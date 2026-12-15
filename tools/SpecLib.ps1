<#
.SYNOPSIS
  Shared functions of the spec tools (dot-sourced): the workbook readers, rule parser and tab importers (moved from
  Import-Specs.ps1 unchanged), plus WP-SYNC (D-058, SIGNATURE_INDEX section 5.2): the content fingerprint, the master
  stamps, the three-way decision, the row diff, the CSV writers and the device file access.
.DESCRIPTION
  The master copy of the expected results is Assets/_Automation/Configs/Specs/<name>.json (git). The CSV (or Google
  Sheet) and the device are two ways to edit it. A spec's content is its JSON minus the bookkeeping; its fingerprint
  (contentSha) is the first 16 hex characters of SHA-256 over the canonical content text. Only these PC tools compute
  it; the device only carries the stamps (contentSha, baseSha).
  Usage: . (Join-Path $PSScriptRoot 'SpecLib.ps1')
#>

. (Join-Path $PSScriptRoot 'ProjectLib.ps1')                       # WP-AUTO: the project profile (package, adb), loaded at file level
$script:SpecRepo = Get-QAProjectRoot                               # WP-AUTO step 5: the game project (QA_PROJECT_ROOT, or this repo)
$script:SpecDir = Get-QASpecDir                                    # the master copy of the expected results (project.json)
$script:SpecNames = @('tracking_plan', 'unlock_flow', 'iap_spec', 'level_spec', 'test_settings')
# the specs the phone keeps a copy of (Sync sends them; step 4b-a, D-076: the Levels list and the Test settings too)
$script:PhoneSpecNames = @('tracking_plan', 'unlock_flow', 'iap_spec', 'level_spec', 'test_settings')
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName Microsoft.VisualBasic

$script:Errors = New-Object System.Collections.ArrayList
$script:Warnings = New-Object System.Collections.ArrayList
function Reset-SpecProblems { $script:Errors = New-Object System.Collections.ArrayList; $script:Warnings = New-Object System.Collections.ArrayList }
function Add-Problem([string]$level, [string]$where, [string]$message) {
    $item = [ordered]@{ where = $where; message = $message }
    if ($level -eq 'error') { [void]$script:Errors.Add($item) } else { [void]$script:Warnings.Add($item) }
}

# ---------------------------------------------------------------- workbook readers (grid = cells[row][col])
function New-Grid([string]$name) { return @{ Name = $name; Cells = @{}; MaxRow = 0; MaxCol = 0 } }
function Set-GridCell($grid, [int]$r, [int]$c, [string]$v) {
    $grid.Cells["$r,$c"] = $v
    if ($r -gt $grid.MaxRow) { $grid.MaxRow = $r }
    if ($c -gt $grid.MaxCol) { $grid.MaxCol = $c }
}
function Get-GridCell($grid, [int]$r, [int]$c) {
    $v = $grid.Cells["$r,$c"]
    if ($null -eq $v) { return '' } else { return [string]$v }
}
function ConvertFrom-CellRef([string]$ref) {
    if ($ref -notmatch '^([A-Z]+)(\d+)$') { throw "bad cell ref $ref" }
    $col = 0; foreach ($ch in $Matches[1].ToCharArray()) { $col = $col * 26 + ([int][char]$ch - 64) }
    return @([int]$Matches[2], $col)
}
function ConvertTo-ColumnLetter([int]$col) {
    $s = ''; while ($col -gt 0) { $m = ($col - 1) % 26; $s = [char](65 + $m) + $s; $col = [int][math]::Floor(($col - 1) / 26) }
    return $s
}

function Read-XlsxWorkbook([string]$path) {
    $zip = [IO.Compression.ZipFile]::OpenRead($path)
    try {
        function Read-ZipText([string]$entryName) {
            $e = $zip.GetEntry($entryName); if (-not $e) { return $null }
            $sr = New-Object IO.StreamReader($e.Open()); $t = $sr.ReadToEnd(); $sr.Close(); return $t
        }
        $shared = New-Object System.Collections.ArrayList
        $ssText = Read-ZipText 'xl/sharedStrings.xml'
        if ($ssText) {
            $ss = [xml]$ssText
            foreach ($si in $ss.sst.si) { [void]$shared.Add((($si.SelectNodes('.//*[local-name()="t"]') | ForEach-Object { $_.InnerText }) -join '')) }
        }
        $wb = [xml](Read-ZipText 'xl/workbook.xml')
        $rels = [xml](Read-ZipText 'xl/_rels/workbook.xml.rels')
        $relNs = 'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
        $book = [ordered]@{}
        foreach ($sheet in $wb.workbook.sheets.sheet) {
            $rid = $sheet.GetAttribute('id', $relNs)
            $target = ($rels.Relationships.Relationship | Where-Object { $_.Id -eq $rid }).Target
            $target = $target -replace '^/?xl/', ''
            $xml = [xml](Read-ZipText ("xl/" + $target))
            $grid = New-Grid $sheet.name
            foreach ($row in $xml.worksheet.sheetData.row) {
                foreach ($c in $row.c) {
                    $rc = ConvertFrom-CellRef $c.r
                    $t = $c.GetAttribute('t'); $v = $null
                    if ($t -eq 's') { $v = $shared[[int]$c.v] }
                    elseif ($t -eq 'inlineStr') { $v = (($c.SelectNodes('.//*[local-name()="t"]') | ForEach-Object { $_.InnerText }) -join '') }
                    elseif ($t -eq 'b') { if ($c.v -eq '1') { $v = 'TRUE' } else { $v = 'FALSE' } }
                    else { $v = [string]$c.v; if ($v -match '^-?\d+\.0+$') { $v = $v -replace '\.0+$', '' } }
                    if ($null -ne $v -and $v -ne '') { Set-GridCell $grid $rc[0] $rc[1] $v }
                }
            }
            # merged cells: every cell in the range gets the top-left value
            if ($xml.worksheet.mergeCells) {
                foreach ($m in $xml.worksheet.mergeCells.mergeCell) {
                    $parts = $m.ref.Split(':'); $a = ConvertFrom-CellRef $parts[0]; $b = ConvertFrom-CellRef $parts[1]
                    $val = Get-GridCell $grid $a[0] $a[1]
                    if ($val -ne '') { for ($r = $a[0]; $r -le $b[0]; $r++) { for ($cc = $a[1]; $cc -le $b[1]; $cc++) { Set-GridCell $grid $r $cc $val } } }
                }
            }
            $book[$sheet.name] = $grid
        }
        return $book
    }
    finally { $zip.Dispose() }
}

function Read-CsvFolderWorkbook([string]$folder) {
    $book = [ordered]@{}
    foreach ($f in Get-ChildItem $folder -Filter *.csv) {
        $grid = New-Grid $f.BaseName
        $p = New-Object Microsoft.VisualBasic.FileIO.TextFieldParser($f.FullName, [Text.Encoding]::UTF8)
        $p.SetDelimiters(','); $p.HasFieldsEnclosedInQuotes = $true
        $r = 0
        while (-not $p.EndOfData) { $r++; $fields = $p.ReadFields(); for ($c = 0; $c -lt $fields.Length; $c++) { if ($fields[$c] -ne '') { Set-GridCell $grid $r ($c + 1) $fields[$c] } } }
        $p.Close()
        $book[$f.BaseName] = $grid
    }
    return $book
}

function Get-Workbook([string]$src) {
    if ($src -match '^https://docs\.google\.com/spreadsheets/d/([A-Za-z0-9_-]+)') {
        $id = $Matches[1]
        $cache = Join-Path $script:SpecRepo 'Builds\QA\specs-cache'
        New-Item -ItemType Directory -Force $cache | Out-Null
        $file = Join-Path $cache "$id.xlsx"
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Write-Host "[QA][specs] downloading sheet $id as .xlsx (needs 'anyone with the link can view')"
        Invoke-WebRequest -UseBasicParsing -Uri "https://docs.google.com/spreadsheets/d/$id/export?format=xlsx" -OutFile $file
        $script:SourceLabel = "google-sheet:$id"
        return Read-XlsxWorkbook $file
    }
    if (Test-Path $src -PathType Container) { $script:SourceLabel = "csv-folder:" + (Split-Path $src -Leaf); return Read-CsvFolderWorkbook $src }
    if ($src -match '\.xlsx$' -and (Test-Path $src)) { $script:SourceLabel = "xlsx:" + (Split-Path $src -Leaf); return Read-XlsxWorkbook (Resolve-Path $src).Path }
    throw "Source must be a Google Sheets URL, an .xlsx file or a folder of CSVs: $src"
}

function Find-Tab($book, [string]$name) {
    $norm = { param($s) ($s -replace '[^A-Za-z0-9]', '').ToLowerInvariant() }
    foreach ($k in $book.Keys) { if ((& $norm $k) -eq (& $norm $name)) { return $book[$k] } }
    return $null
}

# Finds the header row that contains all $required headers; returns @{ Row; Cols = @{ normalizedHeader = col } }
function Find-Header($grid, [string[]]$required) {
    for ($r = 1; $r -le [math]::Min($grid.MaxRow, 30); $r++) {
        $cols = @{}
        for ($c = 1; $c -le $grid.MaxCol; $c++) {
            $h = ((Get-GridCell $grid $r $c) -replace '[^A-Za-z0-9]', '').ToLowerInvariant()
            if ($h -and -not $cols.ContainsKey($h)) { $cols[$h] = $c }
        }
        $ok = $true; foreach ($q in $required) { if (-not $cols.ContainsKey($q)) { $ok = $false } }
        if ($ok) { return @{ Row = $r; Cols = $cols } }
    }
    return $null
}
# True when a row just repeats the header (a header merged over two rows fills both).
function Test-HeaderRepeat($grid, $hdr, [int]$r) {
    $same = 0; $filled = 0
    foreach ($c in $hdr.Cols.Values) { $v = Get-Val $grid $r $c; if ($v -ne '') { $filled++; if ($v -eq (Get-Val $grid $hdr.Row $c)) { $same++ } } }
    return ($filled -gt 0 -and $same -eq $filled)
}
function Get-Col($hdr, [string[]]$names) { foreach ($n in $names) { if ($hdr.Cols.ContainsKey($n)) { return $hdr.Cols[$n] } }; return 0 }
function Get-Val($grid, [int]$r, [int]$c) { if ($c -le 0) { return '' }; return (Get-GridCell $grid $r $c).Trim() }
function Get-Where($grid, [int]$r, [int]$c) { return "{0}!{1}{2}" -f $grid.Name, (ConvertTo-ColumnLetter ([math]::Max($c, 1))), $r }

# ---------------------------------------------------------------- rules
$RuleVocabulary = '^(any|ignore|absent|json|uuid|=.+|!=.+|in:.+|range:-?[\d.]*\.\.-?[\d.]*|regex:.+)$'
$ConditionRegex = '^\s*(?:when|if)\s+([A-Za-z_][\w]*)\s*={1,2}\s*(-?[\w.]+)\s*,?\s*(?:then\s+)?(?:the\s+)?(?:value\s+)?(?:must\s+be|=|is)\s*(\S.*?)\s*$'

function Test-RuleSyntax([string]$rule) { return ($rule -match $RuleVocabulary) }

# "must be 1" -> "=1"; "must be absent" -> "absent"; "must be in:0|1" -> "in:0|1"
function ConvertTo-ThenRule([string]$v) {
    $v = $v.Trim()
    if ($v -match '^(absent|any|ignore|uuid|json)$|^(in|range|regex):|^[=!]') { return $v }
    return "=" + $v
}
function New-Condition($m) { return [ordered]@{ when = [ordered]@{ param = $m[1]; equals = $m[2] }; then = (ConvertTo-ThenRule $m[3]) } }

