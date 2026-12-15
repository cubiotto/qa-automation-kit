<#
.SYNOPSIS
  Runs the QA unit tests (RULES R16) in the Unity Editor, batchmode, before any build, and writes the unit test
  report (REPORT_FORMATS section 11).
.DESCRIPTION
  1. Refuses to start when a game-owned file is modified (run Restore-ToolingFiles.ps1 first).
  2. Unity batchmode -runTests -testPlatform EditMode with -activeBuildProfile QA-Automation (the tests are compiled
     only with QA_AUTOMATION), filtered to QA.Automation.UnitTests. Play Mode cases are Edit Mode [UnityTest]s that
     enter Play Mode themselves (spike S11, SIGNATURE_INDEX section 8).
  3. Re-activates classic Android, one plain open (R0.8 check 2a), Restore-ToolingFiles.ps1.
  4. Reads the NUnit XML: normal tests must pass and negative controls (category QA.Control) must fail (R16.6).
     A failing case with a KnownIssue property is KNOWN (a proven finding, RULES R2.2): listed, not red. A skipped
     case with a Testability property is a testability finding (RULES R16.3). WP-U2 templates: one case per
     expectation row, summarised per test id.
  The Code Scanner (WP-U1) runs as UNIT-SCAN-001/-901; its report goes to <out>\scan\ (scan_report.md/.html/.json,
  code_facts.json) and its summary into unit_report.md.
  Output: Automation\DebugLogs\unit\<ts>\ nunit.xml, unit_report.md, unit_report.html, unity.log, scan\.
  Exit 0 = every normal test passed and every control failed as planted.
.EXAMPLE
  .\Invoke-UnitTests.ps1
.EXAMPLE
  .\Invoke-UnitTests.ps1 -Filter QA.Automation.UnitTests.ConfigUnitTests
.EXAMPLE
  .\Invoke-UnitTests.ps1 -ValidatorRun latest    # the coverage table also shows the latest pulled validation session
.EXAMPLE
  .\Invoke-UnitTests.ps1 -AllowGameChanges     # run against a bug you seeded in the game code on purpose
#>
param(
    [string]$Filter = 'QA.Automation.UnitTests',
    [switch]$KeepEditorProfile,    # debugging only: leave the Editor on the QA-Automation profile afterwards
    [switch]$AllowGameChanges,     # the owner's seeded bugs: modified game files are allowed, listed in the report, never reverted
    [switch]$RoslynProbe,          # spike S12 evidence: the scan also parses the tracking files with Roslyn from the Unity install
    [string[]]$ValidatorRun = @()  # WP-U2b: pulled validation sessions (folders, or "latest") for the combined coverage table
)
$ErrorActionPreference = 'Stop'
$tools = $PSScriptRoot
. (Join-Path $tools 'ProjectLib.ps1'); $repo = Get-QAProjectRoot   # WP-AUTO step 5
$ts = Get-Date -Format 'yyyyMMdd-HHmmss'
$out = Join-Path $repo "Automation\DebugLogs\unit\$ts"
New-Item -ItemType Directory -Force $out | Out-Null
$xml = Join-Path $out 'nunit.xml'
$log = Join-Path $out 'unity.log'

