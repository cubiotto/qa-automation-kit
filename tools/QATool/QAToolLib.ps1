<#
.SYNOPSIS
  The QA Tool's shared functions (WP-UX step 7, D-061; SIGNATURE_INDEX section 6.1), dot-sourced by Start-QATool.ps1 and
  Invoke-QAJob.ps1. Read-only status (the phone, the reports, the copies of the expected results, the code checks, the
  game files) and the PC report page writer. Every job that changes something calls the scripts in the kit tools folder.
  ASCII only (PowerShell 5.1 reads BOM-less scripts as ANSI).
#>
. (Join-Path $PSScriptRoot '..\ProjectLib.ps1')                     # WP-AUTO: the project profile
$script:QAToolDir = $PSScriptRoot
$script:QATools = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$script:QAUtf8 = New-Object Text.UTF8Encoding($false)
# WP-AUTO step 5 phase 3: run from the kit, the tool may have no project yet (only the Projects page works then). The
# window's own files (instance, log) live in the kit's .state; a job's files live in its project's Builds\QA\qatool.
$script:QAKit = Get-QAKitInfo
$script:QAHasProject = $true
try { $null = Get-QAProjectRoot } catch { $script:QAHasProject = $false }
if ($script:QAHasProject) {
    . (Join-Path $PSScriptRoot '..\SpecLib.ps1')
    $script:QARepo = $script:SpecRepo
    $script:QAState = Join-Path $script:QARepo 'Builds\QA\qatool'
    $script:QALogs = Join-Path $script:QARepo 'Automation\DebugLogs'
    $script:QAProject = Get-QAProject
    $script:QAAdb = $script:QAProject.Local.adb
} else {
    $script:QARepo = $script:QAKit.root
    $script:QAState = $script:QAKit.state
    $script:SpecDir = Join-Path $script:QAKit.state 'no-project'   # never read: only the Projects page works without a game
}
$script:QAHome = if ($script:QAKit) { $script:QAKit.state } else { $script:QAState }
$script:QADocs = if ($script:QAKit) { Join-Path $script:QAKit.root 'docs' } else { Join-Path $script:QARepo 'Automation\Docs' }
New-Item -ItemType Directory -Force $script:QAState, $script:QAHome | Out-Null

function Read-QAText([string]$Path) { return [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) }
function Write-QAText([string]$Path, [string]$Text) { [IO.File]::WriteAllText($Path, $Text, $script:QAUtf8) }
function Write-QAJson($Obj, [string]$Path) { Write-QAText $Path ($Obj | ConvertTo-Json -Depth 12) }
function Read-QAJson([string]$Path) { if (Test-Path $Path) { return (Read-QAText $Path | ConvertFrom-Json) }; return $null }
# The game's settings as the QA Tool has always read them, now from the project profile (project.json + this PC's
# local.json; WP-AUTO step 1). Re-read each call, so an edit of this PC's settings applies at once.
function Get-QAGame {
    $p = Get-QAProject $script:QAProject.id
    return [pscustomobject][ordered]@{ game = $p.id.ToLowerInvariant(); title = $p.title; package = $p.android.package; phones = @($p.Local.phones)
        phoneSpecs = @($p.expected.phoneSpecs); names = $p.names; durations = $p.durations }
}
function Write-QALog([string]$Line) {
    $l = "{0:yyyy-MM-dd HH:mm:ss} {1}" -f (Get-Date), $Line
    try { [IO.File]::AppendAllText((Join-Path $script:QAHome 'qatool.log'), $l + "`r`n", $script:QAUtf8) } catch { }
    Write-Host $l
}

# adb without letting its stderr progress ("1 file pulled") become an error; returns the output lines.
function Invoke-QAAdb([string[]]$AdbArgs) {
    $ErrorActionPreference = 'Continue'
    $out = & $script:QAAdb @AdbArgs 2>$null
    return @($out | ForEach-Object { [string]$_ })
}

# ---------------------------------------------------------------- the PC helper (WP-AUTO step 3e, D-074)
# An automatic run started by the QA Tool has the PC as helper: the phone writes QAAutomation/pc/request.json when a test
# must leave the app or close it; this does it for real with adb (keys and launching only, never a tap on the screen) and
# writes pc/done.json back. Refused while an ad has focus (D-054). Returns the answer, or $null when no request waits.
function Invoke-QAPcStep($Phone, [string]$Package) {
    $dir = "/sdcard/Android/data/$Package/files/QAAutomation/pc"
    $txt = (Invoke-QAAdb @('-s', $Phone.serial, 'shell', "cat $dir/request.json 2>/dev/null")) -join "`n"
    if (-not $txt -or $txt -notmatch '"id"') { return $null }
    try { $req = $txt | ConvertFrom-Json } catch { return $null }
    Invoke-QAAdb @('-s', $Phone.serial, 'shell', "rm -f $dir/request.json") | Out-Null
    $done = [ordered]@{ id = [string]$req.id; action = [string]$req.action; ok = $true; did = ''; why = $null; utc = '' }
    $focus = (Invoke-QAAdb @('-s', $Phone.serial, 'shell', 'dumpsys window | grep mCurrentFocus')) -join ' '
    $launch = { Invoke-QAAdb @('-s', $Phone.serial, 'shell', "monkey -p $Package -c android.intent.category.LAUNCHER 1 >/dev/null 2>&1") | Out-Null }
    $answer = {
        $done.utc = (Get-Date).ToUniversalTime().ToString('o')
        $local = Join-Path $env:TEMP "qa-done-$([guid]::NewGuid().ToString('N')).json"
        [IO.File]::WriteAllText($local, ($done | ConvertTo-Json -Compress), (New-Object Text.UTF8Encoding($false)))
        Invoke-QAAdb @('-s', $Phone.serial, 'push', $local, "$dir/done.json") | Out-Null
        Remove-Item $local -Force -ErrorAction SilentlyContinue
    }
    if ($focus -match 'AppLovin|FullscreenActivity|AdActivity') {
        $done.ok = $false; $done.why = 'an ad has focus on the phone, and the PC never presses keys over an ad (D-054)'
        & $answer
    }
    elseif ($done.action -eq 'leave') {
        $away = [Math]::Max(1, [Math]::Min(60, [double]$req.seconds))
        Invoke-QAAdb @('-s', $Phone.serial, 'shell', 'input keyevent KEYCODE_HOME') | Out-Null
        Start-Sleep -Milliseconds ([int]($away * 1000))
        & $launch
        $done.did = "the Home key, $away s away, then the game opened from its icon"
        & $answer
    }
    elseif ($done.action -eq 'relaunch') {
        # what a player does: Home (the game saves as it goes to the background), close it, open it again
        Invoke-QAAdb @('-s', $Phone.serial, 'shell', 'input keyevent KEYCODE_HOME') | Out-Null
        Start-Sleep -Seconds 2
        Invoke-QAAdb @('-s', $Phone.serial, 'shell', "am force-stop $Package") | Out-Null
        # step 4b-c: a Saved progress case's Away seconds keep the game closed that long (1 s when not given)
        $closed = [Math]::Max(1, [Math]::Min(120, [double]$req.seconds))
        Start-Sleep -Milliseconds ([int]($closed * 1000))
        $done.did = "the Home key, the game closed for $closed s, then opened from its icon"
        & $answer                                                   # before the launch: the phone reads it after its boot
        & $launch
    }
    else { $done.ok = $false; $done.why = "unknown request '$($done.action)'"; & $answer }
    Write-QALog "[QA][tool] phone asked the PC to $($done.action) ($($req.test)): $(if ($done.ok) { $done.did } else { 'refused: ' + $done.why })"
    return $done
}

# ---------------------------------------------------------------- the phone
# found, serial, name, installed, version, installedAt, reason
function Find-QAPhone {
    $game = Get-QAGame
    $r = [ordered]@{ found = $false; serial = ''; name = ''; installed = $false; version = ''; installedAt = ''; reason = '' }
    if (-not (Test-Path $script:QAAdb)) { $r.reason = 'adb is not installed (Android SDK platform-tools)'; return $r }
    $list = { @(Invoke-QAAdb @('devices') | Where-Object { $_ -match "^(\S+)\s+device$" } | ForEach-Object { ($_ -split '\s+')[0] }) }
    $devices = & $list
    if ($devices.Count -eq 0) {
        foreach ($p in @($game.phones)) { if ($p.serial -match ':') { Invoke-QAAdb @('connect', $p.serial) | Out-Null } }
        $devices = & $list
    }
    if ($devices.Count -eq 0) { $r.reason = 'no phone answered (is BlueStacks running?)'; return $r }
    $serial = $null
    foreach ($p in @($game.phones)) { if ($devices -contains $p.serial) { $serial = $p.serial; $r.name = $p.name; break } }
    if (-not $serial) { $serial = $devices[0] }
    $r.found = $true; $r.serial = $serial
    if (-not $r.name) { $r.name = ((Invoke-QAAdb @('-s', $serial, 'shell', 'getprop ro.product.model')) -join '').Trim() }
    $pkg = $game.package
    $dump = Invoke-QAAdb @('-s', $serial, 'shell', "dumpsys package $pkg")
    $vn = $dump | Where-Object { $_ -match 'versionName=' } | Select-Object -First 1
    if ($vn) {
        $r.installed = $true
        $r.version = ($vn -replace '.*versionName=', '').Trim()
        $lu = $dump | Where-Object { $_ -match 'lastUpdateTime=' } | Select-Object -First 1
        if ($lu) { $r.installedAt = ($lu -replace '.*lastUpdateTime=', '').Trim() }
    }
    return $r
}