function ConvertTo-QARule([string]$raw) {
    $res = @{ Rule = 'any'; Origin = 'empty'; Examples = @(); Conditions = New-Object System.Collections.ArrayList; Note = '' }
    $text = ($raw -replace "`r", '').Trim()
    if ($text -eq '') { return $res }
    if ($text -match '^uuid$') { $res.Rule = 'uuid'; $res.Origin = 'parsed'; return $res }
    if ($text -match "^[^`n]+$" -and (Test-RuleSyntax $text) -and $text -notmatch ' ' -and $text -match '^(any|ignore|absent|json|uuid)$|^[=!]|^(in|range|regex):') { $res.Rule = $text; $res.Origin = 'explicit'; return $res }
    # a single bare word like "tutorial_id" names what goes there; it is not the literal value
    if ($text -match '^[A-Za-z_][A-Za-z0-9_]*$') { $res.Origin = 'unparsed'; $res.Note = "'$text' looks like a placeholder name, not a value: not checked. Put the literal in Expected Rule (=$text) if it is one"; return $res }
    if ($text -match '^\{.*\}$') { $res.Rule = 'json'; $res.Origin = 'parsed'; $res.Examples = @($text); return $res }
    if ($text -match '^(-?\d+(?:\.\d+)?)\s*(?:to|-|\.\.)\s*(-?\d+(?:\.\d+)?)$') { $res.Rule = "range:$($Matches[1])..$($Matches[2])"; $res.Origin = 'parsed'; return $res }
    if ($text -match '^(-?\d+)\s*,\s*-?\d+(\s*,\s*-?\d+)*\s*,?\s*(\.\.\.|\u2026)$') { $res.Rule = "range:$($Matches[1]).."; $res.Origin = 'parsed'; return $res }

    $lines = @($text -split "`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
    if ($lines.Count -eq 1 -and $text -match '/') {
        $parts = @($text -split '/' | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
        $open = $parts[-1] -match '^(\.\.\.|\u2026)$'
        $vals = @($parts | Where-Object { $_ -notmatch '^(\.\.\.|\u2026)$' })
        if ($open) { $res.Rule = 'any'; $res.Origin = 'examples'; $res.Examples = $vals; $res.Note = 'open list (ends with ...): values not enforced'; return $res }
        $res.Rule = 'in:' + ($vals -join '|'); $res.Origin = 'parsed'
        if (@($vals | Where-Object { $_ -match ' ' }).Count -gt 0) { $res.Note = 'a value contains a space (the sheet asks for snake_case)' }
        return $res
    }
    if ($lines.Count -eq 1 -and $text -match ',\s*(\.\.\.|\u2026)\s*$') {
        $res.Rule = 'any'; $res.Origin = 'examples'; $res.Examples = @($text -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ -notmatch '^(\.\.\.|\u2026)$' }); $res.Note = 'open list: values not enforced'; return $res
    }

    # bullet / label lines: "*0: start", "* -1 (did not win or lose)", "source (gaining the resource)", "* when context = -1, value must be 1"
    $values = New-Object System.Collections.ArrayList; $unparsed = 0
    foreach ($l in $lines) {
        $body = ($l -replace '^[\*\-\u2022]\s*', '').Trim()
        if ($body -match $ConditionRegex) { [void]$res.Conditions.Add((New-Condition $Matches)); continue }
        if ($body -match '^(-?[A-Za-z0-9_.]+)\s*(?::|\(|$)') { [void]$values.Add($Matches[1]); continue }
        $unparsed++
    }
    if ($values.Count -gt 0 -and $unparsed -eq 0) { $res.Rule = 'in:' + ($values -join '|'); $res.Origin = 'parsed'; return $res }
    if ($values.Count -eq 0 -and $unparsed -eq 0 -and $res.Conditions.Count -gt 0) { $res.Origin = 'parsed'; return $res }
    $res.Origin = 'unparsed'; $res.Note = 'free text: kept as a note, not checked. Add an Expected Rule to check it'
    return $res
}

function ConvertTo-QAType([string]$raw) {
    switch -Regex ($raw.Trim().ToLowerInvariant()) {
        '^$' { return '' }
        '^(string|text)$' { return 'string' }
        '^(int|integer|long|number)$' { return 'long' }
        '^(float|double|decimal)$' { return 'double' }
        '^(bool|boolean)$' { return 'bool' }
        default { return '?' + $raw.Trim() }
    }
}
function ConvertTo-QABool([string]$raw) { return ($raw.Trim() -match '^(true|yes|y|x|1|\u2713|\u2714)$') }

# ---------------------------------------------------------------- tabs
function Import-TrackingEvents($grid) {
    $hdr = Find-Header $grid @('eventname', 'eventparams')
    if (-not $hdr) { Add-Problem 'error' $grid.Name "header row with 'Event Name' and 'Event Params' not found"; return $null }
    $cEvent = Get-Col $hdr @('eventname'); $cDesc = Get-Col $hdr @('eventdescription')
    $cParam = Get-Col $hdr @('eventparams', 'eventparam'); $cPDesc = Get-Col $hdr @('eventparamdescription')
    $cReq = Get-Col $hdr @('required'); $cType = Get-Col $hdr @('datatype', 'type')
    $cPoss = Get-Col $hdr @('parampossiblevalue', 'possiblevalue', 'possiblevalues')
    $cRule = Get-Col $hdr @('expectedrule', 'rule', 'expected'); $cCond = Get-Col $hdr @('condition', 'conditions'); $cSrc = Get-Col $hdr @('source')
    # WP-PICK (D-063, D-064): Tested = No on the event's first row (kept, not tested); Check By Hand = Yes (from the code, unchecked)
    $cTested = Get-Col $hdr @('tested'); $cHand = Get-Col $hdr @('checkbyhand', 'checkedbyhand', 'tocheck')
    # step 4b-d: Topic (what a Live Check can watch), on the event's first row; 'a; b' for two topics
    $cTopic = Get-Col $hdr @('topic', 'topics')

    $events = [ordered]@{}; $rows = New-Object System.Collections.ArrayList; $lastEvent = ''
    for ($r = $hdr.Row + 1; $r -le $grid.MaxRow; $r++) {
        if (Test-HeaderRepeat $grid $hdr $r) { continue }
        $ev = Get-Val $grid $r $cEvent; $param = Get-Val $grid $r $cParam
        if ($ev -eq '' -and $param -eq '') { continue }
        if ($ev -eq '') { $ev = $lastEvent } else { $lastEvent = $ev }
        if ($ev -eq '') { Add-Problem 'warning' (Get-Where $grid $r $cParam) "param '$param' has no event above it; skipped"; continue }
        if (-not $events.Contains($ev)) {
            if (($ev -replace '\{[A-Za-z0-9_]*\}', '1') -notmatch '^[A-Za-z][A-Za-z0-9_]{0,39}$') { Add-Problem 'warning' (Get-Where $grid $r $cEvent) "event name '$ev' breaks Firebase rules (letters/digits/_ , max 40, starts with a letter)" }
            $events[$ev] = [ordered]@{ name = $ev; description = (Get-Val $grid $r $cDesc); row = (Get-Where $grid $r $cEvent) }
            if ((Get-Val $grid $r $cTested) -match '^(?i:no|n|false|0)$') { $events[$ev]['notTested'] = $true }
            if ($param -eq '') {
                $evSrc = Get-Val $grid $r $cSrc; if ($evSrc -ne '') { $events[$ev]['source'] = $evSrc }
                if (ConvertTo-QABool (Get-Val $grid $r $cHand)) { $events[$ev]['checkByHand'] = $true }
            }
            $events[$ev]['params'] = (New-Object System.Collections.ArrayList)
        }
        $tp = Get-Val $grid $r $cTopic
        if ($tp -ne '' -and -not $events[$ev].Contains('topic')) { $events[$ev]['topic'] = (($tp -split ';' | ForEach-Object { $_.Trim() } | Where-Object { $_ }) -join '; ') }
        if ($param -eq '') { continue }
        $where = Get-Where $grid $r $cParam
        if (@($events[$ev].params | Where-Object { $_.name -eq $param }).Count -gt 0) { Add-Problem 'error' $where "duplicate param '$param' in event '$ev'"; continue }
        $typeRaw = Get-Val $grid $r $cType; $type = ConvertTo-QAType $typeRaw
        $required = ConvertTo-QABool (Get-Val $grid $r $cReq)
        if ($type.StartsWith('?')) { Add-Problem 'warning' (Get-Where $grid $r $cType) "unknown data type '$typeRaw' for $ev.$param"; $type = $type.Substring(1) }
        if ($type -eq '' -and $required) { Add-Problem 'warning' (Get-Where $grid $r $cType) "required param $ev.$param has no data type" }
        $possible = Get-Val $grid $r $cPoss
        $parsed = ConvertTo-QARule $possible
        $explicit = Get-Val $grid $r $cRule
        if ($explicit -ne '') {
            if (-not (Test-RuleSyntax $explicit)) { Add-Problem 'error' (Get-Where $grid $r $cRule) "Expected Rule '$explicit' is not valid (see SPEC_AUTHORING.md)" }
            $parsed.Rule = $explicit; $parsed.Origin = 'explicit'; $parsed.Note = ''
        }
        $cond = Get-Val $grid $r $cCond
        if ($cond -ne '') {
            # a filled Condition cell replaces the conditions read from Possible Value (WP-SYNC, D-058)
            $parsed.Conditions = New-Object System.Collections.ArrayList
            foreach ($cl in ($cond -split "[`n;]" | Where-Object { $_.Trim() })) {
                if ($cl -match $ConditionRegex) { [void]$parsed.Conditions.Add((New-Condition $Matches)) }
                else { Add-Problem 'error' (Get-Where $grid $r $cCond) "Condition '$cl' is not in the form 'when <param> = <value>, value must be <value>'" }
            }
        }
        if ($parsed.Origin -in @('unparsed', 'examples')) { Add-Problem 'warning' (Get-Where $grid $r $cPoss) "$ev.$param : $($parsed.Note) -> '$($possible -replace "`n", ' / ')'" }
        elseif ($parsed.Note) { Add-Problem 'warning' (Get-Where $grid $r $cPoss) "$ev.$param : $($parsed.Note)" }
        $p = [ordered]@{
            name = $param; required = $required; type = $type; rule = $parsed.Rule; ruleOrigin = $parsed.Origin
            conditions = [object[]]$parsed.Conditions.ToArray(); examples = [object[]]@($parsed.Examples)
            possibleValue = $possible; description = (Get-Val $grid $r $cPDesc); source = (Get-Val $grid $r $cSrc); row = $where
        }
        if (ConvertTo-QABool (Get-Val $grid $r $cHand)) { $p.Remove('row'); $p['checkByHand'] = $true; $p['row'] = $where }
        [void]$events[$ev].params.Add($p)
        [void]$rows.Add([pscustomobject]([ordered]@{
                    sheet_row = $where; event = $ev; param = $param; required = $required; type = $type; rule = $parsed.Rule
                    rule_origin = $parsed.Origin; conditions = (($parsed.Conditions | ForEach-Object { "when $($_.when.param)=$($_.when.equals) then $($_.then)" }) -join '; ')
                    possible_value = ($possible -replace "`n", ' / '); description = (Get-Val $grid $r $cPDesc); source = (Get-Val $grid $r $cSrc)
                }))
    }
    $list = foreach ($k in $events.Keys) { $e = $events[$k]; $e.params = [object[]]$e.params.ToArray(); $e }
    return @{ Events = [object[]]@($list); Rows = $rows }
}

$ScenarioActions = '^(level\.load|level\.win|level\.lose|level\.restart|level\.resume|level\.abandon|home\.back|app\.unfocus|app\.focus|app\.background|app\.foreground|app\.relaunch|wait|booster\.use|ad\.watch|iap\.buy|tutorial\.complete)$'
function Import-Scenarios($grid) {
    $hdr = Find-Header $grid @('scenario', 'step', 'action')
    if (-not $hdr) { Add-Problem 'error' $grid.Name "header row with 'Scenario', 'Step', 'Action' not found"; return $null }
    $cSc = Get-Col $hdr @('scenario'); $cStep = Get-Col $hdr @('step'); $cAct = Get-Col $hdr @('action')
    $cEv = Get-Col $hdr @('expectedevent', 'event'); $cPar = Get-Col $hdr @('param', 'eventparam'); $cExp = Get-Col $hdr @('expected', 'expectedrule', 'rule')
    $cFix = Get-Col $hdr @('fixture', 'startstate'); $cTitle = Get-Col $hdr @('title', 'name'); $cNote = Get-Col $hdr @('note', 'notes')
    $scenarios = [ordered]@{}; $rows = New-Object System.Collections.ArrayList; $sc = ''; $step = ''; $act = ''
    for ($r = $hdr.Row + 1; $r -le $grid.MaxRow; $r++) {
        if (Test-HeaderRepeat $grid $hdr $r) { continue }
        $vSc = Get-Val $grid $r $cSc; $vStep = Get-Val $grid $r $cStep; $vAct = Get-Val $grid $r $cAct
        $vEv = Get-Val $grid $r $cEv; $vPar = Get-Val $grid $r $cPar; $vExp = Get-Val $grid $r $cExp
        if (($vSc + $vStep + $vAct + $vEv + $vPar + $vExp) -eq '') { continue }
        if ($vSc -ne '') { if ($vSc -ne $sc) { $step = ''; $act = '' }; $sc = $vSc }
        if ($vStep -ne '') { if ($vStep -ne $step) { $act = '' }; $step = $vStep }
        if ($vAct -ne '') { $act = $vAct }
        if ($sc -eq '' -or $step -eq '') { Add-Problem 'error' (Get-Where $grid $r $cSc) 'row has no scenario or step'; continue }
        if (-not $scenarios.Contains($sc)) { $scenarios[$sc] = [ordered]@{ id = $sc; title = (Get-Val $grid $r $cTitle); fixture = (Get-Val $grid $r $cFix); steps = [ordered]@{} } }
        $steps = $scenarios[$sc].steps
        if (-not $steps.Contains($step)) {
            $verb = ($act -split '\s+')[0]
            if ($verb -notmatch $ScenarioActions) { Add-Problem 'error' (Get-Where $grid $r $cAct) "unknown action '$act' (see SPEC_AUTHORING.md)" }
            $steps[$step] = [ordered]@{ step = $step; action = $act; row = (Get-Where $grid $r $cAct); expects = (New-Object System.Collections.ArrayList) }
        }
        if ($vEv -ne '') {
            $rule = if ($vExp -eq '') { 'any' } else { $vExp }
            if (-not (Test-RuleSyntax $rule)) { Add-Problem 'error' (Get-Where $grid $r $cExp) "Expected '$vExp' is not a valid rule" }
            [void]$steps[$step].expects.Add([ordered]@{ event = $vEv; param = $vPar; rule = $rule; note = (Get-Val $grid $r $cNote); row = (Get-Where $grid $r $cExp) })
        }
        [void]$rows.Add([pscustomobject]([ordered]@{ sheet_row = (Get-Where $grid $r $cSc); scenario = $sc; step = $step; action = $act; event = $vEv; param = $vPar; expected = $vExp; note = (Get-Val $grid $r $cNote) }))
    }
    $list = foreach ($k in $scenarios.Keys) {
        $s = $scenarios[$k]
        $s.steps = [object[]]@(foreach ($sk in $s.steps.Keys) { $st = $s.steps[$sk]; $st.expects = [object[]]$st.expects.ToArray(); $st })
        $s
    }
    return @{ Scenarios = [object[]]@($list); Rows = $rows }
}

$UnlockStates = '^(hidden|visible|locked|usable|shown|disabled|none)$'
function Import-Unlocks($grid) {
    $hdr = Find-Header $grid @('feature', 'unlocklevel')
    if (-not $hdr) { Add-Problem 'error' $grid.Name "header row with 'Feature' and 'Unlock Level' not found"; return $null }
    $cF = Get-Col $hdr @('feature'); $cL = Get-Col $hdr @('unlocklevel'); $cU = Get-Col $hdr @('untillevel')
    $cB = Get-Col $hdr @('before', 'beforeunlock'); $cA = Get-Col $hdr @('after', 'afterunlock'); $cLab = Get-Col $hdr @('lockedlabel', 'label')
    $cT = Get-Col $hdr @('tutorial'); $cS = Get-Col $hdr @('source'); $cN = Get-Col $hdr @('note', 'notes')
    $items = New-Object System.Collections.ArrayList; $rows = New-Object System.Collections.ArrayList; $seen = @{}
    for ($r = $hdr.Row + 1; $r -le $grid.MaxRow; $r++) {
        if (Test-HeaderRepeat $grid $hdr $r) { continue }
        $f = Get-Val $grid $r $cF; if ($f -eq '') { continue }
        $where = Get-Where $grid $r $cF
        if ($seen.ContainsKey($f)) { Add-Problem 'error' $where "feature '$f' listed twice"; continue }; $seen[$f] = 1
        $lvl = Get-Val $grid $r $cL; $until = Get-Val $grid $r $cU
        if ($lvl -notmatch '^\d+$') { Add-Problem 'error' (Get-Where $grid $r $cL) "Unlock Level for '$f' must be a whole number, got '$lvl'"; continue }
        if ($until -ne '' -and $until -notmatch '^\d+$') { Add-Problem 'error' (Get-Where $grid $r $cU) "Until Level for '$f' must be a whole number"; continue }
        $before = (Get-Val $grid $r $cB).ToLowerInvariant(); $after = (Get-Val $grid $r $cA).ToLowerInvariant()
        if ($before -eq '') { $before = 'locked' }; if ($after -eq '') { $after = 'usable' }
        foreach ($pair in @(@($cB, $before), @($cA, $after))) { if ($pair[1] -notmatch $UnlockStates) { Add-Problem 'error' (Get-Where $grid $r $pair[0]) "state '$($pair[1])' for '$f' must be one of hidden, visible, locked, usable, shown, disabled, none" } }
        $item = [ordered]@{ feature = $f; unlockLevel = [int]$lvl; untilLevel = $(if ($until) { [int]$until } else { $null }); before = $before; after = $after
            lockedLabel = (Get-Val $grid $r $cLab); tutorial = (Get-Val $grid $r $cT); source = (Get-Val $grid $r $cS); note = (Get-Val $grid $r $cN); row = $where }
        [void]$items.Add($item)
        [void]$rows.Add([pscustomobject]([ordered]@{ sheet_row = $where; feature = $f; unlock_level = $lvl; until_level = $until; before = $before; after = $after; locked_label = $item.lockedLabel; tutorial = $item.tutorial; source = $item.source; note = $item.note }))
    }
    return @{ Unlocks = [object[]]$items.ToArray(); Rows = $rows }
}

