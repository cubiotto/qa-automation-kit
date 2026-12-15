<#
.SYNOPSIS
  One command that brings every copy of the expected results in step with the master (WP-SYNC, D-058; SIGNATURE_INDEX
  section 5.2). The master is Assets\_Automation\Configs\Specs\*.json (git); the CSV and the device are ways to edit it.
.DESCRIPTION
  1. device -> master  (with -Serial / -DeviceFolder): Pull-Specs.ps1 takes the device's edits.
  2. hand edits        a master changed without the tools gets revision + 1 and a fresh stamp.
  3. CSV <-> master    per spec, whichever side changed since they last agreed: the CSV's edits are imported, or the
                       master's are exported into the CSV (a Google Sheet gets a folder to upload by hand).
  4. master -> device  Push-Specs.ps1.
  5. check             Test-SpecSync.ps1.
  When both sides of a step changed, that spec stops with the differing rows and nothing is overwritten: decide with
  -Take csv | master | device. -WhatIf shows the decisions and writes nothing.
  Exit code: 0 = in step, 1 = the final check found drift, 2 = something was refused.
.EXAMPLE
  .\Sync-Specs.ps1
  .\Sync-Specs.ps1 -Serial 127.0.0.1:5555
  .\Sync-Specs.ps1 -Source Automation\Docs\SpecSources\DinoDoku -WhatIf
#>
param(
    [string[]]$Source,                                  # CSV source (default: each master's sync.csv)
    [string]$Serial,
    [string]$DeviceFolder,
    [string[]]$Name,
    [ValidateSet('csv', 'master', 'device')][string]$Take,
    [string]$Game,   # default: the project's id, lower case
    [switch]$WhatIf
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'SpecLib.ps1')
if (-not $Game) { $Game = (Get-QAProject).id.ToLowerInvariant() }
$tools = $PSScriptRoot
$specDir = $script:SpecDir
$names = if ($Name) { $Name } else { @($script:SpecNames | Where-Object { Test-Path (Join-Path $specDir "$_.json") }) }
$deviceNames = @($names | Where-Object { $_ -in $script:PhoneSpecNames })   # the specs the phone keeps (R15.2; D-076)
$dev = @{}; if ($Serial) { $dev['Serial'] = $Serial }; if ($DeviceFolder) { $dev['DeviceFolder'] = $DeviceFolder }
$refused = 0

# 1. device -> master
if ($dev.Count -gt 0 -and $deviceNames.Count -gt 0) {
    Write-Host '[QA][sync] 1/5 device -> master'
    $pullArgs = @{ Name = $deviceNames; NoPushBack = $true; WhatIf = $WhatIf }; if ($Take -eq 'device') { $pullArgs['Take'] = 'device' }
    & "$tools\Pull-Specs.ps1" @dev @pullArgs
    if ($LASTEXITCODE -eq 2) { Write-Host '[QA][sync] stopped: resolve the device conflict above first (-Take device, or Push-Specs.ps1 -Force to keep the master)' -ForegroundColor Red; exit 2 }
}

# 2. hand edits
Write-Host '[QA][sync] 2/5 hand edits'
foreach ($n in $names) {
    $path = Join-Path $specDir "$n.json"; $m = Read-Spec $path; $sha = Get-SpecSha $m; $stored = Get-JsonText $m 'contentSha'
    if ($stored -and $stored -ne $sha) {
        $rev = [int](Get-JsonProp $m 'revision') + 1
        if (-not $WhatIf) { Write-Spec (New-SpecDocument $m @{ revision = $rev; editedBy = 'hand'; editedUtc = (Get-Date).ToUniversalTime().ToString('o') }) $path }
        Write-Host "[QA][sync] $n : changed by hand since the tools last wrote it; stamped as r$rev$(if ($WhatIf) { ' (WhatIf)' })"
    }
}