# ---------------------------------------------------------------- reports
# Test-case names from the main copy, for reports made before the Title column (as QAWords.CaseName does on the phone).
function Get-QACaseTitles {
    $titles = @{}
    try { foreach ($sc in @((Read-Spec (Join-Path $script:SpecDir 'tracking_plan.json')).scenarios)) { if ($sc.title) { $titles[[string]$sc.id] = [string]$sc.title } } } catch { }
    return $titles
}
# Live Check and other phone runs copied to Automation\DebugLogs\<date>_<model>_<runId>
# ---------------------------------------------------------------- Test settings (WP-AUTO step 4b-a, D-076, SIGNATURE_INDEX 18)
$script:QASettingsPath = Join-Path $script:SpecDir 'test_settings.json'
$script:QASetOrder = [ordered]@{ CONTRACT = 'Test build is safe'; FLOW = 'Feature unlocks'; TRK = 'Tracking events'; REG = 'Saved progress'; LVL = 'Every level' }
# The set ids switched off for Run all (entries with no dash).
function Get-QASetsOff {
    if (-not (Test-Path $script:QASettingsPath)) { return @() }
    # foreach, not the pipeline: Get-JsonList returns its array whole (an empty list would come through as one item)
    $ids = @(); foreach ($x in (Get-JsonList (Read-Spec $script:QASettingsPath) 'off')) { $t = [string](Get-JsonText $x 'test'); if ($t -and $t -notmatch '-') { $ids += $t } }
    return $ids
}
# The card's data: the values, the tests switched off, and the tests of each set from its newest report (self-checks left
# out; a template with many cases, such as LVL-PLAY-001..060, is one row).
function Get-QATestSettingsView {
    $m = if (Test-Path $script:QASettingsPath) { Read-Spec $script:QASettingsPath } else { $null }
    $vals = [ordered]@{}; $set = if ($m) { Get-JsonProp $m 'settings' } else { $null }
    foreach ($k in $script:TestSettingKeys.Keys) { $v = if ($set) { Get-JsonProp $set $k } else { $null }; $vals[$k] = $(if ($null -ne $v -and "$v" -ne '') { [int]$v } else { $null }) }
    $off = @(); if ($m) { foreach ($x in (Get-JsonList $m 'off')) { if (Get-JsonText $x 'test') { $off += [ordered]@{ test = [string](Get-JsonText $x 'test'); title = [string](Get-JsonText $x 'title'); note = [string](Get-JsonText $x 'note') } } } }
    $limits = [ordered]@{}; foreach ($k in $script:TestSettingKeys.Keys) { $limits[$k] = [ordered]@{ min = $script:TestSettingKeys[$k].min; max = $script:TestSettingKeys[$k].max; what = $script:TestSettingKeys[$k].what } }
    $runs = @(Get-QARunList)
    $sets = @()
    foreach ($s in $script:QASetOrder.Keys) {
        $tests = @(); $from = ''
        $run = $runs | Where-Object { $_.suite -eq $s -and $_.result -notin @('INCOMPLETE', 'UNREADABLE') } | Select-Object -First 1
        if ($run) {
            $from = $run.runId
            try {
                $j = Read-QAText (Join-Path $script:QARepo ($run.folder + '\report.json')) | ConvertFrom-Json
                $real = @($j.tests | Where-Object { -not $_.expectedResult -and $_.id -notmatch '-9\d\d$' })
                $groups = $real | Group-Object { $id = [string]$_.id; if ($id -match '^(.+)-\d{3}$') { $Matches[1] } else { $id } }
                foreach ($g in $groups) {
                    if ($g.Count -gt 3) { $tests += [ordered]@{ id = $g.Name; title = "all $($g.Count) cases ($(($g.Group | Select-Object -First 1).id) to $(($g.Group | Select-Object -Last 1).id))" } }
                    else { foreach ($t in $g.Group) { $tests += [ordered]@{ id = [string]$t.id; title = [string]$t.title } } }
                }
            } catch { }
        }
        $sets += [ordered]@{ suite = $s; name = $script:QASetOrder[$s]; tests = @($tests); fromRun = $from }
    }
    return [ordered]@{ found = [bool]$m; revision = $(if ($m) { [int](Get-JsonProp $m 'revision') } else { 0 }); settings = $vals; limits = $limits; off = @($off); sets = @($sets) }
}

# ---------------------------------------------------------------- Test cases (WP-AUTO step 4b-b, SIGNATURE_INDEX 19)
$script:QATrackingPath = Join-Path $script:SpecDir 'tracking_plan.json'
# The steps the phone plays by itself (TrackingPlay.Actions); anything else makes a case Skipped in an automatic run.
$script:QACaseActions = @('level.load', 'level.win', 'wait', 'booster.use', 'level.lose', 'level.restart', 'home.back', 'level.resume', 'app.unfocus', 'app.focus')
function Get-QATestCaseView {
    # step 5: a new game has no expected results yet: an empty page, not an error
    $tp = if (Test-Path $script:QATrackingPath) { Read-Spec $script:QATrackingPath } else { [pscustomobject]@{ revision = 0; events = @(); scenarios = @() } }
    $events = @(); foreach ($e in (Get-JsonList $tp 'events')) {
        $ps = @(); foreach ($p in (Get-JsonList $e 'params')) { $ps += [ordered]@{ name = [string](Get-JsonText $p 'name'); type = [string](Get-JsonText $p 'type') } }
        $events += [ordered]@{ name = [string](Get-JsonText $e 'name'); params = @($ps); notTested = [bool](Get-JsonProp $e 'notTested') }
    }
    $boosters = @(); $uf = Join-Path $script:SpecDir 'unlock_flow.json'
    if (Test-Path $uf) { foreach ($u in (Get-JsonList (Read-Spec $uf) 'unlocks')) { $f = [string](Get-JsonText $u 'feature'); if ($f -like 'booster.*') { $boosters += $f.Substring(8) } } }
    # step 4b-c (SIGNATURE_INDEX 20): the Saved progress cases and Level cases (level_spec), and the words a Level case may check
    $ls = if (Test-Path $script:QALevelPath) { Read-Spec $script:QALevelPath } else { $null }
    $words = Get-LevelFactWords $script:QAProject.id
    $facts = @(); if ($words) { foreach ($k in $words.Keys) { $facts += [ordered]@{ word = $k; popup = [bool]$words[$k].popup; claim = [bool]$words[$k].claim } } }
    $gw = Get-GameRuleWords $script:QAProject.id; $rf = @(); $rw = @()
    if ($gw) {
        $seenF = @{}
        foreach ($f in $gw.features.Values) { if ($seenF.ContainsKey($f.id)) { continue }; $seenF[$f.id] = 1; $rf += [ordered]@{ id = $f.id; name = $f.name; screen = $f.screen; save = $f.save; stored = $f.stored; event = $f.event } }
        $rw = @($gw.whens.Values)
    }
    return [ordered]@{ revision = [int](Get-JsonProp $tp 'revision'); events = @($events); cases = @(foreach ($x in (Get-JsonList $tp 'scenarios')) { $x }); boosters = @($boosters); actions = $script:QACaseActions
        levelRevision = $(if ($ls) { [int](Get-JsonProp $ls 'revision') } else { 0 }); resumeCases = @(if ($ls) { foreach ($x in (Get-JsonList $ls 'resumeCases')) { $x } })
        levelCases = @(if ($ls) { foreach ($x in (Get-JsonList $ls 'levelCases')) { $x } }); levelFacts = @($facts); leaveWords = @($script:ResumeLeave); whenWords = @($script:LevelCaseWhen)
        # step 4b-e (SIGNATURE_INDEX 22): the Game rules, and the features and happenings a rule may name (the game map)
        gameRules = @(if ($ls) { foreach ($x in (Get-JsonList $ls 'gameRules')) { $x } }); ruleFeatures = @($rf); ruleWhens = @($rw); ruleReadings = @($script:GameRuleReadings) }
}
$script:QALevelPath = Join-Path $script:SpecDir 'level_spec.json'