# ================================================================ WP-SYNC: IAP and level tabs (D-058)
# Each returns $null when none of its tabs is in the book (that spec is not in this CSV source).
function Import-IapTabs($book) {
    $tP = Find-Tab $book 'Iap_products'; $tE = Find-Tab $book 'Iap_entry_points'; $tO = Find-Tab $book 'Iap_outcomes'; $tA = Find-Tab $book 'Iap_ads'
    if (-not ($tP -or $tE -or $tO -or $tA)) { return $null }
    $spec = [ordered]@{}; $rows = [ordered]@{}
    if ($tP) {
        $hdr = Find-Header $tP @('productid', 'type')
        if (-not $hdr) { Add-Problem 'error' $tP.Name "header row with 'Product ID' and 'Type' not found" }
        else {
            $cId = Get-Col $hdr @('productid'); $cType = Get-Col $hdr @('type'); $cPay = Get-Col $hdr @('payout'); $cTitle = Get-Col $hdr @('title')
            $cPrice = Get-Col $hdr @('pricerule'); $cSrc = Get-Col $hdr @('source')
            $list = New-Object System.Collections.ArrayList; $out = New-Object System.Collections.ArrayList; $seen = @{}
            for ($r = $hdr.Row + 1; $r -le $tP.MaxRow; $r++) {
                if (Test-HeaderRepeat $tP $hdr $r) { continue }
                $id = Get-Val $tP $r $cId; if ($id -eq '') { continue }
                $where = Get-Where $tP $r $cId
                if ($seen.ContainsKey($id)) { Add-Problem 'error' $where "product '$id' listed twice"; continue }; $seen[$id] = 1
                $type = Get-Val $tP $r $cType
                if ($type -notmatch '^(NonConsumable|Consumable|Subscription)$') { Add-Problem 'error' (Get-Where $tP $r $cType) "Type of '$id' must be NonConsumable, Consumable or Subscription, got '$type'" }
                $price = Get-Val $tP $r $cPrice
                if ($price -ne '' -and -not (Test-RuleSyntax $price)) { Add-Problem 'error' (Get-Where $tP $r $cPrice) "Price Rule '$price' is not a valid rule (see SPEC_AUTHORING.md)" }
                $item = [ordered]@{ id = $id; type = $type; payout = (Get-Val $tP $r $cPay); title = (Get-Val $tP $r $cTitle); priceRule = $price; source = (Get-Val $tP $r $cSrc); row = $where }
                [void]$list.Add($item)
                [void]$out.Add([pscustomobject]([ordered]@{ sheet_row = $where; product_id = $id; type = $type; payout = $item.payout; title = $item.title; price_rule = $price; source = $item.source }))
            }
            $spec['products'] = [object[]]$list.ToArray(); $rows['Iap_products'] = $out
        }
    }
    if ($tE) {
        $hdr = Find-Header $tE @('screen', 'product')
        if (-not $hdr) { Add-Problem 'error' $tE.Name "header row with 'Screen' and 'Product' not found" }
        else {
            $cS = Get-Col $hdr @('screen'); $cPath = Get-Col $hdr @('path'); $cProd = Get-Col $hdr @('product'); $cReach = Get-Col $hdr @('reachablebyplayer', 'reachable')
            $cSrc = Get-Col $hdr @('source'); $cNote = Get-Col $hdr @('note', 'notes')
            $list = New-Object System.Collections.ArrayList; $out = New-Object System.Collections.ArrayList; $seen = @{}
            for ($r = $hdr.Row + 1; $r -le $tE.MaxRow; $r++) {
                if (Test-HeaderRepeat $tE $hdr $r) { continue }
                $screen = Get-Val $tE $r $cS; if ($screen -eq '') { continue }
                $where = Get-Where $tE $r $cS
                if ($seen.ContainsKey($screen)) { Add-Problem 'error' $where "entry point '$screen' listed twice"; continue }; $seen[$screen] = 1
                $reach = (Get-Val $tE $r $cReach).ToLowerInvariant()
                if ($reach -notmatch '^(yes|no|)$') { Add-Problem 'warning' (Get-Where $tE $r $cReach) "Reachable By Player of '$screen' should be yes or no, got '$reach'" }
                $item = [ordered]@{ screen = $screen; path = (Get-Val $tE $r $cPath); product = (Get-Val $tE $r $cProd); reachableByPlayer = $reach; source = (Get-Val $tE $r $cSrc); note = (Get-Val $tE $r $cNote); row = $where }
                [void]$list.Add($item)
                [void]$out.Add([pscustomobject]([ordered]@{ sheet_row = $where; screen = $screen; path = $item.path; product = $item.product; reachable_by_player = $reach; source = $item.source; note = $item.note }))
            }
            $spec['entryPoints'] = [object[]]$list.ToArray(); $rows['Iap_entry_points'] = $out
        }
    }
    if ($tO) {
        $hdr = Find-Header $tO @('outcome')
        if (-not $hdr) { Add-Problem 'error' $tO.Name "header row with 'Outcome' not found" }
        else {
            $cO = Get-Col $hdr @('outcome'); $cNotice = Get-Col $hdr @('notice'); $cFlags = Get-Col $hdr @('flags'); $cEv = Get-Col $hdr @('events')
            $cSrc = Get-Col $hdr @('source'); $cNote = Get-Col $hdr @('note', 'notes')
            $map = [ordered]@{}; $out = New-Object System.Collections.ArrayList
            for ($r = $hdr.Row + 1; $r -le $tO.MaxRow; $r++) {
                if (Test-HeaderRepeat $tO $hdr $r) { continue }
                $name = Get-Val $tO $r $cO; if ($name -eq '') { continue }
                $where = Get-Where $tO $r $cO
                if ($map.Contains($name)) { Add-Problem 'error' $where "outcome '$name' listed twice"; continue }
                $flags = [ordered]@{}; $flagText = Get-Val $tO $r $cFlags
                foreach ($line in ($flagText -split "[`n;]" | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })) {
                    if ($line -match '^([A-Za-z_][A-Za-z0-9_.]*)\s*:\s*(\S.*)$') {
                        $rule = $Matches[2].Trim()
                        if (-not (Test-RuleSyntax $rule)) { Add-Problem 'error' (Get-Where $tO $r $cFlags) "flag rule '$rule' of '$name' is not valid (see SPEC_AUTHORING.md)" }
                        $flags[$Matches[1]] = $rule
                    } else { Add-Problem 'error' (Get-Where $tO $r $cFlags) "flag '$line' of '$name' is not in the form 'Flag: rule'" }
                }
                $events = @($((Get-Val $tO $r $cEv) -split "[`n;,]") | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
                $map[$name] = [ordered]@{ notice = (Get-Val $tO $r $cNotice); flags = $flags; events = [object[]]$events; source = (Get-Val $tO $r $cSrc); note = (Get-Val $tO $r $cNote); row = $where }
                [void]$out.Add([pscustomobject]([ordered]@{ sheet_row = $where; outcome = $name; notice = ((Get-Val $tO $r $cNotice) -replace "`n", ' / '); flags = ($flagText -replace "`n", '; '); events = ($events -join '; '); source = (Get-Val $tO $r $cSrc); note = (Get-Val $tO $r $cNote) }))
            }
            $spec['outcomes'] = $map; $rows['Iap_outcomes'] = $out
        }
    }
    if ($tA) {
        $hdr = Find-Header $tA @('interstitial', 'banner')
        if (-not $hdr) { Add-Problem 'error' $tA.Name "header row with 'Interstitial' and 'Banner' not found" }
        else {
            $cI = Get-Col $hdr @('interstitial'); $cB = Get-Col $hdr @('banner'); $cK = Get-Col $hdr @('knownissue'); $cSrc = Get-Col $hdr @('source')
            $out = New-Object System.Collections.ArrayList
            for ($r = $hdr.Row + 1; $r -le $tA.MaxRow; $r++) {
                if (Test-HeaderRepeat $tA $hdr $r) { continue }
                if (((Get-Val $tA $r $cI) + (Get-Val $tA $r $cB) + (Get-Val $tA $r $cK) + (Get-Val $tA $r $cSrc)) -eq '') { continue }
                $where = Get-Where $tA $r $cI
                if ($spec.Contains('adsWithRemoveAds')) { Add-Problem 'warning' $where 'Iap_ads holds one row (ads with Remove Ads owned); this extra row is skipped'; continue }
                $spec['adsWithRemoveAds'] = [ordered]@{ interstitial = (Get-Val $tA $r $cI); banner = (Get-Val $tA $r $cB); knownIssue = (Get-Val $tA $r $cK); source = (Get-Val $tA $r $cSrc); row = $where }
                [void]$out.Add([pscustomobject]([ordered]@{ sheet_row = $where; interstitial = (Get-Val $tA $r $cI); banner = (Get-Val $tA $r $cB); known_issue = (Get-Val $tA $r $cK); source = (Get-Val $tA $r $cSrc) }))
            }
            $rows['Iap_ads'] = $out
        }
    }
    return @{ Spec = $spec; Rows = $rows }
}

