<#
.SYNOPSIS
  Turns the owner's expected-results workbook (Google Sheet / .xlsx / folder of CSVs) into the master JSON specs the
  automation reads (DECISIONS D-025, D-026, D-058; format guide: Automation/Docs/SPEC_AUTHORING.md).
.DESCRIPTION
  Reads these tabs, found by name (a spec whose tabs are all missing is left alone):
    Tracking_event, Tracking_scenarios   -> tracking_plan.json   (the studio tracking-plan layout + scenarios)
    Unlock_flow                          -> unlock_flow.json
    Iap_products, Iap_entry_points, Iap_outcomes, Iap_ads -> iap_spec.json
    Level_range, Level_rules, Level_sizes -> level_spec.json
  The JSON in Assets/_Automation/Configs/Specs is the master (D-058). A spec is written only when the master has not
  changed since it last agreed with the CSV (its sync.csvSha); otherwise the import stops for that spec and lists the
  rows, so an edit made on a device is never erased (run Export-Specs.ps1 first, or -Take csv to drop it).
  A changed spec gets revision + 1. Also writes Configs/Source/<tab>.csv (normalized review copy) and import_report.md.
  "Param Possible Value" free text is turned into a machine rule when it is unambiguous (lists, bullets, ranges,
  UUID, JSON, "when X = v, value must be w"); everything else is kept as a note and listed in the report.
  Exit code: 0 = imported (warnings allowed), 1 = errors (nothing written unless -Force), 2 = a spec was refused.
.EXAMPLE
  .\Import-Specs.ps1 -Source Automation\Docs\SpecSources\DinoDoku
  .\Import-Specs.ps1 -Source 'https://docs.google.com/spreadsheets/d/<id>/edit' -DryRun
  .\Import-Specs.ps1 -Source D:\Downloads\tracking.xlsx -Name unlock_flow -Take csv
#>
param(
    [Parameter(Mandatory = $true)][string[]]$Source,   # several sources are merged; the first one with a tab wins
    [string]$OutDir,
    [string]$Game,   # default: the project's id, lower case
    [string]$TrackingTab = 'Tracking_event',
    [string]$ScenarioTab = 'Tracking_scenarios',
    [string]$UnlockTab = 'Unlock_flow',
    [string[]]$Name,                                   # only these specs (default: every spec found in the source)
    [ValidateSet('csv')][string]$Take,                 # keep the CSV even when the master has its own changes
    [switch]$DryRun,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'SpecLib.ps1')
if (-not $Game) { $Game = (Get-QAProject).id.ToLowerInvariant() }
$repo = $script:SpecRepo
if (-not $OutDir) { $OutDir = Join-Path (Get-QAGameDir) 'Configs' }
$srcDir = Join-Path $OutDir 'Source'; $specDir = Join-Path $OutDir 'Specs'

Reset-SpecProblems
$src = Read-SpecSource $Source
Write-Host "[QA][specs] source $($src.Label), tabs: $(@($src.Book.Keys) -join ', ')"
$imp = Import-SpecBook $src.Book $Game $src.Label $TrackingTab $ScenarioTab $UnlockTab
foreach ($n in $script:SpecNames) { if (-not $imp.Specs.Contains($n)) { Write-Host "[QA][specs] $n : no tab in this source, left as it is" } }

$ok = ($script:Errors.Count -eq 0) -or $Force
$results = @()
$outputs = @()
if ($ok) {
    New-Item -ItemType Directory -Force $specDir | Out-Null
    foreach ($n in @($imp.Specs.Keys)) {
        if ($Name -and $Name -notcontains $n) { continue }
        $results += Invoke-SpecImport $n $imp.Specs[$n] $specDir $src.Label $src.Location $Take -DryRun:$DryRun
    }
    if (-not $DryRun) {
        # review copies of the tabs whose spec now equals the CSV
        $rows = [ordered]@{}
        foreach ($r in @($results | Where-Object { $_.Action -ne 'refused' })) { foreach ($t in (Get-SpecTabNames $r.Name)) { $k = @($imp.Rows.Keys | Where-Object { $_ -eq $t -or ($t -eq 'Tracking_event' -and $_ -eq $TrackingTab) -or ($t -eq 'Tracking_scenarios' -and $_ -eq $ScenarioTab) -or ($t -eq 'Unlock_flow' -and $_ -eq $UnlockTab) }); foreach ($kk in $k) { $rows[$kk] = $imp.Rows[$kk] } } }
        if ($rows.Count -gt 0) { $outputs += Write-SourceRows $rows $srcDir }
        foreach ($r in @($results | Where-Object { $_.Action -in @('written', 'metadata') })) { $outputs += (Join-Path $specDir "$($r.Name).json") }
    }
}