# Speed (owner 2026-10-23, "delays while pressing buttons"): each run's row is kept in memory and read again only when its
# folder or its report.json changed (the folder's time changes when a page or the report is written into it).
if (-not $script:QARunCache) { $script:QARunCache = @{} }
function Get-QARunList {
    $runs = @()
    if (-not (Test-Path $script:QALogs)) { return @() }
    $titles = $null
    foreach ($d in (Get-ChildItem $script:QALogs -Directory)) {
        if ($d.Name -notmatch '^\d{4}-\d{2}-\d{2}_.+?_(\d{8}-\d{6}_([a-z]+)_.+)$') { continue }
        $runId = $Matches[1]; $suite = $Matches[2].ToUpperInvariant()
        $rjf = Join-Path $d.FullName 'report.json'
        $stamp = "$($d.LastWriteTimeUtc.Ticks)|$(if (Test-Path $rjf) { (Get-Item $rjf).LastWriteTimeUtc.Ticks })"
        $hit = $script:QARunCache[$d.FullName]
        if ($hit -and $hit.stamp -eq $stamp) { $runs += $hit.row; continue }
        if ($null -eq $titles) { $titles = Get-QACaseTitles }
        $o = [ordered]@{ runId = $runId; suite = $suite; folder = $d.FullName.Substring($script:QARepo.Length + 1); result = ''; problems = 0; title = ''; startNeeded = ''; startSetUp = $false; page = '' }
        $rj = Join-Path $d.FullName 'report.json'
        if (Test-Path $rj) {
            try {
                $j = Read-QAText $rj | ConvertFrom-Json
                $o.result = [string]$j.run.result; $o.problems = [int]$j.counts.fail
                if ($j.module -and $j.module.scenario) { $id = [string]$j.module.scenario.id; $o.title = [string]$(if ($j.module.scenario.title) { $j.module.scenario.title } elseif ($titles.ContainsKey($id)) { $titles[$id] } else { $id }) }
                if ($j.module -and $j.module.start) { $o.startNeeded = [string]$j.module.start.needed; $o.startSetUp = [bool]$j.module.start.setUp }
            } catch { $o.result = 'UNREADABLE' }
        } else { $o.result = 'INCOMPLETE' }
        if (Test-Path (Join-Path $d.FullName 'live_check.html')) { $o.page = $o.folder + '\live_check.html' }
        elseif (Test-Path (Join-Path $d.FullName 'autotest.html')) { $o.page = $o.folder + '\autotest.html' }
        elseif (Test-Path (Join-Path $d.FullName 'report.html')) { $o.page = $o.folder + '\report.html' }
        $row = [pscustomobject]$o
        $script:QARunCache[$d.FullName] = @{ stamp = $stamp; row = $row }
        $runs += $row
    }
    return @($runs | Sort-Object runId -Descending)
}

# Copies the phone's runs that are not on the PC yet (or were still running when copied), and writes their PC pages.
function Copy-QANewRuns($Phone) {
    $game = Get-QAGame
    $remote = "/sdcard/Android/data/$($game.package)/files/QAAutomation/Runs"
    $onPhone = @(Invoke-QAAdb @('-s', $Phone.serial, 'shell', "ls $remote 2>/dev/null") | ForEach-Object { $_.Trim() } | Where-Object { $_ -match '^\d{8}-\d{6}_' })
    $local = @{}; foreach ($r in (Get-QARunList)) { $local[$r.runId] = $r }
    $copied = @()
    foreach ($id in $onPhone) {
        $have = $local[$id]
        if ($have -and $have.result -notin @('INCOMPLETE', 'RUNNING', 'UNREADABLE', '')) { continue }
        try { & (Join-Path $script:QATools 'Pull-Runs.ps1') -Serial $Phone.serial -RunId $id | Out-Null } catch { Write-QALog "[QA][tool] copy of $id failed: $($_.Exception.Message)"; continue }
        $copied += $id
    }
    Update-QAPages $Phone.name $copied
    return , @($copied)
}

# Writes the PC page of every Live Check that has none, was just copied, or whose page is older than the renderer
# (web\*.js, qa.css), and the pages of the latest code checks likewise. Pages only: no report data changes.
function Update-QAPages([string]$PhoneName, [string[]]$Copied = @()) {
    $web = Join-Path $script:QAToolDir 'web'
    $renderer = (@(Get-ChildItem $web -File | Where-Object { $_.Extension -in @('.js', '.css') -and $_.Name -ne 'app.js' }) | Sort-Object LastWriteTime -Descending | Select-Object -First 1).LastWriteTime
    foreach ($r in (Get-QARunList)) {
        # a Live Check gets its report page; an automatic run (WP-AUTO step 3) its own plain page
        if ($r.suite -in @('SELF')) { continue }
        $dir = Join-Path $script:QARepo $r.folder
        $page = Join-Path $dir $(if ($r.suite -eq 'VAL') { 'live_check.html' } else { 'autotest.html' })
        if (($Copied -contains $r.runId) -or -not (Test-Path $page) -or (Get-Item $page).LastWriteTime -lt $renderer) {
            if (Test-Path (Join-Path $dir 'report.json')) {
                try { if ($r.suite -eq 'VAL') { Write-QALiveCheckPage $dir $PhoneName } else { Write-QAAutoTestPage $dir $PhoneName } }
                catch { Write-QALog "[QA][tool] page for $($r.runId) failed: $($_.Exception.Message)" }
            }
        }
    }
    $u = @(Get-QAUnitRuns) | Select-Object -First 1
    if ($u) {
        $cc = Join-Path $u.FullName 'code_checks.html'
        if ((Test-Path (Join-Path $u.FullName 'coverage.json')) -and (-not (Test-Path $cc) -or (Get-Item $cc).LastWriteTime -lt $renderer)) {
            try { Write-QACodeChecksPages $u.FullName } catch { Write-QALog "[QA][tool] code checks pages failed: $($_.Exception.Message)" }
        }
    }
}

# ---------------------------------------------------------------- the copies of the expected results (D-058)
# Flattened content values of a spec (SpecLib's row keys), for row-by-row comparisons.
function Get-QAFlat($Spec) { $o = [ordered]@{}; if ($Spec) { Add-SpecFlat (Get-SpecContentNode $Spec $true) '' $o }; return $o }
# The rows that differ between the copies given (a hashtable place -> spec), at most $Max.
function Get-QADiffRows([hashtable]$Copies, [string[]]$Order, [int]$Max = 40) {
    $flat = @{}; foreach ($k in $Order) { $flat[$k] = Get-QAFlat $Copies[$k] }
    $keys = New-Object System.Collections.ArrayList
    foreach ($k in $Order) { foreach ($key in $flat[$k].Keys) { if (-not $keys.Contains($key)) { [void]$keys.Add($key) } } }
    $rows = @()
    foreach ($key in $keys) {
        $vals = [ordered]@{}; $distinct = @{}
        foreach ($k in $Order) { $v = if ($flat[$k].Contains($key)) { [string]$flat[$k][$key] } else { $null }; $vals[$k] = $v; $distinct["$v"] = 1 }
        if ($distinct.Count -gt 1) { $vals['key'] = $key; $rows += [pscustomobject]$vals }
        if ($rows.Count -ge $Max) { break }
    }
    return , $rows
}

