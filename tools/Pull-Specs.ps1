<#
.SYNOPSIS
  Takes the expected results edited on a device into the master specs (Assets\_Automation\Configs\Specs\), WP-V3 and
  WP-SYNC (RULES R15.4, D-058; SIGNATURE_INDEX section 5.2).
.DESCRIPTION
  Reads persistentDataPath/QAAutomation/Specs/<name>.json from the device (or -DeviceFolder, a local folder: debug path).
  Decides by content fingerprints, not revision numbers: the device copy carries baseSha, the master it was made from.
    - only the device changed since then  -> the master takes the device's content (revision + 1, the device's editedBy),
                                             and the device copy is re-stamped to equal the master;
    - the device copy is an unedited older copy -> nothing to pull (Push-Specs.ps1 updates it);
    - both changed (or the copy predates WP-SYNC and differs) -> NOT pulled: the rows are listed and the device copy is
      kept in Builds\QA\specs-cache\device\<name>.conflict.json. -Take device takes it anyway.
  It never commits: review the diff, then commit. Afterwards run Sync-Specs.ps1 (or Export-Specs.ps1) so the CSV gets it.
  Exit code: 0 = done, 2 = a spec was refused.
.EXAMPLE
  .\Pull-Specs.ps1 -Serial 127.0.0.1:5555
.EXAMPLE
  .\Pull-Specs.ps1 -Serial 127.0.0.1:5555 -Name tracking_plan -WhatIf
#>
param(
    [string]$Serial,
    [string]$DeviceFolder,
    [string[]]$Name = @('tracking_plan', 'unlock_flow', 'iap_spec', 'level_spec', 'test_settings'),
    [ValidateSet('device')][string]$Take,
    [switch]$NoPushBack,
    [switch]$WhatIf
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'SpecLib.ps1')
if (-not $Serial -and -not $DeviceFolder) { throw 'pass -Serial <device> (or -DeviceFolder <folder> as a debug path)' }
$t = New-DeviceTarget $Serial $DeviceFolder
$specDir = $script:SpecDir
$onDevice = Get-DeviceSpecNames $t
$pulled = 0; $refused = 0
foreach ($n in $Name) {
    if ($onDevice -notcontains $n) { Write-Host "[QA][specs] $n : no device copy on $($t.Label) (the device uses the baked one)"; continue }
    $text = Read-DeviceSpecText $t $n
    try { $dev = ConvertFrom-SpecJsonText $text } catch { Write-Warning "[QA][specs] $n : the device copy is not valid JSON, skipped ($($_.Exception.Message))"; continue }
    if ((Get-JsonText $dev 'spec') -and (Get-JsonText $dev 'spec') -ne $n) { Write-Warning "[QA][specs] $n : the device file says spec '$(Get-JsonText $dev 'spec')', skipped"; continue }
    $path = Join-Path $specDir "$n.json"
    if (-not (Test-Path $path)) { Write-Warning "[QA][specs] $n : no master in Configs\Specs, skipped"; continue }
    $m = Read-Spec $path; $mSha = Get-SpecSha $m; $dSha = Get-SpecSha $dev; $rev = [int](Get-JsonProp $m 'revision')
    $base = Get-JsonText $dev 'baseSha'
    $d = Get-SyncDecision $base $dSha $mSha
    $who = if (Get-JsonText $dev 'editedBy') { "edited by $(Get-JsonText $dev 'editedBy') at $(Get-JsonText $dev 'editedUtc')" } else { 'not edited on a device' }
    $line = "[QA][specs] $n : device r$([int](Get-JsonProp $dev 'revision')) ($who), master r$rev"
    if ($d -eq 'same') {
        $stale = ($base -ne $mSha) -or ((Get-JsonText $dev 'contentSha') -ne $mSha)
        if ($stale -and -not $NoPushBack -and -not $WhatIf) { Write-DeviceSpec $t $n (New-DeviceCopy $m); Write-Host "$line : same content; device copy re-stamped" }
        else { Write-Host "$line : already the same" }
        continue
    }
    if ($d -eq 'take-right') { Write-Host "$line : the device copy is an unedited older copy, nothing to pull (Push-Specs.ps1 updates it)"; continue }
    $rows = Compare-SpecRows $m $dev 'master' 'device'
    if ($d -eq 'conflict' -and $Take -ne 'device') {
        $keep = Join-Path $t.Cache "$n.conflict.json"; [IO.File]::WriteAllText($keep, $text, (New-Object Text.UTF8Encoding($false)))
        $why = if ($base) { 'the master and the device copy both changed since the device got its copy' } else { 'the device copy was made before WP-SYNC (no baseSha), so the tools cannot tell which side changed' }
        Write-Host "$line : NOT pulled, $why. Differences:" -ForegroundColor Red
        foreach ($l in $rows) { Write-Host $l -ForegroundColor Red }
        Write-Host "    The device copy is kept in $keep. Keep the device: -Take device. Keep the master: Push-Specs.ps1 -Force." -ForegroundColor Red
        $refused++; continue
    }
    $doc = New-SpecDocument $dev @{ source = (Get-JsonText $m 'source'); importedAt = (Get-JsonText $m 'importedAt'); tool = (Get-JsonText $m 'tool'); revision = ($rev + 1)
        editedBy = $(if (Get-JsonText $dev 'editedBy') { Get-JsonText $dev 'editedBy' } else { "device $($t.Label)" })
        editedUtc = $(if (Get-JsonText $dev 'editedUtc') { Get-JsonText $dev 'editedUtc' } else { (Get-Date).ToUniversalTime().ToString('o') }); sync = (Get-JsonProp $m 'sync') }
    if ($WhatIf) { Write-Host "$line : would be taken into the master as r$($rev + 1) (WhatIf). Changes:"; foreach ($l in $rows) { Write-Host $l }; continue }
    Write-Spec $doc $path
    Write-Host "$line : taken into the master as r$($rev + 1)$(if ($d -eq 'conflict') { ' (-Take device: the master''s own changes were dropped)' }). Changes:"
    foreach ($l in $rows) { Write-Host $l }
    if (-not $NoPushBack) { Write-DeviceSpec $t $n (New-DeviceCopy $doc) }
    $pulled++
}
if ($pulled -gt 0) {
    Write-Host "[QA][specs] $pulled spec(s) taken from the device. Next: Sync-Specs.ps1 (or Export-Specs.ps1) puts them into the CSV; then review and commit:"
    $ErrorActionPreference = 'Continue'   # git warns about line endings on stderr; that must not stop the tool
    git -C $script:SpecRepo diff --stat -- $script:SpecDir 2>$null | ForEach-Object { Write-Host "    $_" }
    $ErrorActionPreference = 'Stop'
}
if ($refused -gt 0) { exit 2 } else { exit 0 }
