# Test-KitOnBlankProject.ps1 - proves the kit carries no game's code and the qa-onboard stubs work on a game that is
# not Dino Doku. It makes a new Unity project with only the kit, the In-game Debug Console, Newtonsoft JSON, the Test
# Framework and uGUI, adds a three-class sample game (tools\blankproof), the scanner and unit bindings stubs, the
# generated game map and the seven adapter stubs, then runs the kit's Edit Mode checks on it.
#
# Run it after any kit change that could carry one game's facts or assume a game has a feature (lessons L-012, L-017).
# It writes only in -Out. Never run it while a phone run is going (Unity and the phone run fight over adb).
#
# PASS = Unity compiles everything with no error, every stub type is compiled, the kit found the sample's bindings,
# and the checks ran with no crash-like failure. The checks themselves fail on purpose (the sample has no expected
# results and no prefabs); the list shows each one, and every failure must say what is missing.
#
#   .\tools\Test-KitOnBlankProject.ps1 -From "D:\Automation Projects\Dino-Automation-Test"
#   -From   a game that already runs the kit: the console plugin, the package versions and the Unity version come from it
#   -Out    where the project and the logs go (default: %TEMP%\qa-kit-blank-proof)
#   -Reuse  keep the Unity project of the last run (skips the 1 to 2 minute create)
param(
    [Parameter(Mandatory = $true)][string]$From,
    [string]$Out = (Join-Path $env:TEMP 'qa-kit-blank-proof'),
    [switch]$Reuse
)
$ErrorActionPreference = 'Stop'
$Kit = Split-Path -Parent $PSScriptRoot
$Skill = Join-Path $Kit '.claude\skills\qa-onboard'
$Here = Join-Path $PSScriptRoot 'blankproof'
$P = Join-Path $Out 'BlankKit'
$problems = New-Object System.Collections.ArrayList
function Add-Problem([string]$Text) { [void]$problems.Add($Text); "  PROBLEM: $Text" }

# ---------------------------------------------------------------- what the proof needs
$console = Join-Path $From 'Assets\Plugins\IngameDebugConsole'
if (-not (Test-Path $console)) { throw "No In-game Debug Console in $From (Assets\Plugins\IngameDebugConsole). Pass a game that runs the kit." }
$verFile = Join-Path $From 'ProjectSettings\ProjectVersion.txt'
if (-not (Test-Path $verFile)) { throw "$From is not a Unity project (no ProjectSettings\ProjectVersion.txt)." }
$ver = ((Get-Content $verFile | Select-String '^m_EditorVersion:').ToString().Split(':')[1]).Trim()
$roots = @('D:\Unity\Hub\Editor', "$env:ProgramFiles\Unity\Hub\Editor")
$sec = Join-Path $env:APPDATA 'UnityHub\secondaryInstallPath.json'
if (Test-Path $sec) { try { $s = ([IO.File]::ReadAllText($sec)).Trim().Trim('"'); if ($s) { $roots += $s } } catch { } }
$U = $roots | ForEach-Object { Join-Path $_ "$ver\Editor\Unity.exe" } | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $U) { throw "Unity $ver (the version of $From) is not installed in $($roots -join ', ')." }
$fromManifest = [IO.File]::ReadAllText((Join-Path $From 'Packages\manifest.json'))
New-Item -ItemType Directory -Force $Out | Out-Null
"[blank] kit $([IO.File]::ReadAllText((Join-Path $Kit 'unity\_Automation\Kit\kit.version.txt')).Trim()) | Unity $ver | project $P"

function Invoke-Unity([string[]]$UnityArgs, [string]$Log) {
    $p = Start-Process -FilePath $U -ArgumentList $UnityArgs -PassThru -NoNewWindow
    $null = $p.Handle   # keeps the exit code readable after the wait
    $p.WaitForExit()
    $errors = @(Select-String -Path $Log -Pattern 'error CS\d+' -ErrorAction SilentlyContinue)
    $script:LastExit = $p.ExitCode; $script:LastErrors = $errors.Count
    "  unity exit=$($p.ExitCode), error CS lines=$($errors.Count), log $Log"
    $errors | Select-Object -First 10 | ForEach-Object { '    ' + $_.Line.Trim() }
}
function Copy-Stub([string]$Source, [string]$Target, [hashtable]$Also) {
    New-Item -ItemType Directory -Force (Split-Path $Target) | Out-Null
    $text = [IO.File]::ReadAllText($Source).Replace('__GAME__', 'Sample')
    if ($Also) { foreach ($k in $Also.Keys) { $text = $text.Replace($k, $Also[$k]) } }
    [IO.File]::WriteAllText($Target, $text, (New-Object Text.UTF8Encoding($false)))
}
function Invoke-Robocopy([string]$Source, [string]$Target) {
    robocopy $Source $Target /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy $Source failed ($LASTEXITCODE)" }
}