$dirty = @(git -C $repo status --porcelain -- . ':!Automation' ':!Assets/_Automation' ':!Assets/_Automation.meta' | Where-Object { $_ -and -not (Test-QAIdeNoise $_) })
$seeds = @($dirty | ForEach-Object { $_.Substring(3) })
if ($dirty.Count -gt 0 -and -not $AllowGameChanges) { throw "[QA][unit] game-owned files are modified; run Restore-ToolingFiles.ps1 first (or -AllowGameChanges for a seeded bug):`n$($dirty -join "`n")" }
if ($seeds.Count -gt 0) { Write-Host "[QA][unit] seeded game changes (allowed, not reverted): $($seeds -join ', ')" }
foreach ($l in (Update-QABuildProfiles -LogDir $out)) { Write-Host $l }   # kit 0.2.0: profiles made by the installed kit (SDK adapter defines; a new game has none yet)
$commit = (git -C $repo rev-parse --short HEAD).Trim()
$started = Get-Date
$scanOut = Join-Path $out 'scan'
$seedArg = if ($seeds.Count -gt 0) { $seeds -join ';' } else { 'none' }
$unityArgs = @('-runTests', '-testPlatform', 'EditMode', '-testFilter', $Filter, '-testResults', "`"$xml`"", '-qaScanOut', "`"$scanOut`"", '-qaScanSeeds', "`"$seedArg`"")
if ($RoslynProbe) { $unityArgs += '-qaScanRoslynProbe' }

try {
    & "$tools\Invoke-UnityBatch.ps1" -NoQuit -BuildProfile (Get-QAProject).builds.automation -LogFile $log `
        -UnityArgs $unityArgs
    $unityExit = $LASTEXITCODE
}
finally {
    if (-not $KeepEditorProfile) {
        & "$tools\Invoke-UnityBatch.ps1" -ExecuteMethod 'QA.Automation.Editor.QABuildProfiles.ActivateClassicAndroidFromCommandLine' -LogFile (Join-Path $out 'classic.log') | Out-Host
        # the switch applies at the next compile: one plain open recompiles without QA defines (R0.8 check 2a)
        & "$tools\Invoke-UnityBatch.ps1" -LogFile (Join-Path $out 'plain.log') | Out-Host
    }
    & "$tools\Restore-ToolingFiles.ps1" | Out-Host
}
$duration = [math]::Round(((Get-Date) - $started).TotalSeconds)

if (-not (Test-Path $xml)) {
    Write-Warning "[QA][unit] no NUnit results (Unity exit $unityExit): compile error or no tests found? See $log"
    exit 1
}

