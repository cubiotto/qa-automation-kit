<#
.SYNOPSIS
  Read-only drift check of the expected results (WP-SYNC, D-058; SIGNATURE_INDEX section 5.2): red when the copies
  of a spec disagree.
.DESCRIPTION
  For every master spec (Assets\_Automation\Configs\Specs\*.json):
    0 round trip  the master written as CSV tabs and read back gives the same content (proves the CSV layout holds it)
    1 stamp       the master's contentSha matches its content (else it was changed without the sync tools)
    2 csv         the CSV's content equals the master's (source: -Source, or the master's sync.csv). An online source
                  (Google Sheet, .xlsx) is only read when given with -Source
    3 device      with -Serial / -DeviceFolder: the device copy equals the master (no copy = the baked one is used)
    4 pick marks  WP-PICK: Tested No, Check By Hand and an event's own source, planted on a copy, survive the CSV
  -Plant runs planted controls in a scratch copy that starts in step: a CSV cell changed, a master value changed
  without a stamp, a device copy edited, a stale device copy, a Check By Hand cell cleared (WP-PICK). Each must turn red; one that stays green means the
  check is broken.
  Writes spec_sync.json (qa-spec-sync/1.0) and spec_sync.md into -OutDir when given.
  Exit code: 0 = all copies in step (and every control red), 1 = drift or a broken control.
.EXAMPLE
  .\Test-SpecSync.ps1
  .\Test-SpecSync.ps1 -Plant -OutDir Automation\DebugLogs\unit\<run>\spec_sync
  .\Test-SpecSync.ps1 -Serial 127.0.0.1:5555
#>
param(
    [string[]]$Source,
    [string]$Serial,
    [string]$DeviceFolder,
    [string[]]$Name,
    [switch]$Plant,
    [string]$OutDir,
    [string]$Game   # default: the project's id, lower case
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'SpecLib.ps1')
if (-not $Game) { $Game = (Get-QAProject).id.ToLowerInvariant() }
$specDir = $script:SpecDir

function New-Check([string]$spec, [string]$check, [string]$verdict, [string]$detail, [string[]]$lines = @()) {
    return [pscustomobject]@{ spec = $spec; check = $check; verdict = $verdict; detail = $detail; lines = @($lines) }
}

# $CsvLocations: explicit sources (paths or URLs) for every spec; else each master's sync.csv.
function Get-SyncChecks([string]$Dir, [string[]]$Names, [string[]]$CsvLocations, $Target, [switch]$NoRoundTrip, [switch]$OnlineAllowed) {
    $checks = New-Object System.Collections.ArrayList; $csvCache = @{}
    foreach ($n in $Names) {
        $path = Join-Path $Dir "$n.json"
        if (-not (Test-Path $path)) { [void]$checks.Add((New-Check $n 'master' 'FAIL' 'no master file')); continue }
        $m = Read-Spec $path; $mSha = Get-SpecSha $m
        if (-not $NoRoundTrip) {
            $tmp = Join-Path ([IO.Path]::GetTempPath()) ('qa-spec-rt-' + [guid]::NewGuid().ToString('N'))
            try {
                $null = Export-SpecTabs $m $n $tmp; Reset-SpecProblems
                $back = (Import-SpecBook (Read-CsvFolderWorkbook $tmp) $Game 'round trip').Specs[$n]
                if ($back -and (Get-SpecSha $back) -eq $mSha -and $script:Errors.Count -eq 0) { [void]$checks.Add((New-Check $n 'round trip' 'PASS' 'the CSV layout holds every value')) }
                else { [void]$checks.Add((New-Check $n 'round trip' 'FAIL' 'written as CSV and read back, the content changed (a value the CSV layout cannot hold)' $(if ($back) { Compare-SpecRows $m $back 'master' 'read back' } else { @() }))) }
            } finally { if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp } }
        }
        $stored = Get-JsonText $m 'contentSha'
        if ($stored -eq $mSha) { [void]$checks.Add((New-Check $n 'stamp' 'PASS' "contentSha $mSha matches the content")) }
        elseif ($stored) { [void]$checks.Add((New-Check $n 'stamp' 'FAIL' "the content changed without the sync tools (stamped $stored, content $mSha): a hand edit? Sync-Specs.ps1 stamps it and puts it into the CSV")) }
        else { [void]$checks.Add((New-Check $n 'stamp' 'FAIL' 'not stamped yet: run Sync-Specs.ps1')) }

        $locs = if ($CsvLocations) { @($CsvLocations) } else { @((Get-JsonText (Get-JsonProp $m 'sync') 'csv') -split ',' | Where-Object { $_ }) }
        if ($locs.Count -eq 0) { [void]$checks.Add((New-Check $n 'csv' 'FAIL' 'no CSV source recorded: run Sync-Specs.ps1 -Source <folder>')) }
        elseif (@($locs | Where-Object { Test-SpecLocationOnline $_ }).Count -gt 0 -and -not $OnlineAllowed) { [void]$checks.Add((New-Check $n 'csv' 'SKIP' "online source ($($locs -join ', ')) is not downloaded by this check: run Test-SpecSync.ps1 -Source <url>")) }
        else {
            $key = $locs -join ','
            if (-not $csvCache.ContainsKey($key)) {
                Reset-SpecProblems
                $paths = @(foreach ($l in $locs) { Resolve-SpecLocation $l })
                $missing = @($paths | Where-Object { -not ($_ -match '^https?://') -and -not (Test-Path $_) })
                if ($missing.Count -gt 0) { $csvCache[$key] = @{ Specs = $null; Errors = @("CSV source not found: $($missing -join ', ')") } }
                else { $src = Read-SpecSource $paths; $specs = (Import-SpecBook $src.Book $Game $src.Label).Specs; $csvCache[$key] = @{ Specs = $specs; Errors = @(foreach ($e in $script:Errors) { "$($e.where): $($e.message)" }) } }
            }
            $c = $csvCache[$key]
            if ($c.Errors.Count -gt 0) { [void]$checks.Add((New-Check $n 'csv' 'FAIL' 'the CSV cannot be read cleanly' $c.Errors)) }
            elseif (-not $c.Specs -or -not $c.Specs.Contains($n)) { [void]$checks.Add((New-Check $n 'csv' 'FAIL' "not in the CSV ($key has none of its tabs): run Export-Specs.ps1")) }
            else {
                $csv = $c.Specs[$n]; $cSha = Get-SpecSha $csv
                if ($cSha -eq $mSha) { [void]$checks.Add((New-Check $n 'csv' 'PASS' "CSV = master ($mSha)")) }
                else {
                    $d = Get-SyncDecision (Get-JsonText (Get-JsonProp $m 'sync') 'csvSha') $cSha $mSha
                    $hint = switch ($d) { 'take-left' { 'the CSV has edits that are not in the master: run Import-Specs.ps1 (or Sync-Specs.ps1)' } 'take-right' { 'the master has edits that are not in the CSV: run Export-Specs.ps1 (or Sync-Specs.ps1)' } default { 'both changed since they last agreed: Sync-Specs.ps1 lists the rows; resolve with -Take csv or -Take master' } }
                    [void]$checks.Add((New-Check $n 'csv' 'FAIL' "CSV and master differ: $hint" (Compare-SpecRows $csv $m 'CSV' 'master')))
                }
            }
        }
        if ($Target) {
            $text = Read-DeviceSpecText $Target $n
            if (-not $text) { [void]$checks.Add((New-Check $n 'device' 'PASS' "no device copy on $($Target.Label): the device uses its baked copy")) }
            else {
                $dev = ConvertFrom-SpecJsonText $text; $dSha = Get-SpecSha $dev
                $d = Get-SyncDecision (Get-JsonText $dev 'baseSha') $dSha $mSha
                switch ($d) {
                    'same' { [void]$checks.Add((New-Check $n 'device' 'PASS' "device copy = master ($mSha)")) }
                    'take-left' { [void]$checks.Add((New-Check $n 'device' 'FAIL' 'the device has edits that are not in the master: run Pull-Specs.ps1 (or Sync-Specs.ps1)' (Compare-SpecRows $dev $m 'device' 'master'))) }
                    'take-right' { [void]$checks.Add((New-Check $n 'device' 'FAIL' 'the device copy is older than the master: run Push-Specs.ps1 (or Sync-Specs.ps1)' (Compare-SpecRows $dev $m 'device' 'master'))) }
                    default { [void]$checks.Add((New-Check $n 'device' 'FAIL' 'the device copy and the master both changed (or the copy predates WP-SYNC): Pull-Specs.ps1 lists the rows' (Compare-SpecRows $dev $m 'device' 'master'))) }
                }
            }
        }
    }
    return , $checks.ToArray()
}

