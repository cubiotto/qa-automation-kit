<#
.SYNOPSIS
  The combined coverage table (WP-U2b, SIGNATURE_INDEX section 10.1): one row per expectation of the committed specs,
  with what each tool said about it - the Code Scanner, the unit tests and the Live Validator.
.DESCRIPTION
  Rows come from Assets\_Automation\Configs\Specs (tracking_plan events, params and scenario rows; unlock_flow rows;
  iap_spec products, entry points, outcomes and ads; level_spec range and levels).
  Verdicts:
   - Code Scanner: <UnitRun>\scan\scan_report.json (PASS / FAIL / NOT FOUND, known findings marked).
   - Unit tests: <UnitRun>\nunit.xml, by the Expectation property "<spec> r<rev> <row>" (controls left out).
   - Live Validator: report.json of each pulled session given (tracking and scenario checks by row, unlock rows,
     NOT SEEN; planted rows left out). Several sessions are merged; the worst verdict wins.
  Flags: NOT JUDGED (no tool judged the row) and DISAGREE (one tool passes the row while another fails it).
  Output: coverage.md, coverage.html, coverage.json (schema qa-coverage/1.0) in -OutDir (default: the unit run).
.EXAMPLE
  .\Get-Coverage.ps1                                   # the latest unit run, no Validator session
.EXAMPLE
  .\Get-Coverage.ps1 -ValidatorRun latest             # plus the latest pulled validation session
.EXAMPLE
  .\Get-Coverage.ps1 -ValidatorRun ..\DebugLogs\2026-09-30_SM-G998B_20260930-150749_val_1.1.0
