<#
.SYNOPSIS
  Writes the master specs (Assets\_Automation\Configs\Specs\*.json) back into the CSV tabs, so an edit made on a device
  (pulled into the master) reaches the CSV / Google Sheet (WP-SYNC, D-058; SIGNATURE_INDEX section 5.2).
.DESCRIPTION
  For each spec: the CSV is its recorded source (sync.csv), or -Out. The tabs are written only when the CSV has no edits
  of its own since it last agreed with the master; otherwise the export stops for that spec and lists the rows (run
  Import-Specs.ps1 first, or -Take master to overwrite them). The written tabs are read back and must give the same
  content as the master, else nothing is written. A Google Sheet / .xlsx source gets a folder in
  Builds\QA\specs-export\<game>\ to upload by hand (nothing is ever uploaded by the tools).
  Exit code: 0 = done, 2 = a spec was refused.
.EXAMPLE
  .\Export-Specs.ps1
  .\Export-Specs.ps1 -Name iap_spec,level_spec -Out Automation\Docs\SpecSources\DinoDoku -WhatIf
#>
param(
    [string]$Out,                                   # CSV folder (default: each spec's sync.csv)
    [string[]]$Name,                                # default: every master spec
    [ValidateSet('master')][string]$Take,           # overwrite the CSV's own edits with the master
    [string]$Game,   # default: the project's id, lower case
    [switch]$WhatIf
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'SpecLib.ps1')
if (-not $Game) { $Game = (Get-QAProject).id.ToLowerInvariant() }
$specDir = $script:SpecDir
$names = if ($Name) { $Name } else { @($script:SpecNames | Where-Object { Test-Path (Join-Path $specDir "$_.json") }) }
if ($Out) { New-Item -ItemType Directory -Force $Out | Out-Null; $outLoc = ConvertTo-SpecLocation $Out }

$cache = @{}; $results = @()
foreach ($n in $names) {
    $path = Join-Path $specDir "$n.json"
    if (-not (Test-Path $path)) { Write-Warning "[QA][specs] $n : no master in Configs\Specs, skipped"; continue }
    $m = Read-Spec $path
    $loc = if ($Out) { $outLoc } else { @((Get-JsonText (Get-JsonProp $m 'sync') 'csv') -split ',' | Where-Object { $_ })[0] }
    if (-not $loc) { Write-Warning "[QA][specs] $n : no CSV source recorded for it; pass -Out <folder>"; continue }
    $online = Test-SpecLocationOnline $loc
    $folder = if ($online) { Join-Path $script:SpecRepo "Builds\QA\specs-export\$Game" } else { Resolve-SpecLocation $loc }
    if (-not $cache.ContainsKey($loc)) {
        Reset-SpecProblems
        $specs = $null
        if ($online -or (Test-Path $folder)) { $src = Read-SpecSource @($(if ($online) { $loc } else { $folder })); $specs = (Import-SpecBook $src.Book $Game $src.Label).Specs }
        foreach ($p in $script:Errors) { Write-Host "[QA][specs] the CSV has an error at $($p.where): $($p.message)" -ForegroundColor Red }
        $cache[$loc] = $specs
    }
    $csv = if ($cache[$loc]) { $cache[$loc][$n] } else { $null }
    $results += Invoke-SpecExport $n $specDir $folder $csv $loc $online $Game $Take -WhatIf:$WhatIf
}
foreach ($r in $results) { foreach ($l in $r.Messages) { if ($r.Action -eq 'refused') { Write-Host "[QA][specs] $l" -ForegroundColor Red } else { Write-Host "[QA][specs] $l" } } }
$refused = @($results | Where-Object { $_.Action -eq 'refused' }).Count
Write-Host "[QA][specs] export done: $(@($results | Where-Object { $_.Action -eq 'exported' }).Count) exported, $refused refused"
if ($refused -gt 0) { exit 2 } else { exit 0 }