# ---------------------------------------------------------------- read the results
[xml]$r = Get-Content $xml -Raw -Encoding UTF8
function Get-Prop($node, [string]$name) {
    $p = $node.SelectNodes("properties/property[@name='$name']") | Select-Object -First 1
    if ($p) { return $p.value } else { return $null }
}
$rows = @()
foreach ($tc in $r.SelectNodes('//test-case')) {
    $cats = @($tc.SelectNodes("properties/property[@name='Category']") | ForEach-Object { $_.value })
    $isControl = $cats -contains 'QA.Control'
    $mode = if ($cats -contains 'Play') { 'Play' } elseif ($cats -contains 'Edit') { 'Edit' } else { '?' }
    $msg = if ($tc.failure) { ($tc.failure.message.'#cdata-section' -replace '\s+', ' ').Trim() } else { '' }
    $result = [string]$tc.result
    $known = [string](Get-Prop $tc 'KnownIssue')            # a proven finding (RULES R2.2): reported KNOWN, not red
    $testability = [string](Get-Prop $tc 'Testability')     # not runnable without changing the game (RULES R16.3)
    if (-not $msg -and $tc.reason) { $msg = ($tc.reason.message.'#cdata-section' -replace '\s+', ' ').Trim() }
    $verdict = if ($isControl) { if ($result -eq 'Failed') { 'CONTROL OK' } else { 'CONTROL MISMATCH' } }
               elseif ($result -eq 'Passed') { 'PASS' } elseif ($result -eq 'Skipped' -or $result -eq 'Inconclusive') { 'SKIPPED' }
               elseif ($known) { 'KNOWN' } else { 'FAIL' }
    $rows += [pscustomobject]@{
        id = $(if (Get-Prop $tc 'Id') { Get-Prop $tc 'Id' } else { $tc.name }); name = [string]$tc.fullname; mode = $mode
        expectation = [string](Get-Prop $tc 'Expectation'); control = $isControl; nunit = $result; verdict = $verdict
        known = $known; testability = $testability
        ms = [math]::Round([double]$tc.duration * 1000); message = $msg
    }
}
$normal = @($rows | Where-Object { -not $_.control })
$controls = @($rows | Where-Object { $_.control })
$passed = @($normal | Where-Object { $_.verdict -eq 'PASS' }).Count
$failed = @($normal | Where-Object { $_.verdict -eq 'FAIL' }).Count
$knownCount = @($normal | Where-Object { $_.verdict -eq 'KNOWN' }).Count
$skipped = @($normal | Where-Object { $_.verdict -eq 'SKIPPED' }).Count
$untestable = @($normal | Where-Object { $_.verdict -eq 'SKIPPED' -and $_.testability })
# one line per test id (a data-driven template has one id and one case per expectation row, WP-U2)
$byId = @($rows | Group-Object id | Sort-Object Name | ForEach-Object {
    $g = $_.Group
    [pscustomobject]@{ id = $_.Name; mode = $g[0].mode; cases = $g.Count
        pass = @($g | Where-Object { $_.verdict -eq 'PASS' -or $_.verdict -eq 'CONTROL OK' }).Count
        known = @($g | Where-Object { $_.verdict -eq 'KNOWN' }).Count
        fail = @($g | Where-Object { $_.verdict -eq 'FAIL' -or $_.verdict -eq 'CONTROL MISMATCH' }).Count
        skipped = @($g | Where-Object { $_.verdict -eq 'SKIPPED' }).Count; control = $g[0].control }
})
$matched = @($controls | Where-Object { $_.verdict -eq 'CONTROL OK' }).Count
$green = ($rows.Count -gt 0) -and ($failed -eq 0) -and ($matched -eq $controls.Count) -and ($normal.Count -gt 0)
# ---------------------------------------------------------------- spec copies in step (WP-SYNC, D-058)
$syncOut = Join-Path $out 'spec_sync'
& "$tools\Test-SpecSync.ps1" -Plant -OutDir $syncOut | Out-Host
$syncOk = ($LASTEXITCODE -eq 0)
$syncLine = if (Test-Path (Join-Path $syncOut 'spec_sync.json')) { (Get-Content (Join-Path $syncOut 'spec_sync.json') -Raw -Encoding UTF8 | ConvertFrom-Json).summary } else { 'Spec sync: no result (the check did not run)' }
$green = $green -and $syncOk
# ---------------------------------------------------------------- the project profile matches the project (WP-AUTO step 1, D-066)
. (Join-Path $tools 'ProjectLib.ps1')
$qaProject = Get-QAProject
$projRows = Test-QAProject $qaProject -Plant
$projBad = @($projRows | Where-Object { -not $_.ok -and $_.level -eq 'error' })
$projOk = ($projBad.Count -eq 0)
$projLine = if ($projOk) { "Project profile PASS | $($projRows.Count) checks (Unity version, package, folders; control PROJ-C1 caught)" } else { 'Project profile FAIL | ' + (($projBad | ForEach-Object { "$($_.check): $($_.detail)" }) -join '; ') }
$green = $green -and $projOk
$result = if ($green) { 'PASS' } else { 'FAIL' }
$unity = (Get-Content (Join-Path $repo 'ProjectSettings\ProjectVersion.txt') | Select-String 'm_EditorVersion:').ToString().Split(':')[1].Trim()