#>
param(
    [string]$UnitRun,
    [string[]]$ValidatorRun = @(),
    [string]$OutDir
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ProjectLib.ps1'); $repo = Get-QAProjectRoot   # WP-AUTO step 5
$logs = Join-Path $repo 'Automation\DebugLogs'
$specDir = Get-QASpecDir
if (-not $UnitRun) {
    $UnitRun = (Get-ChildItem (Join-Path $logs 'unit') -Directory | Sort-Object Name -Descending | Select-Object -First 1).FullName
}
if (-not (Test-Path $UnitRun)) { throw "[QA][coverage] no unit run folder: $UnitRun" }
if (-not $OutDir) { $OutDir = $UnitRun }
$runs = @()
foreach ($v in $ValidatorRun) {
    if ($v -eq 'latest') {
        $l = Get-ChildItem $logs -Directory | Where-Object { $_.Name -match '_val_' -and (Test-Path (Join-Path $_.FullName 'report.json')) } | Sort-Object { $_.Name.Split('_')[2] } -Descending | Select-Object -First 1
        if ($l) { $runs += $l.FullName }
    } elseif (Test-Path (Join-Path $v 'report.json')) { $runs += (Resolve-Path $v).Path }
    else { Write-Warning "[QA][coverage] no report.json in $v (skipped)" }
}

function Read-Json([string]$path) { Get-Content $path -Raw -Encoding UTF8 | ConvertFrom-Json }
function Get-Rev($spec) { if ($spec.revision) { [int]$spec.revision } else { 0 } }

# ------------------------------------------------------------------ the expectation rows (committed specs)
$rows = New-Object System.Collections.ArrayList
$index = @{}
# WP-PICK (D-063, D-064): notTested = the QA unticked the event (its rows stay, judged by nobody, by choice);
# toCheck = a value pre-filled from the game code that no QA has checked yet
function Add-Row([string]$spec, [int]$rev, [string]$row, [string]$kind, [string]$what, [bool]$notTested = $false, [bool]$toCheck = $false) {
    $key = "$spec|$row"
    if ($index.ContainsKey($key)) { return }
    $o = [pscustomobject]@{ spec = $spec; revision = $rev; row = $row; kind = $kind; what = $what
        scanner = ''; unit = ''; validator = ''; judgedBy = 0; flag = ''; notTested = $notTested; toCheck = $toCheck }
    $index[$key] = $o; [void]$rows.Add($o)
}
$revs = @{}
$tp = Read-Json (Join-Path $specDir 'tracking_plan.json'); $revs['tracking_plan'] = Get-Rev $tp
$eventRow = @{}
foreach ($e in $tp.events) {
    $nt = ($e.notTested -eq $true); $evParams = @($e.params | Where-Object { $_ })
    Add-Row 'tracking_plan' $revs['tracking_plan'] $e.row 'event' $e.name $nt ((-not $nt) -and $evParams.Count -eq 0 -and $e.checkByHand -eq $true)
    $eventRow[$e.name] = $e.row
    foreach ($p in $evParams) { Add-Row 'tracking_plan' $revs['tracking_plan'] $p.row 'param' "$($e.name).$($p.name)" $nt ((-not $nt) -and $p.checkByHand -eq $true) }
}
foreach ($s in $tp.scenarios) { foreach ($st in $s.steps) { foreach ($x in $st.expects) {
    $w = "$($s.id) step $($st.step) $($x.event)$(if ($x.param) { '.' + $x.param }) $($x.rule)"
    Add-Row 'tracking_plan' $revs['tracking_plan'] $x.row 'scenario' $w } } }
$uf = Read-Json (Join-Path $specDir 'unlock_flow.json'); $revs['unlock_flow'] = Get-Rev $uf
foreach ($u in $uf.unlocks) { Add-Row 'unlock_flow' $revs['unlock_flow'] $u.row 'unlock' $u.feature }
$iap = Read-Json (Join-Path $specDir 'iap_spec.json'); $revs['iap_spec'] = Get-Rev $iap
foreach ($p in $iap.products) { Add-Row 'iap_spec' $revs['iap_spec'] "products/$($p.id)" 'iap.product' $p.id }
foreach ($p in $iap.entryPoints) { Add-Row 'iap_spec' $revs['iap_spec'] "entryPoints/$($p.screen)" 'iap.entry' "$($p.screen) $($p.path)" }
foreach ($k in $iap.outcomes.PSObject.Properties.Name) { Add-Row 'iap_spec' $revs['iap_spec'] "outcomes/$k" 'iap.outcome' "purchase $k" }
if ($iap.adsWithRemoveAds) { Add-Row 'iap_spec' $revs['iap_spec'] 'adsWithRemoveAds' 'iap.ads' 'ads with Remove Ads owned' }
$lsPath = Join-Path $specDir 'level_spec.json'
if (Test-Path $lsPath) {
    $ls = Read-Json $lsPath; $revs['level_spec'] = Get-Rev $ls
    Add-Row 'level_spec' $revs['level_spec'] $ls.range.row 'level.range' "lv$($ls.range.first)..lv$($ls.range.last)"
    foreach ($l in $ls.levels) { Add-Row 'level_spec' $revs['level_spec'] $l.row 'level' "lv$($l.id) $($l.size)x$($l.size)" }
}

# verdict order, worst first: a row shows the worst verdict any case or session gave it
$rank = @{ 'FAIL' = 0; 'NOT FOUND' = 1; 'KNOWN' = 2; 'WARN' = 3; 'PASS' = 4; 'NOT SEEN' = 5; 'SKIPPED' = 6; '' = 9 }   # NOT SEEN: the session didn't play it
function Get-Worse([string]$a, [string]$b) {
    $ka = ($a -split ' ')[0]; if ($a -like 'NOT *') { $ka = ($a -split ' ')[0..1] -join ' ' }
    $kb = ($b -split ' ')[0]; if ($b -like 'NOT *') { $kb = ($b -split ' ')[0..1] -join ' ' }
    $ra = $(if ($rank.ContainsKey($ka)) { $rank[$ka] } else { 8 }); $rb = $(if ($rank.ContainsKey($kb)) { $rank[$kb] } else { 8 })
    if ($rb -lt $ra) { $b } else { $a }
}
function Set-Verdict([string]$spec, [string]$row, [string]$tool, [string]$verdict) {
    $o = $index["$spec|$row"]
    if (-not $o) { return }
    $o.$tool = Get-Worse $o.$tool $verdict
}

# ------------------------------------------------------------------ Code Scanner
$notes = New-Object System.Collections.ArrayList
$scanPath = Join-Path $UnitRun 'scan\scan_report.json'
if (Test-Path $scanPath) {
    $scan = Read-Json $scanPath
    foreach ($x in $scan.expectations) {
        $v = switch ($x.verdict) { 'Pass' { 'PASS' } 'NotFound' { 'NOT FOUND' } default { 'FAIL' } }
        if ($v -ne 'PASS' -and $x.known) { $v = "KNOWN $($x.known)" }
        if ($x.revision -ne $revs[$x.spec]) { [void]$notes.Add("Code Scanner judged $($x.spec) r$($x.revision); the PC spec is r$($revs[$x.spec])") }
        Set-Verdict $x.spec $x.row 'scanner' $v
    }
} else { [void]$notes.Add("no Code Scanner report in $UnitRun\scan") }

# ------------------------------------------------------------------ unit tests
$xmlPath = Join-Path $UnitRun 'nunit.xml'
if (Test-Path $xmlPath) {
    [xml]$x = Get-Content $xmlPath -Raw -Encoding UTF8
    foreach ($tc in $x.SelectNodes('//test-case')) {
        $props = @{}
        foreach ($p in $tc.SelectNodes('properties/property')) { if ($p.name -eq 'Category') { $props['Category'] += ',' + $p.value } else { $props[$p.name] = $p.value } }
        if ($props['Category'] -match 'QA.Control') { continue }
        $m = [regex]::Match([string]$props['Expectation'], '^(\S+) r(\d+) (.+)$')
        if (-not $m.Success) { continue }
        $spec = $m.Groups[1].Value; $row = $m.Groups[3].Value
        $v = switch ([string]$tc.result) { 'Passed' { 'PASS' } 'Skipped' { "SKIPPED $($props['Testability'])".Trim() } 'Inconclusive' { 'SKIPPED' } default { if ($props['KnownIssue']) { "KNOWN $($props['KnownIssue'])" } else { 'FAIL' } } }
        Set-Verdict $spec $row 'unit' $v
    }
} else { [void]$notes.Add("no nunit.xml in $UnitRun") }

# ------------------------------------------------------------------ Live Validator sessions
$runIds = @()
foreach ($r in $runs) {
    $rep = Read-Json (Join-Path $r 'report.json')
    $m = $rep.module
    $runIds += (Split-Path $r -Leaf)
    foreach ($s in @($m.specs)) {
        $rv = [regex]::Match([string]$s.origin, 'r(\d+)')
        if ($rv.Success -and $revs.ContainsKey($s.name) -and [int]$rv.Groups[1].Value -ne $revs[$s.name]) { [void]$notes.Add("session $(Split-Path $r -Leaf) used $($s.name) $($s.origin); the PC spec is r$($revs[$s.name])") }
    }
    $seen = @{}
    foreach ($t in @($m.tracking)) {
        if ($t.planted) { continue }
        $seen[$t.event] = 1 + [int]$seen[$t.event]
        foreach ($c in @($t.checks)) { if ($c.row) { Set-Verdict 'tracking_plan' $c.row 'validator' ([string]$c.verdict).Replace('SKIP', 'SKIPPED') } }
        $limitFail = @($t.checks | Where-Object { $_.origin -eq 'limits' -and $_.verdict -eq 'FAIL' }).Count -gt 0
        if ($eventRow.ContainsKey($t.event)) { Set-Verdict 'tracking_plan' $eventRow[$t.event] 'validator' $(if ($limitFail) { 'FAIL' } else { 'PASS' }) }
    }
    foreach ($st in @($m.steps)) { foreach ($c in @($st.checks)) { if ($c.row) { Set-Verdict 'tracking_plan' $c.row 'validator' ([string]$c.verdict).Replace('SKIP', 'SKIPPED') } } }
    foreach ($n in @($m.notSeen)) { if ($n.source) { Set-Verdict 'tracking_plan' $n.source 'validator' 'NOT SEEN' } }
    foreach ($u in @($m.unlocks)) { if (-not $u.planted -and $u.row) { Set-Verdict 'unlock_flow' $u.row 'validator' ([string]$u.verdict) } }
    foreach ($n in @($m.unlocksNotSeen)) { if ($n.source) { Set-Verdict 'unlock_flow' $n.source 'validator' 'NOT SEEN' } }
}
if ($runs.Count -eq 0) { [void]$notes.Add('no Live Validator session given (-ValidatorRun <folder | latest>): the Validator column is empty') }

# ------------------------------------------------------------------ flags
function Test-Judged([string]$v) { $v -and $v -notlike 'SKIPPED*' -and $v -notlike 'NOT SEEN*' }
function Test-Bad([string]$v) { $v -like 'FAIL*' -or $v -like 'NOT FOUND*' }
foreach ($o in $rows) {
    $vs = @($o.scanner, $o.unit, $o.validator)
    $o.judgedBy = @($vs | Where-Object { Test-Judged $_ }).Count
    $bad = @($vs | Where-Object { Test-Bad $_ }).Count; $known = @($vs | Where-Object { $_ -like 'KNOWN*' }).Count; $good = @($vs | Where-Object { $_ -eq 'PASS' }).Count
    # DISAGREE: a new failure next to a PASS. KNOWN vs PASS: a proven finding one tool didn't reproduce (path not played, or fixed)
    $o.flag = if ($o.notTested) { 'NOT TESTED' } elseif ($o.judgedBy -eq 0) { 'NOT JUDGED' } elseif ($bad -gt 0 -and $good -gt 0) { 'DISAGREE' } elseif ($known -gt 0 -and $good -gt 0) { 'KNOWN vs PASS' } else { '' }
}
$counts = [ordered]@{ rows = $rows.Count
    notTested = @($rows | Where-Object { $_.notTested }).Count; toCheck = @($rows | Where-Object { $_.toCheck }).Count
    judgedBy0 = @($rows | Where-Object { $_.judgedBy -eq 0 -and -not $_.notTested }).Count; judgedBy1 = @($rows | Where-Object { $_.judgedBy -eq 1 }).Count
    judgedBy2 = @($rows | Where-Object { $_.judgedBy -eq 2 }).Count; judgedBy3 = @($rows | Where-Object { $_.judgedBy -eq 3 }).Count
    disagree = @($rows | Where-Object { $_.flag -eq 'DISAGREE' }).Count
    scanner = @($rows | Where-Object { Test-Judged $_.scanner }).Count; unit = @($rows | Where-Object { Test-Judged $_.unit }).Count
    validator = @($rows | Where-Object { Test-Judged $_.validator }).Count }

# ------------------------------------------------------------------ output
$enc = New-Object Text.UTF8Encoding($false)
$json = [ordered]@{ schema = 'qa-coverage/1.0'; generated = (Get-Date -Format 'yyyy-MM-dd HH:mm'); unitRun = (Split-Path $UnitRun -Leaf)
    validatorRuns = $runIds; specs = $revs; counts = $counts; notes = @($notes | Select-Object -Unique)
    toCheck = [ordered]@{ count = $counts.toCheck; items = @($rows | Where-Object { $_.toCheck } | ForEach-Object { $_.what }) }; rows = $rows }
[IO.File]::WriteAllText((Join-Path $OutDir 'coverage.json'), ($json | ConvertTo-Json -Depth 6), $enc)

$summary = "Expectations $($counts.rows) | judged by the Code Scanner $($counts.scanner), the unit tests $($counts.unit), the Live Validator $($counts.validator) | by 3 tools $($counts.judgedBy3), 2 $($counts.judgedBy2), 1 $($counts.judgedBy1), none $($counts.judgedBy0) | disagree $($counts.disagree)$(if ($counts.toCheck) { " | values from the code still to check $($counts.toCheck)" })$(if ($counts.notTested) { " | not tested by choice $($counts.notTested)" })"
$levelRows = @($rows | Where-Object { $_.kind -eq 'level' })
$shown = @($rows | Where-Object { $_.kind -ne 'level' })
$levelLine = if ($levelRows.Count -gt 0) { "$($levelRows[0].what -replace ' .*$','')..$($levelRows[-1].what -replace ' .*$','') ($($levelRows.Count) rows): unit PASS $(@($levelRows | Where-Object { $_.unit -eq 'PASS' }).Count)/$($levelRows.Count); not judged $(@($levelRows | Where-Object { $_.judgedBy -eq 0 }).Count); see coverage.json" } else { '' }

$md = New-Object Text.StringBuilder
[void]$md.AppendLine("# Coverage - what each tool said about each expectation | $(Split-Path $UnitRun -Leaf) | $(Get-Date -Format 'yyyy-MM-dd HH:mm')")
[void]$md.AppendLine($summary)
[void]$md.AppendLine("Validator sessions: $(if ($runIds.Count) { $runIds -join ', ' } else { 'none' })")
foreach ($n in ($notes | Select-Object -Unique)) { [void]$md.AppendLine("- $n") }
[void]$md.AppendLine('')
[void]$md.AppendLine('NOT TESTED = the event is unticked: kept, judged by no tool, by choice. NOT JUDGED = no tool judged the row. DISAGREE = one tool passes the row while another fails it with a new failure (look here first after a seeded bug). KNOWN vs PASS = a proven finding that one tool did not reproduce (its path was not played, or it was fixed). NOT SEEN = the Validator session did not play that path (not a verdict).')
[void]$md.AppendLine('')
[void]$md.AppendLine('| Spec | Row | Kind | Expectation | Code Scanner | Unit tests | Live Validator | Flag |')
[void]$md.AppendLine('|---|---|---|---|---|---|---|---|')
foreach ($o in $shown) { [void]$md.AppendLine("| $($o.spec) r$($o.revision) | $($o.row) | $($o.kind) | $(($o.what -replace '\|', '/')) | $($o.scanner) | $($o.unit) | $($o.validator) | $($o.flag) |") }
if ($levelLine) { [void]$md.AppendLine("| level_spec | levels | level | $levelLine | | | | |") }
[IO.File]::WriteAllText((Join-Path $OutDir 'coverage.md'), $md.ToString(), $enc)

Add-Type -AssemblyName System.Web
function ConvertTo-HtmlText([string]$s) { [System.Web.HttpUtility]::HtmlEncode($s) }
function Get-Class([string]$v) { if ($v -eq 'PASS') { 'p' } elseif ($v -like 'KNOWN*') { 'k' } elseif (Test-Bad $v) { 'f' } elseif ($v) { 's' } else { 'n' } }
$h = New-Object Text.StringBuilder
[void]$h.Append('<!doctype html><html><head><meta charset="utf-8"><title>Coverage</title><style>body{font:14px/1.45 Segoe UI,Roboto,sans-serif;margin:0;background:#fafafa}main{max-width:1200px;margin:auto;padding:16px}table{border-collapse:collapse;width:100%;background:#fff}td,th{border:1px solid #ddd;padding:3px 6px;text-align:left;vertical-align:top}th{background:#f0f0f0;position:sticky;top:0}.p{color:#1b7f3b}.f{color:#b3261e;font-weight:600}.k{color:#8a5a00;font-weight:600}.s{color:#666}.n{color:#bbb}tr.DISAGREE td{background:#fff3f0}tr.NOT_JUDGED td{background:#f4f4f4}</style></head><body><main>')
[void]$h.Append("<h1 style=`"font-size:20px`">Coverage: what each tool said about each expectation</h1><p>$(ConvertTo-HtmlText $summary)</p><p>Unit run $(ConvertTo-HtmlText (Split-Path $UnitRun -Leaf)) | Validator sessions: $(ConvertTo-HtmlText $(if ($runIds.Count) { $runIds -join ', ' } else { 'none' }))</p>")
if ($notes.Count) { [void]$h.Append('<ul>'); foreach ($n in ($notes | Select-Object -Unique)) { [void]$h.Append("<li>$(ConvertTo-HtmlText $n)</li>") }; [void]$h.Append('</ul>') }
[void]$h.Append('<p>NOT TESTED = the event is unticked: kept, judged by no tool, by choice. NOT JUDGED = no tool judged the row. DISAGREE = one tool passes the row while another fails it with a new failure (look here first after a seeded bug). KNOWN vs PASS = a proven finding that one tool did not reproduce (its path was not played, or it was fixed). NOT SEEN = the Validator session did not play that path (not a verdict).</p>')
[void]$h.Append('<table><tr><th>Spec</th><th>Row</th><th>Kind</th><th>Expectation</th><th>Code Scanner</th><th>Unit tests</th><th>Live Validator</th><th>Flag</th></tr>')
foreach ($o in $shown) {
    [void]$h.Append("<tr class=`"$($o.flag -replace ' ', '_')`"><td>$($o.spec) r$($o.revision)</td><td>$(ConvertTo-HtmlText $o.row)</td><td>$($o.kind)</td><td>$(ConvertTo-HtmlText $o.what)</td>")
    foreach ($v in @($o.scanner, $o.unit, $o.validator)) { [void]$h.Append("<td class=`"$(Get-Class $v)`">$(if ($v) { ConvertTo-HtmlText $v } else { '-' })</td>") }
    [void]$h.Append("<td>$($o.flag)</td></tr>")
}
if ($levelLine) { [void]$h.Append("<tr><td>level_spec</td><td>levels</td><td>level</td><td colspan=`"5`">$(ConvertTo-HtmlText $levelLine)</td></tr>") }
[void]$h.Append('</table></main></body></html>')
[IO.File]::WriteAllText((Join-Path $OutDir 'coverage.html'), $h.ToString(), $enc)

Write-Host "[QA][coverage] $summary"
foreach ($o in @($rows | Where-Object { $_.flag })) { Write-Host "[QA][coverage] $($o.flag) $($o.spec) r$($o.revision) $($o.row) $($o.what) | scanner $(if ($o.scanner) { $o.scanner } else { '-' }) | unit $(if ($o.unit) { $o.unit } else { '-' }) | validator $(if ($o.validator) { $o.validator } else { '-' })" }
Write-Host "[QA][coverage] report: $(Join-Path $OutDir 'coverage.html')"