function Import-LevelTabs($book, [string]$Game) {
    $tR = Find-Tab $book 'Level_range'; $tU = Find-Tab $book 'Level_rules'; $tS = Find-Tab $book 'Level_sizes'
    if (-not ($tR -or $tU -or $tS -or (Find-Tab $book 'Saved_progress_cases') -or (Find-Tab $book 'Level_cases') -or (Find-Tab $book 'Game_rules'))) { return $null }
    $spec = [ordered]@{}; $rows = [ordered]@{}
    if ($tR) {
        $hdr = Find-Header $tR @('first', 'last')
        if (-not $hdr) { Add-Problem 'error' $tR.Name "header row with 'First' and 'Last' not found" }
        else {
            $cF = Get-Col $hdr @('first'); $cL = Get-Col $hdr @('last'); $cP = Get-Col $hdr @('path'); $cSrc = Get-Col $hdr @('source')
            $out = New-Object System.Collections.ArrayList
            for ($r = $hdr.Row + 1; $r -le $tR.MaxRow; $r++) {
                if (Test-HeaderRepeat $tR $hdr $r) { continue }
                $f = Get-Val $tR $r $cF; $l = Get-Val $tR $r $cL
                if (($f + $l + (Get-Val $tR $r $cP)) -eq '') { continue }
                $where = Get-Where $tR $r $cF
                if ($spec.Contains('range')) { Add-Problem 'warning' $where 'Level_range holds one row; this extra row is skipped'; continue }
                if ($f -notmatch '^\d+$' -or $l -notmatch '^\d+$') { Add-Problem 'error' $where "First and Last must be whole numbers, got '$f' and '$l'"; continue }
                if ([int]$f -gt [int]$l) { Add-Problem 'error' $where "First ($f) is after Last ($l)" }
                $spec['range'] = [ordered]@{ first = [int]$f; last = [int]$l; path = (Get-Val $tR $r $cP); row = $where; source = (Get-Val $tR $r $cSrc) }
                [void]$out.Add([pscustomobject]([ordered]@{ sheet_row = $where; first = $f; last = $l; path = (Get-Val $tR $r $cP); source = (Get-Val $tR $r $cSrc) }))
            }
            $rows['Level_range'] = $out
        }
    }
    if ($tU) {
        $hdr = Find-Header $tU @('rule', 'check')
        if (-not $hdr) { Add-Problem 'error' $tU.Name "header row with 'Rule' and 'Check' not found" }
        else {
            $cId = Get-Col $hdr @('rule'); $cC = Get-Col $hdr @('check'); $cSrc = Get-Col $hdr @('source')
            $list = New-Object System.Collections.ArrayList; $out = New-Object System.Collections.ArrayList; $seen = @{}
            for ($r = $hdr.Row + 1; $r -le $tU.MaxRow; $r++) {
                if (Test-HeaderRepeat $tU $hdr $r) { continue }
                $id = Get-Val $tU $r $cId; if ($id -eq '') { continue }
                $where = Get-Where $tU $r $cId
                if ($seen.ContainsKey($id)) { Add-Problem 'error' $where "rule '$id' listed twice"; continue }; $seen[$id] = 1
                [void]$list.Add([ordered]@{ id = $id; check = (Get-Val $tU $r $cC); row = $where; source = (Get-Val $tU $r $cSrc) })
                [void]$out.Add([pscustomobject]([ordered]@{ sheet_row = $where; rule = $id; check = (Get-Val $tU $r $cC); source = (Get-Val $tU $r $cSrc) }))
            }
            $spec['rules'] = [object[]]$list.ToArray(); $rows['Level_rules'] = $out
        }
    }
    if ($tS) {
        $hdr = Find-Header $tS @('level', 'size')
        if (-not $hdr) { Add-Problem 'error' $tS.Name "header row with 'Level' and 'Size' not found" }
        else {
            $cId = Get-Col $hdr @('level'); $cSize = Get-Col $hdr @('size'); $cSrc = Get-Col $hdr @('source')
            $list = New-Object System.Collections.ArrayList; $out = New-Object System.Collections.ArrayList; $seen = @{}
            for ($r = $hdr.Row + 1; $r -le $tS.MaxRow; $r++) {
                if (Test-HeaderRepeat $tS $hdr $r) { continue }
                $id = Get-Val $tS $r $cId; if ($id -eq '') { continue }
                $where = Get-Where $tS $r $cId; $size = Get-Val $tS $r $cSize
                if ($id -notmatch '^\d+$' -or $size -notmatch '^\d+$') { Add-Problem 'error' $where "Level and Size must be whole numbers, got '$id' and '$size'"; continue }
                if ($seen.ContainsKey($id)) { Add-Problem 'error' $where "level $id listed twice"; continue }; $seen[$id] = 1
                $item = [ordered]@{ id = [int]$id; size = [int]$size; row = $where }
                $src = Get-Val $tS $r $cSrc; if ($src -ne '') { $item['source'] = $src }
                [void]$list.Add($item)
                [void]$out.Add([pscustomobject]([ordered]@{ sheet_row = $where; level = $id; size = $size; source = $src }))
            }
            $spec['levels'] = [object[]]$list.ToArray(); $rows['Level_sizes'] = $out
        }
    }
    # WP-AUTO step 4b-c (SIGNATURE_INDEX 20): saved progress cases (one row each) and level cases (one row per fact)
    $tP = Find-Tab $book 'Saved_progress_cases'; $tC = Find-Tab $book 'Level_cases'
    if ($tP) {
        $hdr = Find-Header $tP @('case', 'leaveby')
        if (-not $hdr) { Add-Problem 'error' $tP.Name "header row with 'Case' and 'Leave by' not found" }
        else {
            $col = @{}; foreach ($k in @('case', 'title', 'level', 'findfossils', 'markx', 'losehearts', 'leaveby', 'awayseconds', 'levelafter', 'heartsafter', 'fossilsafter', 'board', 'gamestart', 'note')) { $col[$k] = Get-Col $hdr @($k) }
            $list = New-Object System.Collections.ArrayList; $out = New-Object System.Collections.ArrayList; $seen = @{}
            for ($r = $hdr.Row + 1; $r -le $tP.MaxRow; $r++) {
                if (Test-HeaderRepeat $tP $hdr $r) { continue }
                $v = @{}; foreach ($k in $col.Keys) { $v[$k] = Get-Val $tP $r $col[$k] }
                if ($v.case -eq '') { if (($v.Values -join '') -ne '') { Add-Problem 'error' (Get-Where $tP $r $col.case) 'row has no Case id' }; continue }
                $where = Get-Where $tP $r $col.case
                $c = ConvertTo-ResumeCase $v $where
                foreach ($p in (Test-ResumeCase $c)) { Add-Problem 'error' $where "case '$($v.case)': $p" }
                if ($seen.ContainsKey($v.case)) { Add-Problem 'error' $where "case '$($v.case)' listed twice"; continue }; $seen[$v.case] = 1
                [void]$list.Add($c)
                [void]$out.Add([pscustomobject]([ordered]@{ sheet_row = $where; case = $v.case; title = $v.title; level = $v.level; find_fossils = $v.findfossils; mark_x = $v.markx; lose_hearts = $v.losehearts; leave_by = $v.leaveby
                    away_seconds = $v.awayseconds; level_after = $v.levelafter; hearts_after = $v.heartsafter; fossils_after = $v.fossilsafter; board = $v.board; game_start = $v.gamestart; note = $v.note }))
            }
            $spec['resumeCases'] = [object[]]$list.ToArray(); $rows['Saved_progress_cases'] = $out
        }
    }
    if ($tC) {
        $hdr = Find-Header $tC @('case', 'when', 'check', 'expected')
        if (-not $hdr) { Add-Problem 'error' $tC.Name "header row with 'Case', 'When', 'Check' and 'Expected' not found" }
        else {
            $cId = Get-Col $hdr @('case'); $cT = Get-Col $hdr @('title'); $cL = Get-Col $hdr @('level'); $cW = Get-Col $hdr @('when'); $cK = Get-Col $hdr @('check'); $cE = Get-Col $hdr @('expected'); $cN = Get-Col $hdr @('note')
            $words = Get-LevelFactWords $Game
            if ($null -eq $words) { Add-Problem 'warning' $tC.Name "the game map has no levelFacts: the Check words are not checked" }
            $cases = [ordered]@{}; $out = New-Object System.Collections.ArrayList; $cur = ''
            for ($r = $hdr.Row + 1; $r -le $tC.MaxRow; $r++) {
                if (Test-HeaderRepeat $tC $hdr $r) { continue }
                $id = Get-Val $tC $r $cId; $when = (Get-Val $tC $r $cW).ToLowerInvariant(); $chk = (Get-Val $tC $r $cK).ToLowerInvariant(); $exp = Get-Val $tC $r $cE
                if (($id + $when + $chk + $exp + (Get-Val $tC $r $cL)) -eq '') { continue }
                if ($id -ne '') {
                    $cur = $id
                    if ($cases.Contains($id)) { Add-Problem 'error' (Get-Where $tC $r $cId) "case '$id' is split: keep its rows together"; continue }
                    $lv = Get-Val $tC $r $cL
                    $cases[$id] = [ordered]@{ id = $id; title = (Get-Val $tC $r $cT); level = $(if ($lv -match '^\d+$') { [int]$lv } else { 0 }); checks = (New-Object System.Collections.ArrayList); row = (Get-Where $tC $r $cId) }
                    foreach ($p in (Test-LevelCaseHead $id (Get-Val $tC $r $cT) $lv)) { Add-Problem 'error' (Get-Where $tC $r $cId) "case '$id': $p" }
                }
                if ($cur -eq '') { Add-Problem 'error' (Get-Where $tC $r $cId) 'row has no Case id (put it on the first row of the case)'; continue }
                $where = Get-Where $tC $r $cK
                foreach ($p in (Test-LevelCaseCheck $when $chk $exp $words)) { Add-Problem 'error' $where "case '$cur': $p" }
                [void]$cases[$cur].checks.Add([ordered]@{ when = $when; check = $chk; expected = $exp; note = (Get-Val $tC $r $cN); row = $where })
                [void]$out.Add([pscustomobject]([ordered]@{ sheet_row = $where; case = $id; title = (Get-Val $tC $r $cT); level = (Get-Val $tC $r $cL); when = $when; check = $chk; expected = $exp; note = (Get-Val $tC $r $cN) }))
            }
            $spec['levelCases'] = [object[]]@(foreach ($k in $cases.Keys) { $x = $cases[$k]; $x.checks = [object[]]$x.checks.ToArray(); if ($x.checks.Count -eq 0) { Add-Problem 'error' $x.row "case '$k' has no check" }; $x })
            $rows['Level_cases'] = $out
        }
    }
    # WP-AUTO step 4b-e (SIGNATURE_INDEX 22): game rules, one row each, judged in a Live Check watching Game rules
    $tG = Find-Tab $book 'Game_rules'
    if ($tG) {
        $hdr = Find-Header $tG @('rule', 'feature', 'when', 'change')
        if (-not $hdr) { Add-Problem 'error' $tG.Name "header row with 'Rule', 'Feature', 'When' and 'Change' not found" }
        else {
            $col = @{}; foreach ($k in @('rule', 'feature', 'when', 'change', 'readings', 'wait', 'topic', 'note')) { $col[$k] = Get-Col $hdr @($k) }
            $words = Get-GameRuleWords $Game
            if ($null -eq $words) { Add-Problem 'warning' $tG.Name "the game map has no displays or happenings: the Feature and When words are not checked" }
            $list = New-Object System.Collections.ArrayList; $out = New-Object System.Collections.ArrayList; $seen = @{}
            for ($r = $hdr.Row + 1; $r -le $tG.MaxRow; $r++) {
                if (Test-HeaderRepeat $tG $hdr $r) { continue }
                $v = @{}; foreach ($k in $col.Keys) { $v[$k] = Get-Val $tG $r $col[$k] }
                if ($v.rule -eq '') { if (($v.Values -join '') -ne '') { Add-Problem 'error' (Get-Where $tG $r $col.rule) 'row has no Rule id' }; continue }
                $where = Get-Where $tG $r $col.rule
                $g = ConvertTo-GameRule $v $where
                foreach ($p in (Test-GameRule $g $words)) { Add-Problem 'error' $where "rule '$($v.rule)': $p" }
                if ($seen.ContainsKey($v.rule)) { Add-Problem 'error' $where "rule '$($v.rule)' listed twice"; continue }; $seen[$v.rule] = 1
                [void]$list.Add($g)
                [void]$out.Add([pscustomobject]([ordered]@{ sheet_row = $where; rule = $v.rule; feature = $v.feature; when = $v.when; change = $v.change; readings = $v.readings; wait = $v.wait; topic = $v.topic; note = $v.note }))
            }
            $spec['gameRules'] = [object[]]$list.ToArray(); $rows['Game_rules'] = $out
        }
    }
    return @{ Spec = $spec; Rows = $rows }
}

# ---------------------------------------------------------------- WP-AUTO step 4b-c: the cases' own checks (the sheet and the QA Tool)
$script:ResumeLeave = @('home', 'app', 'close')
$script:LevelCaseWhen = @('opened', 'won', 'home after win', 'reward claimed')
# The words a Level case may check (the game map's levelFacts): word -> @{ popup; claim }. $null when the map has none.
function Get-LevelFactWords([string]$Game) {
    $dir = Join-Path $script:SpecRepo 'Automation\Projects'
    foreach ($d in @(Get-ChildItem $dir -Directory -ErrorAction SilentlyContinue)) {
        if ($Game -and $d.Name -ne $Game) { continue }
        $p = Join-Path $d.FullName 'game_map.json'; if (-not (Test-Path $p)) { continue }
        $facts = Get-JsonList (Read-Spec $p) 'levelFacts'
        if ($facts.Count -eq 0) { return $null }
        $out = [ordered]@{}
        foreach ($f in $facts) { $out[([string](Get-JsonText $f 'word')).ToLowerInvariant()] = @{ popup = ((Get-JsonText $f 'screen') -ne ''); claim = ((Get-JsonText $f 'claim') -ne '') } }
        return $out
    }
    return $null
}
# A sheet row (or the QA Tool form: the same keys) -> a resumeCases item. Empty numbers stay null (= as before leaving).
function ConvertTo-ResumeCase($v, [string]$where) {
    function Num($s) { $s = "$s".Trim(); if ($s -match '^\d+$') { return [int]$s }; if ($s -eq '') { return $null }; return $s }
    $lv = "$($v.level)".Trim(); if ($lv -eq '' -or $lv -ieq 'n') { $lv = 'N' }
    $leave = "$($v.leaveby)".Trim().ToLowerInvariant(); $board = "$($v.board)".Trim().ToLowerInvariant(); $gs = "$($v.gamestart)".Trim().ToLowerInvariant()
    if ($board -eq '') { $board = 'as before' }; if ($gs -eq '') { $gs = 'not sent' }
    $c = [ordered]@{ id = "$($v.case)".Trim(); title = "$($v.title)".Trim(); level = $lv; fossils = (Num $v.findfossils); marks = (Num $v.markx); hearts = (Num $v.losehearts); leave = $leave
        awaySec = (Num $v.awayseconds); levelAfter = (Num $v.levelafter); heartsAfter = (Num $v.heartsafter); fossilsAfter = (Num $v.fossilsafter); board = $board; gameStart = $gs; note = "$($v.note)".Trim() }
    foreach ($k in @('fossils', 'marks', 'hearts')) { if ($null -eq $c[$k]) { $c[$k] = 0 } }
    if ($where) { $c['row'] = $where }
    return $c
}
# What is wrong with a saved progress case, in plain words (empty = fine).
function Test-ResumeCase($c) {
    $p = @()
    if ($c.id -notmatch '^[A-Za-z][A-Za-z0-9_-]{0,39}$') { $p += "the id '$($c.id)' must start with a letter: letters, digits, - or _, up to 40 (e.g. R1-close)" }
    if ($c.title -eq '') { $p += 'give the case a name (Title)' }
    if ("$($c.level)" -notmatch '^(N|[1-9]\d*)$') { $p += "Level must be N or a level number, got '$($c.level)'" }
    foreach ($k in @(@('fossils', 'Find fossils'), @('marks', 'Mark X'), @('hearts', 'Lose hearts'))) { if ($c[$k[0]] -isnot [int]) { $p += "$($k[1]) must be a whole number (0 or more), got '$($c[$k[0]])'" } }
    if ($c.leave -notin $script:ResumeLeave) { $p += "Leave by must be home (Back to Home), app (leave the app and come back) or close (close the game and open it again), got '$($c.leave)'" }
    if ($null -ne $c.awaySec -and ($c.awaySec -isnot [int] -or $c.awaySec -lt 1 -or $c.awaySec -gt 120)) { $p += "Away seconds must be 1 to 120, or empty, got '$($c.awaySec)'" }
    foreach ($k in @(@('levelAfter', 'Level after'), @('heartsAfter', 'Hearts after'), @('fossilsAfter', 'Fossils after'))) { if ($null -ne $c[$k[0]] -and $c[$k[0]] -isnot [int]) { $p += "$($k[1]) must be a whole number, or empty (= as before leaving), got '$($c[$k[0]])'" } }
    if ($c.board -notin @('as before', 'any')) { $p += "Board must be 'as before' or 'any', got '$($c.board)'" }
    if ($c.gameStart -notin @('not sent', 'sent')) { $p += "game_start must be 'not sent' or 'sent', got '$($c.gameStart)'" }
    return , $p
}
function Test-LevelCaseHead([string]$id, [string]$title, [string]$level) {
    $p = @()
    if ($id -notmatch '^[A-Za-z][A-Za-z0-9_-]{0,39}$') { $p += "the id '$id' must start with a letter: letters, digits, - or _, up to 40 (e.g. L12-size)" }
    if ($title.Trim() -eq '') { $p += 'give the case a name (Title, on its first row)' }
    if ($level -notmatch '^[1-9]\d*$') { $p += "Level must be a level number (on its first row), got '$level'" }
    return , $p
}
# One fact of a level case: when, the word checked (the game map's levelFacts) and the expected value.
function Test-LevelCaseCheck([string]$when, [string]$check, [string]$expected, $words) {
    $p = @(); $expected = $expected.Trim()
    if ($when -notin $script:LevelCaseWhen) { $p += "When must be one of: $($script:LevelCaseWhen -join ', '); got '$when'" }
    $w = $null
    if ($check -eq '') { $p += 'Check is empty' }
    elseif ($null -ne $words) { if ($words.Contains($check)) { $w = $words[$check] } else { $p += "'$check' is not a thing the phone can check (one of: $(@($words.Keys) -join ', '))" } }
    if ($expected -eq '') { $p += "type the expected value for '$check'" }
    elseif ($w -and $w.popup) { if ($expected -notin @('shows', 'not shown')) { $p += "'$check' is a popup: Expected must be shows or not shown, got '$expected'" } }
    elseif ($expected -in @('shows', 'not shown')) { if ($w) { $p +="'$check' is a number, not a popup: shows / not shown don't fit" } }
    elseif ($expected -notmatch '^[+-]\d+$' -and -not (Test-RuleSyntax $expected)) { $p += "the expected value '$expected' can't be read (e.g. =6, in:5|6, range:1..3, +1)" }
    if ($when -eq 'reward claimed' -and $null -ne $words -and -not @($words.Values | Where-Object { $_.claim }).Count) { $p += 'this game has no reward popup to claim (the game map names none)' }
    return , $p
}