# ---------------------------------------------------------------- report (REPORT_FORMATS section 11)
$md = New-Object Text.StringBuilder
[void]$md.AppendLine("# Unit tests - $result | $($qaProject.id) | commit $commit | Unity $unity | $(Get-Date -Format 'yyyy-MM-dd HH:mm')")
[void]$md.AppendLine("Passed $passed | Failed $failed | Known $knownCount | Skipped $skipped | Controls $matched/$($controls.Count) $(if ($matched -eq $controls.Count) { 'OK' } else { 'MISMATCH' }) | $($rows.Count) test(s) | $duration s (incl. Editor opens)")
[void]$md.AppendLine("$syncLine (the master specs, the CSV and their stamps agree; details: spec_sync/spec_sync.md)")
[void]$md.AppendLine("$projLine")
[void]$md.AppendLine('')
[void]$md.AppendLine('## By test (a data-driven template has one case per expectation row)')
[void]$md.AppendLine('| Test | Mode | Cases | Pass | Known | Fail | Skipped |')
[void]$md.AppendLine('|---|---|---|---|---|---|---|')
foreach ($g in $byId) { [void]$md.AppendLine("| $($g.id)$(if ($g.control) { ' (control)' }) | $($g.mode) | $($g.cases) | $($g.pass) | $($g.known) | $($g.fail) | $($g.skipped) |") }
[void]$md.AppendLine('')
[void]$md.AppendLine('## Every case')
[void]$md.AppendLine('| Test | Mode | Expectation | Result | ms | Message |')
[void]$md.AppendLine('|---|---|---|---|---|---|')
foreach ($x in $rows) { [void]$md.AppendLine("| $($x.id) | $($x.mode) | $($x.expectation) | $($x.verdict)$(if ($x.known) { ' ' + $x.known }) | $($x.ms) | $(($x.message -replace '\|', '/'))|") }
[void]$md.AppendLine('')
[void]$md.AppendLine('Controls are planted failures: CONTROL OK means the test failed as planted (R8.2). KNOWN = the case fails on a finding already proven (RULES R2.2); it stays listed and does not turn the run red.')
[void]$md.AppendLine("Seeded game changes in this run: $(if ($seeds.Count -gt 0) { $seeds -join ', ' } else { 'none' })")
[void]$md.AppendLine('Document vs code disagreements: every FAIL and KNOWN row above names both sides (expected from the spec, the value the game gave); the Code Scanner lists its own below.')
if ($untestable.Count -gt 0) {
    [void]$md.AppendLine('')
    [void]$md.AppendLine("## Testability findings (RULES R16.3): $($untestable.Count) expectation(s) can't be run as a unit test without changing the game")
    foreach ($x in $untestable) { [void]$md.AppendLine("- $($x.testability) | $($x.expectation) | $($x.message -replace '\|', '/')") }
} else { [void]$md.AppendLine('Testability findings: none in this run.') }

# ---------------------------------------------------------------- Code Scanner summary (REPORT_FORMATS section 11.1)
$scanJson = Join-Path $scanOut 'scan_report.json'
$scan = $null
if (Test-Path $scanJson) {
    $scan = Get-Content $scanJson -Raw -Encoding UTF8 | ConvertFrom-Json
    $c = $scan.counts
    $scanLine = "Code Scanner $($scan.result): expectations $($c.expectations) | PASS $($c.pass) | FAIL $($c.fail) | NOT FOUND $($c.notFound) | known findings $($c.known) | checked by value $($c.value), presence $($c.presence), exists $($c.exists) | controls $($c.controlsMatched)/$($c.controls)"
    # WP-PICK (D-063): values pre-filled from the game code that no QA checked yet, and the event catalog
    if ($c.toCheck) { $scanLine += " | values from the code still to check $($c.toCheck)" }
    if ($scan.catalog -and $scan.catalog.events) { $scanLine += " | event catalog $($scan.catalog.events) events (sent $($scan.catalog.sent), nothing calls it $($scan.catalog.noCaller), unused code $($scan.catalog.unused))" }
    [void]$md.AppendLine('')
    [void]$md.AppendLine('## Code Scanner (static, before any build)')
    [void]$md.AppendLine($scanLine)
    [void]$md.AppendLine('Full report: scan/scan_report.html (every expectation with its file:line); facts: scan/code_facts.json.')
    $bad = @($scan.expectations | Where-Object { $_.verdict -ne 'Pass' })
    if ($bad.Count -gt 0) {
        [void]$md.AppendLine('')
        [void]$md.AppendLine('| Verdict | Expectation | Row | Expected | Code | Known |')
        [void]$md.AppendLine('|---|---|---|---|---|---|')
        foreach ($e in $bad) {
            $v = if ($e.verdict -eq 'NotFound') { 'NOT FOUND' } else { 'FAIL' }
            [void]$md.AppendLine("| $v | $($e.what -replace '\|', '/') | $($e.spec) r$($e.revision) $($e.row) | $($e.expected -replace '\|', '/') | $($e.code -replace '\|', '/') | $($e.known) |")
        }
    }
}
[IO.File]::WriteAllText((Join-Path $out 'unit_report.md'), $md.ToString(), (New-Object Text.UTF8Encoding($false)))
# the same results as data, for the QA Tool's Code checks page (WP-UX step 7, SIGNATURE_INDEX section 6.1)
$unitJson = [ordered]@{ schema = 'qa-unit/1.0'; result = $result; commit = $commit; unity = $unity; generated = (Get-Date).ToString('o'); durationSec = $duration
    seeds = @($seeds); counts = [ordered]@{ passed = $passed; failed = $failed; known = $knownCount; skipped = $skipped; total = $rows.Count; controls = $controls.Count; controlsMatched = $matched }
    sync = [ordered]@{ ok = $syncOk; summary = $syncLine }
    project = [ordered]@{ ok = $projOk; summary = $projLine; rows = @($projRows) }
    toCheck = [ordered]@{ count = $(if ($scan) { @($scan.toCheck).Count } else { 0 }); items = @(if ($scan) { @($scan.toCheck) }) }   # WP-PICK
    notTested = @(if ($scan) { @($scan.notTested) }); rows = @($rows) }
