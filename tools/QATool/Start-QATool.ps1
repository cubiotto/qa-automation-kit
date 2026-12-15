<#
.SYNOPSIS
  The QA Tool (WP-UX step 7, D-061; SIGNATURE_INDEX section 6.1): serves the QA Tool screens to this PC only and opens
  them in an Edge app window. Started by Automation\QA Tool.cmd (double-click).
.DESCRIPTION
  - One instance per PC: a second start opens a new window on the running one.
  - Listens on http://127.0.0.1:<port>/ only. The first address carries a random key, which becomes a SameSite=Strict
    cookie; any request without it gets 403, so other web pages cannot drive the tool.
  - Jobs run one at a time in hidden child processes (Invoke-QAJob.ps1); their files go to Builds\QA\qatool\jobs\.
  - Quits 3 minutes after the window's last request, or soon after the window closes, but never while a job runs.
  - Developer log: Builds\QA\qatool\qatool.log. ASCII only.
.EXAMPLE
  .\Start-QATool.ps1
  .\Start-QATool.ps1 -NoBrowser    # prints the address instead of opening Edge
#>
param(
    [int]$Port = 0,
    [switch]$NoBrowser,
    [string]$Key           # WP-AUTO step 5 phase 3: a restart after a project switch keeps the window's port and key
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'QAToolLib.ps1')
$web = Join-Path $PSScriptRoot 'web'
$jobsDir = Join-Path $script:QAState 'jobs'
New-Item -ItemType Directory -Force $jobsDir | Out-Null
$instFile = Join-Path $script:QAHome 'instance.json'
$script:Restart = $false

function Open-QAWindow([string]$Url) {
    if ($NoBrowser) { Write-Host "QA Tool: $Url"; return }
    $edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
    if ($edge) { Start-Process $edge -ArgumentList @("--app=$Url", '--start-maximized') } else { Start-Process $Url }
}

# ---------------------------------------------------------------- one instance
$old = Read-QAJson $instFile
if (-not $Key -and $old -and $old.port -and $old.key) {
    $alive = $false
    try { $alive = ((Invoke-WebRequest -UseBasicParsing -TimeoutSec 3 "http://127.0.0.1:$($old.port)/api/ping").Content -eq 'qatool') } catch { }
    if ($alive) { Write-QALog '[QA][tool] already running: opening a window on it'; Open-QAWindow "http://127.0.0.1:$($old.port)/?k=$($old.key)"; exit 0 }
}

# ---------------------------------------------------------------- listen
$bytes = New-Object byte[] 16; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$key = if ($Key -match '^[0-9a-f]{32}$') { $Key } else { -join ($bytes | ForEach-Object { $_.ToString('x2') }) }
$listener = $null
$ports = if ($Port) { @($Port) } else { 48700..48719 }
for ($try = 0; $try -lt 20 -and -not $listener; $try++) {
    foreach ($p in $ports) {
        $l = New-Object System.Net.HttpListener; $l.Prefixes.Add("http://127.0.0.1:$p/")
        try { $l.Start(); $listener = $l; $Port = $p; break } catch { $l.Close() }
    }
    if (-not $listener -and $Key) { Start-Sleep -Milliseconds 250 } else { break }   # a restart waits for the old one to let go
}
if (-not $listener) { throw '[QA][tool] no free port in 48700-48719' }
Write-QAJson ([ordered]@{ port = $Port; key = $key; pid = $PID; started = (Get-Date).ToString('o') }) $instFile
Write-QALog "[QA][tool] QA Tool listening on http://127.0.0.1:$Port/ (pid $PID)"
$origin = "http://127.0.0.1:$Port"