# report
$sb = New-Object Text.StringBuilder
[void]$sb.AppendLine("# Spec import report"); [void]$sb.AppendLine()
[void]$sb.AppendLine("- Source: ``$($src.Label)``, imported $((Get-Date).ToUniversalTime().ToString('o'))")
$tp = $imp.Specs['tracking_plan']
if ($tp) {
    $all = @(foreach ($e in (Get-JsonList $tp 'events')) { foreach ($p in (Get-JsonList $e 'params')) { $p } })
    $checked = @($all | Where-Object { $_.ruleOrigin -in @('parsed', 'explicit') -or @($_.conditions).Count -gt 0 })
    [void]$sb.AppendLine("- Tracking: $(@(Get-JsonList $tp 'events').Count) events, $($all.Count) params; $($checked.Count) have a value check, the rest are checked for presence and type only")
    [void]$sb.AppendLine("- Scenarios: $(@(Get-JsonList $tp 'scenarios').Count), steps: $(@(foreach ($s in (Get-JsonList $tp 'scenarios')) { Get-JsonList $s 'steps' }).Count)")
}
if ($imp.Specs['unlock_flow']) { [void]$sb.AppendLine("- Unlock flow: $(@(Get-JsonList $imp.Specs['unlock_flow'] 'unlocks').Count) features") }
if ($imp.Specs['iap_spec']) { [void]$sb.AppendLine("- IAP: $(@(Get-JsonList $imp.Specs['iap_spec'] 'products').Count) product(s), $(@(Get-JsonList $imp.Specs['iap_spec'] 'entryPoints').Count) entry point(s), $(@(Get-JsonNames (Get-JsonProp $imp.Specs['iap_spec'] 'outcomes')).Count) outcome(s)") }
if ($imp.Specs['level_spec']) { [void]$sb.AppendLine("- Levels: $(@(Get-JsonList $imp.Specs['level_spec'] 'levels').Count) level size(s), $(@(Get-JsonList $imp.Specs['level_spec'] 'rules').Count) rule(s)") }
[void]$sb.AppendLine("- Errors: $($script:Errors.Count), warnings: $($script:Warnings.Count)"); [void]$sb.AppendLine()
foreach ($set in @(@('Errors', $script:Errors), @('Warnings (not blocking)', $script:Warnings))) {
    if ($set[1].Count -eq 0) { continue }
    [void]$sb.AppendLine("## $($set[0])"); [void]$sb.AppendLine(); [void]$sb.AppendLine('| Where | Message |'); [void]$sb.AppendLine('|---|---|')
    foreach ($p in $set[1]) { [void]$sb.AppendLine("| $($p.where) | $(($p.message -replace '\|', '\|'))") }
    [void]$sb.AppendLine()
}
$reportText = $sb.ToString()
if (-not $DryRun -and $ok -and @($results | Where-Object { $_.Action -ne 'refused' }).Count -gt 0) {
    New-Item -ItemType Directory -Force $srcDir | Out-Null
    [IO.File]::WriteAllText((Join-Path $srcDir 'import_report.md'), $reportText, (New-Object Text.UTF8Encoding($false))); $outputs += , (Join-Path $srcDir 'import_report.md')
}

foreach ($p in $script:Errors) { Write-Host "[QA][specs] ERROR   $($p.where): $($p.message)" -ForegroundColor Red }
foreach ($p in $script:Warnings) { Write-Host "[QA][specs] warning $($p.where): $($p.message)" -ForegroundColor Yellow }
foreach ($r in $results) { foreach ($l in $r.Messages) { if ($r.Action -eq 'refused') { Write-Host "[QA][specs] $l" -ForegroundColor Red } else { Write-Host "[QA][specs] $l" } } }
foreach ($o in $outputs) { Write-Host "[QA][specs] wrote $o" }
if ($DryRun) { Write-Host '[QA][specs] dry run: nothing written' }
elseif (-not $ok) { Write-Host '[QA][specs] errors found: nothing written (fix the sheet, or -Force to write anyway)' }
$refused = @($results | Where-Object { $_.Action -eq 'refused' }).Count
Write-Host "[QA][specs] done: $($script:Errors.Count) error(s), $($script:Warnings.Count) warning(s), $refused spec(s) refused"
if ($script:Errors.Count -gt 0) { exit 1 } elseif ($refused -gt 0) { exit 2 } else { exit 0 }
