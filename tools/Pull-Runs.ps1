<#
.SYNOPSIS
  Copies run reports from a device into Automation\DebugLogs\<yyyy-MM-dd>_<device>_<runId>\ (RULES R10.3).
.DESCRIPTION
  Pulls persistentDataPath/QAAutomation/Runs/<runId> (all runs, or one with -RunId). Git-ignored target folder.
  Prints each run's summary card. Existing local copies are refreshed.
.EXAMPLE
  .\Pull-Runs.ps1 -Serial emulator-5554
  .\Pull-Runs.ps1 -Serial emulator-5554 -RunId 20260928-230101_self_1.1.0 -Open
#>
param(
    [Parameter(Mandatory = $true)][string]$Serial,
    [string]$RunId,
    [switch]$Open
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ProjectLib.ps1'); $qaProject = Get-QAProject   # WP-AUTO: the package and adb come from the project profile
$package = $qaProject.android.package
$adb = $qaProject.Local.adb
$repo = Get-QAProjectRoot   # WP-AUTO step 5
$remoteRuns = "/sdcard/Android/data/$package/files/QAAutomation/Runs"
$model = ((& $adb -s $Serial shell getprop ro.product.model) | Out-String).Trim() -replace '[^A-Za-z0-9_-]', '_'

$runs = @((& $adb -s $Serial shell "ls $remoteRuns 2>/dev/null") | ForEach-Object { $_.Trim() } | Where-Object { $_ })
if ($RunId) { $runs = @($runs | Where-Object { $_ -eq $RunId }) }
if ($runs.Count -eq 0) { Write-Warning "[QA][pull] no runs on $Serial under $remoteRuns"; exit 1 }

$last = $null
foreach ($r in $runs) {
    $datePart = $r.Substring(0, 8)
    $date = "{0}-{1}-{2}" -f $datePart.Substring(0, 4), $datePart.Substring(4, 2), $datePart.Substring(6, 2)
    $dest = Join-Path $repo "Automation\DebugLogs\${date}_${model}_$r"
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    New-Item -ItemType Directory -Force $dest | Out-Null
    & $adb -s $Serial pull "$remoteRuns/$r/." $dest | Out-Null
    Write-Host "[QA][pull] $r -> $dest"
    $summary = Join-Path $dest 'summary.md'
    if (Test-Path $summary) { Get-Content $summary -Encoding UTF8 | ForEach-Object { Write-Host "    $_" } }
    $last = $dest
}
if ($Open -and $last) { Start-Process (Join-Path $last 'report.html') }