# Per spec, without writing anything: state = match | phone-edits | sheet-edits | pc-edits | phone-older | same-edits |
# two-places (places = the two that differ) | sheet-error; plus the differing rows. -Phone = Find-QAPhone's result.
# Speed (owner 2026-10-23): a spec's fingerprint (Get-SpecSha) takes about 0.25 s, and the phone check needed about 15
# of them plus a full import of the sheet's CSV files. Fingerprints are kept on disk (qatool\fingerprints.json) under a
# key made from the exact text they came from (the master file, the phone's copy, the sheet's tabs), so an unchanged
# copy is never measured or imported again. Same algorithm, same values: only the repeat work is skipped.
function Get-QATextKey([string]$Text) {
    $h = [Security.Cryptography.SHA256]::Create()
    try { $b = $h.ComputeHash([Text.Encoding]::UTF8.GetBytes($Text)) } finally { $h.Dispose() }
    return (-join ($b[0..11] | ForEach-Object { $_.ToString('x2') }))
}
function Get-QAShaCache {
    if ($null -eq $script:QAShaCache) {
        $script:QAShaCache = @{}; $script:QAShaDirty = $false
        $j = $null; try { $j = Read-QAJson (Join-Path $script:QAState 'fingerprints.json') } catch { }
        if ($j) { foreach ($p in $j.PSObject.Properties) { $script:QAShaCache[$p.Name] = [string]$p.Value } }
    }
    return $script:QAShaCache
}
function Get-QASpecShaFor($Spec, [string]$Key) {
    $c = Get-QAShaCache
    if ($Key -and $c.ContainsKey($Key)) { return $c[$Key] }
    $s = Get-SpecSha $Spec
    if ($Key) { $c[$Key] = $s; $script:QAShaDirty = $true }
    return $s
}
function Save-QAShaCache {
    if (-not $script:QAShaDirty -or $null -eq $script:QAShaCache) { return }
    $o = [ordered]@{}; foreach ($k in @($script:QAShaCache.Keys | Select-Object -Last 2000)) { $o[$k] = $script:QAShaCache[$k] }
    try { Write-QAJson ([pscustomobject]$o) (Join-Path $script:QAState 'fingerprints.json'); $script:QAShaDirty = $false } catch { }
}
function Get-QASpecStatus($Phone, [switch]$ReadOnline, [string]$Source) {
    $game = Get-QAGame
    $specDir = $script:SpecDir
    $names = @($script:SpecNames | Where-Object { Test-Path (Join-Path $specDir "$_.json") })
    $masters = @{}; $mKey = @{}
    foreach ($n in $names) { $f = Join-Path $specDir "$n.json"; $masters[$n] = Read-Spec $f; $mKey[$n] = 'm|' + (Get-QATextKey (Read-QAText $f)) }
    # the sheet: one import per source location (as Sync-Specs.ps1 groups them); a sheet unchanged since the last look is
    # not imported again: its fingerprints come from the cache, and the import happens only if a sheet copy is needed
    $csv = @{}; $csvErr = @{}; $csvLoc = @{}; $online = @{}; $csvSha = @{}; $csvKey = @{}
    $groups = @{}
    foreach ($n in $names) { $loc = if ($Source) { ConvertTo-SpecLocation $Source } else { Get-JsonText (Get-JsonProp $masters[$n] 'sync') 'csv' }; $csvLoc[$n] = $loc; if ($loc) { if (-not $groups.ContainsKey($loc)) { $groups[$loc] = @() }; $groups[$loc] += $n } }
    $importGroup = {
        param($loc, $src)
        try {
            Reset-SpecProblems
            $imp = Import-SpecBook $src.Book $game.game $src.Label
            $script:QASheetWarnings = @($script:Warnings | ForEach-Object { "$($_.where): $($_.message)" })
            if ($script:Errors.Count -gt 0) { foreach ($n in $groups[$loc]) { $csvErr[$n] = (@($script:Errors | ForEach-Object { "$($_.where): $($_.message)" }) -join '; ') } }
            else { foreach ($n in $groups[$loc]) { if ($imp.Specs.Contains($n)) { $csv[$n] = $imp.Specs[$n] } } }
        } catch { foreach ($n in $groups[$loc]) { $csvErr[$n] = $_.Exception.Message } }
    }
    $srcOf = @{}
    foreach ($loc in $groups.Keys) {
        $parts = @($loc -split ',' | Where-Object { $_ })
        $isOnline = @($parts | Where-Object { Test-SpecLocationOnline $_ }).Count -gt 0
        foreach ($n in $groups[$loc]) { $online[$n] = $isOnline }
        if ($isOnline -and -not $ReadOnline) { foreach ($n in $groups[$loc]) { $csvErr[$n] = 'online' }; continue }
        try { $src = Read-SpecSource @($parts | ForEach-Object { Resolve-SpecLocation $_ }) } catch { foreach ($n in $groups[$loc]) { $csvErr[$n] = $_.Exception.Message }; continue }
        $srcOf[$loc] = $src
        $cache = Get-QAShaCache
        $bookKey = $(if ($isOnline) { '' } else { Get-QATextKey ($game.game + '|' + ($src.Book | ConvertTo-Json -Depth 8 -Compress)) })
        $known = $bookKey -and $cache.ContainsKey("sheetok|$bookKey") -and @($groups[$loc] | Where-Object { -not $cache.ContainsKey("c|$bookKey|$_") }).Count -eq 0
        if ($known) { foreach ($n in $groups[$loc]) { $v = $cache["c|$bookKey|$n"]; if ($v -ne '-') { $csvSha[$n] = $v; $csvKey[$n] = "c|$bookKey|$n" } } ; continue }
        & $importGroup $loc $src
        if ($bookKey -and -not @($groups[$loc] | Where-Object { $csvErr.ContainsKey($_) }).Count) {
            foreach ($n in $groups[$loc]) { if ($csv.ContainsKey($n)) { $csvSha[$n] = Get-QASpecShaFor $csv[$n] "c|$bookKey|$n" } else { $cache["c|$bookKey|$n"] = '-' } }
            $cache["sheetok|$bookKey"] = '1'; $script:QAShaDirty = $true
        }
    }
    # a sheet copy, imported now if the cache let the import be skipped
    $sheetCopy = { param($n) if (-not $csv.ContainsKey($n) -and $srcOf.ContainsKey($csvLoc[$n])) { & $importGroup $csvLoc[$n] $srcOf[$csvLoc[$n]] }; $csv[$n] }
    # the phone
    $t = $null; $onDevice = @()
    if ($Phone -and $Phone.found) { $t = New-DeviceTarget $Phone.serial $null; $onDevice = Get-DeviceSpecNames $t }
    $out = @()
    foreach ($n in $names) {
        $m = $masters[$n]; $mSha = Get-QASpecShaFor $m $mKey[$n]
        $s = [ordered]@{ name = $n; state = 'match'; notes = @(); places = @(); rows = @(); revision = [int](Get-JsonProp $m 'revision'); sheet = ''; phone = ''; error = ''; sheetAt = [string]$csvLoc[$n] }
        # sheet vs main copy
        $c = $null; $cSha = $null
        if (-not $csvLoc[$n]) { $s.sheet = 'none' }
        elseif ($csvErr.ContainsKey($n)) { $s.sheet = $(if ($csvErr[$n] -eq 'online') { 'online' } else { 'error' }); if ($s.sheet -eq 'error') { $s.error = $csvErr[$n] } }
        elseif (-not $csv.ContainsKey($n) -and -not $csvSha.ContainsKey($n)) { $s.sheet = 'pc-edits' }
        else {
            $cSha = if ($csvSha.ContainsKey($n)) { $csvSha[$n] } else { Get-SpecSha $csv[$n] }
            $s.sheet = switch (Get-SyncDecision (Get-JsonText (Get-JsonProp $m 'sync') 'csvSha') $cSha $mSha) { 'same' { 'same' } 'take-left' { 'sheet-edits' } 'take-right' { 'pc-edits' } default { 'conflict' } }
            if ($s.sheet -ne 'same') { $c = & $sheetCopy $n }
        }
        # phone vs main copy
        $d = $null; $dSha = $null
        if (-not $t -or @($game.phoneSpecs) -notcontains $n) { $s.phone = $(if ($t) { 'n/a' } else { 'no-phone' }) }
        elseif ($onDevice -notcontains $n) { $s.phone = 'baked' }
        else {
            $dText = $null; try { $dText = Read-DeviceSpecText $t $n; $d = ConvertFrom-SpecJsonText $dText } catch { $d = $null }
            if (-not $d) { $s.phone = 'unreadable' }
            else { $dSha = Get-QASpecShaFor $d ('p|' + (Get-QATextKey $dText)); $s.phone = switch (Get-SyncDecision (Get-JsonText $d 'baseSha') $dSha $mSha) { 'same' { 'same' } 'take-left' { 'phone-edits' } 'take-right' { 'phone-older' } default { 'conflict' } } }
        }
        # together
        $sheetChanged = $s.sheet -in @('sheet-edits', 'conflict')
        if ($s.phone -eq 'phone-edits' -and $sheetChanged) {
            if ($dSha -eq $cSha) { $s.state = 'same-edits'; $s.rows = Get-QADiffRows @{ pc = $m; phone = $d } @('pc', 'phone') }
            else { $s.state = 'two-places'; $s.places = @('phone', 'sheet'); $s.rows = Get-QADiffRows @{ pc = $m; phone = $d; sheet = $c } @('pc', 'phone', 'sheet') }
        }
        elseif ($s.phone -eq 'conflict') { $s.state = 'two-places'; $s.places = @('phone', 'pc'); $s.rows = Get-QADiffRows @{ pc = $m; phone = $d } @('pc', 'phone') }
        elseif ($s.sheet -eq 'conflict') { $s.state = 'two-places'; $s.places = @('sheet', 'pc'); $s.rows = Get-QADiffRows @{ pc = $m; sheet = $c } @('pc', 'sheet') }
        else {
            if ($s.phone -eq 'phone-edits') { $s.notes += 'phone-edits'; $s.rows = Get-QADiffRows @{ pc = $m; phone = $d } @('pc', 'phone') }
            if ($s.sheet -eq 'sheet-edits') { $s.notes += 'sheet-edits'; if ($s.rows.Count -eq 0) { $s.rows = Get-QADiffRows @{ pc = $m; sheet = $c } @('pc', 'sheet') } }
            if ($s.sheet -eq 'pc-edits') { $s.notes += 'pc-edits' }
            if ($s.phone -eq 'phone-older') { $s.notes += 'phone-older' }
            if ($s.sheet -eq 'error') { $s.notes += 'sheet-error' }
            if ($s.notes.Count -gt 0) { $s.state = $s.notes[0] }
        }
        $out += [pscustomobject]$s
    }
    Save-QAShaCache
    return , $out
}

