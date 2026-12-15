<#
.SYNOPSIS
  Copies the master specs from Assets\_Automation\Configs\Specs\ to a device, as its own copy (WP-V3, WP-SYNC; RULES
  R15.4, D-058). The device then judges by them without a new build.
.DESCRIPTION
  Writes persistentDataPath/QAAutomation/Specs/<name>.json (or -DeviceFolder, a local folder: debug path), stamped with
  baseSha = contentSha = the master's fingerprint. Decides by fingerprints, not revision numbers:
    - no device copy, or the device copy is an unedited older copy -> pushed;
    - the device has edits that are not in the master (or both changed) -> NOT pushed: run Pull-Specs.ps1 first.
      -Force pushes anyway; the device copy is kept in Builds\QA\specs-cache\device\<name>.before-push.json first.
  The app reads the file at its next launch, or when the Specs tab or 'qa.spec.discard <name>' reloads it.
  Exit code: 0 = done, 2 = a spec was refused.
.EXAMPLE
  .\Push-Specs.ps1 -Serial 127.0.0.1:5555 -Name tracking_plan
#>
param(
    [string]$Serial,
    [string]$DeviceFolder,
    [string[]]$Name = @('tracking_plan', 'unlock_flow', 'iap_spec', 'level_spec', 'test_settings'),
    [switch]$Force,
    [switch]$WhatIf
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'SpecLib.ps1')
if (-not $Serial -and -not $DeviceFolder) { throw 'pass -Serial <device> (or -DeviceFolder <folder> as a debug path)' }
$t = New-DeviceTarget $Serial $DeviceFolder
$specDir = $script:SpecDir
$refused = 0
foreach ($n in $Name) {
    $path = Join-Path $specDir "$n.json"
    if (-not (Test-Path $path)) { Write-Warning "[QA][specs] $n : not in Configs\Specs, skipped"; continue }
    $m = Read-Spec $path; $mSha = Get-SpecSha $m; $rev = [int](Get-JsonProp $m 'revision')
    if ((Get-JsonText $m 'contentSha') -ne $mSha) { Write-Host "[QA][specs] $n : note: the master has a change the sync tools have not stamped (a hand edit?). Sync-Specs.ps1 stamps it and puts it into the CSV" -ForegroundColor Yellow }
    $text = Read-DeviceSpecText $t $n
    if ($text) {
        $dev = $null; try { $dev = ConvertFrom-SpecJsonText $text } catch { Write-Warning "[QA][specs] $n : the device copy is not valid JSON; it will be replaced" }
        if ($dev) {
            $d = Get-SyncDecision (Get-JsonText $dev 'baseSha') (Get-SpecSha $dev) $mSha
            if ($d -eq 'same' -and (Get-JsonText $dev 'baseSha') -eq $mSha -and (Get-JsonText $dev 'contentSha') -eq $mSha) { Write-Host "[QA][specs] $n : the device already has master r$rev"; continue }
            if ($d -in @('take-left', 'conflict')) {
                $why = if ($d -eq 'take-left') { 'the device has edits that are not in the master' } else { 'the device copy and the master both changed (or the copy predates WP-SYNC)' }
                if (-not $Force) {
                    Write-Host "[QA][specs] $n : NOT pushed, $why. Differences:" -ForegroundColor Red
                    foreach ($l in (Compare-SpecRows $m $dev 'master' 'device')) { Write-Host $l -ForegroundColor Red }
                    Write-Host "    Run Pull-Specs.ps1 first (or -Force to overwrite the device copy)." -ForegroundColor Red
                    $refused++; continue
                }
                $keep = Join-Path $t.Cache "$n.before-push.json"; [IO.File]::WriteAllText($keep, $text, (New-Object Text.UTF8Encoding($false)))
                Write-Host "[QA][specs] $n : -Force: $why; the device copy is kept in $keep" -ForegroundColor Yellow
            }
        }
    }
    if ($WhatIf) { Write-Host "[QA][specs] $n : master r$rev would be pushed to $($t.Label) (WhatIf)"; continue }
    Write-DeviceSpec $t $n (New-DeviceCopy $m)
    Write-Host "[QA][specs] $n : master r$rev pushed to $($t.Label)"
}
if ($refused -gt 0) { exit 2 } else { exit 0 }