# ---------------------------------------------------------------- WP-AUTO step 4b-e: game rules (the sheet and the QA Tool)
$script:GameRuleReadings = @('screen', 'save', 'stored', 'event')
# What a rule may name, from the game map: features (by id or name, lower case) -> @{ id; name; screen; save; stored; event }
# and whens (happening words, lower case -> as written). $null when the map has no displays.
function Get-GameRuleWords([string]$Game) {
    $dir = Join-Path $script:SpecRepo 'Automation\Projects'
    foreach ($d in @(Get-ChildItem $dir -Directory -ErrorAction SilentlyContinue)) {
        if ($Game -and $d.Name -ne $Game) { continue }
        $p = Join-Path $d.FullName 'game_map.json'; if (-not (Test-Path $p)) { continue }
        $map = Read-Spec $p
        $displays = Get-JsonList $map 'displays'
        if ($displays.Count -eq 0) { return $null }
        $roots = @(foreach ($s in (Get-JsonList $map 'stored')) { [string](Get-JsonText $s 'root') })
        $paths = @{}; foreach ($s in (Get-JsonList $map 'state')) { $paths[[string](Get-JsonText $s 'key')] = [string](Get-JsonText $s 'path') }
        $byId = [ordered]@{}
        foreach ($x in $displays) {
            $id = ([string](Get-JsonText $x 'feature')).ToLowerInvariant(); if ($id -eq '') { continue }
            if (-not $byId.Contains($id)) { $byId[$id] = @{ id = $id; name = [string](Get-JsonText $x 'name'); screen = $false; save = $false; stored = $false; event = $false } }
            $f = $byId[$id]
            if ((Get-JsonText $x 'kind') -ne 'none') { $f.screen = $true }
            $save = [string](Get-JsonText $x 'save'); $pref = [string](Get-JsonText $x 'pref')
            if ($save -ne '' -or $pref -ne '') { $f.save = $true }
            if ($pref -ne '') { $f.stored = $true }
            if ($save -ne '' -and $paths.ContainsKey($save)) { foreach ($r in $roots) { if ($r -ne '' -and $paths[$save].StartsWith($r + '.')) { $f.stored = $true } } }
            if ($null -ne (Get-JsonProp $x 'event')) { $f.event = $true }
        }
        $features = [ordered]@{}
        foreach ($f in $byId.Values) { $features[$f.id] = $f; if ($f.name -ne '') { $features[$f.name.ToLowerInvariant()] = $f } }
        $whens = [ordered]@{}; foreach ($h in (Get-JsonList $map 'happenings')) { $w = [string](Get-JsonText $h 'word'); if ($w -ne '') { $whens[$w.ToLowerInvariant()] = $w } }
        return @{ features = $features; whens = $whens }
    }
    return $null
}
# A sheet row (or the QA Tool form: the same keys) -> a gameRules item. Wait empty = null (the phone uses 1 second).
function ConvertTo-GameRule($v, [string]$where) {
    $w = "$($v.wait)".Trim(); $wait = $null
    if ($w -ne '') { $d = 0.0; if ([double]::TryParse($w, [System.Globalization.NumberStyles]::Float, [System.Globalization.CultureInfo]::InvariantCulture, [ref]$d)) { $wait = $d } else { $wait = $w } }
    $readings = (@("$($v.readings)".ToLowerInvariant() -split '[;,]' | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' }) -join ', ')
    $g = [ordered]@{ id = "$($v.rule)".Trim(); feature = "$($v.feature)".Trim(); when = "$($v.when)".Trim(); change = "$($v.change)".Trim(); readings = $readings; waitSec = $wait; topic = "$($v.topic)".Trim(); note = "$($v.note)".Trim() }
    if ($where) { $g['row'] = $where }
    return $g
}
# What is wrong with a game rule, in plain words (empty = fine).
function Test-GameRule($g, $words) {
    $p = @()
    if ($g.id -notmatch '^[A-Za-z][A-Za-z0-9_-]{0,39}$') { $p += "the id '$($g.id)' must start with a letter: letters, digits, - or _, up to 40 (e.g. GR-01)" }
    $feats = @("$($g.feature)" -split '[;,]' | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })
    if ($feats.Count -eq 0) { $p += 'Feature is empty (e.g. Hint, or Hint; Magnifier)' }
    $known = @()
    foreach ($f in $feats) {
        if ($null -eq $words) { continue }
        if ($words.features.Contains($f.ToLowerInvariant())) { $known += $words.features[$f.ToLowerInvariant()] }
        else { $p += "'$f' is not a feature the phone can read (one of: $(@($words.features.Values | ForEach-Object { $_.name } | Select-Object -Unique) -join ', '))" }
    }
    if ($g.when -eq '') { $p += 'When is empty' }
    elseif ($null -ne $words -and -not $words.whens.Contains($g.when.ToLowerInvariant())) { $p += "When '$($g.when)' is not something the phone notices (one of: $(@($words.whens.Values) -join ', '))" }
    $c = "$($g.change)"
    if ($c -eq '') { $p += 'Change is empty (e.g. -1, +1, =2, same, flips)' }
    elseif ($c -match '^[+-]\s*\d+$' -or $c -in @('same', 'flips')) { }
    elseif ($c -match '^\+\s*(\D.*)$') {
        $ref = $Matches[1].Trim().ToLowerInvariant()
        if ($null -ne $words -and -not ($words.features.Contains($ref) -and $words.features[$ref].screen)) { $p += "Change '$c': '$($Matches[1].Trim())' is not a feature shown on a screen" }
    }
    elseif (-not (Test-RuleSyntax $c)) { $p += "Change '$c' can't be read (e.g. -1, +1, =2, same, flips, +Chapter reward hint, range:0..3)" }
    foreach ($r in @("$($g.readings)" -split '[;,]' | ForEach-Object { $_.Trim() } | Where-Object { $_ -ne '' })) {
        if ($r -notin $script:GameRuleReadings) { $p += "Readings: '$r' is not one of $($script:GameRuleReadings -join ', ')"; continue }
        foreach ($f in $known) { if (-not $f[$r]) { $p += "$($f.name) has no '$r' reading (it has: $(@($script:GameRuleReadings | Where-Object { $f[$_] }) -join ', '))" } }
    }
    if ($null -ne $g.waitSec -and ($g.waitSec -isnot [double] -or $g.waitSec -lt 0.25 -or $g.waitSec -gt 3600)) { $p += "Wait must be seconds from 0.25 to 3600, or empty (= 1), got '$($g.waitSec)'" }
    return , $p
}

# WP-AUTO step 4b-a (D-076): the run's own settings. Tab Test_settings: one row per setting (Setting = the key, Value,
# What it does); an empty Value = the tool's default. Tab Tests_off: the tests a run skips (a test id, a template id such
# as TRK-TC for all its cases, or a set id such as LVL for Run all).
$script:TestSettingKeys = [ordered]@{
    levelsFrom   = @{ min = 1; max = 9999; what = 'Every level: the first level a run plays (empty = the first of your Levels list)' }
    levelsTo     = @{ min = 1; max = 9999; what = 'Every level: the last level a run plays (empty = the last of your Levels list)' }
    awaySec      = @{ min = 1; max = 120; what = 'Seconds the app stays away when a test leaves it (empty = 5)' }
    levelOpenSec = @{ min = 3; max = 300; what = 'Seconds to wait for a level to open (empty = 15)' }
    winPopupSec  = @{ min = 3; max = 300; what = 'Seconds to wait for the win popup (empty = 15)' }
    stepEventSec = @{ min = 3; max = 300; what = 'Seconds to wait for the event a step expects (empty = 15)' }
}
function Import-TestSettingsTabs($book) {
    $tS = Find-Tab $book 'Test_settings'; $tO = Find-Tab $book 'Tests_off'
    if (-not ($tS -or $tO)) { return $null }
    $spec = [ordered]@{}; $rows = [ordered]@{}
    $set = [ordered]@{}; foreach ($k in $script:TestSettingKeys.Keys) { $set[$k] = $null }
    if ($tS) {
        $hdr = Find-Header $tS @('setting', 'value')
        if (-not $hdr) { Add-Problem 'error' $tS.Name "header row with 'Setting' and 'Value' not found" }
        else {
            $cK = Get-Col $hdr @('setting'); $cV = Get-Col $hdr @('value')
            $out = New-Object System.Collections.ArrayList; $seen = @{}
            for ($r = $hdr.Row + 1; $r -le $tS.MaxRow; $r++) {
                if (Test-HeaderRepeat $tS $hdr $r) { continue }
                $k = Get-Val $tS $r $cK; $v = Get-Val $tS $r $cV
                if ($k -eq '') { continue }
                $where = Get-Where $tS $r $cK
                if (-not $script:TestSettingKeys.Contains($k)) { Add-Problem 'error' $where "unknown setting '$k' (known: $($script:TestSettingKeys.Keys -join ', '))"; continue }
                if ($seen.ContainsKey($k)) { Add-Problem 'error' $where "setting '$k' listed twice"; continue }; $seen[$k] = 1
                $lim = $script:TestSettingKeys[$k]
                if ($v -ne '') {
                    if ($v -notmatch '^\d+$') { Add-Problem 'error' $where "$k must be a whole number or empty, got '$v'"; continue }
                    if ([int]$v -lt $lim.min -or [int]$v -gt $lim.max) { Add-Problem 'error' $where "$k must be between $($lim.min) and $($lim.max), got $v"; continue }
                    $set[$k] = [int]$v
                }
                [void]$out.Add([pscustomobject]([ordered]@{ sheet_row = $where; setting = $k; value = $v }))
            }
            if ($null -ne $set.levelsFrom -and $null -ne $set.levelsTo -and $set.levelsFrom -gt $set.levelsTo) { Add-Problem 'error' $tS.Name "levelsFrom ($($set.levelsFrom)) is after levelsTo ($($set.levelsTo))" }
            $rows['Test_settings'] = $out
        }
    }
    $spec['settings'] = $set
    $list = New-Object System.Collections.ArrayList
    if ($tO) {
        $hdr = Find-Header $tO @('test')
        if (-not $hdr) { Add-Problem 'error' $tO.Name "header row with 'Test' not found" }
        else {
            $cT = Get-Col $hdr @('test'); $cN = Get-Col $hdr @('name', 'title'); $cNote = Get-Col $hdr @('note'); $cSrc = Get-Col $hdr @('source')
            $out = New-Object System.Collections.ArrayList; $seen = @{}
            for ($r = $hdr.Row + 1; $r -le $tO.MaxRow; $r++) {
                if (Test-HeaderRepeat $tO $hdr $r) { continue }
                $id = Get-Val $tO $r $cT; if ($id -eq '') { continue }
                $where = Get-Where $tO $r $cT
                if ($id -notmatch '^[A-Z][A-Z0-9]*(-[A-Za-z0-9_.]+)*$') { Add-Problem 'error' $where "'$id' is not a test, template or set id (e.g. TRK-TC-S6-booster, TRK-TC, LVL)"; continue }
                if ($id -match '-9\d\d$') { Add-Problem 'error' $where "$id is a self-check: it can't be switched off"; continue }
                if ($seen.ContainsKey($id)) { Add-Problem 'warning' $where "$id listed twice; the extra row is skipped"; continue }; $seen[$id] = 1
                $item = [ordered]@{ test = $id; title = (Get-Val $tO $r $cN); note = (Get-Val $tO $r $cNote); source = (Get-Val $tO $r $cSrc); row = $where }
                [void]$list.Add($item)
                [void]$out.Add([pscustomobject]([ordered]@{ sheet_row = $where; test = $id; name = $item.title; note = $item.note; source = $item.source }))
            }
            $rows['Tests_off'] = $out
        }
    }
    $spec['off'] = [object[]]$list.ToArray()
    return @{ Spec = $spec; Rows = $rows }
}

# Every spec found in a workbook, as ConvertFrom-Json would read it from a file (so read and imported specs compare
# the same way). Rows = the normalized review rows per tab (Configs/Source/<Tab>.csv).
function Import-SpecBook($book, [string]$Game, [string]$Label, [string]$TrackingTab = 'Tracking_event', [string]$ScenarioTab = 'Tracking_scenarios', [string]$UnlockTab = 'Unlock_flow') {
    $meta = [ordered]@{ schema = 'qa-spec/1.0'; game = $Game; source = $Label; importedAt = (Get-Date).ToUniversalTime().ToString('o'); tool = 'QA-Kit/tools/Import-Specs.ps1' }
    $tTab = Find-Tab $book $TrackingTab; $sTab = Find-Tab $book $ScenarioTab; $uTab = Find-Tab $book $UnlockTab
    $tracking = $null; $scen = $null; $unl = $null
    if ($tTab) { $tracking = Import-TrackingEvents $tTab }
    if ($sTab) { $scen = Import-Scenarios $sTab }
    if ($uTab) { $unl = Import-Unlocks $uTab }
    # cross-check: scenario expectations must reference known events/params
    if ($tracking -and $scen) {
        foreach ($s in $scen.Scenarios) { foreach ($st in $s.steps) { foreach ($x in $st.expects) {
            $e = $tracking.Events | Where-Object { $_.name -eq $x.event }
            if (-not $e) { Add-Problem 'warning' $x.row "scenario $($s.id) step $($st.step): event '$($x.event)' is not in $TrackingTab" }
            elseif ($x.param -and -not ($e.params | Where-Object { $_.name -eq $x.param })) { Add-Problem 'warning' $x.row "scenario $($s.id) step $($st.step): param '$($x.event).$($x.param)' is not in $TrackingTab" }
        } } }
    }
    $specs = [ordered]@{}; $rows = [ordered]@{}
    function New-MetaCopy([string]$spec) { $o = [ordered]@{}; foreach ($k in $meta.Keys) { $o[$k] = $meta[$k] }; $o['spec'] = $spec; return $o }
    if ($tracking -or $scen) {
        $plan = New-MetaCopy 'tracking_plan'
        $plan['events'] = $(if ($tracking) { $tracking.Events } else { [object[]]@() })
        $plan['scenarios'] = $(if ($scen) { $scen.Scenarios } else { [object[]]@() })
        $specs['tracking_plan'] = $plan
        if ($tracking) { $rows[$TrackingTab] = $tracking.Rows }
        if ($scen) { $rows[$ScenarioTab] = $scen.Rows }
    }
    if ($unl) { $u = New-MetaCopy 'unlock_flow'; $u['unlocks'] = $unl.Unlocks; $specs['unlock_flow'] = $u; $rows[$UnlockTab] = $unl.Rows }
    foreach ($pair in @(@('iap_spec', (Import-IapTabs $book)), @('level_spec', (Import-LevelTabs $book $Game)), @('test_settings', (Import-TestSettingsTabs $book)))) {
        if (-not $pair[1]) { continue }
        $s = New-MetaCopy $pair[0]; foreach ($k in $pair[1].Spec.Keys) { $s[$k] = $pair[1].Spec[$k] }
        $specs[$pair[0]] = $s
        foreach ($k in $pair[1].Rows.Keys) { $rows[$k] = $pair[1].Rows[$k] }
    }
    $norm = [ordered]@{}
    foreach ($k in $specs.Keys) { $norm[$k] = ConvertFrom-SpecJsonText (ConvertTo-SpecJson $specs[$k] -Compact) }
    return @{ Specs = $norm; Rows = $rows }
}

# ================================================================ WP-SYNC: JSON text, content and fingerprint
$script:Inv = [Globalization.CultureInfo]::InvariantCulture
function ConvertTo-JsonString([string]$s) {
    $t = $s.Replace('\', '\\').Replace('"', '\"').Replace("`r", '\r').Replace("`n", '\n').Replace("`t", '\t')
    $t = [regex]::Replace($t, '[\x00-\x1f]', [Text.RegularExpressions.MatchEvaluator] { param($m) '\u{0:x4}' -f [int][char]$m.Value })
    return '"' + $t + '"'
}
function Test-JsonObject($v) { return (($v -is [Collections.IDictionary]) -or ($v -is [Management.Automation.PSCustomObject])) }
function Test-JsonArray($v) { return (($null -ne $v) -and -not (Test-JsonObject $v) -and ($v -is [Collections.IEnumerable]) -and -not ($v -is [string])) }
function ConvertTo-JsonScalar($v) {
    if ($null -eq $v) { return 'null' }
    if ($v -is [string]) { return (ConvertTo-JsonString $v) }
    if ($v -is [bool]) { if ($v) { return 'true' } else { return 'false' } }
    if ($v -is [double] -or $v -is [single]) { return $v.ToString('R', $script:Inv) }
    if ($v -is [int] -or $v -is [long] -or $v -is [decimal] -or $v -is [int16] -or $v -is [byte]) { return ([decimal]$v).ToString($script:Inv) }
    return (ConvertTo-JsonString ([string]$v))
}
# Stable text for a spec: 2-space indent, key order kept; an object or array holding only scalars goes on one line
# when it fits in 120 characters. -Compact: no whitespace (used for the fingerprint).
function ConvertTo-SpecJson($v, [int]$Level = 0, [switch]$Compact) {
    $isObj = Test-JsonObject $v; $isArr = Test-JsonArray $v
    if (-not $isObj -and -not $isArr) { return (ConvertTo-JsonScalar $v) }
    $keys = New-Object System.Collections.ArrayList; $vals = New-Object System.Collections.ArrayList
    if ($v -is [Collections.IDictionary]) { foreach ($k in @($v.Keys)) { [void]$keys.Add([string]$k); [void]$vals.Add($v[$k]) } }
    elseif ($isObj) { foreach ($p in $v.PSObject.Properties) { [void]$keys.Add($p.Name); [void]$vals.Add($p.Value) } }
    else { foreach ($x in $v) { [void]$vals.Add($x) } }
    $open = if ($isObj) { '{' } else { '[' }; $close = if ($isObj) { '}' } else { ']' }
    if ($vals.Count -eq 0) { return $open + $close }
    $parts = New-Object System.Collections.ArrayList; $flat = $true
    for ($i = 0; $i -lt $vals.Count; $i++) {
        $child = $vals[$i]
        if ((Test-JsonObject $child) -or (Test-JsonArray $child)) { $flat = $false }
        $text = ConvertTo-SpecJson $child ($Level + 1) -Compact:$Compact
        if ($isObj) { $text = (ConvertTo-JsonString $keys[$i]) + $(if ($Compact) { ':' } else { ': ' }) + $text }
        [void]$parts.Add($text)
    }
    if ($Compact) { return $open + ($parts -join ',') + $close }
    if ($flat) { $line = $open + ' ' + ($parts -join ', ') + ' ' + $close; if (($Level * 2 + $line.Length) -le 120) { return $line } }
    $pad = '  ' * ($Level + 1)
    return $open + "`n" + $pad + ($parts -join (",`n" + $pad)) + "`n" + ('  ' * $Level) + $close
}
function ConvertFrom-SpecJsonText([string]$text) { return ($text | ConvertFrom-Json) }
function Read-Spec([string]$path) { return (ConvertFrom-SpecJsonText ([IO.File]::ReadAllText($path, [Text.Encoding]::UTF8))) }
function Write-Spec($doc, [string]$path) { [IO.File]::WriteAllText($path, (ConvertTo-SpecJson $doc) + "`n", (New-Object Text.UTF8Encoding($false))) }

# A property of a parsed object or a dictionary; arrays come back as arrays (never unrolled).
function Get-JsonProp($o, [string]$name) {
    if ($null -eq $o) { return $null }
    $val = $null
    if ($o -is [Collections.IDictionary]) { if ($o.Contains($name)) { $val = $o[$name] } }
    elseif ($o.PSObject) { $p = $o.PSObject.Properties[$name]; if ($p) { $val = $p.Value } }
    if (Test-JsonArray $val) { return , $val }
    return $val
}
function Get-JsonText($o, [string]$name) { $v = Get-JsonProp $o $name; if ($null -eq $v) { return '' }; return [string]$v }
function Get-JsonList($o, [string]$name) { $v = Get-JsonProp $o $name; if ($null -eq $v) { return , @() }; return , @($v) }
function Get-JsonNames($o) {
    if ($null -eq $o) { return , [string[]]@() }
    if ($o -is [Collections.IDictionary]) { return , [string[]]@($o.Keys) }
    return , [string[]]@($o.PSObject.Properties | ForEach-Object { $_.Name })
}

# Bookkeeping left out of the content (SIGNATURE_INDEX section 5.2).
$script:TopBookkeeping = @('schema', 'game', 'source', 'importedAt', 'tool', 'version', 'revision', 'editedBy', 'editedUtc', 'contentSha', 'baseSha', 'baseRevision', 'sync')
$script:MetaFields = @('row', 'ruleOrigin', 'examples', 'possibleValue')
function Test-JsonEmpty($c) {
    if ($null -eq $c) { return $true }
    if ($c -is [string]) { return ($c -eq '') }
    if ($c -is [Collections.IDictionary]) { return ($c.Count -eq 0) }
    if ($c -is [array]) { return ($c.Count -eq 0) }
    return $false
}
function Get-SpecContentNode($v, [bool]$Top = $false) {
    if (Test-JsonObject $v) {
        $sorted = [string[]](Get-JsonNames $v); [Array]::Sort($sorted, [StringComparer]::Ordinal)
        $o = [ordered]@{}
        foreach ($k in $sorted) {
            if ($Top -and $script:TopBookkeeping -ccontains $k) { continue }
            if ($script:MetaFields -ccontains $k) { continue }
            $c = Get-SpecContentNode (Get-JsonProp $v $k)
            if (-not (Test-JsonEmpty $c)) { $o[$k] = $c }
        }
        return $o
    }
    if (Test-JsonArray $v) {
        $list = New-Object System.Collections.ArrayList
        foreach ($x in $v) { $c = Get-SpecContentNode $x; if (-not (Test-JsonEmpty $c)) { [void]$list.Add($c) } }
        return , $list.ToArray()
    }
    return $v
}
function Get-SpecContentText($spec) { return (ConvertTo-SpecJson (Get-SpecContentNode $spec $true) -Compact) }
function Get-SpecSha($spec) {
    $bytes = [Text.Encoding]::UTF8.GetBytes((Get-SpecContentText $spec))
    $h = [Security.Cryptography.SHA256]::Create()
    try { $hash = $h.ComputeHash($bytes) } finally { $h.Dispose() }
    return (-join ($hash[0..7] | ForEach-Object { $_.ToString('x2') }))
}

# The file as the tools write it: bookkeeping first in a fixed order, then the spec's own fields in its order.
# $Stamp overrides header fields; contentSha is always recomputed. -Device keeps baseSha (a device copy).
$script:HeadFields = @('schema', 'game', 'spec', 'source', 'importedAt', 'tool', 'revision', 'editedBy', 'editedUtc', 'contentSha', 'baseSha', 'baseRevision', 'sync')
function New-SpecDocument($spec, [hashtable]$Stamp = @{}, [switch]$Device) {
    $o = [ordered]@{}
    foreach ($h in $script:HeadFields) {
        if (($h -eq 'baseSha' -or $h -eq 'baseRevision') -and -not $Device) { continue }
        if ($h -eq 'contentSha') { $o[$h] = ''; continue }
        $val = if ($Stamp.ContainsKey($h)) { $Stamp[$h] } else { Get-JsonProp $spec $h }
        if ($null -ne $val -and -not ($val -is [string] -and $val -eq '')) { $o[$h] = $val }
    }
    foreach ($n in (Get-JsonNames $spec)) { if ($script:HeadFields -cnotcontains $n) { $o[$n] = Get-JsonProp $spec $n } }
    $o['contentSha'] = Get-SpecSha $o
    return $o
}
function New-SyncStamp([string]$Csv, [string]$CsvSha) { return [ordered]@{ csv = $Csv; csvSha = $CsvSha } }

# ================================================================ WP-SYNC: decision and row diff
# same | take-left (only left changed since base) | take-right | conflict (both changed, or base unknown)
function Get-SyncDecision([string]$Base, [string]$Left, [string]$Right) {
    if ($Left -eq $Right) { return 'same' }
    if ($Base -and $Right -eq $Base) { return 'take-left' }
    if ($Base -and $Left -eq $Base) { return 'take-right' }
    return 'conflict'
}
function Add-SpecFlat($node, [string]$path, $out) {
    if ($node -is [Collections.IDictionary]) {
        foreach ($k in @($node.Keys)) { Add-SpecFlat $node[$k] $(if ($path) { "$path.$k" } else { [string]$k }) $out }
        return
    }
    if ($node -is [array]) {
        $scalars = $true; foreach ($x in $node) { if ($x -is [Collections.IDictionary] -or $x -is [array]) { $scalars = $false } }
        if ($scalars) { $out[$path] = (@(foreach ($x in $node) { [string]$x }) -join ' | '); return }
        $used = @{}
        for ($i = 0; $i -lt $node.Count; $i++) {
            $x = $node[$i]; $label = "#$i"
            if ($x -is [Collections.IDictionary]) {
                if ($x.Contains('event')) { $label = [string]$x['event'] + $(if ($x.Contains('param')) { '.' + $x['param'] } else { '' }) }
                else { foreach ($kf in @('name', 'id', 'feature', 'screen', 'step')) { if ($x.Contains($kf)) { $label = [string]$x[$kf]; break } } }
            }
            if ($used.ContainsKey($label)) { $label = "$label#$i" }; $used[$label] = 1
            Add-SpecFlat $x "$path[$label]" $out
        }
        return
    }
    $out[$path] = [string]$node
}
# The content values that differ between two specs, one line each (for messages), at most $Max lines.
function Compare-SpecRows($A, $B, [string]$NameA, [string]$NameB, [int]$Max = 12) {
    $fa = [ordered]@{}; $fb = [ordered]@{}
    Add-SpecFlat (Get-SpecContentNode $A $true) '' $fa
    Add-SpecFlat (Get-SpecContentNode $B $true) '' $fb
    $lines = New-Object System.Collections.ArrayList
    $all = @($fa.Keys) + @(@($fb.Keys) | Where-Object { -not $fa.Contains($_) })
    foreach ($k in $all) {
        $va = if ($fa.Contains($k)) { '"' + ($fa[$k] -replace "`n", '\n') + '"' } else { '(none)' }
        $vb = if ($fb.Contains($k)) { '"' + ($fb[$k] -replace "`n", '\n') + '"' } else { '(none)' }
        if ($va -cne $vb) { [void]$lines.Add("    $k : $NameA $va | $NameB $vb") }
    }
    if ($lines.Count -gt $Max) { $more = $lines.Count - $Max; $keep = @($lines[0..($Max - 1)]); $keep += "    ... and $more more"; return , [string[]]$keep }
    return , [string[]]@($lines)
}

# ================================================================ WP-SYNC: CSV export (the master back into the tabs)
function ConvertTo-CsvField($s) {
    $t = if ($null -eq $s) { '' } else { [string]$s }
    if ($t -match '[",\r\n]' -or $t -ne $t.Trim()) { return '"' + $t.Replace('"', '""') + '"' }
    return $t
}
function Write-CsvTab([string]$Path, [string[]]$Header, $Rows) {
    $sb = New-Object Text.StringBuilder
    [void]$sb.Append((@(foreach ($h in $Header) { ConvertTo-CsvField $h }) -join ',') + "`n")
    foreach ($row in $Rows) { [void]$sb.Append((@(foreach ($f in $row) { ConvertTo-CsvField $f }) -join ',') + "`n") }
    [IO.File]::WriteAllText($Path, $sb.ToString(), (New-Object Text.UTF8Encoding($false)))
}
# "=gameplay" is written as "gameplay" (the importer adds the "=" back), as the owner writes it.
function Format-SpecCondition($c) {
    $w = Get-JsonProp $c 'when'; $then = Get-JsonText $c 'then'
    if ($then -match '^=(.+)$' -and $Matches[1] -notmatch '^(absent|any|ignore|uuid|json)$|^(in|range|regex):|^[=!]') { $then = $Matches[1] }
    return ('when {0} = {1}, value must be {2}' -f (Get-JsonText $w 'param'), (Get-JsonText $w 'equals'), $then)
}
function Get-SpecTabNames([string]$Name) {
    switch ($Name) {
        'tracking_plan' { return , @('Tracking_event', 'Tracking_scenarios') }
        'unlock_flow' { return , @('Unlock_flow') }
        'iap_spec' { return , @('Iap_products', 'Iap_entry_points', 'Iap_outcomes', 'Iap_ads') }
        'level_spec' { return , @('Level_range', 'Level_rules', 'Level_sizes', 'Saved_progress_cases', 'Level_cases', 'Game_rules') }
        'test_settings' { return , @('Test_settings', 'Tests_off') }
    }
    return , @()
}
# Writes the tabs of one spec as <Tab>.csv into $Folder; returns the files.
function Export-SpecTabs($Spec, [string]$Name, [string]$Folder) {
    New-Item -ItemType Directory -Force $Folder | Out-Null
    $files = New-Object System.Collections.ArrayList
    function Save-Tab([string]$tab, [string[]]$header, $rows) { $f = Join-Path $Folder "$tab.csv"; Write-CsvTab $f $header $rows; [void]$files.Add($f) }
    function If-First([bool]$first, [string]$v) { if ($first) { return $v } else { return '' } }
    switch ($Name) {
        'tracking_plan' {
            $rows = New-Object System.Collections.ArrayList; $n = 0
            foreach ($e in (Get-JsonList $Spec 'events')) {
                $n++; $params = Get-JsonList $e 'params'; $evName = Get-JsonText $e 'name'; $evDesc = Get-JsonText $e 'description'
                # WP-PICK: Tested (No = kept but not tested) on the event's first row; Check By Hand on each row from the code
                $tested = if ((Get-JsonProp $e 'notTested') -eq $true) { 'No' } else { '' }
                $topic = Get-JsonText $e 'topic'
                if ($params.Count -eq 0) { [void]$rows.Add([object[]]@("$n", $evName, $evDesc, '', '', '', '', '', '', '', (Get-JsonText $e 'source'), $tested, $(if ((Get-JsonProp $e 'checkByHand') -eq $true) { 'Yes' } else { '' }), $topic)); continue }
                $first = $true
                foreach ($p in $params) {
                    $pv = Get-JsonText $p 'possibleValue'; $parsed = ConvertTo-QARule $pv
                    $rule = Get-JsonText $p 'rule'; if ($rule -eq '') { $rule = 'any' }
                    $origin = Get-JsonText $p 'ruleOrigin'
                    $expRule = if ($origin -eq 'explicit' -or $origin -eq 'owner' -or $rule -ne $parsed.Rule) { $rule } else { '' }
                    $conds = @(foreach ($c in (Get-JsonList $p 'conditions')) { Format-SpecCondition $c })
                    $pconds = @(foreach ($c in $parsed.Conditions) { Format-SpecCondition $c })
                    $condText = if (($conds -join "`n") -cne ($pconds -join "`n")) { $conds -join '; ' } else { '' }
                    $type = Get-JsonText $p 'type'; if ($type -eq 'long') { $type = 'integer' }
                    $req = if ((Get-JsonProp $p 'required') -eq $true) { 'TRUE' } else { 'FALSE' }
                    [void]$rows.Add([object[]]@((If-First $first "$n"), (If-First $first $evName), (If-First $first $evDesc), (Get-JsonText $p 'name'), (Get-JsonText $p 'description'),
                            $req, $type, $pv, $expRule, $condText, (Get-JsonText $p 'source'), (If-First $first $tested), $(if ((Get-JsonProp $p 'checkByHand') -eq $true) { 'Yes' } else { '' }), (If-First $first $topic)))
                    $first = $false
                }
            }
            Save-Tab 'Tracking_event' @('No. #', 'Event Name', 'Event Description', 'Event Params', 'Event Param Description', 'Required', 'Data Type', 'Param Possible Value', 'Expected Rule', 'Condition', 'Source', 'Tested', 'Check By Hand', 'Topic') $rows
            $rows = New-Object System.Collections.ArrayList
            foreach ($sc in (Get-JsonList $Spec 'scenarios')) {
                $firstSc = $true; $id = Get-JsonText $sc 'id'; $title = Get-JsonText $sc 'title'; $fix = Get-JsonText $sc 'fixture'
                foreach ($st in (Get-JsonList $sc 'steps')) {
                    $firstSt = $true; $step = Get-JsonText $st 'step'; $act = Get-JsonText $st 'action'; $ex = Get-JsonList $st 'expects'
                    if ($ex.Count -eq 0) { [void]$rows.Add([object[]]@((If-First $firstSc $id), (If-First $firstSc $title), $step, $act, (If-First $firstSc $fix), '', '', '', '')); $firstSc = $false; continue }
                    foreach ($x in $ex) {
                        [void]$rows.Add([object[]]@((If-First $firstSc $id), (If-First $firstSc $title), $step, (If-First $firstSt $act), (If-First $firstSc $fix), (Get-JsonText $x 'event'), (Get-JsonText $x 'param'), (Get-JsonText $x 'rule'), (Get-JsonText $x 'note')))
                        $firstSc = $false; $firstSt = $false
                    }
                }
            }
            Save-Tab 'Tracking_scenarios' @('Scenario', 'Title', 'Step', 'Action', 'Fixture', 'Expected Event', 'Param', 'Expected', 'Note') $rows
        }
        'unlock_flow' {
            $rows = New-Object System.Collections.ArrayList
            foreach ($u in (Get-JsonList $Spec 'unlocks')) {
                [void]$rows.Add([object[]]@((Get-JsonText $u 'feature'), (Get-JsonText $u 'unlockLevel'), (Get-JsonText $u 'untilLevel'), (Get-JsonText $u 'before'), (Get-JsonText $u 'after'),
                        (Get-JsonText $u 'lockedLabel'), (Get-JsonText $u 'tutorial'), (Get-JsonText $u 'source'), (Get-JsonText $u 'note')))
            }
            Save-Tab 'Unlock_flow' @('Feature', 'Unlock Level', 'Until Level', 'Before', 'After', 'Locked Label', 'Tutorial', 'Source', 'Note') $rows
        }
        'iap_spec' {
            $rows = New-Object System.Collections.ArrayList
            foreach ($p in (Get-JsonList $Spec 'products')) { [void]$rows.Add([object[]]@((Get-JsonText $p 'id'), (Get-JsonText $p 'type'), (Get-JsonText $p 'payout'), (Get-JsonText $p 'title'), (Get-JsonText $p 'priceRule'), (Get-JsonText $p 'source'))) }
            Save-Tab 'Iap_products' @('Product ID', 'Type', 'Payout', 'Title', 'Price Rule', 'Source') $rows
            $rows = New-Object System.Collections.ArrayList
            foreach ($p in (Get-JsonList $Spec 'entryPoints')) { [void]$rows.Add([object[]]@((Get-JsonText $p 'screen'), (Get-JsonText $p 'path'), (Get-JsonText $p 'product'), (Get-JsonText $p 'reachableByPlayer'), (Get-JsonText $p 'source'), (Get-JsonText $p 'note'))) }
            Save-Tab 'Iap_entry_points' @('Screen', 'Path', 'Product', 'Reachable By Player', 'Source', 'Note') $rows
            $rows = New-Object System.Collections.ArrayList; $oc = Get-JsonProp $Spec 'outcomes'
            foreach ($on in (Get-JsonNames $oc)) {
                $o = Get-JsonProp $oc $on; $fl = Get-JsonProp $o 'flags'
                $flags = @(foreach ($fn in (Get-JsonNames $fl)) { "${fn}: " + (Get-JsonText $fl $fn) }) -join "`n"
                $events = @(foreach ($ev in (Get-JsonList $o 'events')) { [string]$ev }) -join "`n"
                [void]$rows.Add([object[]]@($on, (Get-JsonText $o 'notice'), $flags, $events, (Get-JsonText $o 'source'), (Get-JsonText $o 'note')))
            }
            Save-Tab 'Iap_outcomes' @('Outcome', 'Notice', 'Flags', 'Events', 'Source', 'Note') $rows
            $rows = New-Object System.Collections.ArrayList; $a = Get-JsonProp $Spec 'adsWithRemoveAds'
            if ($a) { [void]$rows.Add([object[]]@((Get-JsonText $a 'interstitial'), (Get-JsonText $a 'banner'), (Get-JsonText $a 'knownIssue'), (Get-JsonText $a 'source'))) }
            Save-Tab 'Iap_ads' @('Interstitial', 'Banner', 'Known Issue', 'Source') $rows
        }
        'level_spec' {
            $rows = New-Object System.Collections.ArrayList; $rg = Get-JsonProp $Spec 'range'
            if ($rg) { [void]$rows.Add([object[]]@((Get-JsonText $rg 'first'), (Get-JsonText $rg 'last'), (Get-JsonText $rg 'path'), (Get-JsonText $rg 'source'))) }
            Save-Tab 'Level_range' @('First', 'Last', 'Path', 'Source') $rows
            $rows = New-Object System.Collections.ArrayList
            foreach ($x in (Get-JsonList $Spec 'rules')) { [void]$rows.Add([object[]]@((Get-JsonText $x 'id'), (Get-JsonText $x 'check'), (Get-JsonText $x 'source'))) }
            Save-Tab 'Level_rules' @('Rule', 'Check', 'Source') $rows
            $rows = New-Object System.Collections.ArrayList
            foreach ($x in (Get-JsonList $Spec 'levels')) { [void]$rows.Add([object[]]@((Get-JsonText $x 'id'), (Get-JsonText $x 'size'), (Get-JsonText $x 'source'))) }
            Save-Tab 'Level_sizes' @('Level', 'Size', 'Source') $rows
            # WP-AUTO step 4b-c: the two kinds of test case
            $rows = New-Object System.Collections.ArrayList
            foreach ($x in (Get-JsonList $Spec 'resumeCases')) {
                [void]$rows.Add([object[]]@((Get-JsonText $x 'id'), (Get-JsonText $x 'title'), (Get-JsonText $x 'level'), (Get-JsonText $x 'fossils'), (Get-JsonText $x 'marks'), (Get-JsonText $x 'hearts'), (Get-JsonText $x 'leave'),
                        (Get-JsonText $x 'awaySec'), (Get-JsonText $x 'levelAfter'), (Get-JsonText $x 'heartsAfter'), (Get-JsonText $x 'fossilsAfter'), (Get-JsonText $x 'board'), (Get-JsonText $x 'gameStart'), (Get-JsonText $x 'note')))
            }
            Save-Tab 'Saved_progress_cases' @('Case', 'Title', 'Level', 'Find fossils', 'Mark X', 'Lose hearts', 'Leave by', 'Away seconds', 'Level after', 'Hearts after', 'Fossils after', 'Board', 'game_start', 'Note') $rows
            $rows = New-Object System.Collections.ArrayList
            foreach ($x in (Get-JsonList $Spec 'levelCases')) {
                $first = $true
                foreach ($k in (Get-JsonList $x 'checks')) {
                    [void]$rows.Add([object[]]@((If-First $first (Get-JsonText $x 'id')), (If-First $first (Get-JsonText $x 'title')), (If-First $first (Get-JsonText $x 'level')), (Get-JsonText $k 'when'), (Get-JsonText $k 'check'), (Get-JsonText $k 'expected'), (Get-JsonText $k 'note')))
                    $first = $false
                }
            }
            Save-Tab 'Level_cases' @('Case', 'Title', 'Level', 'When', 'Check', 'Expected', 'Note') $rows
            # WP-AUTO step 4b-e: game rules
            $rows = New-Object System.Collections.ArrayList
            foreach ($x in (Get-JsonList $Spec 'gameRules')) {
                [void]$rows.Add([object[]]@((Get-JsonText $x 'id'), (Get-JsonText $x 'feature'), (Get-JsonText $x 'when'), (Get-JsonText $x 'change'), (Get-JsonText $x 'readings'), (Get-JsonText $x 'waitSec'), (Get-JsonText $x 'topic'), (Get-JsonText $x 'note')))
            }
            Save-Tab 'Game_rules' @('Rule', 'Feature', 'When', 'Change', 'Readings', 'Wait', 'Topic', 'Note') $rows
        }
        'test_settings' {
            # every setting gets its row, empty when the tool's default is used
            $rows = New-Object System.Collections.ArrayList; $set = Get-JsonProp $Spec 'settings'
            foreach ($k in $script:TestSettingKeys.Keys) { [void]$rows.Add([object[]]@($k, $(if ($set) { Get-JsonText $set $k } else { '' }), $script:TestSettingKeys[$k].what)) }
            Save-Tab 'Test_settings' @('Setting', 'Value', 'What it does') $rows
            $rows = New-Object System.Collections.ArrayList
            foreach ($x in (Get-JsonList $Spec 'off')) { [void]$rows.Add([object[]]@((Get-JsonText $x 'test'), (Get-JsonText $x 'title'), (Get-JsonText $x 'note'), (Get-JsonText $x 'source'))) }
            Save-Tab 'Tests_off' @('Test', 'Name', 'Note', 'Source') $rows
        }
        default { throw "no CSV layout for spec '$Name'" }
    }
    return , $files.ToArray()
}
# The normalized review copies in Configs/Source/<Tab>.csv (not read by any tool).
function Write-SourceRows($Rows, [string]$SrcDir) {
    New-Item -ItemType Directory -Force $SrcDir | Out-Null
    $written = @()
    foreach ($tab in $Rows.Keys) { $p = Join-Path $SrcDir "$tab.csv"; $Rows[$tab] | Export-Csv -NoTypeInformation -Encoding UTF8 -Path $p; $written += $p }
    return , $written
}

# ================================================================ WP-SYNC: sources
# repo-relative folder (forward slashes), an absolute path outside the repo, or a URL
function ConvertTo-SpecLocation([string]$s) {
    if ($s -match '^https?://') { return $s }
    $full = (Resolve-Path $s).Path
    if ($full.StartsWith($script:SpecRepo + '\', [StringComparison]::OrdinalIgnoreCase)) { return ($full.Substring($script:SpecRepo.Length + 1) -replace '\\', '/') }
    return $full
}
function Resolve-SpecLocation([string]$loc) {
    if ($loc -match '^https?://' -or [IO.Path]::IsPathRooted($loc)) { return $loc }
    return (Join-Path $script:SpecRepo ($loc -replace '/', '\'))
}
function Test-SpecLocationOnline([string]$loc) { return ($loc -match '^https?://' -or $loc -match '\.xlsx$') }
# Reads one or more sources (first source with a tab wins). Location = what goes into sync.csv.
function Read-SpecSource([string[]]$Source) {
    $book = [ordered]@{}; $labels = @(); $locs = @()
    foreach ($s in $Source) {
        $part = Get-Workbook $s; $labels += $script:SourceLabel; $locs += (ConvertTo-SpecLocation $s)
        foreach ($k in $part.Keys) { if (-not (Find-Tab $book $k)) { $book[$k] = $part[$k] } }
    }
    return @{ Book = $book; Label = ($labels -join ' + '); Location = ($locs -join ','); Online = (@($locs | Where-Object { Test-SpecLocationOnline $_ }).Count -gt 0) }
}

# ================================================================ WP-SYNC: guarded import and export of one spec
function New-SyncResult([string]$Name) { return [pscustomobject]@{ Name = $Name; Decision = ''; Action = ''; Revision = 0; Files = @(); Messages = (New-Object System.Collections.ArrayList) } }
function Add-SyncLines($res, [string[]]$lines) { foreach ($l in $lines) { [void]$res.Messages.Add($l) } }

# CSV -> master. Takes the CSV only when the master did not change since they last agreed (or -Take csv).
function Invoke-SpecImport([string]$Name, $New, [string]$SpecDir, [string]$Label, [string]$Location, [string]$Take, [switch]$DryRun) {
    $path = Join-Path $SpecDir "$Name.json"
    $m = $null; if (Test-Path $path) { $m = Read-Spec $path }
    $cSha = Get-SpecSha $New
    $res = New-SyncResult $Name
    $res.Decision = if (-not $m) { 'new' } else { Get-SyncDecision (Get-JsonText (Get-JsonProp $m 'sync') 'csvSha') $cSha (Get-SpecSha $m) }
    $rev = if ($m) { [int](Get-JsonProp $m 'revision') } else { 0 }
    $src = if ($m -and (Get-JsonText $m 'source')) { Get-JsonText $m 'source' } else { $Label }
    $forced = ($Take -eq 'csv' -and $res.Decision -in @('take-right', 'conflict'))
    if ($res.Decision -in @('new', 'take-left') -or $forced) {
        $newRev = if ($m) { $rev + 1 } else { 0 }
        $doc = New-SpecDocument $New @{ source = $src; revision = $newRev; editedBy = $Label; editedUtc = (Get-Date).ToUniversalTime().ToString('o'); sync = (New-SyncStamp $Location $cSha) }
        if ($forced) { Add-SyncLines $res (@("$Name : -Take csv: the master's own changes below are dropped") + (Compare-SpecRows $m $New 'master' 'CSV')) }
        if (-not $DryRun) { Write-Spec $doc $path }
        $res.Action = 'written'; $res.Revision = $newRev
        [void]$res.Messages.Add($(if ($m) { "$Name : the CSV's changes are now in the master (r$newRev)" } else { "$Name : created from the CSV (r$newRev)" }))
        return $res
    }
    $res.Revision = $rev
    if ($res.Decision -eq 'same') {
        $impAt = Get-JsonText $m 'importedAt'; if (-not $impAt) { $impAt = Get-JsonText $New 'importedAt' }
        $tool = Get-JsonText $m 'tool'; if (-not $tool) { $tool = Get-JsonText $New 'tool' }
        $doc = New-SpecDocument $New @{ source = $src; importedAt = $impAt; tool = $tool; revision = $rev
            editedBy = (Get-JsonText $m 'editedBy'); editedUtc = (Get-JsonText $m 'editedUtc'); sync = (New-SyncStamp $Location $cSha) }
        $old = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
        if (((ConvertTo-SpecJson $doc) + "`n") -cne $old) {
            if (-not $DryRun) { Write-Spec $doc $path }
            $res.Action = 'metadata'; [void]$res.Messages.Add("$Name : same content as the CSV (r$rev); stamps and sheet rows refreshed")
        } else { $res.Action = 'unchanged'; [void]$res.Messages.Add("$Name : same content as the CSV (r$rev)") }
        return $res
    }
    $res.Action = 'refused'
    if ($res.Decision -eq 'take-right') {
        Add-SyncLines $res (@("$Name : NOT imported. The master has changes the CSV does not have (made on a device or by hand):") + (Compare-SpecRows $m $New 'master' 'CSV') +
            @("    Run Export-Specs.ps1 to write them into the CSV first, then edit the CSV. (-Take csv drops them.)"))
    } else {
        Add-SyncLines $res (@("$Name : NOT imported. The CSV and the master both changed since they last agreed:") + (Compare-SpecRows $m $New 'master' 'CSV') +
            @("    Keep the CSV: Import-Specs.ps1 -Take csv. Keep the master: Export-Specs.ps1 -Take master. Or copy the master's rows into the CSV by hand and import again."))
    }
    return $res
}

# master -> CSV folder. Writes only when the CSV did not change since they last agreed (or -Take master). The written
# tabs are read back and must give the same content, else nothing is written.
function Invoke-SpecExport([string]$Name, [string]$SpecDir, [string]$Folder, $Csv, [string]$Location, [bool]$Online, [string]$Game, [string]$Take, [switch]$WhatIf) {
    $path = Join-Path $SpecDir "$Name.json"; $m = Read-Spec $path; $mSha = Get-SpecSha $m
    $sync = Get-JsonProp $m 'sync'; $base = Get-JsonText $sync 'csvSha'; $rev = [int](Get-JsonProp $m 'revision')
    $res = New-SyncResult $Name; $res.Revision = $rev
    $res.Decision = if ($null -eq $Csv) { 'absent' } else { Get-SyncDecision $base (Get-SpecSha $Csv) $mSha }
    if ($res.Decision -eq 'same') {
        if (-not $Online -and ($base -ne $mSha -or (Get-JsonText $sync 'csv') -ne $Location -or (Get-JsonText $m 'contentSha') -ne $mSha)) {
            if (-not $WhatIf) { Write-Spec (New-SpecDocument $m @{ revision = $rev; sync = (New-SyncStamp $Location $mSha) }) $path }
            $res.Action = 'stamped'; [void]$res.Messages.Add("$Name : the CSV already holds the master's content (r$rev); stamps refreshed")
        } else { $res.Action = 'unchanged'; [void]$res.Messages.Add("$Name : the CSV already holds the master's content (r$rev)") }
        return $res
    }
    $go = $res.Decision -in @('absent', 'take-right') -or ($Take -eq 'master' -and $res.Decision -in @('take-left', 'conflict'))
    if (-not $go) {
        $res.Action = 'refused'
        if ($res.Decision -eq 'take-left') {
            Add-SyncLines $res (@("$Name : NOT exported. The CSV has changes the master does not have:") + (Compare-SpecRows $Csv $m 'CSV' 'master') +
                @("    Run Import-Specs.ps1 first. (-Take master overwrites them.)"))
        } else {
            Add-SyncLines $res (@("$Name : NOT exported. The CSV and the master both changed since they last agreed:") + (Compare-SpecRows $Csv $m 'CSV' 'master') +
                @("    Keep the master: Export-Specs.ps1 -Take master. Keep the CSV: Import-Specs.ps1 -Take csv."))
        }
        return $res
    }
    if ($Take -eq 'master' -and $res.Decision -in @('take-left', 'conflict')) { Add-SyncLines $res (@("$Name : -Take master: the CSV's own changes below are overwritten") + (Compare-SpecRows $Csv $m 'CSV' 'master')) }
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('qa-spec-export-' + [guid]::NewGuid().ToString('N'))
    try {
        $files = Export-SpecTabs $m $Name $tmp
        $saveE = $script:Errors; $saveW = $script:Warnings; Reset-SpecProblems
        $imp = Import-SpecBook (Read-CsvFolderWorkbook $tmp) $Game ('csv-folder:' + (Split-Path $Folder -Leaf))
        $rtErrors = @($script:Errors); $script:Errors = $saveE; $script:Warnings = $saveW
        $back = $imp.Specs[$Name]
        if ($rtErrors.Count -gt 0 -or $null -eq $back -or (Get-SpecSha $back) -ne $mSha) {
            $res.Action = 'refused'
            $why = @("$Name : NOT exported. Reading the written tabs back did not give the same content (a value the CSV layout cannot hold); nothing was written:")
            if ($back) { $why += (Compare-SpecRows $m $back 'master' 'read back') }
            foreach ($e in $rtErrors) { $why += "    $($e.where): $($e.message)" }
            Add-SyncLines $res $why
            return $res
        }
        if (-not $WhatIf) {
            New-Item -ItemType Directory -Force $Folder | Out-Null
            foreach ($f in $files) { Copy-Item $f (Join-Path $Folder (Split-Path $f -Leaf)) -Force }
            if (-not $Online) {
                $doc = New-SpecDocument $back @{ source = (Get-JsonText $m 'source'); importedAt = (Get-JsonText $m 'importedAt'); tool = (Get-JsonText $m 'tool'); revision = $rev
                    editedBy = (Get-JsonText $m 'editedBy'); editedUtc = (Get-JsonText $m 'editedUtc'); sync = (New-SyncStamp $Location $mSha) }
                Write-Spec $doc $path
                [void](Write-SourceRows $imp.Rows (Join-Path (Split-Path $SpecDir) 'Source'))
            }
        }
        $res.Files = @($files | ForEach-Object { Split-Path $_ -Leaf })
        $res.Action = 'exported'
        [void]$res.Messages.Add("$Name : master r$rev written into $Folder ($($res.Files -join ', '))$(if ($WhatIf) { ' (WhatIf: not written)' })")
        if ($Online) { [void]$res.Messages.Add("    The source is online: upload these tabs to the sheet by hand (File > Import > Upload > Replace current sheet). Test-SpecSync.ps1 turns green when the sheet matches.") }
        return $res
    } finally { if (Test-Path $tmp) { Remove-Item -Recurse -Force $tmp } }
}

# ================================================================ WP-SYNC: device copies (adb, or a local folder as a debug path)
function New-DeviceTarget([string]$Serial, [string]$Folder) {
    if (-not $Serial -and -not $Folder) { return $null }
    $qp = Get-QAProject   # WP-AUTO: the package and adb come from the project profile
    $t = @{ Serial = $Serial; Folder = $Folder; Adb = $qp.Local.adb
        Remote = "/sdcard/Android/data/$($qp.android.package)/files/QAAutomation/Specs"; Cache = (Join-Path $script:SpecRepo 'Builds\QA\specs-cache\device') }
    New-Item -ItemType Directory -Force $t.Cache | Out-Null
    if ($Folder) { New-Item -ItemType Directory -Force $Folder | Out-Null; $t.Label = "folder $Folder" }
    else { if ($Serial -match ':') { Invoke-Adb $t @('connect', $Serial) | Out-Null }; $t.Label = $Serial }
    return $t
}
# adb prints normal progress ("1 file pulled") on stderr; with ErrorActionPreference Stop in a caller (or 2>&1 around
# a tool) PowerShell 5.1 would turn it into a terminating error, so stderr is dropped here and the exit code checked.
function Invoke-Adb($t, [string[]]$AdbArgs) {
    $ErrorActionPreference = 'Continue'
    $out = & $t.Adb @AdbArgs 2>$null
    if ($LASTEXITCODE -ne 0) { throw "adb $($AdbArgs -join ' ') failed (exit $LASTEXITCODE)" }
    return $out
}
function Get-DeviceSpecNames($t) {
    if ($t.Folder) { return , [string[]]@(Get-ChildItem $t.Folder -Filter *.json | ForEach-Object { $_.BaseName }) }
    return , [string[]]@((Invoke-Adb $t @('-s', $t.Serial, 'shell', "ls $($t.Remote) 2>/dev/null; true")) | ForEach-Object { $_.Trim() } | Where-Object { $_ -like '*.json' } | ForEach-Object { $_ -replace '\.json$', '' })
}
function Read-DeviceSpecText($t, [string]$Name) {
    if ($t.Folder) { $p = Join-Path $t.Folder "$Name.json"; if (Test-Path $p) { return [IO.File]::ReadAllText($p, [Text.Encoding]::UTF8) }; return $null }
    if ((Get-DeviceSpecNames $t) -notcontains $Name) { return $null }
    $tmp = Join-Path $t.Cache "$Name.json"
    Invoke-Adb $t @('-s', $t.Serial, 'pull', "$($t.Remote)/$Name.json", $tmp) | Out-Null
    return [IO.File]::ReadAllText($tmp, [Text.Encoding]::UTF8)
}
function Write-DeviceSpec($t, [string]$Name, $Doc) {
    $text = (ConvertTo-SpecJson $Doc) + "`n"; $utf8 = New-Object Text.UTF8Encoding($false)
    if ($t.Folder) { [IO.File]::WriteAllText((Join-Path $t.Folder "$Name.json"), $text, $utf8); return }
    $tmp = Join-Path $t.Cache "$Name.push.json"; [IO.File]::WriteAllText($tmp, $text, $utf8)
    Invoke-Adb $t @('-s', $t.Serial, 'shell', "mkdir -p $($t.Remote)") | Out-Null
    # step 4b-a: adb push of a NEW file into the app's folder fails on BlueStacks ("remote fchown failed"); through
    # /sdcard and a shell copy it works (the app's folder keeps its owner)
    try { Invoke-Adb $t @('-s', $t.Serial, 'push', $tmp, "$($t.Remote)/$Name.json") | Out-Null }
    catch {
        $via = "/sdcard/qa_push_$Name.json"
        Invoke-Adb $t @('-s', $t.Serial, 'push', $tmp, $via) | Out-Null
        Invoke-Adb $t @('-s', $t.Serial, 'shell', "cp $via $($t.Remote)/$Name.json && rm $via") | Out-Null
    }
}
# The device copy of a master: the same file plus baseSha = the master's fingerprint (contentSha = baseSha: unedited).
function New-DeviceCopy($master) { $rev = [int](Get-JsonProp $master 'revision'); return (New-SpecDocument $master @{ baseSha = (Get-SpecSha $master); baseRevision = $rev; revision = $rev } -Device) }

# ================================================================ WP-PICK: events from the game code (D-063, D-064; SIGNATURE_INDEX section 11)
# The values pre-filled from the code no QA has checked yet: "event.param", or "event" for an event without params.
# Not-tested events are left out (TrackingPlanSpec.ToCheck in Core counts the same way).
function Get-SpecToCheck($Spec) {
    $out = New-Object System.Collections.ArrayList
    foreach ($e in (Get-JsonList $Spec 'events')) {
        if ((Get-JsonProp $e 'notTested') -eq $true) { continue }
        $ps = Get-JsonList $e 'params'; $n = Get-JsonText $e 'name'
        if ($ps.Count -eq 0) { if ((Get-JsonProp $e 'checkByHand') -eq $true) { [void]$out.Add($n) }; continue }
        foreach ($p in $ps) { if ((Get-JsonProp $p 'checkByHand') -eq $true) { [void]$out.Add("$n.$(Get-JsonText $p 'name')") } }
    }
    return , [string[]]@($out)
}
function Remove-JsonProp($o, [string]$Name) {
    if ($o -is [Collections.IDictionary]) { if ($o.Contains($Name)) { $o.Remove($Name) }; return }
    if ($o.PSObject.Properties[$Name]) { $o.PSObject.Properties.Remove($Name) }
}
function Set-JsonProp($o, [string]$Name, $Value) {
    if ($o -is [Collections.IDictionary]) { $o[$Name] = $Value; return }
    if ($o.PSObject.Properties[$Name]) { $o.$Name = $Value } else { $o | Add-Member -NotePropertyName $Name -NotePropertyValue $Value }
}
# Applies the QA's picks to a tracking_plan (parsed JSON) in place; returns one plain line per change.
#  Tested: an event in the plan loses notTested (kept as it was, D-064); one not in the plan gets the catalog's prefill
#          (its values marked checkByHand, D-063). NotTested: notTested = true (nothing deleted). Confirm: "event" or
#          "event.param" loses checkByHand (the source stays code@...).
function Set-SpecPicks($Spec, $Catalog, [string[]]$Tested = @(), [string[]]$NotTested = @(), [string[]]$Confirm = @()) {
    $lines = New-Object System.Collections.ArrayList
    $events = New-Object System.Collections.ArrayList; foreach ($e in (Get-JsonList $Spec 'events')) { [void]$events.Add($e) }
    $find = { param($n) foreach ($e in $events) { if ((Get-JsonText $e 'name') -ceq $n) { return $e } }; return $null }
    foreach ($n in $Tested) {
        if (-not $n) { continue }
        $e = & $find $n
        if ($e) { if ((Get-JsonProp $e 'notTested') -eq $true) { Remove-JsonProp $e 'notTested'; [void]$lines.Add("$n : tested again, with the expected results it had") }; continue }
        $c = $null; foreach ($x in (Get-JsonList $Catalog 'events')) { if ((Get-JsonText $x 'name') -ceq $n) { $c = $x } }
        if (-not $c) { throw "'$n' is not in the event catalog" }
        $pre = ConvertFrom-SpecJsonText (ConvertTo-SpecJson (Get-JsonProp $c 'prefill') -Compact)
        [void]$events.Add($pre)
        $k = (Get-SpecToCheck ([pscustomobject]@{ events = @($pre) })).Count
        [void]$lines.Add("$n : added from the game code, $k value(s) to check by hand")
    }
    foreach ($n in $NotTested) {
        if (-not $n) { continue }
        $e = & $find $n
        if ($e -and (Get-JsonProp $e 'notTested') -ne $true) { Set-JsonProp $e 'notTested' $true; [void]$lines.Add("$n : not tested (its expected results are kept)") }
    }
    foreach ($w in $Confirm) {
        if (-not $w) { continue }
        $dot = $w.IndexOf('.'); $en = if ($dot -gt 0) { $w.Substring(0, $dot) } else { $w }
        $e = & $find $en; if (-not $e) { continue }
        $target = $e
        if ($dot -gt 0) { $target = $null; foreach ($p in (Get-JsonList $e 'params')) { if ((Get-JsonText $p 'name') -ceq $w.Substring($dot + 1)) { $target = $p } } }
        if ($target -and (Get-JsonProp $target 'checkByHand') -eq $true) { Remove-JsonProp $target 'checkByHand'; [void]$lines.Add("$w : checked by hand") }
    }
    Set-JsonProp $Spec 'events' ([object[]]$events.ToArray())
    return , [string[]]@($lines)
}