# ---------------------------------------------------------------- jobs
$script:Current = $null      # @{ name; dir; proc }
function Get-JobStatus([string]$Dir) {
    $p = Join-Path $Dir 'status.json'
    for ($i = 0; $i -lt 3; $i++) { try { if (Test-Path $p) { return (Read-QAText $p | ConvertFrom-Json) } else { return $null } } catch { Start-Sleep -Milliseconds 60 } }
    return $null
}
function Get-LogTail([string]$Dir, [int]$N = 12) {
    $f = Join-Path $Dir 'job.log'
    if (-not (Test-Path $f)) { return @() }
    try {
        $fs = [IO.File]::Open($f, 'Open', 'Read', 'ReadWrite'); $sr = New-Object IO.StreamReader($fs)
        $all = $sr.ReadToEnd(); $sr.Close()
        return @($all -split "`r?`n" | Where-Object { $_.Trim() } | Select-Object -Last $N)
    } catch { return @() }
}
function Update-Current {
    if (-not $script:Current) { return }
    if ($script:Current.proc.HasExited) {
        $st = Get-JobStatus $script:Current.dir
        if ($st -and $st.state -eq 'running') {
            # the job died without finishing its status: say so
            $st.state = 'failed'; $st.error = "the job stopped unexpectedly (exit $($script:Current.proc.ExitCode))"
            $st.result = [pscustomobject]@{ lines = @("Something went wrong: the job stopped unexpectedly. See Technical details.") }
            Write-QAJson $st (Join-Path $script:Current.dir 'status.json')
        }
        Write-QALog "[QA][tool] job $($script:Current.name) ended (exit $($script:Current.proc.ExitCode))"
        if ($script:Current.name -eq 'storage') { $script:QASizeCache = @{}; $script:QAPngCache = @{} }   # pictures were rewritten in place
        $script:Current = $null
    }
}
function Start-QAJob([string]$Name, [string]$ArgsJson) {
    $dir = Join-Path $jobsDir ("{0:yyyyMMdd-HHmmss}_{1}" -f (Get-Date), $Name)
    New-Item -ItemType Directory -Force $dir | Out-Null
    $argsFile = Join-Path $dir 'args.json'
    Write-QAText $argsFile $(if ($ArgsJson) { $ArgsJson } else { '{}' })
    $jobScript = Join-Path $PSScriptRoot 'Invoke-QAJob.ps1'
    $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$jobScript`" -Job $Name -JobDir `"$dir`" -ArgsFile `"$argsFile`""
    $proc = Start-Process powershell.exe -ArgumentList $argList -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $dir 'job.log') -RedirectStandardError (Join-Path $dir 'job.err')
    $null = $proc.Handle   # keeps the handle so ExitCode is readable later (PowerShell 5.1)
    $script:Current = @{ name = $Name; dir = $dir; proc = $proc }
    Write-QALog "[QA][tool] job $Name started (pid $($proc.Id)) in $dir"
    return $dir
}
function Get-LastJobs {
    $last = [ordered]@{}
    foreach ($d in (Get-ChildItem $jobsDir -Directory | Sort-Object Name -Descending)) {
        $n = ($d.Name -split '_', 2)[1]
        if (-not $n -or $last.Contains($n)) { continue }   # a folder not named <time>_<job> is not one of this tool's jobs
        if ($script:Current -and $d.FullName -eq $script:Current.dir) { continue }
        $st = Get-JobStatus $d.FullName
        if ($st -and $st.state -ne 'running') { $last[$n] = $st }
    }
    return $last
}

# ---------------------------------------------------------------- responses
$types = @{ '.html' = 'text/html; charset=utf-8'; '.css' = 'text/css; charset=utf-8'; '.js' = 'text/javascript; charset=utf-8'; '.json' = 'application/json; charset=utf-8'
    '.png' = 'image/png'; '.jpg' = 'image/jpeg'; '.md' = 'text/plain; charset=utf-8'; '.txt' = 'text/plain; charset=utf-8'; '.log' = 'text/plain; charset=utf-8'; '.xml' = 'text/plain; charset=utf-8'; '.svg' = 'image/svg+xml' }
function Send-Bytes($Ctx, [int]$Code, [string]$Type, [byte[]]$Body, [hashtable]$Headers = @{}) {
    $res = $Ctx.Response
    try {
        $res.StatusCode = $Code; $res.ContentType = $Type
        $res.Headers['Cache-Control'] = 'no-store'; $res.Headers['X-Content-Type-Options'] = 'nosniff'; $res.Headers['Referrer-Policy'] = 'no-referrer'
        foreach ($k in $Headers.Keys) { $res.Headers[$k] = $Headers[$k] }
        $res.ContentLength64 = $Body.Length
        $res.OutputStream.Write($Body, 0, $Body.Length)
    } catch { } finally { try { $res.Close() } catch { } }
}
function Send-Text($Ctx, [int]$Code, [string]$Type, [string]$Text, [hashtable]$Headers = @{}) { Send-Bytes $Ctx $Code $Type $script:QAUtf8.GetBytes($Text) $Headers }
function Send-Json($Ctx, $Obj, [int]$Code = 200) { Send-Text $Ctx $Code 'application/json; charset=utf-8' ($Obj | ConvertTo-Json -Depth 14 -Compress) }
function Send-File($Ctx, [string]$Path, [hashtable]$Headers = @{}) {
    if (-not (Test-Path $Path -PathType Leaf)) { Send-Text $Ctx 404 'text/plain' 'Not found'; return }
    $ext = [IO.Path]::GetExtension($Path).ToLowerInvariant()
    $type = if ($types.ContainsKey($ext)) { $types[$ext] } else { 'application/octet-stream' }
    Send-Bytes $Ctx 200 $type ([IO.File]::ReadAllBytes($Path)) $Headers
}
function Read-Body($Ctx) {
    $sr = New-Object IO.StreamReader($Ctx.Request.InputStream, [Text.Encoding]::UTF8)
    try { return $sr.ReadToEnd() } finally { $sr.Close() }
}
$denied = '<!doctype html><meta charset="utf-8"><title>QA Tool</title><body style="font-family:Segoe UI,sans-serif;background:#0E141B;color:#EEF2F6;padding:40px"><h1>QA Tool</h1><p>Open the QA Tool by double-clicking <b>QA Tool.cmd</b> in the kit folder.</p></body>'

