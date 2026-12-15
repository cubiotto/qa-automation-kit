<#
.SYNOPSIS
  Runs one QA Tool job in its own (hidden) process (WP-UX step 7, D-061; SIGNATURE_INDEX section 6.1). Start-QATool.ps1
  starts it; developers may run it by hand.
.DESCRIPTION
  Jobs: look (find the phone, copy new reports, compare the expected results; writes nothing else), sync, codechecks,
  build, prove, sheet, coverage, pick (WP-PICK: the events to test, picked from the game code; then Sync). Each calls the scripts in the kit tools folder unchanged. Progress and the result go to
  <JobDir>\status.json: { job, state: running|done|conflict|blocked|failed, steps[{text,state}], expectSec, result }.
  The result holds plain sentences (lines) and the data the QA Tool screen shows. ASCII only.
.EXAMPLE
  .\Invoke-QAJob.ps1 -Job look -JobDir $env:TEMP\qa-look
#>
param(
    [Parameter(Mandatory = $true)][ValidateSet('look', 'sync', 'codechecks', 'build', 'prove', 'sheet', 'coverage', 'pick', 'autotest', 'settings', 'testcase', 'storage')][string]$Job,
    [Parameter(Mandatory = $true)][string]$JobDir,
    [string]$ArgsFile
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'QAToolLib.ps1')
New-Item -ItemType Directory -Force $JobDir | Out-Null
$a = if ($ArgsFile -and (Test-Path $ArgsFile)) { Read-QAJson $ArgsFile } else { [pscustomobject]@{} }
$game = Get-QAGame
$tools = $script:QATools

$stepTexts = switch ($Job) {
    'look' { @('Looking for the phone', 'Copying new reports from the phone', 'Comparing the copies of the expected results') }
    'sync' { @('Looking at every copy', 'Keeping a backup of every copy', 'Bringing the copies in step', 'Checking that all copies match') }
    'codechecks' { @('Unity is closed', 'Checking the game code against the expected results (Unity runs in the background, then the project is put back as it was)', 'Writing the report') }
    'build' { @('Checking the game files and the expected results', 'Building the QA build (then the project is put back as it was)', 'Installing on the phone and starting the game') }
    'prove' { @('Checking the game files and the latest builds', 'Writing the proof') }
    'sheet' { @('Reading the sheet', 'Comparing it with this PC') }
    'coverage' { @('Putting the reports together') }
    'pick' { @('Looking at every copy of the tracking events', 'Keeping a backup of the main copy', 'Writing your picks into the main copy', 'Sending them to the sheet and the phone (Sync)') }
    'autotest' { @('Looking for the phone', 'Running the tests on the phone (the game restarts)', 'Copying the report') }
    'testcase' { @('Looking at every copy of the tracking events', 'Keeping a backup of the main copy', 'Writing the test case into the main copy', 'Sending it to the sheet and the phone (Sync)') }
    'settings' { @('Looking at every copy of the Test settings', 'Keeping a backup of the main copy', 'Writing your settings into the main copy', 'Sending them to the sheet and the phone (Sync)') }
    'storage' { @('Looking at the reports and builds on this PC', 'Freeing space') }
}
$expect = [int]$game.durations.$Job
$durFile = Join-Path $script:QAState 'durations.json'
$durs = Read-QAJson $durFile
if ($durs -and $durs.$Job) { $expect = [int]$durs.$Job }
if ($Job -eq 'autotest' -and "$($a.suite)" -eq 'ALL') { $expect = 900 }   # Run all: the five sets, about 15 minutes (step 4b-a)
$script:St = [ordered]@{ job = $Job; state = 'running'; startedUtc = (Get-Date).ToUniversalTime().ToString('o'); endedUtc = ''; expectSec = $expect
    steps = @($stepTexts | ForEach-Object { [ordered]@{ text = $_; state = 'todo' } }); result = $null; error = ''; pid = $PID }
function Save-Status {
    $p = Join-Path $JobDir 'status.json'; $tmp = "$p.tmp"
    Write-QAText $tmp ($script:St | ConvertTo-Json -Depth 14)
    Move-Item -Force $tmp $p
}
function Set-Step([int]$i, [string]$Text) {
    for ($k = 0; $k -lt $script:St.steps.Count; $k++) {
        if ($k -lt $i -and $script:St.steps[$k].state -eq 'now') { $script:St.steps[$k].state = 'done' }
        if ($k -gt $i -and $script:St.steps[$k].state -eq 'now') { $script:St.steps[$k].state = 'todo' }   # Run all goes back to step 1 per set
    }
    $script:St.steps[$i].state = 'now'; if ($Text) { $script:St.steps[$i].text = $Text }
    Save-Status; Write-QALog "[QA][tool] $Job : $($script:St.steps[$i].text)"
}
function Complete-Job([string]$State, $Result) {
    foreach ($s in $script:St.steps) { if ($s.state -eq 'now') { $s.state = $(if ($State -in @('done', 'conflict')) { 'done' } else { 'fail' }) } }
    $script:St.state = $State; $script:St.result = $Result; $script:St.endedUtc = (Get-Date).ToUniversalTime().ToString('o'); Save-Status
    if ($State -eq 'done' -and $Job -in @('codechecks', 'build')) {
        $o = [ordered]@{}; if ($durs) { foreach ($p in $durs.PSObject.Properties) { $o[$p.Name] = $p.Value } }
        $o[$Job] = [int]((Get-Date) - [datetime]::Parse($script:St.startedUtc).ToLocalTime()).TotalSeconds; Write-QAJson $o $durFile
    }
    Write-QALog "[QA][tool] $Job : $State"
}
function Get-SpecLines($Specs, $Phone) {
    $lines = @()
    $two = @($Specs | Where-Object { $_.state -eq 'two-places' })
    foreach ($s in $two) { $lines += "$(Get-QASpecWord $s.name) changed in two places ($($s.places -join ' and ')). Nothing was overwritten: choose which to keep." }
    foreach ($s in @($Specs | Where-Object { $_.state -eq 'phone-edits' })) { $lines += "The phone has edits not yet on the PC: $(Get-QASpecWord $s.name)." }
    foreach ($s in @($Specs | Where-Object { $_.state -eq 'sheet-edits' })) { $lines += "The sheet has edits not yet on the PC: $(Get-QASpecWord $s.name)." }
    foreach ($s in @($Specs | Where-Object { $_.state -eq 'same-edits' })) { $lines += "The phone and the sheet have the same edits, not yet on the PC: $(Get-QASpecWord $s.name)." }
    foreach ($s in @($Specs | Where-Object { $_.state -eq 'pc-edits' })) { $lines += "The sheet lacks this PC's changes: $(Get-QASpecWord $s.name)." }
    foreach ($s in @($Specs | Where-Object { $_.state -eq 'phone-older' })) { $lines += "The phone has an older copy: $(Get-QASpecWord $s.name)." }
    foreach ($s in @($Specs | Where-Object { $_.state -eq 'sheet-error' })) { $lines += "The sheet could not be read for $(Get-QASpecWord $s.name): $($s.error)" }
    if ($lines.Count -eq 0) { $lines += $(if ($Phone -and $Phone.found) { 'Expected results: all copies match.' } else { 'Expected results: the sheet and this PC match (no phone to compare).' }) }
    return , $lines
}
function Get-QASpecWord([string]$n) { switch ($n) { 'tracking_plan' { 'Tracking events' } 'unlock_flow' { 'Feature unlocks' } 'iap_spec' { 'In-app purchases' } 'level_spec' { 'Levels' } 'test_settings' { 'Test settings' } default { $n } } }
function Get-PhoneLine($Phone) {
    if (-not $Phone.found) { return "No phone found: $($Phone.reason). Start BlueStacks or plug in the phone, then tap Look again." }
    return "Found $($Phone.name)$(if (-not $Phone.installed) { ', but the game is not installed on it' })."
}
function Get-NewestApk([datetime]$After, [string]$Profile) {
    return (Get-ChildItem (Join-Path $script:QARepo 'Builds\QA') -Filter "$($script:QAProject.id)_${Profile}_*.apk" -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -ge $After } | Sort-Object LastWriteTime -Descending | Select-Object -First 1)
}
function Get-RecentLiveChecks([int]$Days = 7) {
    $runs = Get-QARunList
    # step 4 (a step 10 note): only the Live Checks made on the newest test build, so sessions on an older one (e.g. a
    # seeded-bug build) no longer show as "Tools disagree"; the last $Days days when no build is found
    $apk = Get-ChildItem (Join-Path $script:QARepo 'Builds\QA') -Filter '*.apk' -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    $from = $(if ($apk) { $apk.LastWriteTime.ToString('yyyyMMdd-HHmmss') } else { (Get-Date).AddDays(-$Days).ToString('yyyyMMdd') })
    return , @($runs | Where-Object { $_.suite -eq 'VAL' -and $_.result -notin @('INCOMPLETE', 'RUNNING', 'UNREADABLE') -and $_.runId -ge $from } | ForEach-Object { Join-Path $script:QARepo $_.folder })
}

