<#
.SYNOPSIS
  Runs the SELF suite in Editor Play Mode (RULES R1.4 parity) through Unity's test runner, then puts the Editor
  back on the game's own defines and restores the tooling rewrites.
.DESCRIPTION
  1. Unity batchmode with -activeBuildProfile QA-Automation -runTests -testPlatform PlayMode, filtered to the SELF
     harness (QA.Automation.Tests.SelfSuitePlayModeTest). The game is not booted in the test scene.
  2. Re-activate classic Android. 3. Restore-ToolingFiles.ps1.
  Results: Builds\QA\logs\editor-self-<ts>.xml (NUnit) and the run folder under the Editor's persistentDataPath.
.EXAMPLE
  .\Invoke-EditorSelfTest.ps1
#>
param()
$ErrorActionPreference = 'Stop'
$tools = $PSScriptRoot
. (Join-Path $tools 'ProjectLib.ps1'); $repo = Get-QAProjectRoot   # WP-AUTO step 5
$logs = Join-Path $repo 'Builds\QA\logs'
New-Item -ItemType Directory -Force $logs | Out-Null
$ts = Get-Date -Format 'yyyyMMdd-HHmmss'
$xml = Join-Path $logs "editor-self-$ts.xml"

$dirty = @(git -C $repo status --porcelain -- . ':!Automation' ':!Assets/_Automation' ':!Assets/_Automation.meta' | Where-Object { $_ -and -not (Test-QAIdeNoise $_) })
if ($dirty.Count -gt 0) { throw "[QA][editor] game-owned files are modified; run Restore-ToolingFiles.ps1 first:`n$($dirty -join "`n")" }
foreach ($l in (Update-QABuildProfiles -LogDir $logs)) { Write-Host $l }   # kit 0.2.0: profiles made by the installed kit

try {
    & "$tools\Invoke-UnityBatch.ps1" -NoQuit -BuildProfile (Get-QAProject).builds.automation -LogFile (Join-Path $logs "editor-self-$ts.log") `
        -UnityArgs @('-runTests', '-testPlatform', 'PlayMode', '-testFilter', 'QA.Automation.Tests.SelfSuitePlayModeTest', '-testResults', "`"$xml`"")
    $testExit = $LASTEXITCODE
}
finally {
    & "$tools\Invoke-UnityBatch.ps1" -ExecuteMethod 'QA.Automation.Editor.QABuildProfiles.ActivateClassicAndroidFromCommandLine' -LogFile (Join-Path $logs "editor-self-$ts.classic.log") | Out-Host
    # the switch applies at the next compile: one plain open recompiles without QA defines (R0.8 check 2a)
    & "$tools\Invoke-UnityBatch.ps1" -LogFile (Join-Path $logs "editor-self-$ts.plain.log") | Out-Host
    & "$tools\Restore-ToolingFiles.ps1" | Out-Host
}

if (Test-Path $xml) {
    [xml]$r = Get-Content $xml -Raw
    $run = $r.'test-run'
    Write-Host "[QA][editor] NUnit: result=$($run.result) passed=$($run.passed) failed=$($run.failed) total=$($run.total)"
    foreach ($tc in $r.SelectNodes('//test-case')) {
        Write-Host "[QA][editor] $($tc.fullname): $($tc.result)"
        if ($tc.failure) { Write-Host "  $($tc.failure.message.'#cdata-section')" }
    }
} else { Write-Warning "[QA][editor] no results file: see $logs\editor-self-$ts.log" }
exit $testExit