# ---------------------------------------------------------------- code checks and game files
function Get-QAUnitRuns {
    $dir = Join-Path $script:QALogs 'unit'
    if (-not (Test-Path $dir)) { return @() }
    return @(Get-ChildItem $dir -Directory | Where-Object { $_.Name -match '^\d{8}-\d{6}$' -and (Test-Path (Join-Path $_.FullName 'unit_report.md')) } | Sort-Object Name -Descending)
}
function Get-QACodeChecksSummary {
    $runs = @(Get-QAUnitRuns)
    if ($runs.Count -eq 0) { return $null }
    $d = $runs[0]; $rel = $d.FullName.Substring($script:QARepo.Length + 1)
    $first = (Get-Content (Join-Path $d.FullName 'unit_report.md') -TotalCount 1 -Encoding UTF8)
    $o = [ordered]@{ folder = $rel; runId = $d.Name; result = $(if ($first -match ' - PASS') { 'PASS' } else { 'FAIL' }); page = ''; coveragePage = ''; data = '' }
    if (Test-Path (Join-Path $d.FullName 'code_checks.html')) { $o.page = "$rel\code_checks.html"; $o.data = "$rel\code_checks.data.json" } else { $o.page = "$rel\unit_report.html" }
    if (Test-Path (Join-Path $d.FullName 'what_was_checked.html')) { $o.coveragePage = "$rel\what_was_checked.html" } elseif (Test-Path (Join-Path $d.FullName 'coverage.html')) { $o.coveragePage = "$rel\coverage.html" }
    return [pscustomobject]$o
}
# Game-owned files changed in the working tree (a seeded bug, or a leftover of a build), R0.8 pathspec.
function Get-QAGameChanges {
    $ErrorActionPreference = 'Continue'
    $lines = @(git -C $script:QARepo status --porcelain -- . ':!Automation' ':!Assets/_Automation' ':!Assets/_Automation.meta' 2>$null | Where-Object { $_ -and -not (Test-QAIdeNoise $_) })
    return @($lines | ForEach-Object { $_.Substring(3).Trim().Trim('"') })
}
function Test-QAUnityOpen {
    $lock = Join-Path $script:QARepo 'Temp\UnityLockfile'
    if (-not (Test-Path $lock)) { return $false }
    try { [IO.File]::Open($lock, 'Open', 'ReadWrite', 'None').Close(); return $false } catch { return $true }
}
function Get-QAProofList {
    $dir = Join-Path $script:QALogs 'contract'
    if (-not (Test-Path $dir)) { return @() }
    return @(Get-ChildItem $dir -Filter 'contract_pc_*.json' | Sort-Object Name -Descending | ForEach-Object {
        $j = $null; try { $j = Read-QAText $_.FullName | ConvertFrom-Json } catch { }
        [pscustomobject]@{ file = $_.FullName.Substring($script:QARepo.Length + 1); runId = ($_.BaseName -replace '^contract_pc_', ''); result = $(if ($j) { [string]$j.result } else { '' })
            failed = @(if ($j) { @($j.checks | Where-Object { $_.result -eq 'FAIL' } | ForEach-Object { [string]$_.title }) }) }
    })
}

# ---------------------------------------------------------------- WP-PICK: events in the game code (read-only)
$script:QACatalog = $script:QAProject.Paths.'expected.catalog'   # WP-AUTO: from the project profile
# One row per catalog event, with whether the main copy tests it, plus the main copy's own events the code never sends
# (typed by a QA) and the values from the code still to check. Nothing is written.
function Get-QAEventCatalog {
    $mp = Join-Path $script:SpecDir 'tracking_plan.json'
    $master = if (Test-Path $mp) { Read-Spec $mp } else { [pscustomobject]@{ revision = 0; events = @(); scenarios = @() } }   # step 5: a new game
    $plan = @{}; foreach ($e in (Get-JsonList $master 'events')) { $plan[(Get-JsonText $e 'name')] = $e }
    $toCheck = Get-SpecToCheck $master
    $r = [ordered]@{ present = (Test-Path $script:QACatalog); gameCommit = ''; rows = @(); typed = @(); toCheck = @($toCheck); counts = [ordered]@{ events = 0; tested = 0; notTested = 0; notPicked = 0; toCheck = $toCheck.Count } }
    if (-not $r.present) { return $r }
    $cat = Read-QAJson $script:QACatalog
    $r.gameCommit = [string]$cat.gameCommit
    $rows = New-Object System.Collections.ArrayList
    foreach ($c in @($cat.events)) {
        $n = [string]$c.name; $e = $plan[$n]
        $tested = if (-not $e) { 'not-picked' } elseif ((Get-JsonProp $e 'notTested') -eq $true) { 'no' } else { 'yes' }
        $sends = @(foreach ($p in @($c.params)) { if ($p) { $v = @($p.values); "$($p.name)$(if ($v.Count -eq 1) { ' = ' + $v[0] } elseif ($v.Count -gt 1) { ' (' + (($v | Select-Object -First 4) -join ' or ') + ')' })" } })
        $mine = @($toCheck | Where-Object { $_ -eq $n -or $_.StartsWith("$n.") })
        [void]$rows.Add([ordered]@{ name = $n; status = [string]$c.status; why = [string]$c.why; destination = [string]$c.destination; pattern = [bool]$c.pattern; tested = $tested
            sends = @($sends); where = @(@($c.sites) | ForEach-Object { [string]$_.where }); toCheck = @($mine) })
        switch ($tested) { 'yes' { $r.counts.tested++ } 'no' { $r.counts.notTested++ } default { $r.counts.notPicked++ } }
    }
    $r.counts.events = $rows.Count
    $r.rows = @($rows)
    $names = @($rows | ForEach-Object { $_.name })
    $r.typed = @(foreach ($k in $plan.Keys) { if ($names -notcontains $k) { [ordered]@{ name = $k; tested = $(if ((Get-JsonProp $plan[$k] 'notTested') -eq $true) { 'no' } else { 'yes' }) } } })
    return $r
}

# ---------------------------------------------------------------- PC report pages
# One self-contained HTML file: qa.css, words.js, pages.js and the data inline (opens from a file or the QA Tool).
# $DataJson is JSON text; it is also kept beside the page as <name>.data.json for the QA Tool's own screen.
function Write-QAPage([string]$Path, [string]$Title, [string]$DataJson) {
    $web = Join-Path $script:QAToolDir 'web'
    $css = Read-QAText (Join-Path $web 'qa.css'); $words = Read-QAText (Join-Path $web 'words.js'); $pages = Read-QAText (Join-Path $web 'pages.js')
    $safe = $DataJson -replace '</', '<\/'
    $enc = [System.Net.WebUtility]::HtmlEncode($Title)
    $html = "<!doctype html>`n<html lang=`"en`"><head><meta charset=`"utf-8`"><meta name=`"viewport`" content=`"width=device-width, initial-scale=1`"><title>$enc</title>`n<style>`n$css`n</style></head>`n<body><div id=`"app`"></div>`n<script type=`"application/json`" id=`"qa-data`">$safe</script>`n<script>`n$words`n</script>`n<script>`n$pages`n</script>`n<script>QAPages.render();</script></body></html>`n"
    Write-QAText $Path $html
    Write-QAText ([IO.Path]::ChangeExtension($Path, '.data.json')) $DataJson
}
function ConvertTo-QAJsonText($Obj) { return ($Obj | ConvertTo-Json -Depth 12 -Compress) }
function Get-QANamesJson { return (ConvertTo-QAJsonText (Get-QAGame).names) }

function Write-QALiveCheckPage([string]$RunFolder, [string]$PhoneName) {
    $game = Get-QAGame
    $report = (Read-QAText (Join-Path $RunFolder 'report.json')).Trim()
    $caseTitle = ''
    if ($report -match '"scenario"\s*:\s*\{[^{}]*"id"\s*:\s*"([^"]+)"') { $t = Get-QACaseTitles; if ($t.ContainsKey($Matches[1])) { $caseTitle = $t[$Matches[1]] } }
    $meta = ConvertTo-QAJsonText ([ordered]@{ game = $game.title; phone = $PhoneName; folder = (Split-Path $RunFolder -Leaf); caseTitle = $caseTitle })
    $json = '{"kind":"livecheck","names":' + (Get-QANamesJson) + ',"meta":' + $meta + ',"report":' + $report + '}'
    Write-QAPage (Join-Path $RunFolder 'live_check.html') 'Live Check report' $json
}

# An automatic test run (WP-AUTO step 3, SIGNATURE_INDEX section 14): the phone's report.json as a plain page.
function Write-QAAutoTestPage([string]$RunFolder, [string]$PhoneName) {
    $game = Get-QAGame
    $report = (Read-QAText (Join-Path $RunFolder 'report.json')).Trim()
    $meta = ConvertTo-QAJsonText ([ordered]@{ game = $game.title; phone = $PhoneName; folder = (Split-Path $RunFolder -Leaf) })
    $json = '{"kind":"autotest","names":' + (Get-QANamesJson) + ',"meta":' + $meta + ',"report":' + $report + '}'
    Write-QAPage (Join-Path $RunFolder 'autotest.html') 'Automatic tests report' $json
}