function Get-Overview {
    $runs = Get-QARunList
    $units = Get-QAUnitRuns
    $phoneRuns = @($runs | Select-Object -First 60)
    return [ordered]@{
        game = (Get-QAGame); place = ($(if ($script:QAKit) { @((Get-QAKitProjects).projects) | Where-Object { $_.root -and [IO.Path]::GetFullPath($_.root) -eq $script:QARepo } | Select-Object -First 1 -ExpandProperty title }));   # rehearsal 2026-10-26: which copy is open
        runs = $phoneRuns; codeChecks = (Get-QACodeChecksSummary)
        unitRuns = @($units | Select-Object -First 20 | ForEach-Object { $rel = $_.FullName.Substring($script:QARepo.Length + 1); [ordered]@{ runId = $_.Name; folder = $rel
                result = $(if ((Get-Content (Join-Path $_.FullName 'unit_report.md') -TotalCount 1 -Encoding UTF8) -match ' - PASS') { 'PASS' } else { 'FAIL' })
                page = $(if (Test-Path (Join-Path $_.FullName 'code_checks.html')) { "$rel\code_checks.html" } else { "$rel\unit_report.html" }) } })
        proofs = @(Get-QAProofList | Select-Object -First 20); gameChanges = @(Get-QAGameChanges); unityOpen = (Test-QAUnityOpen)
        events = $(try { (Get-QAEventCatalog).counts } catch { $null })                       # WP-PICK: for the Expected results card
        log = 'Builds\QA\qatool\qatool.log'
    }
}