# WP-PICK (D-063, D-064): the marks a pick leaves (Tested No, Check By Hand, an event's own source) survive the CSV.
# A copy of the master gets them planted on its first events, is written as CSV tabs and read back: same content.
function Get-PickMarkCheck([string]$Dir) {
    $path = Join-Path $Dir 'tracking_plan.json'
    if (-not (Test-Path $path)) { return $null }
    $m = Read-Spec $path; $evs = Get-JsonList $m 'events'          # assigned, not @(...): Get-JsonList returns the array as one item
    if ($evs.Count -lt 2) { return (New-Check 'tracking_plan' 'pick marks' 'SKIP' 'fewer than two events to plant the marks on') }
    Set-JsonProp $evs[0] 'notTested' $true
    $ps = Get-JsonList $evs[1] 'params'; if ($ps.Count -gt 0) { Set-JsonProp $ps[0] 'checkByHand' $true }
    $m.events = @($evs) + @([pscustomobject][ordered]@{ name = 'qa_pick_{N}'; description = ''; row = 'planted'; source = 'code@0000000 Planted.cs:1'; checkByHand = $true; params = @() })
    $want = (Get-SpecToCheck $m).Count
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('qa-spec-pick-' + [guid]::NewGuid().ToString('N'))
    try {
        $null = Export-SpecTabs $m 'tracking_plan' $tmp; Reset-SpecProblems
        $back = (Import-SpecBook (Read-CsvFolderWorkbook $tmp) $Game 'pick marks').Specs['tracking_plan']
        $same = $back -and (Get-SpecSha $back) -eq (Get-SpecSha $m) -and $script:Errors.Count -eq 0
        $got = if ($back) { (Get-SpecToCheck $back).Count } else { -1 }
        if ($same -and $got -eq $want) { return (New-Check 'tracking_plan' 'pick marks' 'PASS' "Tested No, Check By Hand ($want values to check) and an event's source survive the CSV") }
        return (New-Check 'tracking_plan' 'pick marks' 'FAIL' "the CSV lost a mark of a picked event (values to check: master $want, read back $got)" $(if ($back) { Compare-SpecRows $m $back 'master' 'read back' } else { @() }))
    } finally { if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp } }
}