# 3. CSV <-> master
Write-Host '[QA][sync] 3/5 CSV <-> master'
$groups = [ordered]@{}
foreach ($n in $names) {
    $m = Read-Spec (Join-Path $specDir "$n.json")
    $loc = if ($Source) { (@(foreach ($s in $Source) { ConvertTo-SpecLocation $s }) -join ',') } else { Get-JsonText (Get-JsonProp $m 'sync') 'csv' }
    if (-not $loc) { Write-Host "[QA][sync] $n : no CSV source recorded; pass -Source <folder>" -ForegroundColor Yellow; continue }
    if (-not $groups.Contains($loc)) { $groups[$loc] = New-Object System.Collections.ArrayList }
    [void]$groups[$loc].Add($n)
}
$results = @()
foreach ($loc in $groups.Keys) {
    $parts = @($loc -split ',' | Where-Object { $_ })
    $online = @($parts | Where-Object { Test-SpecLocationOnline $_ }).Count -gt 0
    $folder = if ($online) { Join-Path $script:SpecRepo "Builds\QA\specs-export\$Game" } else { Resolve-SpecLocation $parts[0] }
    Reset-SpecProblems
    $paths = @(foreach ($p in $parts) { Resolve-SpecLocation $p })
    $book = $null; $label = $loc
    if ($online -or @($paths | Where-Object { Test-Path $_ }).Count -eq $paths.Count) { $src = Read-SpecSource $paths; $book = $src.Book; $label = $src.Label }
    $imp = if ($book) { Import-SpecBook $book $Game $label } else { @{ Specs = [ordered]@{}; Rows = [ordered]@{} } }
    if ($script:Errors.Count -gt 0) {
        foreach ($p in $script:Errors) { Write-Host "[QA][sync] the CSV has an error at $($p.where): $($p.message)" -ForegroundColor Red }
        Write-Host "[QA][sync] $loc : CSV step skipped until the errors are fixed" -ForegroundColor Red; $refused++; continue
    }
    foreach ($n in $groups[$loc]) {
        $m = Read-Spec (Join-Path $specDir "$n.json"); $csv = if ($imp.Specs.Contains($n)) { $imp.Specs[$n] } else { $null }
        $d = if ($null -eq $csv) { 'absent' } else { Get-SyncDecision (Get-JsonText (Get-JsonProp $m 'sync') 'csvSha') (Get-SpecSha $csv) (Get-SpecSha $m) }
        $import = ($d -in @('take-left', 'same')) -or ($d -eq 'conflict' -and $Take -ne 'master')
        if ($import) {
            $r = Invoke-SpecImport $n $csv $specDir $label $loc $(if ($Take -eq 'csv') { 'csv' } else { '' }) -DryRun:$WhatIf
            if (-not $WhatIf -and $r.Action -in @('written', 'metadata')) {
                $rows = [ordered]@{}; foreach ($t in (Get-SpecTabNames $n)) { if ($imp.Rows.Contains($t)) { $rows[$t] = $imp.Rows[$t] } }
                if ($rows.Count) { [void](Write-SourceRows $rows (Join-Path (Get-QAGameDir) 'Configs\Source')) }
            }
        } else { $r = Invoke-SpecExport $n $specDir $folder $csv $loc $online $Game $(if ($Take -eq 'master') { 'master' } else { '' }) -WhatIf:$WhatIf }
        $results += $r
    }
}
foreach ($r in $results) { foreach ($l in $r.Messages) { Write-Host "[QA][sync] $l" -ForegroundColor $(if ($r.Action -eq 'refused') { 'Red' } else { 'Gray' }) } }
$refused += @($results | Where-Object { $_.Action -eq 'refused' }).Count

# 4. master -> device
if ($dev.Count -gt 0 -and $deviceNames.Count -gt 0) {
    Write-Host '[QA][sync] 4/5 master -> device'
    if ($refused -gt 0) { Write-Host '[QA][sync] skipped: resolve the refused specs first' -ForegroundColor Yellow }
    else { & "$tools\Push-Specs.ps1" @dev -Name $deviceNames -WhatIf:$WhatIf; if ($LASTEXITCODE -eq 2) { $refused++ } }
}

# 5. check
Write-Host '[QA][sync] 5/5 check'
if ($WhatIf) { Write-Host '[QA][sync] WhatIf: nothing was written, so the check shows the state before the sync' }
$testArgs = @{ Name = $names }; if ($Source) { $testArgs['Source'] = $Source }
& "$tools\Test-SpecSync.ps1" @dev @testArgs
$testExit = $LASTEXITCODE
if ($refused -gt 0) { Write-Host "[QA][sync] $refused step(s) refused: nothing was overwritten; decide with -Take (see above)" -ForegroundColor Red; exit 2 }
if (-not $WhatIf) { Write-Host '[QA][sync] review and commit: git diff -- Assets/_Automation Automation/Docs/SpecSources' }
exit $testExit