Save-Status
try {
    switch ($Job) {
        # ------------------------------------------------------------ look (read-only: nothing is written but copies of reports)
        'look' {
            Set-Step 0
            $phone = Find-QAPhone
            $copied = @()
            Set-Step 1
            if ($phone.found) { $copied = Copy-QANewRuns $phone } else { $script:St.steps[1].text = 'Copying new reports: no phone'; Update-QAPages '' }
            Set-Step 2
            $specs = Get-QASpecStatus $phone
            $lines = @(Get-PhoneLine $phone)
            if ($phone.found) { $lines += $(if ($copied.Count -gt 0) { "Copied $(if ($copied.Count -eq 1) { '1 new report' } else { "$($copied.Count) new reports" }) from the phone." } else { 'No new reports on the phone.' }) }
            $lines += Get-SpecLines $specs $phone
            Complete-Job 'done' ([ordered]@{ phone = $phone; copied = @($copied); specs = @($specs); lines = @($lines) })
        }
        # ------------------------------------------------------------ sync (nothing is written while a spec is changed in two places)
        'sync' {
            Set-Step 0
            $phone = Find-QAPhone
            $src = [string]$a.source
            $specs = if ($src) { Get-QASpecStatus $phone -ReadOnline -Source $src } else { Get-QASpecStatus $phone -ReadOnline }
            $choices = @{}; if ($a.choices) { foreach ($p in $a.choices.PSObject.Properties) { $choices[$p.Name] = [string]$p.Value } }
            $two = @($specs | Where-Object { $_.state -eq 'two-places' })
            $open = @($two | Where-Object { -not $choices.ContainsKey($_.name) -or $choices[$_.name] -notin $_.places })
            if ($open.Count -gt 0) {
                $lines = @(foreach ($s in $open) { "$(Get-QASpecWord $s.name) changed in two places ($($s.places -join ' and ')). Nothing was written: choose which to keep." })
                Complete-Job 'conflict' ([ordered]@{ phone = $phone; specs = @($specs); conflicts = @($open); source = $src; lines = @($lines) })
                break
            }
            Set-Step 1
            $bk = Join-Path $script:QAState ("backup\{0:yyyyMMdd-HHmmss}" -f (Get-Date))
            New-Item -ItemType Directory -Force (Join-Path $bk 'master'), (Join-Path $bk 'sheet'), (Join-Path $bk 'phone') | Out-Null
            Copy-Item (Join-Path $script:SpecDir '*.json') (Join-Path $bk 'master')
            $locs = @{}
            foreach ($n in $script:SpecNames) { $p = Join-Path $script:SpecDir "$n.json"; if (Test-Path $p) { $l = Get-JsonText (Get-JsonProp (Read-Spec $p) 'sync') 'csv'; if ($l) { $locs[$l] = 1 } } }
            if ($src) { $locs[(ConvertTo-SpecLocation $src)] = 1 }
            foreach ($l in $locs.Keys) { foreach ($part in ($l -split ',')) { $f = Resolve-SpecLocation $part; if ($f -notmatch '^https?://' -and (Test-Path $f -PathType Container)) { Copy-Item (Join-Path $f '*.csv') (Join-Path $bk 'sheet') -ErrorAction SilentlyContinue } } }
            if ($phone.found) {
                $t = New-DeviceTarget $phone.serial $null
                foreach ($n in (Get-DeviceSpecNames $t)) { $txt = Read-DeviceSpecText $t $n; if ($txt) { Write-QAText (Join-Path $bk "phone\$n.json") $txt } }
            }
            Set-Step 2
            $dev = @{}; if ($phone.found) { $dev['Serial'] = $phone.serial }
            $srcArg = @{}; if ($src) { $srcArg['Source'] = @($src) }
            $done = @()
            foreach ($s in $two) {
                $c = $choices[$s.name]; $places = ($s.places -join '+')
                Write-QALog "[QA][tool] sync: $($s.name) changed in two places ($places), the owner kept the $c's"
                switch ("$places/$c") {
                    'phone+sheet/phone' { & "$tools\Sync-Specs.ps1" @dev @srcArg -Name $s.name -Take master }
                    'phone+sheet/sheet' { & "$tools\Sync-Specs.ps1" @dev @srcArg -Name $s.name -Take csv }
                    'phone+pc/phone' { & "$tools\Sync-Specs.ps1" @dev @srcArg -Name $s.name -Take device }
                    'phone+pc/pc' { & "$tools\Push-Specs.ps1" @dev -Name $s.name -Force; & "$tools\Sync-Specs.ps1" @dev @srcArg -Name $s.name }
                    'sheet+pc/sheet' { & "$tools\Sync-Specs.ps1" @dev @srcArg -Name $s.name -Take csv }
                    'sheet+pc/pc' { & "$tools\Sync-Specs.ps1" @dev @srcArg -Name $s.name -Take master }
                }
                $done += "$(Get-QASpecWord $s.name): kept the $(if ($c -eq 'pc') { "PC's" } else { "$c's" }) (the other copy is in Builds\QA\qatool\backup\$(Split-Path $bk -Leaf))."
            }
            & "$tools\Sync-Specs.ps1" @dev @srcArg
            $syncExit = $LASTEXITCODE
            Set-Step 3
            $after = if ($src) { Get-QASpecStatus $phone -ReadOnline -Source $src } else { Get-QASpecStatus $phone -ReadOnline }
            $changed = @($specs | Where-Object { $_.state -ne 'match' })
            $lines = @($done)
            foreach ($s in $changed) {
                if ($two | Where-Object { $_.name -eq $s.name }) { continue }
                $what = switch ($s.state) { 'phone-edits' { "taken from the phone into the main copy$(if ($s.sheet -ne 'online') { ' and the sheet' })" } 'sheet-edits' { 'taken from the sheet into the main copy' } 'same-edits' { 'the same edits from the phone and the sheet, now in the main copy' } 'pc-edits' { "this PC's changes written into the sheet" } 'phone-older' { 'the phone got the main copy' } default { $s.state } }
                $lines += "$(Get-QASpecWord $s.name): $what."
            }
            if ($phone.found -and $changed.Count -gt 0) { $lines += 'The phone got the main copy back.' }
            $online = @($after | Where-Object { $_.sheet -eq 'online' -or $_.sheet -eq 'pc-edits' })
            if (@(Get-ChildItem (Join-Path $script:QARepo 'Builds\QA\specs-export') -Recurse -Filter *.csv -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -ge [datetime]::Parse($script:St.startedUtc).ToLocalTime() }).Count -gt 0) {
                $lines += 'The sheet is a Google Sheet: upload the tabs from Builds\QA\specs-export by hand (the QA Tool never writes to Google).'
            }
            $left = Get-SpecLines $after $phone
            $lines += $left
            $state = if ($syncExit -eq 2) { 'failed' } else { 'done' }
            if ($syncExit -eq 2) { $lines += 'Sync refused a step (see Technical details). Nothing was overwritten.' }
            Complete-Job $state ([ordered]@{ phone = $phone; specs = @($after); before = @($specs); backup = $bk.Substring($script:QARepo.Length + 1); lines = @($lines); exit = $syncExit })
        }
        # ------------------------------------------------------------ code checks (about 3 min)
        'codechecks' {
            Set-Step 0
            if (Test-QAUnityOpen) { Complete-Job 'blocked' ([ordered]@{ reason = 'unity'; lines = @('Unity is open. Close Unity, then tap Run code checks again. Nothing was changed.') }); break }
            $changes = Get-QAGameChanges
            $seeded = [bool]$a.seeded
            if ($changes.Count -gt 0 -and -not $seeded) { Complete-Job 'blocked' ([ordered]@{ reason = 'game-files'; changes = @($changes); lines = @("Game files are changed: $($changes -join ', '). If that is your seeded bug, use Advanced > Run code checks with my change. Nothing was changed.") }); break }
            Set-Step 1
            $started = Get-Date
            $vr = Get-RecentLiveChecks
            $ua = @{}; if ($seeded) { $ua['AllowGameChanges'] = $true }; if ($vr.Count -gt 0) { $ua['ValidatorRun'] = $vr }
            & "$tools\Invoke-UnitTests.ps1" @ua
            $exit = $LASTEXITCODE
            Set-Step 2
            $run = Get-QAUnitRuns | Where-Object { $_.CreationTime -ge $started.AddSeconds(-5) } | Select-Object -First 1
            if (-not $run) { Complete-Job 'failed' ([ordered]@{ lines = @('The code checks did not write a report. See Technical details.') }); break }
            Write-QACodeChecksPages $run.FullName
            $rel = $run.FullName.Substring($script:QARepo.Length + 1)
            # one plain line: new problems = an expected result the code check or a unit test fails (known bugs aside)
            $cov = Read-QAJson (Join-Path $run.FullName 'coverage.json')
            $bad = @(if ($cov) { $cov.rows | Where-Object { $_.scanner -in @('FAIL', 'NOT FOUND') -or $_.unit -eq 'FAIL' } })
            $known = @(if ($cov) { $cov.rows | Where-Object { $_.scanner -like 'KNOWN*' -or $_.unit -like 'KNOWN*' } })
            $line = if ($bad.Count -gt 0) { "Code checks failed: $(if ($bad.Count -eq 1) { '1 problem' } else { "$($bad.Count) problems" }). Open the code checks report." }
                    elseif ($exit -ne 0) { 'Code checks failed: see the code checks report (a check did not run normally).' }
                    else { "Code checks passed: no new problems$(if ($known.Count) { " ($($known.Count) checks on known bugs)" })." }
            if ($seeded) { $line += ' Run with your seeded change.' }
            Complete-Job 'done' ([ordered]@{ exit = $exit; folder = $rel; page = "$rel\code_checks.html"; coveragePage = "$rel\what_was_checked.html"; data = "$rel\code_checks.data.json"; seeded = $seeded; liveChecks = @($vr | Split-Path -Leaf); lines = @($line) })
        }
        # ------------------------------------------------------------ build and install (about 6 min)
        'build' {
            Set-Step 0
            $seeded = [bool]$a.seeded
            if (Test-QAUnityOpen) { Complete-Job 'blocked' ([ordered]@{ reason = 'unity'; lines = @('Unity is open. Close Unity, then tap Make a test build again. Nothing was changed.') }); break }
            $changes = Get-QAGameChanges
            if ($changes.Count -gt 0 -and -not $seeded) { Complete-Job 'blocked' ([ordered]@{ reason = 'game-files'; changes = @($changes); lines = @("Game files are changed: $($changes -join ', '). If that is your seeded bug, use Advanced > Build with my change. Nothing was changed.") }); break }
            if ($seeded -and $changes.Count -eq 0) { Complete-Job 'blocked' ([ordered]@{ reason = 'no-seed'; lines = @('No game file is changed, so there is no seeded bug to build. Nothing was changed.') }); break }
            $warn = @()
            $specs = Get-QASpecStatus $null
            if (@($specs | Where-Object { $_.state -notin @('match') }).Count -gt 0) { $warn += 'The sheet and this PC do not match yet: the build carries this PC''s copy. Tap Sync afterwards.' }
            Set-Step 1
            $started = Get-Date
            $ba = @{ Profile = 'QA-Automation' }; if ($seeded) { $ba['AllowGameChanges'] = $true }
            & "$tools\Build-QA.ps1" @ba
            $bexit = $LASTEXITCODE
            $apk = Get-NewestApk $started.AddSeconds(-5) 'QA-Automation'
            if (-not $apk) { Complete-Job 'failed' ([ordered]@{ lines = @('The build did not make an APK. See Technical details.') }); break }
            $rel = $apk.FullName.Substring($script:QARepo.Length + 1)
            $phone = Find-QAPhone
            if (-not $phone.found) { Complete-Job 'done' ([ordered]@{ apk = $rel; installed = $false; lines = @("Built $($apk.Name). No phone found to install it on: start BlueStacks, then build again or install it from Builds\QA.") + $warn }); break }
            Set-Step 2 "Installing on $($phone.name) and starting the game"
            & "$tools\Install-Build.ps1" -Apk $apk.FullName -Serial $phone.serial -Launch
            $when = $apk.LastWriteTime.ToString('d MMM HH:mm', [Globalization.CultureInfo]::InvariantCulture)
            $lines = @("Installed on $($phone.name): QA build of $when$(if ($seeded) { ', with your seeded change' }). The game is starting on the phone.") + $warn
            if ($bexit -eq 2) { $lines += 'The build left unexpected game-file changes in place: run Prove the game is untouched.' }
            Complete-Job 'done' ([ordered]@{ apk = $rel; installed = $true; seeded = $seeded; phone = $phone; lines = @($lines) })
        }
        # ------------------------------------------------------------ R0.8 proof
        'prove' {
            Set-Step 0
            $plain = Get-ChildItem (Join-Path $script:QARepo 'Builds\QA') -Filter "$($script:QAProject.id)_QA-Baseline-Dev_*.apk" -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
            $auto = Get-ChildItem (Join-Path $script:QARepo 'Builds\QA') -Filter "$($script:QAProject.id)_QA-Automation_*.apk" -ErrorAction SilentlyContinue | Where-Object { $_.Name -notmatch '_SEEDED' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1
            $pa = @{}
            if ($plain) { $pa['PlainApk'] = $plain.FullName; $t = [IO.Path]::ChangeExtension($plain.FullName, '.tooling_changes.txt'); if (Test-Path $t) { $pa['PlainChanges'] = $t } }
            if ($auto) { $pa['AutomationApk'] = $auto.FullName; $t = [IO.Path]::ChangeExtension($auto.FullName, '.tooling_changes.txt'); if (Test-Path $t) { $pa['AutomationChanges'] = $t } }
            if (-not ($pa.PlainChanges -and $pa.AutomationChanges)) { $pa.Remove('PlainChanges'); $pa.Remove('AutomationChanges') }
            $started = Get-Date
            & "$tools\Invoke-NonInvasiveCheck.ps1" @pa
            $exit = $LASTEXITCODE
            Set-Step 1
            $proof = Get-QAProofList | Select-Object -First 1
            $changes = Get-QAGameChanges
            $lines = if ($exit -eq 0) { @('Game untouched: yes. No game file changed, and the normal build holds no QA code.') } else { @("Game untouched: no. $(if ($changes.Count) { "Changed game files: $($changes -join ', '). If that is your seeded bug, undo it in git when you are done." } else { 'See the proof for the check that failed.' })") }
            Complete-Job 'done' ([ordered]@{ result = $(if ($exit -eq 0) { 'PASS' } else { 'FAIL' }); file = $(if ($proof) { $proof.file } else { '' }); failed = @(if ($proof) { $proof.failed }); changes = @($changes)
                plainApk = $(if ($plain) { $plain.Name } else { '' }); automationApk = $(if ($auto) { $auto.Name } else { '' }); lines = @($lines) })
        }
        # ------------------------------------------------------------ read a Google Sheet (reads only)
        'sheet' {
            Set-Step 0
            $url = [string]$a.url
            if ($url -notmatch '^https://docs\.google\.com/spreadsheets/') { Complete-Job 'blocked' ([ordered]@{ lines = @('That is not a Google Sheet link. Copy the link from the sheet (shared by link) and try again.') }); break }
            $script:QASheetWarnings = @()
            Set-Step 1
            $specs = Get-QASpecStatus $null -ReadOnline -Source $url
            $bad = @($specs | Where-Object { $_.sheet -eq 'error' })
            $lines = @()
            if ($bad.Count -gt 0) { $lines += "The sheet could not be read: $($bad[0].error)" }
            else {
                $lines += "Sheet read: 0 problems$(if ($script:QASheetWarnings.Count) { "; $($script:QASheetWarnings.Count) cells could not be read (see the list)" })."
                $news = @($specs | Where-Object { $_.sheet -in @('sheet-edits', 'conflict') })
                $lines += $(if ($news.Count) { "$((@($news | ForEach-Object { Get-QASpecWord $_.name })) -join ', '): changes not yet on the PC. Tap Sync from this sheet to bring them in." } else { 'The sheet holds nothing new for this PC.' })
            }
            Complete-Job 'done' ([ordered]@{ url = $url; specs = @($specs); warnings = @($script:QASheetWarnings); lines = @($lines) })
        }
        # ------------------------------------------------------------ what was checked, with the Live Checks picked
        'coverage' {
            Set-Step 0
            $run = Get-QAUnitRuns | Select-Object -First 1
            if (-not $run) { Complete-Job 'blocked' ([ordered]@{ lines = @('There are no code checks yet: tap Run code checks first.') }); break }
            $vr = @($a.runs | Where-Object { $_ } | ForEach-Object { Join-Path $script:QARepo $_ })
            & "$tools\Get-Coverage.ps1" -UnitRun $run.FullName -ValidatorRun $vr
            Write-QACodeChecksPages $run.FullName
            $rel = $run.FullName.Substring($script:QARepo.Length + 1)
            Complete-Job 'done' ([ordered]@{ coveragePage = "$rel\what_was_checked.html"; page = "$rel\code_checks.html"; liveChecks = @($vr | Split-Path -Leaf); lines = @("What was checked: ready, with $(if ($vr.Count -eq 1) { '1 Live Check' } else { "$($vr.Count) Live Checks" }).") })
        }
        # ------------------------------------------------------------ 6c: free space (delete runs, delete old builds, make old runs smaller)
        'storage' {
            Set-Step 0
            $act = [string]$a.action; $names = @($a.names | Where-Object { $_ } | ForEach-Object { [string]$_ })
            $mb = { param($b) if ($b -gt 0 -and $b -lt 1MB) { '<1 MB' } else { '{0:N0} MB' -f ([double]$b / 1MB) } }
            Set-Step 1
            if ($act -eq 'delete') {
                $r = Remove-QARuns $names
                $lines = @("Deleted $(if ($r.deleted -eq 1) { '1 report' } else { "$($r.deleted) reports" }) ($(& $mb $r.bytes) freed). Their results stay in the version summary.")
                if ($r.kept) { $lines += "$($r.kept) kept: pinned, or the newest of its kind." }
            } elseif ($act -eq 'builds') {
                $r = Remove-QABuilds $names
                $lines = @("Deleted $(if ($r.deleted -eq 1) { '1 old build' } else { "$($r.deleted) old builds" }) ($(& $mb $r.bytes) freed).")
                if ($r.kept) { $lines += "$($r.kept) kept: the newest build of each kind is never deleted." }
            } elseif ($act -eq 'shrink') {
                $r = Compress-QARuns
                $lines = @("Made old runs smaller: $($r.pictures) pictures halved, $($r.logs) logs zipped, $(& $mb $r.saved) freed. Every report page still opens.")
            } else { Complete-Job 'blocked' ([ordered]@{ lines = @("Unknown storage action '$act'.") }); break }
            Complete-Job 'done' ([ordered]@{ action = $act; lines = @($lines) })
        }
        # ------------------------------------------------------------ WP-PICK: the events to test, picked from the game code (D-063, D-064)
        'pick' {
            Set-Step 0
            $phone = Find-QAPhone
            $specs = Get-QASpecStatus $phone
            $tp = @($specs | Where-Object { $_.name -eq 'tracking_plan' }) | Select-Object -First 1
            if ($tp -and $tp.state -in @('phone-edits', 'sheet-edits', 'same-edits', 'two-places', 'sheet-error')) {
                $where = switch ($tp.state) { 'phone-edits' { 'the phone has' } 'sheet-edits' { 'the sheet has' } 'same-edits' { 'the phone and the sheet have' } 'two-places' { 'two places have' } default { 'the sheet could not be read, and it may have' } }
                Complete-Job 'blocked' ([ordered]@{ reason = 'sync-first'; phone = $phone; specs = @($specs); lines = @("Tracking events: $where edits not yet on the PC. Tap Sync expected results first, then save your picks again. Nothing was changed.") }); break
            }
            $catPath = $script:QACatalog
            if (-not (Test-Path $catPath)) { Complete-Job 'blocked' ([ordered]@{ reason = 'no-catalog'; lines = @('There is no list of the game code''s events yet: tap Run code checks first. Nothing was changed.') }); break }
            Set-Step 1
            $master = Join-Path $script:SpecDir 'tracking_plan.json'
            $bk = Join-Path $script:QAState ("backup\{0:yyyyMMdd-HHmmss}\master" -f (Get-Date))
            New-Item -ItemType Directory -Force $bk | Out-Null; Copy-Item $master $bk
            Set-Step 2
            $m = Read-Spec $master; $before = Get-SpecToCheck $m
            $changes = Set-SpecPicks $m (Read-QAJson $catPath) ([string[]]@($a.tested)) ([string[]]@($a.notTested)) ([string[]]@($a.confirm))
            if ($changes.Count -eq 0) { Complete-Job 'done' ([ordered]@{ changes = @(); lines = @('Nothing to change: the main copy already has these picks.') }); break }
            $rev = [int](Get-JsonProp $m 'revision') + 1
            Write-Spec (New-SpecDocument $m @{ revision = $rev; editedBy = 'QA Tool (picked events)'; editedUtc = (Get-Date).ToUniversalTime().ToString('o') }) $master
            $after = Get-SpecToCheck (Read-Spec $master)
            Write-QALog "[QA][tool] pick: tracking_plan r$rev, $($changes -join '; '), values to check $($before.Count) -> $($after.Count)"
            Set-Step 3
            $dev = @{}; if ($phone.found) { $dev['Serial'] = $phone.serial }
            & "$tools\Sync-Specs.ps1" @dev
            $syncExit = $LASTEXITCODE
            $now = Get-QASpecStatus $phone
            $lines = @("Tracking events: $(if ($changes.Count -eq 1) { '1 change' } else { "$($changes.Count) changes" }) saved in the main copy (v$rev).")
            $lines += @($changes | ForEach-Object { $_ -replace ' : ', ': ' })
            if ($after.Count -gt 0) { $lines += "$(if ($after.Count -eq 1) { '1 value' } else { "$($after.Count) values" }) from the game code still to check: open Events in the game code, or the phone's Expected results." }
            $lines += $(if ($syncExit -eq 2) { 'Sync refused a step (see Technical details). Your picks are in the main copy.' } else { Get-SpecLines $now $phone })
            Complete-Job $(if ($syncExit -eq 2) { 'failed' } else { 'done' }) ([ordered]@{ phone = $phone; specs = @($now); changes = @($changes); revision = $rev; toCheck = @($after); backup = $bk.Substring($script:QARepo.Length + 1); lines = @($lines) })
        }
        # WP-AUTO step 4b-a (D-076, SIGNATURE_INDEX 18): the Test settings card's Save. Args: settings {key: whole number or
        # null}, off [{test, title, note}]. Checked like the sheet (SpecLib TestSettingKeys); written into the main copy with
        # a backup, then Sync sends it to the sheet and the phone.
        'settings' {
            Set-Step 0
            $phone = Find-QAPhone
            $specs = Get-QASpecStatus $phone
            $ts = @($specs | Where-Object { $_.name -eq 'test_settings' }) | Select-Object -First 1
            if ($ts -and $ts.state -in @('phone-edits', 'sheet-edits', 'same-edits', 'two-places', 'sheet-error')) {
                Complete-Job 'blocked' ([ordered]@{ reason = 'sync-first'; phone = $phone; specs = @($specs); lines = @('Test settings: the phone or the sheet has edits not yet on the PC. Tap Sync expected results first, then save again. Nothing was changed.') }); break
            }
            $problems = @(); $vals = [ordered]@{}
            foreach ($k in $script:TestSettingKeys.Keys) {
                $v = if ($a.settings) { $a.settings.$k } else { $null }
                if ($null -eq $v -or "$v".Trim() -eq '') { $vals[$k] = $null; continue }
                $lim = $script:TestSettingKeys[$k]
                if ("$v".Trim() -notmatch '^\d+$') { $problems += "$($lim.what): a whole number or empty, not '$v'."; continue }
                $n = [int]"$v".Trim(); if ($n -lt $lim.min -or $n -gt $lim.max) { $problems += "$($lim.what): from $($lim.min) to $($lim.max), not $n."; continue }
                $vals[$k] = $n
            }
            if ($null -ne $vals.levelsFrom -and $null -ne $vals.levelsTo -and $vals.levelsFrom -gt $vals.levelsTo) { $problems += "The first level to play ($($vals.levelsFrom)) is after the last ($($vals.levelsTo))." }
            $m0 = Read-Spec $script:QASettingsPath
            $oldOff = @{}; foreach ($x in (Get-JsonList $m0 'off')) { $oldOff[[string](Get-JsonText $x 'test')] = $x }
            $off = @(); $seen = @{}
            foreach ($x in @($a.off)) {
                if (-not $x) { continue }
                $id = ([string]$x.test).Trim(); if ($id -eq '' -or $seen.ContainsKey($id)) { continue }; $seen[$id] = 1
                if ($id -notmatch '^[A-Z][A-Z0-9]*(-[A-Za-z0-9_.]+)*$') { $problems += "'$id' is not a test, template or set id."; continue }
                if ($id -match '-9\d\d$') { $problems += "$id is a self-check: it can't be switched off."; continue }
                $was = $oldOff[$id]
                $off += [ordered]@{ test = $id; title = [string]$x.title; note = [string]$x.note; source = $(if ($was) { [string](Get-JsonText $was 'source') } else { 'QA Tool ' + (Get-Date -Format 'yyyy-MM-dd') }) }
            }
            if ($problems.Count) { Complete-Job 'blocked' ([ordered]@{ reason = 'invalid'; lines = @('Nothing was saved:') + $problems }); break }
            Set-Step 1
            $bk = Join-Path $script:QAState ("backup\{0:yyyyMMdd-HHmmss}\master" -f (Get-Date))
            New-Item -ItemType Directory -Force $bk | Out-Null; Copy-Item $script:QASettingsPath $bk
            Set-Step 2
            $m = Read-Spec $script:QASettingsPath
            Set-JsonProp $m 'settings' $vals; Set-JsonProp $m 'off' ([object[]]$off)
            $before = Get-SpecSha $m0; $after = Get-SpecSha (New-SpecDocument $m)
            if ($before -eq $after) { Complete-Job 'done' ([ordered]@{ lines = @('Nothing to change: the main copy already has these Test settings.') }); break }
            $rev = [int](Get-JsonProp $m 'revision') + 1
            Write-Spec (New-SpecDocument $m @{ revision = $rev; editedBy = 'QA Tool (test settings)'; editedUtc = (Get-Date).ToUniversalTime().ToString('o') }) $script:QASettingsPath
            Write-QALog "[QA][tool] settings: test_settings r$rev, $(($vals.Keys | Where-Object { $null -ne $vals[$_] } | ForEach-Object { "$_=$($vals[$_])" }) -join ' '), off: $(($off | ForEach-Object { $_.test }) -join ', ')"
            Set-Step 3
            $dev = @{}; if ($phone.found) { $dev['Serial'] = $phone.serial }
            & "$tools\Sync-Specs.ps1" @dev
            $syncExit = $LASTEXITCODE
            $now = Get-QASpecStatus $phone
            $lines = @("Test settings saved in the main copy (v$rev).")
            $lines += $(if ($syncExit -eq 2) { 'Sync refused a step (see Technical details). Your settings are in the main copy.' } elseif ($phone.found) { 'The phone uses them from its next automatic run; no new build needed.' } else { 'No phone found: tap Sync expected results when it is connected, so the phone gets them.' })
            Complete-Job $(if ($syncExit -eq 2) { 'failed' } else { 'done' }) ([ordered]@{ phone = $phone; specs = @($now); revision = $rev; backup = $bk.Substring($script:QARepo.Length + 1); lines = @($lines) })
        }
        # WP-AUTO step 4b-b (SIGNATURE_INDEX 19): the Test cases page's Save and Delete. Args: mode save|delete, original (the
        # id being changed, '' for a new case), case {id, title, fixture, steps [{action, expects [{event, param, rule, note}]}]}.
        'testcase' {
            # step 4b-c (SIGNATURE_INDEX 20): kind progress (Saved progress case) or level (Level case) = level_spec's lists,
            # with the sheet's own checks (SpecLib Test-ResumeCase, Test-LevelCaseCheck); kind tracking (default) below
            $kind = if ($a.kind) { [string]$a.kind } else { 'tracking' }
            if ($kind -in @('progress', 'level', 'rule')) {
                # step 4b-e (SIGNATURE_INDEX 22): kind rule (a Game rule) = level_spec's gameRules, checked by SpecLib Test-GameRule
                $tab = if ($kind -eq 'progress') { 'Saved_progress_cases' } elseif ($kind -eq 'rule') { 'Game_rules' } else { 'Level_cases' }
                $kindWord = if ($kind -eq 'progress') { 'Saved progress case' } elseif ($kind -eq 'rule') { 'Game rule' } else { 'Level case' }
                $key = if ($kind -eq 'progress') { 'resumeCases' } elseif ($kind -eq 'rule') { 'gameRules' } else { 'levelCases' }
                Set-Step 0 'Looking at every copy of the Levels expected results'
                $phone = Find-QAPhone
                $specs = Get-QASpecStatus $phone
                $lss = @($specs | Where-Object { $_.name -eq 'level_spec' }) | Select-Object -First 1
                if ($lss -and $lss.state -in @('phone-edits', 'sheet-edits', 'same-edits', 'two-places', 'sheet-error')) {
                    Complete-Job 'blocked' ([ordered]@{ reason = 'sync-first'; kind = $kind; lines = @('Levels: the phone or the sheet has edits not yet on the PC. Tap Sync expected results first, then save again. Nothing was changed.') }); break
                }
                $m = Read-Spec $script:QALevelPath
                $cases = @(foreach ($x in (Get-JsonList $m $key)) { $x })   # foreach: Get-JsonList returns its array whole
                $orig = ([string]$a.original).Trim()
                $problems = @(); $c = $a.case; $new = $null
                if ($a.mode -eq 'delete') {
                    if (-not ($cases | Where-Object { (Get-JsonText $_ 'id') -eq $orig })) { $problems += "There is no $kindWord '$orig'." }
                } elseif ($kind -eq 'rule') {
                    $v = @{ rule = $c.id; feature = $c.feature; when = $c.when; change = $c.change; readings = $c.readings; wait = $c.wait; topic = $c.topic; note = $c.note }
                    $new = ConvertTo-GameRule $v ''
                    foreach ($p in (Test-GameRule $new (Get-GameRuleWords $script:QAProject.id))) { $problems += $p }
                } elseif ($kind -eq 'progress') {
                    $v = @{ case = $c.id; title = $c.title; level = $c.level; findfossils = $c.fossils; markx = $c.marks; losehearts = $c.hearts; leaveby = $c.leave; awayseconds = $c.awaySec
                        levelafter = $c.levelAfter; heartsafter = $c.heartsAfter; fossilsafter = $c.fossilsAfter; board = $c.board; gamestart = $c.gameStart; note = $c.note }
                    $new = ConvertTo-ResumeCase $v ''
                    foreach ($p in (Test-ResumeCase $new)) { $problems += $p }
                } else {
                    $id = ([string]$c.id).Trim(); $title = ([string]$c.title).Trim(); $lv = ([string]$c.level).Trim()
                    foreach ($p in (Test-LevelCaseHead $id $title $lv)) { $problems += $p }
                    $words = Get-LevelFactWords $script:QAProject.id
                    $checks = @(); $n = 0
                    foreach ($k in @($c.checks)) {
                        if (-not $k) { continue }
                        $n++; $w = ([string]$k.when).Trim().ToLowerInvariant(); $ch = ([string]$k.check).Trim().ToLowerInvariant(); $ex = ([string]$k.expected).Trim()
                        foreach ($p in (Test-LevelCaseCheck $w $ch $ex $words)) { $problems += "Fact ${n}: $p" }
                        $checks += [ordered]@{ when = $w; check = $ch; expected = $ex; note = ([string]$k.note).Trim() }
                    }
                    if ($n -eq 0) { $problems += 'Add at least one fact to check.' }
                    $new = [ordered]@{ id = $id; title = $title; level = $(if ($lv -match '^\d+$') { [int]$lv } else { 0 }); checks = [object[]]$checks }
                }
                if ($new -and $new.id -ne $orig -and ($cases | Where-Object { (Get-JsonText $_ 'id') -eq $new.id })) { $problems += "There is already a $kindWord '$($new.id)': choose another id." }
                if ($problems.Count) { Complete-Job 'blocked' ([ordered]@{ reason = 'invalid'; kind = $kind; lines = @('Nothing was saved:') + $problems }); break }
                Set-Step 1 'Keeping a backup of the main copy'
                $bk = Join-Path $script:QAState ("backup\{0:yyyyMMdd-HHmmss}\master" -f (Get-Date))
                New-Item -ItemType Directory -Force $bk | Out-Null; Copy-Item $script:QALevelPath $bk
                Set-Step 2 "Writing the $kindWord into the main copy"
                $out = @(); $placed = $false
                foreach ($x in $cases) {
                    if ((Get-JsonText $x 'id') -eq $orig -and $orig -ne '') { if ($new) { $out += $new; $placed = $true }; continue }   # changed in place, or deleted
                    $out += $x
                }
                if ($new -and -not $placed) { $out += $new }
                Set-JsonProp $m $key ([object[]]$out)
                $rev = [int](Get-JsonProp $m 'revision') + 1
                $verbWord = if ($a.mode -eq 'delete') { 'deleted' } elseif ($orig) { 'changed' } else { 'added' }
                Write-Spec (New-SpecDocument $m @{ revision = $rev; editedBy = 'QA Tool (test case)'; editedUtc = (Get-Date).ToUniversalTime().ToString('o') }) $script:QALevelPath
                Write-QALog "[QA][tool] testcase: level_spec r$rev, $kind $(if ($new) { $new.id } else { $orig }) $verbWord"
                Set-Step 3 'Sending it to the sheet and the phone (Sync)'
                $dev = @{}; if ($phone.found) { $dev['Serial'] = $phone.serial }
                & "$tools\Sync-Specs.ps1" @dev
                $syncExit = $LASTEXITCODE
                # 6b: a game rule has no title; say what it is about (it read "Game rule '' (GR-01)")
                $what = if (-not $new) { '' } elseif ($new.title) { [string]$new.title } elseif ($new.feature) { "$($new.feature), when $($new.when)" } else { '' }
                $lines = @("$kindWord $(if ($new) { if ($what) { "'$what' ($($new.id))" } else { "$($new.id)" } } else { $orig }) $verbWord in the main copy (Levels v$rev).")
                $lines += $(if ($syncExit -eq 2) { 'Sync refused a step (see Technical details). Your change is in the main copy.' } elseif ($phone.found -and $new) { "The sheet ($tab) and the phone have it: Run it now, or $(if ($kind -eq 'progress') { 'Run: Saved progress' } else { 'Run: Every level' })." } elseif ($phone.found) { "The sheet ($tab) and the phone have the change." } else { 'No phone found: tap Sync expected results when it is connected.' })
                Complete-Job $(if ($syncExit -eq 2) { 'failed' } else { 'done' }) ([ordered]@{ revision = $rev; id = $(if ($new) { $new.id } else { $orig }); kind = $kind; mode = [string]$a.mode; backup = $bk.Substring($script:QARepo.Length + 1); lines = @($lines) })
                break
            }
            Set-Step 0
            $phone = Find-QAPhone
            $specs = Get-QASpecStatus $phone
            $tps = @($specs | Where-Object { $_.name -eq 'tracking_plan' }) | Select-Object -First 1
            if ($tps -and $tps.state -in @('phone-edits', 'sheet-edits', 'same-edits', 'two-places', 'sheet-error')) {
                Complete-Job 'blocked' ([ordered]@{ reason = 'sync-first'; lines = @('Tracking events: the phone or the sheet has edits not yet on the PC. Tap Sync expected results first, then save again. Nothing was changed.') }); break
            }
            $m = Read-Spec $script:QATrackingPath
            $cases = @(foreach ($x in (Get-JsonList $m 'scenarios')) { $x })   # foreach: Get-JsonList returns its array whole
            $orig = ([string]$a.original).Trim()
            $problems = @(); $c = $a.case; $new = $null
            if ($a.mode -eq 'delete') {
                if (-not ($cases | Where-Object { (Get-JsonText $_ 'id') -eq $orig })) { $problems += "There is no test case '$orig'." }
            } else {
                $id = ([string]$c.id).Trim(); $title = ([string]$c.title).Trim(); $fixture = ([string]$c.fixture).Trim()
                if ($id -notmatch '^[A-Za-z0-9][A-Za-z0-9_-]{0,39}$') { $problems += "Id '$id': letters, digits, - or _, up to 40, e.g. S6-magnifier." }
                elseif ($id -ne $orig -and ($cases | Where-Object { (Get-JsonText $_ 'id') -eq $id })) { $problems += "There is already a test case '$id': choose another id." }
                if ($title -eq '') { $problems += 'Give the test case a name.' }
                if ($fixture -notin @('', 'level_N_first_play', 'fresh_install')) { $problems += "Unknown start '$fixture'." }
                $events = @{}; foreach ($e in (Get-JsonList $m 'events')) { $ps = @{}; foreach ($p in (Get-JsonList $e 'params')) { $ps[[string](Get-JsonText $p 'name')] = 1 }; $events[[string](Get-JsonText $e 'name')] = $ps }
                $steps = @(); $n = 0; $prev = ''
                foreach ($s in @($c.steps)) {
                    if (-not $s) { continue }
                    $n++; $act = ([string]$s.action).Trim(); $verb = ($act -split '\s+')[0]; $arg = ($act -split '\s+', 2 | Select-Object -Skip 1) -join ''
                    if ($verb -notin $script:QACaseActions) { $problems += "Step ${n}: '$act' is not a step the phone can do by itself." }
                    elseif ($verb -eq 'level.load' -and $arg -notmatch '^(N|\d+)$') { $problems += "Step ${n}: start a level needs N (the level Home is on) or a level number." }
                    elseif ($verb -eq 'wait' -and $arg -notmatch '^\d+$') { $problems += "Step ${n}: wait needs a number of seconds." }
                    if ($verb -eq 'app.focus' -and $prev -ne 'app.unfocus') { $problems += "Step ${n}: Come back must come right after Leave the app." }
                    if ($prev -eq 'app.unfocus' -and $verb -ne 'app.focus') { $problems += "Step ${n}: after Leave the app, the next step must be Come back." }
                    $exp = @()
                    foreach ($x in @($s.expects)) {
                        if (-not $x) { continue }
                        $ev = ([string]$x.event).Trim(); $par = ([string]$x.param).Trim(); $rule = ([string]$x.rule).Trim(); if ($rule -eq '') { $rule = 'any' }
                        if (-not $events.ContainsKey($ev)) { $problems += "Step ${n}: '$ev' is not in your Tracking events."; continue }
                        if ($par -ne '' -and -not $events[$ev].ContainsKey($par)) { $problems += "Step ${n}: $ev has no parameter '$par' in your Tracking events." }
                        if (-not (Test-RuleSyntax $rule)) { $problems += "Step ${n}: the expected value '$rule' can't be read." }
                        $exp += [ordered]@{ event = $ev; param = $par; rule = $rule; note = ([string]$x.note).Trim() }
                    }
                    $steps += [ordered]@{ step = "$n"; action = $act; expects = [object[]]$exp }
                    $prev = $verb
                }
                if ($n -eq 0) { $problems += 'Add at least one step.' }
                if ($prev -eq 'app.unfocus') { $problems += 'The last step is Leave the app: add Come back after it.' }
                $new = [ordered]@{ id = $id; title = $title; fixture = $fixture; steps = [object[]]$steps }
            }
            if ($problems.Count) { Complete-Job 'blocked' ([ordered]@{ reason = 'invalid'; lines = @('Nothing was saved:') + $problems }); break }
            Set-Step 1
            $bk = Join-Path $script:QAState ("backup\{0:yyyyMMdd-HHmmss}\master" -f (Get-Date))
            New-Item -ItemType Directory -Force $bk | Out-Null; Copy-Item $script:QATrackingPath $bk
            Set-Step 2
            $out = @(); $placed = $false
            foreach ($x in $cases) {
                if ((Get-JsonText $x 'id') -eq $orig -and $orig -ne '') { if ($new) { $out += $new; $placed = $true }; continue }   # changed in place, or deleted
                $out += $x
            }
            if ($new -and -not $placed) { $out += $new }
            Set-JsonProp $m 'scenarios' ([object[]]$out)
            $rev = [int](Get-JsonProp $m 'revision') + 1
            $verbWord = if ($a.mode -eq 'delete') { 'deleted' } elseif ($orig) { 'changed' } else { 'added' }
            Write-Spec (New-SpecDocument $m @{ revision = $rev; editedBy = 'QA Tool (test case)'; editedUtc = (Get-Date).ToUniversalTime().ToString('o') }) $script:QATrackingPath
            Write-QALog "[QA][tool] testcase: tracking_plan r$rev, $(if ($new) { $new.id } else { $orig }) $verbWord"
            Set-Step 3
            $dev = @{}; if ($phone.found) { $dev['Serial'] = $phone.serial }
            & "$tools\Sync-Specs.ps1" @dev
            $syncExit = $LASTEXITCODE
            $lines = @("Test case $(if ($new) { "'$($new.title)' ($($new.id))" } else { $orig }) $verbWord in the main copy (Tracking events v$rev).")
            $lines += $(if ($syncExit -eq 2) { 'Sync refused a step (see Technical details). Your change is in the main copy.' } elseif ($phone.found -and $new) { 'The sheet (Tracking_scenarios) and the phone have it: Run it now, or Run: Tracking events.' } elseif ($phone.found) { 'The sheet (Tracking_scenarios) and the phone have the change.' } else { 'No phone found: tap Sync expected results when it is connected.' })
            Complete-Job $(if ($syncExit -eq 2) { 'failed' } else { 'done' }) ([ordered]@{ revision = $rev; id = $(if ($new) { $new.id } else { $orig }); mode = [string]$a.mode; backup = $bk.Substring($script:QARepo.Length + 1); lines = @($lines) })
        }
        # WP-AUTO step 3 (SIGNATURE_INDEX section 14): one suite of automatic tests, run on the phone (RULES R1.1)
        'autotest' {
            $suite = if ($a.suite) { ([string]$a.suite).ToUpperInvariant() } else { 'CONTRACT' }
            if ($suite -notmatch '^[A-Z]{2,12}$') { throw "not a suite name: $suite" }
            $allWords = [ordered]@{ CONTRACT = 'Test build is safe'; FLOW = 'Feature unlocks'; TRK = 'Tracking events'; REG = 'Saved progress'; LVL = 'Every level' }   # the card's words, in Run all's order
            # step 4b-a (D-076): Run all = the sets not switched off in Test settings, one after another
            $skippedSets = @()
            $suites = if ($suite -eq 'ALL') {
                $offSets = @(Get-QASetsOff)
                $skippedSets = @($allWords.Keys | Where-Object { $_ -in $offSets })
                @($allWords.Keys | Where-Object { $_ -notin $offSets })
            } else { @($suite) }
            Set-Step 0
            $phone = Find-QAPhone
            if (-not $phone.found -or -not $phone.installed) { Complete-Job 'blocked' ([ordered]@{ phone = $phone; lines = @($(if (-not $phone.found) { 'No phone found: start BlueStacks or plug in the phone, then try again.' } else { 'The game is not installed on the phone: make a test build first.' })) }); break }
            if ($suites.Count -eq 0) { Complete-Job 'blocked' ([ordered]@{ phone = $phone; suite = $suite; lines = @('Every set is switched off in Test settings: nothing to run.') }); break }
            $remote = "/sdcard/Android/data/$($game.package)/files/QAAutomation/Runs"
            $runs = @(); $lines = @(); $copied = @(); $n = 0
            foreach ($s in $suites) {
                $n++
                $tag = '_' + $s.ToLowerInvariant() + '_'
                $name = if ($allWords.Contains($s)) { $allWords[$s] } else { $s }
                $of = if ($suites.Count -gt 1) { " ($n of $($suites.Count))" } else { '' }
                $before = @(Invoke-QAAdb @('-s', $phone.serial, 'shell', "ls $remote 2>/dev/null") | ForEach-Object { $_.Trim() } | Where-Object { $_ })
                Set-Step 1 "Running $name$of on $($phone.name) (the game restarts)"
                # the PC is the run's helper (D-074): it presses Home and reopens the game when a test asks (pc/request.json)
                # step 4b-b: Run it now = one set with only the chosen tests (test ids, e.g. TRK-TC-S6-magnifier)
                $only = @(@($a.testIds) | Where-Object { $_ -and "$_" -match '^[A-Z][A-Za-z0-9_.-]{1,60}$' } | ForEach-Object { "$_" })
                if ($only.Count -and $suites.Count -eq 1) { & "$tools\Start-QARun.ps1" -Suite $s -Serial $phone.serial -PcHelper -TestIds $only | Out-Null }
                else { & "$tools\Start-QARun.ps1" -Suite $s -Serial $phone.serial -PcHelper | Out-Null }
                # every level (WP-AUTO step 3d) plays the whole game: about 8 minutes on BlueStacks, so it gets a longer wait
                $minutes = if ($s -eq 'LVL') { 30 } else { 12 }
                $runId = $null; $final = $null; $deadline = (Get-Date).AddMinutes($minutes); $tick = 0; $helped = @()
                while ((Get-Date) -lt $deadline -and -not $final) {
                    Start-Sleep -Seconds 2
                    $pc = Invoke-QAPcStep $phone $game.package
                    if ($pc) { $helped += $pc; Set-Step 1 "Running $name$of on $($phone.name): the PC $(if ($pc.ok) { $pc.did } else { 'refused: ' + $pc.why })" }
                    if ((++$tick % 3) -ne 0) { continue }                        # the report every 6 s, the requests every 2 s
                    if (-not $runId) { $runId = @(Invoke-QAAdb @('-s', $phone.serial, 'shell', "ls $remote 2>/dev/null") | ForEach-Object { $_.Trim() } | Where-Object { $_ -and $_ -notin $before -and $_.Contains($tag) }) | Select-Object -First 1 }
                    if (-not $runId) { continue }
                    $txt = (Invoke-QAAdb @('-s', $phone.serial, 'shell', "cat $remote/$runId/report.json 2>/dev/null")) -join "`n"
                    if ($txt -match '"result"\s*:\s*"([A-Z_]+)"' -and $Matches[1] -notin @('RUNNING', 'INCOMPLETE')) { $final = $Matches[1] }
                }
                if (-not $runId) { $lines += "The phone did not start $name within $minutes minutes. Is the test build installed and the game open?"; $runs += [ordered]@{ suite = $s; name = $name; result = 'NOT_RUN'; page = ''; said = '' }; continue }
                Set-Step 2
                $copied += @(Copy-QANewRuns $phone)
                $run = Get-QARunList | Where-Object { $_.runId -eq $runId } | Select-Object -First 1
                # the counts line comes after the save line ("Game save after the run: restored") when a test set a start state
                $summary = if ($run) { Get-Content (Join-Path $script:QARepo ($run.folder + '\summary.md')) -TotalCount 8 -Encoding UTF8 -ErrorAction SilentlyContinue } else { @() }
                if (-not $final) { $lines += "$name was still running after $minutes minutes: the report so far is copied." }
                # plain words for What happened: "CONTRACT tests: passed (5 passed, 0 failed)"
                $counts = @($summary | Where-Object { $_ -match 'Passed (\d+) . Failed (\d+) . Known (\d+) . Flaky \d+ . Skipped (\d+) . Blocked (\d+)' } | Select-Object -First 1)
                $said = if ($counts.Count -gt 0 -and $counts[0] -match 'Passed (\d+) . Failed (\d+) . Known (\d+) . Flaky \d+ . Skipped (\d+) . Blocked (\d+)') { " ($($Matches[1]) passed, $($Matches[2]) failed$(if ([int]$Matches[3]) { ", $($Matches[3]) known bugs" })$(if ([int]$Matches[4]) { ", $($Matches[4]) skipped" })$(if ([int]$Matches[5]) { ", $($Matches[5]) blocked" }))" } else { '' }
                if ($final) { $lines += "$name, automatic tests: $(if ($final -eq 'PASS') { 'passed' } else { $final.ToLowerInvariant() })$said. Open the report on the Automatic tests card." }
                foreach ($h in $helped) { $lines += "The PC helped the phone: $(if ($h.ok) { $h.did } else { 'refused (' + $h.why + ')' })." }
                $runs += [ordered]@{ suite = $s; name = $name; runId = $runId; result = $(if ($final) { $final } else { 'INCOMPLETE' }); page = $(if ($run) { $run.page } else { '' }); said = $said.Trim(' ', '(', ')') }
            }
            foreach ($k in $skippedSets) { $lines += "$($allWords[$k]): not run, switched off in Test settings." }
            # one set: as before; Run all: PASS only when every set passed
            $bad = @($runs | Where-Object { $_.result -ne 'PASS' }) | Select-Object -First 1
            $result = if ($runs.Count -eq 0) { $null } elseif ($bad) { $bad.result } else { 'PASS' }
            $last = $runs[$runs.Count - 1]
            Complete-Job $(if (@($runs | Where-Object { $_.result -in @('NOT_RUN', 'INCOMPLETE') }).Count -eq 0) { 'done' } else { 'failed' }) ([ordered]@{ phone = $phone; suite = $suite; runId = $last.runId; result = $result; page = $last.page; runs = @($runs); skippedSets = @($skippedSets); copied = @($copied); lines = @($lines) })
        }
    }
} catch {
    $script:St.error = $_.Exception.Message
    Write-QALog "[QA][tool] $Job failed: $($_.Exception.Message)"
    Write-Host ($_.ScriptStackTrace)
    Complete-Job 'failed' ([ordered]@{ lines = @("Something went wrong: $($_.Exception.Message)") })
    exit 1
}
exit 0