function Write-QACodeChecksPages([string]$UnitFolder) {
    $game = Get-QAGame
    $read = { param($p) $f = Join-Path $UnitFolder $p; if (Test-Path $f) { (Read-QAText $f).Trim() } else { 'null' } }
    $unit = & $read 'unit_report.json'; $scan = & $read 'scan\scan_report.json'; $cov = & $read 'coverage.json'
    $sync = 'null'
    $sj = Join-Path $UnitFolder 'spec_sync\spec_sync.json'
    if (Test-Path $sj) { $s = Read-QAText $sj | ConvertFrom-Json; $sync = ConvertTo-QAJsonText ([ordered]@{ ok = ([string]$s.result -eq 'PASS'); summary = [string]$s.summary }) }
    $name = Split-Path $UnitFolder -Leaf
    $rel = $UnitFolder.Substring($script:QARepo.Length + 1) -replace '\\', '/'
    $head = '"names":' + (Get-QANamesJson) + ',"game":' + (ConvertTo-QAJsonText $game.title) + ',"when":' + (ConvertTo-QAJsonText $name) + ',"folder":' + (ConvertTo-QAJsonText $rel)
    Write-QAPage (Join-Path $UnitFolder 'code_checks.html') 'Code checks report' ('{"kind":"codechecks",' + $head + ',"coverageLink":"/files/' + $rel + '/what_was_checked.html","unit":' + $unit + ',"scan":' + $scan + ',"coverage":' + $cov + ',"sync":' + $sync + '}')
    Write-QAPage (Join-Path $UnitFolder 'what_was_checked.html') 'What was checked' ('{"kind":"coverage",' + $head + ',"coverage":' + $cov + '}')
}

# ---------------------------------------------------------------- the Projects page (WP-AUTO step 5 phase 3)
# This PC's games in the kit, the current one's automation against the kit's, and what this PC has.
function Get-QAProjectsView {
    $cur = if ($script:QAHasProject) { $script:QARepo } else { $null }
    $list = @()
    if ($script:QAKit) {
        foreach ($p in @((Get-QAKitProjects).projects)) {
            if (-not $p -or -not $p.root) { continue }
            $r = [IO.Path]::GetFullPath($p.root); $ok = Test-Path $r
            $list += [ordered]@{ root = $r; title = [string]$p.title; current = ($cur -and $r -eq $cur); found = $ok
                unity = $(if ($ok) { Get-QAUnityVersionIn $r }); kitVersion = $(if ($ok) { Get-QAKitVersionIn $r }) }
        }
    } elseif ($cur) {
        $list += [ordered]@{ root = $cur; title = $script:QAProject.title; current = $true; found = $true; unity = (Get-QAUnityVersionIn $cur); kitVersion = (Get-QAKitVersionIn $cur) }
    }
    $diff = $null
    if ($script:QAKit -and $cur) {
        $d = Get-QAKitDiff $cur
        $diff = [ordered]@{ kitVersion = $d.kitVersion; gameVersion = $d.gameVersion; same = $d.same; added = $d.added.Count; changed = $d.changed.Count; removed = $d.removed.Count
            files = @(@($d.added | ForEach-Object { "new: $_" }) + @($d.changed | ForEach-Object { "changed: $_" }) + @($d.removed | ForEach-Object { "removed: $_" }) | Select-Object -First 40) }
    }
    $store = $null   # 6d: this game's automation against the kit's copy (games\<Game>)
    if ($script:QAKit -and $cur) { try { $sd = Get-QAGameStoreDiff $cur; $store = [ordered]@{ id = $sd.id; inKit = $sd.inKit; same = $sd.same; onlyGame = $sd.onlyGame.Count; onlyKit = $sd.onlyKit.Count; changed = $sd.changed.Count; gameNewer = $sd.gameNewer; kitNewer = $sd.kitNewer
        files = @(@($sd.onlyGame | ForEach-Object { "only in the game: $_" }) + @($sd.changed | ForEach-Object { "different: $_" }) + @($sd.onlyKit | ForEach-Object { "only in the kit: $_" }) | Select-Object -First 40) } } catch { } }
    $unity = if ($cur) { Get-QAUnityVersionIn $cur } else { $null }
    $pc = Test-QAPc $unity          # assigned first: the function returns , $array (PowerShell 5.1 wrapper)
    return [ordered]@{ inKit = [bool]$script:QAKit; kit = $(if ($script:QAKit) { [ordered]@{ root = $script:QAKit.root; version = $script:QAKit.version } })
        current = $cur; title = $(if ($cur) { $script:QAProject.title }); projects = $list; kitDiff = $diff; gameStore = $store; pc = $pc }
}

# ---------------------------------------------------------------- the Project page (WP-AUTO step 1, SIGNATURE_INDEX section 12)
# The profile in plain rows: settings, this PC's settings, the checks, and what the project knows.
function Get-QAProjectView {
    $p = Get-QAProject $script:QAProject.id
    $specs = @(Get-ChildItem (Join-Path $p.Paths.'expected.master' '*.json') -ErrorAction SilentlyContinue | ForEach-Object {
        $j = Read-QAJson $_.FullName
        $items = [ordered]@{}
        foreach ($prop in $j.PSObject.Properties) { if ($prop.Value -is [array]) { $items[$prop.Name] = @($prop.Value).Count } }
        [ordered]@{ name = $_.BaseName; revision = $j.revision; editedBy = $j.editedBy; editedUtc = $j.editedUtc; items = $items } })
    $runs = @(Get-QARunList)
    $bugs = Get-QAKnownBugs $p
    $checks = Test-QAProject $p          # assigned first: the function returns , $array (PowerShell 5.1 wrapper)
    return [ordered]@{
        id = $p.id; title = $p.title; package = $p.android.package; unityVersion = $p.unity.version; frozenAt = $p.gameCode.frozenAt
        automationVersion = $p.automationVersion; profile = (Join-Path $p.ProfileDir 'project.json').Substring($script:QARepo.Length + 1)
        root = $p.Root; local = $p.Local; checks = $checks; bugs = $bugs
        specs = $specs; catalog = $(try { (Get-QAEventCatalog).counts } catch { $null })
        reports = [ordered]@{ liveChecks = @($runs | Where-Object { $_.suite -eq 'VAL' }).Count; codeChecks = @(Get-QAUnitRuns).Count }
        gameMap = (Get-QAGameMapView $p)
    }
}
# WP-AUTO step 2 (D-067): the game map's sections and hooks, and the last code checks' measure of it (every entry exists
# in the code; what a draft from the code alone found).
function Get-QAGameMapView($p) {
    $path = Join-Path $p.ProfileDir 'game_map.json'
    if (-not (Test-Path $path)) { return [ordered]@{ present = $false } }
    $m = Read-QAJson $path
    $sections = @()
    foreach ($n in 'screens', 'actions', 'state', 'prefs', 'unlocks') {
        $items = @($m.$n)
        $sections += [ordered]@{ name = $n; entries = $items.Count; proven = @($items | Where-Object { $_.status -eq 'proven' }).Count
            draft = @($items | Where-Object { $_.status -eq 'draft' }).Count; confirmed = @($items | Where-Object { $_.status -eq 'confirmed' }).Count }
    }
    $last = $null
    foreach ($u in @(Get-QAUnitRuns)) { $f = Join-Path $u.FullName 'scan\game_map_check.json'; if (Test-Path $f) { $last = @{ dir = $u; file = $f }; break } }
    $check = $null
    if ($last) {
        $j = Read-QAJson $last.file
        $d = $j.draft
        $by = @(); foreach ($prop in $d.bySection.PSObject.Properties) { $v = @($prop.Value); $by += [ordered]@{ name = $prop.Name; found = $v[0]; different = $v[1]; missed = $v[2]; extra = $v[3] } }
        $check = [ordered]@{ summary = $j.summary; when = $last.dir.Name; found = $d.found; different = $d.different; missed = $d.missed; extra = $d.extra; total = $d.total
            percent = $(if ($d.total) { [int][Math]::Round(100 * $d.found / $d.total) } else { 0 }); bySection = $by
            notFound = @($d.rows | Where-Object { $_.verdict -eq 'missed' -or $_.verdict -eq 'different' } | ForEach-Object { [ordered]@{ section = $_.section; id = $_.id; verdict = $_.verdict; map = $_.map; draft = $_.draft } })
            unresolved = @($j.check | Where-Object { -not $_.ok } | ForEach-Object { "$($_.section) $($_.id): $($_.detail)" })
            report = (Join-Path $last.dir.FullName 'scan\game_map_check.md').Substring($script:QARepo.Length + 1) }
    }
    return [ordered]@{ present = $true; file = $path.Substring($script:QARepo.Length + 1); sections = $sections
        hooks = @($m.hooks | ForEach-Object { [ordered]@{ id = $_.id; what = $_.what } }); cheatPanel = $m.cheatPanel.type; check = $check }
}
# This PC's settings from the Project page: only these keys, only text (phones: serial and name).
function Set-QAProjectLocal($Body) {
    $v = @{}
    foreach ($k in 'unityEditor', 'adb', 'preferredPhone') { if ($Body.$k -is [string]) { $v[$k] = $Body.$k.Trim() } }
    if ($Body.phones) { $v['phones'] = @($Body.phones | Where-Object { $_.serial -is [string] -and $_.serial.Trim() } | ForEach-Object { [pscustomobject][ordered]@{ serial = $_.serial.Trim(); name = $(if ($_.name -is [string] -and $_.name.Trim()) { $_.name.Trim() } else { $_.serial.Trim() }) } }) }
    $p = Get-QAProject $script:QAProject.id
    $null = Set-QALocalSettings $p $v
    Write-QALog "[QA][tool] this PC's settings saved: $(($v.Keys | Sort-Object) -join ', ')"
    return (Get-QAProjectView)
}