# ---------------------------------------------------------------- the loop
$script:LastRequest = Get-Date
$script:ByeAt = $null
$idleLimit = 180
try {
    Open-QAWindow "${origin}/?k=$key"
    while ($true) {
        $async = $listener.BeginGetContext($null, $null)
        while (-not $async.AsyncWaitHandle.WaitOne(1000)) {
            Update-Current
            $idle = ((Get-Date) - $script:LastRequest).TotalSeconds
            $closing = $script:ByeAt -and ((Get-Date) - $script:ByeAt).TotalSeconds -gt 8 -and $script:ByeAt -ge $script:LastRequest.AddSeconds(-1)
            if (-not $script:Current -and ($idle -gt $idleLimit -or $closing)) { Write-QALog '[QA][tool] the window is closed: QA Tool stops'; return }
        }
        $ctx = $listener.EndGetContext($async)
        try {
            $req = $ctx.Request
            $path = $req.Url.AbsolutePath
            if ($path -ne '/api/bye') { $script:LastRequest = Get-Date }
            if ($path -eq '/api/ping') { Send-Text $ctx 200 'text/plain' 'qatool'; continue }
            $cookie = $req.Cookies['qatool']
            $hasKey = ($cookie -and $cookie.Value -eq $key)
            if ($path -eq '/' -and $req.QueryString['k'] -eq $key) {
                Send-File $ctx (Join-Path $web 'index.html') @{ 'Set-Cookie' = "qatool=$key; Path=/; HttpOnly; SameSite=Strict" }; continue
            }
            if (-not $hasKey) { Send-Text $ctx 403 'text/html; charset=utf-8' $denied; continue }
            $o = $req.Headers['Origin']
            if ($req.HttpMethod -eq 'POST' -and $o -and $o -ne $origin) { Send-Text $ctx 403 'text/plain' 'Wrong origin'; continue }
            Update-Current
            if ($path -eq '/' -or $path -eq '/index.html') { Send-File $ctx (Join-Path $web 'index.html'); continue }
            if ($path -match '^/web/([A-Za-z0-9_.-]+)$') { Send-File $ctx (Join-Path $web $Matches[1]); continue }
            if ($path -eq '/api/state') {
                $cur = $null
                if ($script:Current) { $cur = [ordered]@{ name = $script:Current.name; dir = $script:Current.dir.Substring($script:QARepo.Length + 1); status = (Get-JobStatus $script:Current.dir); log = @(Get-LogTail $script:Current.dir) } }
                Send-Json $ctx ([ordered]@{ busy = [bool]$script:Current; current = $cur; last = (Get-LastJobs); now = (Get-Date).ToString('o') }); continue
            }
            # WP-AUTO step 5 phase 3: the Projects page (the kit's list on this PC, add one, update its automation, this PC)
            if ($path -eq '/api/projects' -and $req.HttpMethod -eq 'GET') { Send-Json $ctx (Get-QAProjectsView); continue }
            if ($path -match '^/api/projects/(pick|add|check|updatekit|savegame|getgame)$' -and $req.HttpMethod -eq 'POST') {
                $act = $Matches[1]
                if ($act -ne 'check' -and $script:Current) { Send-Json $ctx @{ error = 'busy'; running = $script:Current.name } 409; continue }
                $b = $null; try { $b = (Read-Body $ctx) | ConvertFrom-Json } catch { }
                $root = if ($b -and $b.root -is [string]) { $b.root.Trim().Trim('"') } else { '' }
                if (-not $root -and $act -notin @('updatekit', 'savegame', 'getgame')) { Send-Json $ctx @{ error = 'Type or paste the game folder first.' } 400; continue }
                try {
                    if ($act -eq 'check') {
                        $rows = Test-QAGameFolder $root; $hasP = [bool](Get-ChildItem (Join-Path $root 'Automation\Projects\*\project.json') -ErrorAction SilentlyContinue)
                        # rehearsal 2026-10-26: say when the kit already has this game's automation (Add then gets it)
                        $stored = $(if (-not $hasP -and $script:QAKit -and (Test-Path (Join-Path $root 'ProjectSettings'))) { Find-QAStoredGame (Get-QAProjectPackage $root) })
                        Send-Json $ctx @{ rows = $rows; hasProfile = $hasP; stored = $stored }; continue
                    }
                    if (-not $script:QAKit) { Send-Json $ctx @{ error = 'The tools are inside a game repo, not the kit: projects are picked in the kit.' } 400; continue }
                    if ($act -eq 'pick') { Select-QAKitProject $root; $lines = @("Opening $root.") }
                    elseif ($act -eq 'add') { $lines = Add-QAKitProject $root ([string]$b.title) ([string]$b.id) }
                    elseif ($act -eq 'savegame') { $lines = Save-QAGameToKit $script:QARepo }   # 6d: the kit's game store
                    elseif ($act -eq 'getgame') { $lines = Get-QAGameFromKit $script:QARepo }
                    else { $lines = Update-QAKitInProject $script:QARepo }
                    foreach ($l in $lines) { Write-QALog "[QA][tool] $act`: $l" }
                    $script:Restart = ($act -in @('pick', 'add', 'getgame'))   # a new or replaced game set is read again
                    Send-Json $ctx @{ ok = $true; lines = $lines; restart = $script:Restart }
                    if ($script:Restart) { break }
                } catch { Send-Json $ctx @{ error = ($_.Exception.Message -replace '^\[QA\]\[[a-z]+\] ', '') } 400 }
                continue
            }
            if (-not $script:QAHasProject -and $path -match '^/api/(overview|project|settings|testcases|catalog)') { Send-Json $ctx @{ noProject = $true }; continue }
            if ($path -eq '/api/overview') { Send-Json $ctx (Get-Overview); continue }
            # WP-TRUST T5 (D-072): the tester manual for the Help page (one fixed file, read as it is now)
            # owner 2026-10-20: the test case guide (Guide button on the Test cases page, and the forms' side panel)
            if ($path -eq '/api/guide') { Send-Json $ctx @{ text = [IO.File]::ReadAllText((Join-Path $script:QADocs 'TEST_CASE_GUIDE.md'), [Text.Encoding]::UTF8) }; continue }
            if ($path -eq '/api/manual') { Send-Json $ctx @{ text = [IO.File]::ReadAllText((Join-Path $script:QADocs 'TESTER_MANUAL.md'), [Text.Encoding]::UTF8) }; continue }
            if ($path -eq '/api/catalog') { Send-Json $ctx (Get-QAEventCatalog); continue }      # WP-PICK: Events in the game code
            if ($path -eq '/api/settings') { Send-Json $ctx (Get-QATestSettingsView); continue }   # step 4b-a: the Test settings card (D-076)
            if ($path -eq '/api/testcases') { Send-Json $ctx (Get-QATestCaseView); continue }   # step 4b-b: the Test cases page
            # 6c (owner review 2026-10-23): report storage. Deleting goes through the 'storage' job; pins and measures here
            if ($path -eq '/api/storage') { Send-Json $ctx (Get-QAStorageView); continue }
            if ($path -match '^/api/version/([A-Za-z0-9._-]+)$') { Send-Json $ctx (Get-QAVersionView $Matches[1]); continue }
            if ($path -eq '/api/storage/estimate') { Send-Json $ctx (Compress-QARuns -DryRun); continue }
            if ($path -eq '/api/storage/pin' -and $req.HttpMethod -eq 'POST') {
                $b = $null; try { $b = (Read-Body $ctx) | ConvertFrom-Json } catch { }
                if (-not $b -or -not ($b.name -is [string]) -or $b.name -notmatch '^[A-Za-z0-9._-]+$') { Send-Json $ctx @{ error = 'bad name' } 400; continue }
                $pins = Set-QAPin $b.name ([bool]$b.on); Send-Json $ctx @{ pins = $pins }; continue
            }
            if ($path -eq '/api/project' -and $req.HttpMethod -eq 'GET') { Send-Json $ctx (Get-QAProjectView); continue }   # WP-AUTO: the Project page
            if ($path -eq '/api/project/local' -and $req.HttpMethod -eq 'POST') {
                if ($script:Current) { Send-Json $ctx @{ error = 'busy'; running = $script:Current.name } 409; continue }
                $b = $null; try { $b = (Read-Body $ctx) | ConvertFrom-Json } catch { }
                if (-not $b) { Send-Json $ctx @{ error = 'bad settings' } 400; continue }
                Send-Json $ctx (Set-QAProjectLocal $b); continue
            }
            if ($path -match '^/api/joblog/([A-Za-z0-9_-]+)$') {
                $d = Join-Path $jobsDir $Matches[1]
                Send-Json $ctx ([ordered]@{ log = @(Get-LogTail $d 400) }); continue
            }
            if ($path -match '^/api/job/([a-z]+)$' -and $req.HttpMethod -eq 'POST') {
                $name = $Matches[1]
                if ($name -notin @('look', 'sync', 'codechecks', 'build', 'prove', 'sheet', 'coverage', 'pick', 'autotest', 'settings', 'testcase', 'storage')) { Send-Json $ctx @{ error = 'unknown job' } 404; continue }
                if ($script:Current) { Send-Json $ctx @{ error = 'busy'; running = $script:Current.name } 409; continue }
                $body = Read-Body $ctx
                if ($body) { try { $null = $body | ConvertFrom-Json } catch { Send-Json $ctx @{ error = 'bad arguments' } 400; continue } }
                $dir = Start-QAJob $name $body
                Send-Json $ctx @{ started = $name; dir = $dir.Substring($script:QARepo.Length + 1) }; continue
            }
            if ($path -eq '/api/bye' -and $req.HttpMethod -eq 'POST') { $script:ByeAt = Get-Date; Send-Text $ctx 200 'text/plain' 'bye'; continue }
            if ($path -match '^/files/(.+)$') {
                $rel = [Uri]::UnescapeDataString($Matches[1]) -replace '/', '\'
                $full = [IO.Path]::GetFullPath((Join-Path $script:QARepo $rel))
                $okRoots = @((Join-Path $script:QARepo 'Automation\DebugLogs\'), (Join-Path $script:QARepo 'Builds\QA\'))
                if (@($okRoots | Where-Object { $full.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) }).Count -eq 0 -or $full -match '\.(apk|aab|keystore|jks)$') { Send-Text $ctx 403 'text/plain' 'Not allowed'; continue }
                Send-File $ctx $full; continue
            }
            Send-Text $ctx 404 'text/plain' 'Not found'
        } catch {
            Write-QALog "[QA][tool] request failed: $($_.Exception.Message)"
            try { Send-Text $ctx 500 'text/plain' 'Error' } catch { }
        }
    }
} finally {
    $listener.Close()
    $cur = Read-QAJson $instFile
    if ($cur -and $cur.pid -eq $PID) { Remove-Item $instFile -ErrorAction SilentlyContinue }
    if ($script:Restart) {
        # another project was picked: everything is read again by a fresh tool on the same port and key; the window reloads
        Write-QALog '[QA][tool] project switched: restarting'
        Start-Process powershell.exe -WindowStyle Hidden -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -NoBrowser -Port $Port -Key $key"
    }
}