$names = if ($Name) { $Name } else { @($script:SpecNames | Where-Object { Test-Path (Join-Path $specDir "$_.json") }) }
$target = New-DeviceTarget $Serial $DeviceFolder
$checks = Get-SyncChecks $specDir $names $Source $target -OnlineAllowed:([bool]$Source)
if ($names -contains 'tracking_plan') { $pm = Get-PickMarkCheck $specDir; if ($pm) { $checks = @($checks) + @($pm) } }
$drift = @($checks | Where-Object { $_.verdict -eq 'FAIL' })

# ---------------------------------------------------------------- planted controls (RULES R8.2)
$controls = @()
if ($Plant) {
    $root = Join-Path ([IO.Path]::GetTempPath()) ('qa-spec-sync-' + [guid]::NewGuid().ToString('N'))
    try {
        # a scratch world in step: masters copied, their tabs exported, stamped with that CSV as the source
        $sSpecs = Join-Path $root 'Specs'; $sCsv = Join-Path $root 'Csv'
        New-Item -ItemType Directory -Force $sSpecs, $sCsv | Out-Null
        foreach ($n in $names) {
            $m = Read-Spec (Join-Path $specDir "$n.json"); $null = Export-SpecTabs $m $n $sCsv
            Write-Spec (New-SpecDocument $m @{ revision = [int](Get-JsonProp $m 'revision'); sync = (New-SyncStamp $sCsv (Get-SpecSha $m)) }) (Join-Path $sSpecs "$n.json")
        }
        $clean = Get-SyncChecks $sSpecs $names @() $null -NoRoundTrip
        $cleanRed = @($clean | Where-Object { $_.verdict -ne 'PASS' })
        $controls += [pscustomobject]@{ id = 'SYNC-C0'; planted = 'nothing (a scratch copy in step)'; expect = 'green'; caught = ($cleanRed.Count -eq 0); detail = $(if ($cleanRed.Count) { ($cleanRed | ForEach-Object { "$($_.spec) $($_.check): $($_.detail)" }) -join '; ' } else { "all $($clean.Count) checks PASS" }) }

        # caught = exactly the planted check is red, for the planted reason ($because: a phrase of its detail)
        function Invoke-Control([string]$id, [string]$planted, [string]$spec, [string]$check, [string]$because, [scriptblock]$plantIt, [string[]]$csvLocs, $tgt) {
            & $plantIt
            $all = Get-SyncChecks $sSpecs @($spec) $csvLocs $tgt -NoRoundTrip
            $r = @(foreach ($c in $all) { if ($c.check -eq $check) { $c } })
            $red = @(foreach ($c in $r) { if ($c.verdict -eq 'FAIL' -and $c.detail -like "*$because*") { $c } })
            return [pscustomobject]@{ id = $id; planted = $planted; expect = "$spec $check red ($because)"; caught = ($red.Count -gt 0); detail = $(if ($r.Count) { $r[0].detail } else { 'check not run' }) }
        }
        $un = 'unlock_flow'; $tp = 'tracking_plan'
        if ($names -contains $un) {
            # 1: a CSV cell changed (the first unlock level + 1), the master untouched
            $p1 = Join-Path $root 'CsvP1'; Copy-Item $sCsv $p1 -Recurse
            $controls += Invoke-Control 'SYNC-C1' 'CSV: Unlock_flow first Unlock Level + 1' $un 'csv' 'the CSV has edits that are not in the master' {
                $x = Read-Spec (Join-Path $sSpecs "$un.json"); $u = (Get-JsonList $x 'unlocks')[0]; $u.unlockLevel = [int]$u.unlockLevel + 1; $null = Export-SpecTabs $x $un $p1 } @($p1) $null
            # 3: a device copy edited on top of the master (as SpecStore.Save leaves it: contentSha removed)
            $p3 = Join-Path $root 'DevP3'
            $controls += Invoke-Control 'SYNC-C3' 'device: unlock_flow edited on the device, not pulled' $un 'device' 'the device has edits that are not in the master' {
                $x = Read-Spec (Join-Path $sSpecs "$un.json"); $copy = New-DeviceCopy $x; $u = (Get-JsonList $copy 'unlocks')[0]; $u.unlockLevel = [int]$u.unlockLevel + 1; $copy.Remove('contentSha')
                New-Item -ItemType Directory -Force $p3 | Out-Null; Write-Spec $copy (Join-Path $p3 "$un.json") } @() (New-DeviceTarget '' $p3)
            # 4: a stale device copy (made from an older master, never edited)
            $p4 = Join-Path $root 'DevP4'
            $controls += Invoke-Control 'SYNC-C4' 'device: unlock_flow copy made from an older master' $un 'device' 'the device copy is older than the master' {
                $old = Read-Spec (Join-Path $sSpecs "$un.json"); $u = (Get-JsonList $old 'unlocks')[0]; $u.note = 'older master (planted)'
                New-Item -ItemType Directory -Force $p4 | Out-Null; Write-Spec (New-DeviceCopy $old) (Join-Path $p4 "$un.json") } @() (New-DeviceTarget '' $p4)
        }
        if ($names -contains $tp) {
            # 2: a master value changed by hand, stamp left as it was
            $controls += Invoke-Control 'SYNC-C2' 'master: tracking_plan first param rule set to =planted, not stamped' $tp 'stamp' 'the content changed without the sync tools' {
                $f = Join-Path $sSpecs "$tp.json"; $x = Read-Spec $f; $p = (Get-JsonList (Get-JsonList $x 'events')[0] 'params')[0]; $p.rule = '=planted'; Write-Spec $x $f } @() $null
            # 5 (WP-PICK): a value from the code still to check in the master, its Check By Hand cell cleared in the CSV
            $p5 = Join-Path $root 'CsvP5'
            $controls += Invoke-Control 'SYNC-C5' 'CSV: a Check By Hand cell cleared (tracking_plan first param marked in the master)' $tp 'csv' 'the CSV has edits that are not in the master' {
                $f = Join-Path $sSpecs "$tp.json"; $x = Read-Spec $f; $plain = Read-Spec $f
                $p = (Get-JsonList (Get-JsonList $x 'events')[0] 'params')[0]; $p.rule = 'any'; Set-JsonProp $p 'checkByHand' $true
                $q = (Get-JsonList (Get-JsonList $plain 'events')[0] 'params')[0]; $q.rule = 'any'
                $null = Export-SpecTabs $plain $tp $p5
                Write-Spec (New-SpecDocument $x @{ revision = [int](Get-JsonProp $x 'revision'); sync = (New-SyncStamp $p5 (Get-SpecSha $x)) }) $f } @($p5) $null
        }
    } finally { if (Test-Path $root) { Remove-Item -Recurse -Force $root } }
}
$broken = @($controls | Where-Object { -not $_.caught })
$result = if ($drift.Count -eq 0 -and $broken.Count -eq 0) { 'PASS' } else { 'FAIL' }

