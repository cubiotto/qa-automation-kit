<#
.SYNOPSIS
  Installs a QA APK on one device (phone, tablet or the BlueStacks interim device) and optionally launches it.
.DESCRIPTION
  Connects first when the serial is ip:port (wireless debugging, BlueStacks 127.0.0.1:5555).
  Never uninstalls on its own: if the installed copy has a different signature (e.g. a Play Store build),
  it stops and says so, because uninstalling wipes the save data.
.EXAMPLE
  .\Install-Build.ps1 -Apk C:\...\DinoDoku_QA-Automation_....apk -Serial 127.0.0.1:5555 -Launch
#>
param(
    [Parameter(Mandatory = $true)][string]$Apk,
    [Parameter(Mandatory = $true)][string]$Serial,
    [switch]$Launch
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ProjectLib.ps1'); $qaProject = Get-QAProject   # WP-AUTO: the package and adb come from the project profile
$package = $qaProject.android.package
$adb = $qaProject.Local.adb
if (-not (Test-Path $adb)) { throw "adb not found at $adb" }
if (-not (Test-Path $Apk)) { throw "APK not found: $Apk" }

if ($Serial -match '^[\d\.]+:\d+$') { & $adb connect $Serial | Out-Host }
$state = (& $adb -s $Serial get-state 2>$null)
if ($state -ne 'device') { throw "Device $Serial is not ready (state: '$state'). Check USB/wireless debugging." }

$model = (& $adb -s $Serial shell getprop ro.product.model).Trim()
$sdk = (& $adb -s $Serial shell getprop ro.build.version.sdk).Trim()
Write-Host "[QA][install] $Serial model=$model sdk=$sdk"
Write-Host "[QA][install] installing $(Split-Path $Apk -Leaf) ($([math]::Round((Get-Item $Apk).Length / 1MB, 1)) MB)"

$out = (& $adb -s $Serial install -r $Apk 2>&1 | Out-String)
Write-Host $out.Trim()
if ($out -match 'INSTALL_FAILED_UPDATE_INCOMPATIBLE|signatures do not match') {
    throw "[QA][install] the installed $package has a different signature. Uninstalling wipes its data, so do it yourself if that's fine: adb -s $Serial uninstall $package"
}
if ($out -notmatch 'Success') { throw '[QA][install] install failed' }

if ($Launch) {
    # monkey prints to stderr; keep it on the device so PowerShell 5.1 doesn't turn it into an error
    & $adb -s $Serial shell "monkey -p $package -c android.intent.category.LAUNCHER 1 >/dev/null 2>&1"
    Write-Host "[QA][install] launched $package"
}