# ---------------------------------------------------------------- run 1: a new Unity project
if (-not ($Reuse -and (Test-Path (Join-Path $P 'ProjectSettings')))) {
    '--- run 1: a new Unity project'
    if (Test-Path $P) { Remove-Item -Recurse -Force $P }
    Invoke-Unity @('-batchmode', '-quit', '-createProject', "`"$P`"", '-logFile', "`"$Out\1-create.log`"") "$Out\1-create.log"
    if (-not (Test-Path (Join-Path $P 'ProjectSettings'))) { throw "Unity did not create the project; see $Out\1-create.log" }
}

# the kit, the console plugin, the three packages the kit needs (lesson L-016) and the defines of an automation build
Invoke-Robocopy (Join-Path $Kit 'unity\_Automation\Kit') (Join-Path $P 'Assets\_Automation\Kit')
Invoke-Robocopy $console (Join-Path $P 'Assets\Plugins\IngameDebugConsole')
$man = Join-Path $P 'Packages\manifest.json'
$mt = [IO.File]::ReadAllText($man)
foreach ($pkg in 'com.unity.nuget.newtonsoft-json', 'com.unity.test-framework', 'com.unity.ugui') {
    if ($mt -match [regex]::Escape("`"$pkg`"")) { continue }
    $pv = [regex]::Match($fromManifest, [regex]::Escape("`"$pkg`"") + '\s*:\s*"([^"]+)"').Groups[1].Value
    if (-not $pv) { throw "$From has no $pkg in Packages\manifest.json: the kit needs it (lesson L-016)." }
    $mt = $mt -replace '"dependencies"\s*:\s*\{', "`"dependencies`": {`n    `"$pkg`": `"$pv`","
}
[IO.File]::WriteAllText($man, $mt)
$ps = Join-Path $P 'ProjectSettings\ProjectSettings.asset'
$pt = [IO.File]::ReadAllText($ps)
if ($pt -notmatch 'QA_AUTOMATION') { $pt = $pt -replace 'scriptingDefineSymbols: \{\}', "scriptingDefineSymbols:`n    Standalone: QA_AUTOMATION;CHEAT"; [IO.File]::WriteAllText($ps, $pt) }
if ($pt -notmatch 'QA_AUTOMATION') { throw 'Could not set QA_AUTOMATION in ProjectSettings.asset (its format changed?).' }

# the sample game, its map, the bindings stubs (with the one line a tester fills at S2: where the game code is)
$sampleCode = Join-Path $P 'Assets\SampleGame'
$auto = Join-Path $P 'Assets\_Automation\Sample'
if (Test-Path $auto) { Remove-Item -Recurse -Force $auto }
New-Item -ItemType Directory -Force $sampleCode, (Join-Path $auto 'Editor'), (Join-Path $P 'Automation\Projects\Sample') | Out-Null
Copy-Item (Join-Path $Here 'SampleGame.cs.txt') (Join-Path $sampleCode 'SampleGame.cs') -Force
Copy-Item (Join-Path $Here 'BlankProofGen.cs.txt') (Join-Path $auto 'Editor\BlankProofGen.cs') -Force
Copy-Item (Join-Path $Here 'game_map.json') (Join-Path $P 'Automation\Projects\Sample\game_map.json') -Force
Copy-Stub (Join-Path $Skill 'assets\bindings\ScanBindings.cs.txt') (Join-Path $auto 'UnitTests\Editor\Scanner\SampleScanBindings.cs') @{ '"Assets/Sample"' = '"Assets/SampleGame"' }
Copy-Stub (Join-Path $Skill 'assets\bindings\UnitBindings.cs.txt') (Join-Path $auto 'UnitTests\Editor\DataDriven\SampleUnitBindings.cs') $null

'--- run 2: compile the kit, the sample game and the bindings stubs; write the generated game map code'
Invoke-Unity @('-batchmode', '-quit', '-projectPath', "`"$P`"", '-executeMethod', 'BlankProofGen.Run', '-logFile', "`"$Out\2-generate.log`"") "$Out\2-generate.log"
if ($LastErrors -gt 0 -or $LastExit -ne 0) { Add-Problem 'run 2: the kit, the sample or the bindings stubs do not compile' }
Select-String -Path "$Out\2-generate.log" -Pattern '\[BlankProof\]' | Select-Object -First 3 | ForEach-Object { '  ' + $_.Line.Trim() }
if (-not (Test-Path (Join-Path $auto 'Adapter\Generated\SampleGameMap.g.cs'))) { Add-Problem 'run 2: no generated SampleGameMap.g.cs' }

'--- run 3: add the adapter stubs and compile everything'
foreach ($f in Get-ChildItem (Join-Path $Skill 'assets\adapter') -Filter '*.cs.txt') {
    Copy-Stub $f.FullName (Join-Path $auto ('Adapter\' + $f.Name.Replace('__GAME__', 'Sample').Replace('.cs.txt', '.cs'))) $null
}
Invoke-Unity @('-batchmode', '-quit', '-projectPath', "`"$P`"", '-logFile', "`"$Out\3-compile.log`"") "$Out\3-compile.log"
if ($LastErrors -gt 0 -or $LastExit -ne 0) { Add-Problem 'run 3: the adapter stubs do not compile' }
$dll = Join-Path $P 'Library\ScriptAssemblies\Assembly-CSharp.dll'
if (Test-Path $dll) {
    $text = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($dll))
    $missing = @('SampleBootstrap', 'SampleAdapter', 'SampleScreenMap', 'SampleGameDriver', 'SampleFixtures', 'SampleStateSnapshot', 'SampleCheatPanelLocator', 'SampleGameMap') | Where-Object { -not $text.Contains($_) }
    if ($missing) { Add-Problem ('run 3: not compiled: ' + ($missing -join ', ')) } else { '  all eight stub types are in Assembly-CSharp.dll' }
} else { Add-Problem 'run 3: no Assembly-CSharp.dll' }

'--- run 4: the kit Edit Mode checks on the sample (in a git repo, as the kit needs)'
Push-Location $P
$ErrorActionPreference = 'Continue'   # PowerShell 5.1 turns git notices on stderr into errors under Stop
git init -q 2>&1 | Out-Null
git -c core.autocrlf=false add -A 2>&1 | Out-Null
git -c core.autocrlf=false -c user.name=blank-proof -c user.email=blank-proof@localhost commit -q -m 'blank kit proof' 2>&1 | Out-Null
$ErrorActionPreference = 'Stop'
Pop-Location
$xml = Join-Path $Out '4-tests.xml'
if (Test-Path $xml) { Remove-Item $xml -Force }
Invoke-Unity @('-batchmode', '-projectPath', "`"$P`"", '-runTests', '-testPlatform', 'EditMode', '-testResults', "`"$xml`"", '-logFile', "`"$Out\4-tests.log`"") "$Out\4-tests.log"
foreach ($line in Select-String -Path "$Out\4-tests.log" -Pattern '\[QA\]\[bindings\]' | Select-Object -First 4) { '  ' + $line.Line.Trim() }
if (-not (Select-String -Path "$Out\4-tests.log" -Pattern '\[QA\]\[bindings\] scanner bindings: \S*SampleScanBindings' -Quiet)) { Add-Problem 'run 4: the kit did not find SampleScanBindings' }
if (Test-Path $xml) {
    [xml]$r = Get-Content $xml -Raw
    $run = $r.'test-run'
    "  checks: $($run.total) | passed $($run.passed) | failed $($run.failed) | skipped $($run.skipped)"
    $cases = @($r.SelectNodes('//test-case'))
    function Get-FirstLine($Case, [string]$Node) { $n = $Case.SelectSingleNode($Node); if (-not $n) { return '' }; $l = ([string]$n.InnerText -split "`n" | Where-Object { $_.Trim() } | Select-Object -First 1); $l = ([string]$l).Trim(); if ($l.Length -gt 200) { $l = $l.Substring(0, 200) + '...' }; return $l }
    $crash = @($cases | Where-Object { $_.result -eq 'Failed' -and (Get-FirstLine $_ 'failure/message') -match 'NullReference|ArgumentNull|IndexOutOfRange|KeyNotFound|InvalidCast|DivideByZero' })
    foreach ($c in $crash) { Add-Problem ("run 4: crash-like failure in $($c.name): " + (Get-FirstLine $c 'failure/message')) }
    foreach ($c in $cases | Where-Object { $_.result -eq 'Failed' }) {
        $kind = if ($c.name -match '(?i)^control') { 'control (fails by design: the kit runner counts it as caught)' } else { 'FAIL' }
        "  $kind | $($c.name) :: $(Get-FirstLine $c 'failure/message')"
    }
    foreach ($c in $cases | Where-Object { $_.result -eq 'Skipped' }) { "  SKIP | $($c.name) :: $(Get-FirstLine $c 'reason/message')" }
    foreach ($c in $cases | Where-Object { $_.result -eq 'Passed' }) { "  PASS | $($c.name)" }
} else { Add-Problem 'run 4: no test results (see 4-tests.log)' }

''
if ($problems.Count -eq 0) { "[blank] PASS: the kit and the stubs work on a game that is not Dino Doku. Logs: $Out"; exit 0 }
"[blank] FAIL: $($problems.Count) problem(s):"; $problems | ForEach-Object { "  - $_" }; exit 1