# ---------------------------------------------------------------- report storage (owner review 6c, 2026-10-23)
# Disk use, pinned runs, a summary per game version that outlives deleted runs, deleting runs and old builds, and making
# old runs smaller. Only run folders under Automation\DebugLogs and build files under Builds\QA are touched; a pinned
# run, the newest run of each kind and the newest build of each profile never.
$script:QARunPattern = '^\d{4}-\d{2}-\d{2}_.+?_(\d{8}-\d{6})_([a-z]+)_(.+)$'
$script:QABuildsDir = Join-Path $script:QARepo 'Builds\QA'
function Get-QABytes([string]$Path) {
    if (-not $Path -or -not (Test-Path $Path)) { return [long]0 }
    if (Test-Path $Path -PathType Leaf) { return [long](Get-Item $Path).Length }
    $s = (Get-ChildItem $Path -Recurse -File -Force -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum
    if ($s) { return [long]$s } else { return [long]0 }
}
function Get-QAPins { $j = Read-QAJson (Join-Path $script:QALogs 'pins.json'); if ($j -and $j.pins) { return @($j.pins | ForEach-Object { [string]$_ }) } else { return @() } }
function Set-QAPin([string]$Name, [bool]$On) {
    $Name = Split-Path $Name -Leaf
    $pins = @(Get-QAPins | Where-Object { $_ -ne $Name }); if ($On) { $pins += $Name }
    New-Item -ItemType Directory -Force $script:QALogs | Out-Null
    Write-QAJson ([ordered]@{ comment = 'Runs kept when old runs are deleted (QA Tool, All reports). This PC only.'; pins = @($pins) }) (Join-Path $script:QALogs 'pins.json')
    return , @($pins)
}
# One run in a few numbers, from its report.json: {result, passed, failed, known, knownIds, problems (titles)}.
function Get-QARunSummary([string]$Dir, [string]$Suite) {
    $o = [ordered]@{ result = 'INCOMPLETE'; passed = 0; failed = 0; known = 0; knownIds = @(); problems = @(); title = '' }
    $rj = Join-Path $Dir 'report.json'
    if (-not (Test-Path $rj)) { return $o }
    try { $j = Read-QAText $rj | ConvertFrom-Json } catch { $o.result = 'UNREADABLE'; return $o }
    $o.result = [string]$j.run.result
    if ($Suite -eq 'VAL') {
        $o.passed = [int]$j.counts.pass; $o.failed = [int]$j.counts.fail
        $o.title = $(if ($j.module -and $j.module.scenario -and $j.module.scenario.title) { [string]$j.module.scenario.title } else { 'Free play' })
        return $o
    }
    $real = @($j.tests | Where-Object { -not $_.expectedResult })
    $o.passed = @($real | Where-Object { $_.result -eq 'PASS' }).Count
    $bad = @($real | Where-Object { $_.result -in @('FAIL', 'FLAKY', 'ASSIST_TIMEOUT', 'INCOMPLETE', 'BLOCKED') })
    $o.failed = $bad.Count; $o.problems = @($bad | Select-Object -First 5 | ForEach-Object { [string]$_.title })
    $kn = @($real | Where-Object { $_.result -eq 'KNOWN' }); $o.known = $kn.Count
    $o.knownIds = @($kn | ForEach-Object { [string]$_.knownIssue } | Where-Object { $_ } | Sort-Object -Unique)
    return $o
}
# The version index (Automation\DebugLogs\versions.json): one row per phone run ever copied to this PC, kept when the
# run's folder is deleted (deleted = true), so each game version keeps its summary.
function Update-QAVersionIndex {
    $f = Join-Path $script:QALogs 'versions.json'
    $old = Read-QAJson $f
    $by = [ordered]@{}
    if ($old -and $old.runs) { foreach ($r in $old.runs) { $by[[string]$r.runId] = $r } }
    $present = @{}
    if (Test-Path $script:QALogs) {
        foreach ($d in (Get-ChildItem $script:QALogs -Directory)) {
            if ($d.Name -notmatch $script:QARunPattern) { continue }
            $runId = "$($Matches[1])_$($Matches[2])_$($Matches[3])"; $suite = $Matches[2].ToUpperInvariant(); $ver = $Matches[3]
            $present[$runId] = $true
            $prev = $by[$runId]
            if ($prev -and -not $prev.deleted -and [string]$prev.result -notin @('INCOMPLETE', 'RUNNING', 'UNREADABLE')) { continue }
            $s = Get-QARunSummary $d.FullName $suite
            $by[$runId] = [pscustomobject][ordered]@{ runId = $runId; folder = $d.Name; suite = $suite; version = $ver; when = $Matches[1]; result = $s.result; passed = $s.passed; failed = $s.failed
                known = $s.known; knownIds = @($s.knownIds); problems = @($s.problems); title = $s.title; deleted = $false }
        }
    }
    foreach ($k in @($by.Keys)) { if (-not $present.ContainsKey($k) -and -not $by[$k].deleted) { $by[$k].deleted = $true } }
    $runs = @($by.Values | Sort-Object runId -Descending)
    New-Item -ItemType Directory -Force $script:QALogs | Out-Null
    $txt = [ordered]@{ comment = 'One row per phone run on this PC, kept after the run folder is deleted (QA Tool, All reports, Versions).'; runs = $runs } | ConvertTo-Json -Depth 12
    if (-not (Test-Path $f) -or (Read-QAText $f) -ne $txt) { Write-QAText $f $txt }   # speed: written only when a run came or went
    return , $runs
}
# The QA builds in Builds\QA, newest first: {stem, profile, when, commit, seeded, bytes, keep (newest of its profile)}.
function Get-QABuildList {
    if (-not (Test-Path $script:QABuildsDir)) { return , @() }
    $logs = Join-Path $script:QABuildsDir 'logs'
    $list = @(Get-ChildItem $script:QABuildsDir -Filter '*.apk' | Where-Object { $_.BaseName -match '^.+?_(QA-[A-Za-z-]+?)_(\d{8}-\d{6})_([0-9a-f]+)(_SEEDED)?$' } | ForEach-Object {
        $m = [regex]::Match($_.BaseName, '^.+?_(QA-[A-Za-z-]+?)_(\d{8}-\d{6})_([0-9a-f]+)(_SEEDED)?$')
        $side = @(Get-ChildItem $script:QABuildsDir -File -Filter "$($_.BaseName).*" | Where-Object { $_.Extension -ne '.apk' })
        if (Test-Path $logs) { $side += @(Get-ChildItem $logs -File -Filter "$($_.BaseName).*") }
        [pscustomobject][ordered]@{ stem = $_.BaseName; profile = $m.Groups[1].Value; when = $m.Groups[2].Value; commit = $m.Groups[3].Value; seeded = $m.Groups[4].Success
            bytes = [long]($_.Length + (($side | Measure-Object Length -Sum).Sum)); keep = $false }
    } | Sort-Object when -Descending)
    foreach ($p in @($list | Select-Object -ExpandProperty profile -Unique)) { ($list | Where-Object { $_.profile -eq $p } | Select-Object -First 1).keep = $true }
    return , $list
}
# Everything the storage card shows. Runs: newest first with size, version, pinned, newest of its kind (never deleted).
function Get-QAStorageView {
    $index = Update-QAVersionIndex
    $pins = Get-QAPins
    # every run, not only the newest 60 the home page lists: the Reports page shows and deletes from this list
    $info = @{}; foreach ($r in (Get-QARunList)) { $info[(Split-Path $r.folder -Leaf)] = $r }
    $runs = @(); $newest = @{}
    if (Test-Path $script:QALogs) {
        foreach ($d in (Get-ChildItem $script:QALogs -Directory | Sort-Object Name -Descending)) {
            if ($d.Name -notmatch $script:QARunPattern) { continue }
            $suite = $Matches[2].ToUpperInvariant(); $i = $info[$d.Name]
            $runs += [pscustomobject][ordered]@{ name = $d.Name; runId = "$($Matches[1])_$($Matches[2])_$($Matches[3])"; suite = $suite; version = $Matches[3]; bytes = (Get-QARunBytes $d.FullName)
                pinned = ($pins -contains $d.Name); newest = -not $newest.ContainsKey($suite)
                result = $(if ($i) { $i.result } else { '' }); problems = $(if ($i) { $i.problems } else { 0 }); title = $(if ($i) { $i.title } else { '' }); page = $(if ($i) { $i.page } else { '' })
                startNeeded = $(if ($i) { $i.startNeeded } else { '' }); startSetUp = $(if ($i) { $i.startSetUp } else { $false }) }
            $newest[$suite] = $true
        }
    }
    $unitDir = Join-Path $script:QALogs 'unit'
    $units = @(Get-QAUnitRuns | ForEach-Object { $rel = $_.FullName.Substring($script:QARepo.Length + 1)
        [pscustomobject][ordered]@{ name = $_.Name; bytes = (Get-QARunBytes $_.FullName); pinned = ($pins -contains $_.Name)
            result = $(if ((Get-Content (Join-Path $_.FullName 'unit_report.md') -TotalCount 1 -Encoding UTF8) -match ' - PASS') { 'PASS' } else { 'FAIL' })
            page = $(if (Test-Path (Join-Path $_.FullName 'code_checks.html')) { "$rel\code_checks.html" } else { "$rel\unit_report.html" }) } })
    if ($units.Count) { $units[0] | Add-Member -NotePropertyName newest -NotePropertyValue $true -Force }
    $builds = Get-QABuildList
    $versions = @($index | Group-Object version | Sort-Object Name -Descending | ForEach-Object {
        $v = $_.Name; $here = @($runs | Where-Object { $_.version -eq $v })
        [ordered]@{ version = $v; runs = $_.Count; present = $here.Count; deleted = @($_.Group | Where-Object { $_.deleted }).Count; bytes = [long](($here | Measure-Object bytes -Sum).Sum)
            last = ($_.Group | Sort-Object runId -Descending | Select-Object -First 1).when }
    })
    $unitBytes = [long](($units | Measure-Object bytes -Sum).Sum)   # speed: summed from the cached run sizes, not walked again
    return [ordered]@{ logsBytes = [long](($runs | Measure-Object bytes -Sum).Sum) + $unitBytes; buildsBytes = (Get-QABytes $script:QABuildsDir); runs = $runs; units = $units; unitBytes = $unitBytes
        builds = $builds; buildBytes = [long](($builds | Measure-Object bytes -Sum).Sum); versions = $versions }
}
# The summary of one game version: every run it had (also deleted ones), by test set.
function Get-QAVersionView([string]$Version) {
    $index = Update-QAVersionIndex
    $rows = @($index | Where-Object { $_.version -eq $Version })
    $sets = @($rows | Group-Object suite | ForEach-Object {
        $g = @($_.Group | Sort-Object runId -Descending); $done = @($g | Where-Object { $_.result -in @('PASS', 'FAIL') })
        [ordered]@{ suite = $_.Name; runs = $g.Count; passedRuns = @($done | Where-Object { $_.result -eq 'PASS' }).Count; last = $g[0]
            knownIds = @($g | ForEach-Object { $_.knownIds } | Where-Object { $_ } | Sort-Object -Unique) }
    })
    return [ordered]@{ version = $Version; runs = $rows; sets = $sets; knownIds = @($rows | ForEach-Object { $_.knownIds } | Where-Object { $_ } | Sort-Object -Unique) }
}
# Deletes run folders by name (direct children of DebugLogs, or code checks under DebugLogs\unit). Pinned runs and the
# newest run of each kind are kept. The version index is brought up to date first, so the summary stays.
function Remove-QARuns([string[]]$Names) {
    $view = Get-QAStorageView
    $ok = @{}; foreach ($r in $view.runs) { if (-not $r.pinned -and -not $r.newest) { $ok[$r.name] = Join-Path $script:QALogs $r.name } }
    foreach ($u in $view.units) { if (-not $u.pinned -and -not $u.newest) { $ok[$u.name] = Join-Path (Join-Path $script:QALogs 'unit') $u.name } }
    $done = 0; $kept = 0; $bytes = [long]0
    foreach ($n in @($Names)) {
        if (-not $ok.ContainsKey([string]$n)) { $kept++; continue }
        $p = $ok[[string]$n]; $bytes += Get-QABytes $p
        Remove-Item -LiteralPath $p -Recurse -Force; $done++
    }
    $null = Update-QAVersionIndex
    return [ordered]@{ deleted = $done; kept = $kept; bytes = $bytes }
}
# Deletes QA builds by name (the APK, its notes and its build logs). The newest build of each profile is kept.
function Remove-QABuilds([string[]]$Stems) {
    $list = Get-QABuildList; $done = 0; $kept = 0; $bytes = [long]0
    foreach ($s in @($Stems)) {
        $b = $list | Where-Object { $_.stem -eq $s } | Select-Object -First 1
        if (-not $b -or $b.keep) { $kept++; continue }
        $files = @(Get-ChildItem $script:QABuildsDir -File -Filter "$($b.stem).*")
        $logs = Join-Path $script:QABuildsDir 'logs'; if (Test-Path $logs) { $files += @(Get-ChildItem $logs -File -Filter "$($b.stem).*") }
        foreach ($f in $files) { $bytes += $f.Length; Remove-Item -LiteralPath $f.FullName -Force }
        $done++
    }
    return [ordered]@{ deleted = $done; kept = $kept; bytes = $bytes }
}
# A PNG's width from its header (bytes 16-19, big-endian), without loading the picture; 0 when it is not a PNG.
# Kept in memory by path, size and time (speed: the storage card looks at several hundred pictures).
if (-not $script:QAPngCache) { $script:QAPngCache = @{} }
function Get-QAPngWidth([string]$Path) {
    $f = Get-Item -LiteralPath $Path; $s = "$($f.Length)|$($f.LastWriteTimeUtc.Ticks)"
    $hit = $script:QAPngCache[$Path]; if ($hit -and $hit.s -eq $s) { return $hit.w }
    $fs = [IO.File]::OpenRead($Path); $w = 0
    try { $b = New-Object byte[] 24; if ($fs.Read($b, 0, 24) -ge 24 -and $b[1] -eq 0x50) { $w = $b[16] * 16777216 + $b[17] * 65536 + $b[18] * 256 + $b[19] } } finally { $fs.Dispose() }
    $script:QAPngCache[$Path] = @{ s = $s; w = $w }
    return $w
}
# A run folder's size, kept in memory until the folder or its screenshots folder changes (a run is not edited after
# it is copied; making it smaller rewrites its pictures, which changes the screenshots folder's time only through the
# files, so the storage job clears this cache).
if (-not $script:QASizeCache) { $script:QASizeCache = @{} }
function Get-QARunBytes([string]$Dir) {
    $sd = Join-Path $Dir 'screenshots'
    $s = "$((Get-Item -LiteralPath $Dir).LastWriteTimeUtc.Ticks)|$(if (Test-Path $sd) { (Get-Item -LiteralPath $sd).LastWriteTimeUtc.Ticks })"
    $hit = $script:QASizeCache[$Dir]; if ($hit -and $hit.s -eq $s) { return $hit.b }
    $b = Get-QABytes $Dir
    $script:QASizeCache[$Dir] = @{ s = $s; b = $b }
    return $b
}
# Makes old runs smaller, keeping every report page: pictures wider than 800 px are halved (same file, still PNG), and
# the big logs of code checks are zipped (unity.log -> unity.log.zip). The newest run of each kind and pinned runs stay
# as they are. -DryRun: only measures what would be done.
function Compress-QARuns([switch]$DryRun) {
    $view = Get-QAStorageView
    $pics = @(); $logs = @()
    foreach ($r in @($view.runs | Where-Object { -not $_.pinned -and -not $_.newest })) {
        $sd = Join-Path (Join-Path $script:QALogs $r.name) 'screenshots'
        if (Test-Path $sd) { $pics += @(Get-ChildItem $sd -File -Filter '*.png' | Where-Object { $_.Length -gt 300KB -and (Get-QAPngWidth $_.FullName) -gt 800 }) }
    }
    foreach ($u in @($view.units | Where-Object { -not $_.pinned -and -not $_.newest })) {
        $logs += @(Get-ChildItem (Join-Path (Join-Path $script:QALogs 'unit') $u.name) -File -Filter '*.log' | Where-Object { $_.Length -gt 1MB })
    }
    $before = [long](($pics + $logs | Measure-Object Length -Sum).Sum)
    # measured on old runs: a halved picture saves about 55 %, a zipped log about 90 %
    $est = [long](0.55 * [double](($pics | Measure-Object Length -Sum).Sum) + 0.9 * [double](($logs | Measure-Object Length -Sum).Sum))
    if ($DryRun) { return [ordered]@{ pictures = $pics.Count; logs = $logs.Count; bytes = $before; estimate = $est } }
    Add-Type -AssemblyName System.Drawing
    $after = [long]0
    foreach ($p in $pics) {
        $img = [System.Drawing.Image]::FromFile($p.FullName)
        try {
            if ($img.Width -le 800) { $after += $p.Length; continue }
            $bmp = New-Object System.Drawing.Bitmap($img, [int]($img.Width / 2), [int]($img.Height / 2))
        } finally { $img.Dispose() }
        $bmp.Save($p.FullName, [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
        $after += (Get-Item $p.FullName).Length
    }
    foreach ($l in $logs) {
        $zip = "$($l.FullName).zip"
        Compress-Archive -LiteralPath $l.FullName -DestinationPath $zip -Force
        Remove-Item -LiteralPath $l.FullName -Force
        $after += (Get-Item $zip).Length
    }
    return [ordered]@{ pictures = $pics.Count; logs = $logs.Count; bytes = $before; saved = [long]($before - $after) }
}