# ---------------------------------------------------------------- report
foreach ($c in $checks) {
    $color = switch ($c.verdict) { 'PASS' { 'Gray' } 'SKIP' { 'Yellow' } default { 'Red' } }
    Write-Host "[QA][sync] $($c.verdict) $($c.spec) $($c.check): $($c.detail)" -ForegroundColor $color
    foreach ($l in $c.lines) { Write-Host "[QA][sync] $l" -ForegroundColor $color }
}
foreach ($c in $controls) { Write-Host "[QA][sync] control $($c.id) $(if ($c.caught) { 'OK' } else { 'BROKEN' }): planted $($c.planted) -> $($c.detail)" -ForegroundColor $(if ($c.caught) { 'Gray' } else { 'Red' }) }
$summary = "Spec sync $result | $(@($checks | Where-Object { $_.verdict -eq 'PASS' }).Count) PASS, $($drift.Count) FAIL, $(@($checks | Where-Object { $_.verdict -eq 'SKIP' }).Count) SKIP$(if ($Plant) { " | controls $(@($controls | Where-Object { $_.caught }).Count)/$($controls.Count)" })"
Write-Host "[QA][sync] $summary"
if ($OutDir) {
    New-Item -ItemType Directory -Force $OutDir | Out-Null
    $json = [ordered]@{ schema = 'qa-spec-sync/1.0'; time = (Get-Date).ToUniversalTime().ToString('o'); result = $result; summary = $summary; device = $(if ($target) { $target.Label } else { $null })
        checks = @($checks); controls = @($controls) }
    [IO.File]::WriteAllText((Join-Path $OutDir 'spec_sync.json'), ($json | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
    $md = New-Object Text.StringBuilder
    [void]$md.AppendLine("# Spec sync - $result"); [void]$md.AppendLine($summary); [void]$md.AppendLine()
    [void]$md.AppendLine('Master: the game Configs/Specs folder under Assets/_Automation (D-058). Every check compares the content (bookkeeping left out, SIGNATURE_INDEX 5.2).'); [void]$md.AppendLine()
    [void]$md.AppendLine('| Spec | Check | Verdict | Detail |'); [void]$md.AppendLine('|---|---|---|---|')
    foreach ($c in $checks) { [void]$md.AppendLine("| $($c.spec) | $($c.check) | $($c.verdict) | $(($c.detail -replace '\|', '/'))$(if ($c.lines.Count) { '<br>' + (($c.lines | ForEach-Object { ($_.Trim() -replace '\|', '/') }) -join '<br>') }) |") }
    if ($controls.Count) {
        [void]$md.AppendLine(); [void]$md.AppendLine('## Planted controls (each must turn red; C0 must stay green)'); [void]$md.AppendLine('| Control | Planted | Expected | Result | Detail |'); [void]$md.AppendLine('|---|---|---|---|---|')
        foreach ($c in $controls) { [void]$md.AppendLine("| $($c.id) | $($c.planted) | $($c.expect) | $(if ($c.caught) { 'OK' } else { 'BROKEN' }) | $(($c.detail -replace '\|', '/')) |") }
    }
    [IO.File]::WriteAllText((Join-Path $OutDir 'spec_sync.md'), $md.ToString(), (New-Object Text.UTF8Encoding($false)))
}
if ($result -eq 'PASS') { exit 0 } else { exit 1 }
