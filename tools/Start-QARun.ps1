<#
.SYNOPSIS
  Starts a suite on a device from the PC: writes a trigger file into the app's QAAutomation folder, then launches
  the app. The runner reads and deletes the file a few seconds after boot (QARunner.TriggerPath).
.DESCRIPTION
  For T3/CI and for testing the runner itself. On-device runs normally start from the Cheat Panel (RULES R1.1).
  The app must be an Automation build (RULES R4.6).
.EXAMPLE
  .\Start-QARun.ps1 -Suite SELF -Serial emulator-5554
  .\Start-QARun.ps1 -Suite SELF -Tiers T1,T3 -Serial emulator-5554
#>
param(
    [Parameter(Mandatory = $true)][string]$Suite,
    [Parameter(Mandatory = $true)][string]$Serial,
    [string[]]$Tiers = @('T1'),
    [string[]]$TestIds,
    [ValidateSet('Unattended', 'Assisted', 'Trace')][string]$Mode = 'Unattended',
    [switch]$NoRestart,
    # WP-AUTO step 3e (D-074): the caller serves the phone's outside steps (leave, close and reopen the app) while the run
    # lasts (the QA Tool's automatic tests do); T3 is added to the tiers
    [switch]$PcHelper
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ProjectLib.ps1'); $qaProject = Get-QAProject   # WP-AUTO: the package and adb come from the project profile
$package = $qaProject.android.package
$adb = $qaProject.Local.adb
$remoteDir = "/sdcard/Android/data/$package/files/QAAutomation"

if ($PcHelper -and $Tiers -notcontains 'T3') { $Tiers = @($Tiers) + 'T3' }
$trigger = [ordered]@{ suite = $Suite; tiers = $Tiers; mode = $Mode }
if ($PcHelper) { $trigger.pcHelper = $true }
if ($TestIds) { $trigger.testIds = $TestIds }
$local = Join-Path $env:TEMP "qa-trigger-$([guid]::NewGuid().ToString('N')).json"
[IO.File]::WriteAllText($local, ($trigger | ConvertTo-Json -Compress), (New-Object Text.UTF8Encoding($false)))

& $adb -s $Serial shell "mkdir -p $remoteDir" | Out-Null
& $adb -s $Serial push $local "$remoteDir/trigger.json" | Out-Host
Remove-Item $local -Force
if (-not $NoRestart) {
    & $adb -s $Serial shell "am force-stop $package" | Out-Null
    & $adb -s $Serial shell "monkey -p $package -c android.intent.category.LAUNCHER 1 >/dev/null 2>&1"
    Write-Host "[QA][run] relaunched $package; the run starts a few seconds after boot"
}
Write-Host "[QA][run] trigger: $($trigger | ConvertTo-Json -Compress)"