[IO.File]::WriteAllText((Join-Path $out 'unit_report.json'), ($unitJson | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding($false)))

Add-Type -AssemblyName System.Web
function ConvertTo-HtmlText([string]$s) { [System.Web.HttpUtility]::HtmlEncode($s) }
$color = if ($green) { '#1b7f3b' } else { '#b3261e' }
$html = New-Object Text.StringBuilder
[void]$html.Append("<!doctype html><html><head><meta charset=`"utf-8`"><title>Unit tests $ts</title><style>body{font:14px/1.45 Segoe UI,Roboto,sans-serif;margin:0;background:#fafafa}main{max-width:1100px;margin:auto;padding:16px}.banner{background:$color;color:#fff;padding:14px 16px}table{border-collapse:collapse;width:100%;background:#fff}td,th{border:1px solid #ddd;padding:4px 6px;text-align:left;vertical-align:top}th{background:#f0f0f0}.PASS,.CONTROL_OK{color:#1b7f3b}.FAIL,.CONTROL_MISMATCH{color:#b3261e;font-weight:600}.KNOWN{color:#8a5a00;font-weight:600}.SKIPPED{color:#666}</style></head><body>")
[void]$html.Append("<div class=`"banner`"><h1 style=`"margin:0;font-size:20px`">Unit tests | $result</h1><div>commit $commit | Unity $unity | $ts</div></div><main>")
[void]$html.Append("<p>Passed $passed | Failed $failed | Known $knownCount | Skipped $skipped | Controls $matched/$($controls.Count)</p><p>$(ConvertTo-HtmlText $syncLine) (<a href=`"spec_sync/spec_sync.md`">details</a>)</p><p>$(ConvertTo-HtmlText $projLine)</p>")
[void]$html.Append('<h2>By test</h2><table><tr><th>Test</th><th>Mode</th><th>Cases</th><th>Pass</th><th>Known</th><th>Fail</th><th>Skipped</th></tr>')
foreach ($g in $byId) { [void]$html.Append("<tr><td>$(ConvertTo-HtmlText $g.id)$(if ($g.control) { ' (control)' })</td><td>$($g.mode)</td><td>$($g.cases)</td><td>$($g.pass)</td><td>$($g.known)</td><td class=`"$(if ($g.fail -gt 0) { 'FAIL' })`">$($g.fail)</td><td>$($g.skipped)</td></tr>") }
[void]$html.Append('</table><h2>Every case</h2><table><tr><th>Test</th><th>Mode</th><th>Expectation</th><th>Result</th><th>ms</th><th>Message</th></tr>')
foreach ($x in $rows) { [void]$html.Append("<tr><td>$(ConvertTo-HtmlText $x.id)<br><small>$(ConvertTo-HtmlText $x.name)</small></td><td>$(ConvertTo-HtmlText $x.mode)</td><td>$(ConvertTo-HtmlText $x.expectation)</td><td class=`"$($x.verdict -replace ' ', '_')`">$(ConvertTo-HtmlText $x.verdict)$(if ($x.known) { ' ' + (ConvertTo-HtmlText $x.known) })</td><td>$($x.ms)</td><td>$(ConvertTo-HtmlText $x.message)</td></tr>") }
[void]$html.Append('</table><p>Controls are planted failures: CONTROL OK means the test failed as planted (RULES R8.2). KNOWN = fails on a finding already proven (RULES R2.2); listed, not red.</p>')
if ($untestable.Count -gt 0) { [void]$html.Append('<h2>Testability findings (RULES R16.3)</h2><ul>'); foreach ($x in $untestable) { [void]$html.Append("<li>$(ConvertTo-HtmlText $x.testability) | $(ConvertTo-HtmlText $x.expectation) | $(ConvertTo-HtmlText $x.message)</li>") }; [void]$html.Append('</ul>') }
[void]$html.Append("<p>Seeded game changes in this run: $(ConvertTo-HtmlText $(if ($seeds.Count -gt 0) { $seeds -join ', ' } else { 'none' }))</p>")
if ($scan) { [void]$html.Append("<h2>Code Scanner</h2><p>$(ConvertTo-HtmlText $scanLine)</p><p><a href=`"scan/scan_report.html`">scan report</a> | <a href=`"scan/code_facts.json`">code facts</a></p>") }
[void]$html.Append('</main></body></html>')
[IO.File]::WriteAllText((Join-Path $out 'unit_report.html'), $html.ToString(), (New-Object Text.UTF8Encoding($false)))

Write-Host "[QA][unit] $result | passed $passed | failed $failed | known $knownCount | skipped $skipped | controls $matched/$($controls.Count) (Unity exit $unityExit)"
Write-Host "[QA][unit] $syncLine"
Write-Host "[QA][unit] $projLine"
foreach ($g in $byId) { Write-Host "[QA][unit] $($g.id) [$($g.mode)]$(if ($g.control) { ' control' }) cases $($g.cases): pass $($g.pass) | known $($g.known) | fail $($g.fail) | skipped $($g.skipped)" }
foreach ($x in @($rows | Where-Object { $_.verdict -ne 'PASS' })) { Write-Host "[QA][unit] $($x.id) [$($x.mode)] $($x.verdict)$(if ($x.known) { ' ' + $x.known }) $($x.expectation)$(if ($x.message) { ': ' + $x.message })" }
if ($scan) {
    Write-Host "[QA][scan] $scanLine"
    foreach ($e in @($scan.expectations | Where-Object { $_.verdict -ne 'Pass' })) {
        Write-Host "[QA][scan] $(if ($e.verdict -eq 'NotFound') { 'NOT FOUND' } else { 'FAIL' }) $($e.what)$(if ($e.known) { ' (known ' + $e.known + ')' }): expected $($e.expected) | code $($e.code)"
    }
    Write-Host "[QA][scan] report: $scanOut\scan_report.html"
}
# ---------------------------------------------------------------- combined coverage table (WP-U2b)
try { & "$tools\Get-Coverage.ps1" -UnitRun $out -ValidatorRun $ValidatorRun | Out-Host }
catch { Write-Warning "[QA][coverage] the coverage table could not be written: $($_.Exception.Message)" }
Write-Host "[QA][unit] report: $out"
if ($green) { exit 0 } else { exit 1 }
