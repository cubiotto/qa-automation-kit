<#
.SYNOPSIS
  Where a game stands in its onboarding into the QA Automation Kit: the stage ladder S0-S8 (references/ladder.md), each
  stage done or not with the evidence, and the next step. Read only.
.DESCRIPTION
  Reads the game's QA folders (Assets\_Automation, Automation, Builds\QA), its ProjectSettings and git, and the kit's
  store (games\<Game>). Writes nothing anywhere. Code is recognised by what it implements (": IGameAdapter" and so
  on, in Assets\_Automation\<Game>), results by the files the tools leave (unit_report.json, report.json,
  contract_pc_*.json, the newest QA build).
  The kit is found from -Kit, then QA_KIT_ROOT, then the folders above this script and above the current folder.
  PowerShell 5.1, ASCII only.
.EXAMPLE
  .\Get-OnboardState.ps1 -Game "D:\Automation Projects\Dino-Automation-Test"
.EXAMPLE
  .\Get-OnboardState.ps1 -Game "D:\Games\MyGame" -Json
#>
param(
    [Parameter(Mandatory = $true)][string]$Game,
    [string]$Kit,
    [switch]$Json
)
$ErrorActionPreference = 'Stop'
$Game = [IO.Path]::GetFullPath($Game.Trim().Trim('"').TrimEnd('\'))
if (-not (Test-Path $Game -PathType Container)) { throw "[QA][state] no folder $Game" }

function Find-QAKitFolder([string]$Hint) {
    $c = New-Object System.Collections.ArrayList
    if ($Hint) { [void]$c.Add($Hint) }
    if ($env:QA_KIT_ROOT) { [void]$c.Add($env:QA_KIT_ROOT) }
    foreach ($start in @($PSScriptRoot, (Get-Location).Path)) {
        $d = $start
        for ($i = 0; $i -lt 6 -and $d; $i++) { [void]$c.Add($d); $d = Split-Path $d -Parent }
    }
    foreach ($x in $c) { if ($x -and (Test-Path (Join-Path $x 'kit.json')) -and (Test-Path (Join-Path $x 'tools\ProjectLib.ps1'))) { return [IO.Path]::GetFullPath($x) } }
    return $null
}
$kitRoot = Find-QAKitFolder $Kit
if (-not $kitRoot) { throw '[QA][state] the kit was not found: pass -Kit <QA-Kit folder> or set QA_KIT_ROOT' }
. (Join-Path $kitRoot 'tools\ProjectLib.ps1')
function Read-QAText([string]$p) { if (Test-Path $p) { return [IO.File]::ReadAllText($p) } return $null }
function Get-QAAge([datetime]$t) { $d = (Get-Date) - $t; if ($d.TotalDays -ge 1) { return ('{0:0} day(s) ago' -f [Math]::Floor($d.TotalDays)) } if ($d.TotalHours -ge 1) { return ('{0:0} h ago' -f [Math]::Floor($d.TotalHours)) } return ('{0:0} min ago' -f [Math]::Max(1, [Math]::Floor($d.TotalMinutes))) }

$kitInfo = Get-QAKitInfo
$stages = New-Object System.Collections.ArrayList
# state: done | part | todo | problem
function Add-QAStage([string]$Id, [string]$Title, [string]$State, [string[]]$Seen, [string]$Next) {
    $Seen = @($Seen | Where-Object { $_ })
    # a stub line "TODO S5: ..." still in the game's automation keeps its stage from done
    if ($script:todos -and $script:todos.ContainsKey($Id)) {
        $l = @($script:todos[$Id])
        $Seen += "$($l.Count) TODO $Id line(s) left from the stubs: $(($l | Select-Object -First 4) -join ', ')$(if ($l.Count -gt 4) { ', ...' })"
        if ($State -eq 'done') { $State = 'part' }
    }
    [void]$stages.Add([pscustomobject][ordered]@{ id = $Id; title = $Title; state = $State; seen = $Seen; next = $Next })
}

# ---------------------------------------------------------------- S0 facts: a Unity Android project
$folderRows = Test-QAGameFolder $Game   # assigned, not @(): the kit returns its rows as one array
$bad = @($folderRows | Where-Object { $_.required -and -not $_.ok })
$unity = Get-QAUnityVersionIn $Game; $package = Get-QAProjectPackage $Game
$pcRows = Test-QAPc $unity
$pcBad = @($pcRows | Where-Object { -not $_.ok })
$gitRow = $folderRows | Where-Object { $_.check -eq 'It is a git repo' } | Select-Object -First 1
Add-QAStage 'S0' 'Facts and fit' $(if ($bad.Count) { 'problem' } elseif ($pcBad.Count -or ($gitRow -and -not $gitRow.ok)) { 'part' } else { 'done' }) @(
    "Unity $unity, package $package$(if ($gitRow -and -not $gitRow.ok) { ', not a git repo (kit-gaps.md#no-git)' })"
    $(foreach ($r in $bad) { "$($r.check): $($r.detail)" })
    $(foreach ($r in $pcBad) { "this PC: $($r.check) $($r.detail)" })
) 'Run Get-GameFacts.ps1 and agree the kit fit with the tester (references/ladder.md#s0).'

# ---------------------------------------------------------------- S1 added: profile, QA folders, the kit installed
$id = Get-QAGameId $Game
$profileDir = if ($id) { Join-Path $Game "Automation\Projects\$id" } else { $null }
$profile = if ($id) { Read-QAProjectJson (Join-Path $profileDir 'project.json') } else { $null }
$kitIn = Get-QAKitVersionIn $Game
$gameDir = if ($id) { Join-Path $Game "Assets\_Automation\$id" } else { $null }
$s1 = @()
if (-not $id) { $s1 += 'no project profile (Automation\Projects\<Game>\project.json)' } else { $s1 += "profile $id ($($profile.title)), expected results frozen at $(if ($profile.gameCode.frozenAt) { $profile.gameCode.frozenAt } else { '(not set)' })" }
$s1 += "kit in the game: $(if ($kitIn) { $kitIn } else { 'not installed' }), the kit: $($kitInfo.version)"
$missingDirs = @()
if ($gameDir) { foreach ($d in 'Adapter', 'BuildProfiles', 'Configs\Specs') { if (-not (Test-Path (Join-Path $gameDir $d))) { $missingDirs += "Assets\_Automation\$id\$d" } } }
if ($missingDirs.Count) { $s1 += 'missing: ' + ($missingDirs -join ', ') }
$s1State = if (-not $id -or -not $kitIn) { 'todo' } elseif ($kitIn -ne $kitInfo.version -or $missingDirs.Count) { 'part' } else { 'done' }
$s1Next = if (-not $id) { 'QA Tool: Add a game (or Add-QAKitProject); references/ladder.md#s1' } elseif ($kitIn -ne $kitInfo.version) { "Update the automation (Projects page) so the game has kit $($kitInfo.version), then run the code checks." } else { 'Make the missing folders (references/ladder.md#s1).' }
Add-QAStage 'S1' 'Added to the kit' $s1State $s1 $s1Next

# no profile, but one game folder under Assets\_Automation (stubs copied before Add a game, or a lost profile): the
# stages below look there, so the helper never says "none" about files that exist
if (-not $id) {
    $autoDirs = @(Get-ChildItem (Join-Path $Game 'Assets\_Automation') -Directory -ErrorAction SilentlyContinue | Where-Object { $_.Name -ne 'Kit' })
    if ($autoDirs.Count -eq 1) {
        $id = $autoDirs[0].Name
        $profileDir = Join-Path $Game "Automation\Projects\$id"
        $gameDir = Join-Path $Game "Assets\_Automation\$id"
        $stages[$stages.Count - 1].seen += "no profile, so the stages below look in Assets\_Automation\$id"
    }
}

# ---------------------------------------------------------------- code in the game's own folder, by what it implements
$impl = @{}
$files = @()
if ($gameDir -and (Test-Path $gameDir)) { $files = @(Get-ChildItem $gameDir -Recurse -Filter '*.cs' -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '\\Generated\\' }) }
$contracts = 'IGameAdapter', 'IScreenMap', 'IGameDriver', 'IStateFixtures', 'IStateSnapshot', 'ICheatPanelLocator', 'ILevelPlay', 'IGameReadings', 'IUnlockProbe', 'IScanBindings', 'IUnitBindings'
$bootstrap = $null; $wires = @{}
foreach ($f in $files) {
    $t = [IO.File]::ReadAllText($f.FullName); $rel = $f.FullName.Substring($Game.Length + 1)
    foreach ($c in $contracts) {
        if ($t -match ('class\s+(\w+)[^{;]*:\s*[^{;]*\b' + $c + '\b')) { if (-not $impl.ContainsKey($c)) { $impl[$c] = @() }; $impl[$c] += "$($Matches[1]) ($rel)" }
    }
    if ($t -match 'RuntimeInitializeOnLoadMethod' -and $t -match 'QAGame\.Adapter\s*=') { $bootstrap = $rel }
    foreach ($w in 'QAGame.Adapter', 'QAGame.Play', 'QAGame.Readings', 'QAUnlockMonitor.Probe', 'QAEnvironment.Expected.FirebaseProjectId', 'QAEnvironment.Expected.Obfuscated', 'QASelfCheck.SignalAdapter') {
        if ($t -match ([regex]::Escape($w) + '\s*(=|\()')) { $wires[$w] = $rel }
    }
}
function Get-QAImpl([string]$c) { if ($impl.ContainsKey($c)) { return ($impl[$c] -join '; ') } return $null }
$script:todos = @{}
foreach ($f in $files) {
    $n = 0
    foreach ($line in [IO.File]::ReadAllLines($f.FullName)) {
        $n++
        if ($line -match 'TODO (S\d)\b') { $k = $Matches[1]; if (-not $script:todos.ContainsKey($k)) { $script:todos[$k] = @() }; $script:todos[$k] += "$($f.Name):$n" }
    }
}

# ---------------------------------------------------------------- S2 bindings: the kit's code checks can run
$scanB = Get-QAImpl 'IScanBindings'; $unitB = Get-QAImpl 'IUnitBindings'
$dupes = @($contracts | Where-Object { $impl.ContainsKey($_) -and @($impl[$_]).Count -gt 1 -and $_ -in @('IScanBindings', 'IUnitBindings', 'IUnlockProbe') })
Add-QAStage 'S2' 'Bindings: the code checks can run' $(if ($dupes.Count) { 'problem' } elseif ($scanB -and $unitB) { 'done' } elseif ($scanB -or $unitB) { 'part' } else { 'todo' }) @(
    "scanner bindings: $(if ($scanB) { $scanB } else { 'none' })"
    "unit-test bindings: $(if ($unitB) { $unitB } else { 'none' })"
    $(foreach ($d in $dupes) { "more than one $d (the kit needs exactly one): $($impl[$d] -join '; ')" })
) 'Copy assets/bindings/*.cs.txt into Assets\_Automation\<Game>\UnitTests\Editor (references/ladder.md#s2).'

# ---------------------------------------------------------------- S3 game map and its generated code
$mapPath = if ($profileDir) { Join-Path $profileDir 'game_map.json' } else { $null }
$s3 = @(); $s3State = 'todo'
if ($mapPath -and (Test-Path $mapPath)) {
    $map = $null; try { $map = Read-QAProjectJson $mapPath } catch { $s3 += "game_map.json does not parse: $($_.Exception.Message)"; $s3State = 'problem' }
    if ($map) {
        $count = 0; $proven = 0; $draft = 0; $sections = @()
        foreach ($p in $map.PSObject.Properties) {
            $v = $p.Value
            $items = @(); if ($v -is [array]) { $items = @($v) } elseif ($v -is [pscustomobject] -and $p.Name -notin @('names')) { $items = @($v) }
            if ($v -is [array] -and $v.Count) { $sections += "$($p.Name) $($v.Count)" }
            foreach ($it in $items) {
                $count++
                $st = [string]$it.status
                if (-not $st -and $p.Name -eq 'ads') { foreach ($q in $it.PSObject.Properties) { if ($q.Value.status -eq 'proven') { $proven++ } elseif ($q.Value.status) { $draft++ } } ; continue }
                if ($st -eq 'proven') { $proven++ } elseif ($st) { $draft++ }
            }
        }
        $gen = Join-Path $Game "Assets\_Automation\$id\Adapter\Generated\$($id)GameMap.g.cs"
        $genState = if (-not (Test-Path $gen)) { 'not generated yet' } elseif ((Get-Item $gen).LastWriteTime -lt (Get-Item $mapPath).LastWriteTime) { 'older than the map: run the code checks (UNIT-MAP-002 fails until then)' } else { 'generated after the last map edit' }
        $s3 += "game_map.json: $count entries, $proven proven, $draft not proven yet; $($sections -join ', ')"
        $s3 += "uiController: $(if ($map.uiController) { $map.uiController } else { '(not set: MonoBehaviour)' }); env: firebaseProject $(if ($map.env.firebaseProject) { $map.env.firebaseProject } else { '-' }), obfuscated $(if ($null -ne $map.env.obfuscated) { $map.env.obfuscated } else { 'not said' })"
        $s3 += "generated code: $genState"
        $s3State = if ($s3State -eq 'problem') { 'problem' } elseif (-not (Test-Path $gen) -or -not $map.roles -or -not @($map.screens).Count) { 'part' } else { 'done' }
    }
} else { $s3 += 'no game map yet' }
Add-QAStage 'S3' 'Game map' $s3State $s3 'Draft it from game_map_draft.json of the last code checks and from the code (references/game-map.md), then run the code checks.'

# ---------------------------------------------------------------- S4 expected results
$specDir = if ($gameDir) { Join-Path $gameDir 'Configs\Specs' } else { $null }
$specs = @(); if ($specDir -and (Test-Path $specDir)) { $specs = @(Get-ChildItem $specDir -Filter '*.json' | ForEach-Object { $_.BaseName }) }
$sheetDir = if ($id) { Join-Path $Game "Automation\Docs\SpecSources\$id" } else { $null }
$sheets = @(); if ($sheetDir -and (Test-Path $sheetDir)) { $sheets = @(Get-ChildItem $sheetDir -Filter '*.csv' | ForEach-Object { $_.BaseName }) }
$core = @('tracking_plan', 'unlock_flow')
$haveCore = @($core | Where-Object { $_ -in $specs })
Add-QAStage 'S4' 'Expected results' $(if ($haveCore.Count -eq $core.Count) { 'done' } elseif ($specs.Count -or $sheets.Count) { 'part' } else { 'todo' }) @(
    "master (Configs\Specs): $(if ($specs.Count) { $specs -join ', ' } else { 'none' })"
    "sheets (Automation\Docs\SpecSources\$id): $(if ($sheets.Count) { "$($sheets.Count) tab(s)" } else { 'none' })"
) 'Copy templates\sheet\*.csv, fill them with the tester (or from the frozen commit, marked so), then Sync-Specs.ps1 (references/ladder.md#s4).'

# ---------------------------------------------------------------- S5 adapter core, S6 play and readings
$coreParts = 'IGameAdapter', 'IScreenMap', 'IGameDriver', 'IStateFixtures', 'IStateSnapshot', 'ICheatPanelLocator'
$haveParts = @($coreParts | Where-Object { $impl.ContainsKey($_) })
$s5 = @("parts: $($haveParts.Count) of $($coreParts.Count) ($(if ($haveParts.Count) { $haveParts -join ', ' } else { 'none' }))")
$s5 += "bootstrap: $(if ($bootstrap) { $bootstrap } else { 'none (a [RuntimeInitializeOnLoadMethod] class that sets QAGame.Adapter)' })"
$wireMissing = @('QAGame.Adapter', 'QASelfCheck.SignalAdapter', 'QAEnvironment.Expected.FirebaseProjectId', 'QAEnvironment.Expected.Obfuscated' | Where-Object { -not $wires.ContainsKey($_) })
if ($bootstrap -and $wireMissing.Count) { $s5 += 'the bootstrap does not set: ' + ($wireMissing -join ', ') }
Add-QAStage 'S5' 'Adapter core' $(if ($haveParts.Count -eq $coreParts.Count -and $bootstrap -and -not $wireMissing.Count) { 'done' } elseif ($haveParts.Count -or $bootstrap) { 'part' } else { 'todo' }) $s5 'Fill assets/adapter (bootstrap, adapter, screens, driver, fixtures, save snapshot, cheat panel) (references/adapter.md).'
$playParts = 'ILevelPlay', 'IGameReadings', 'IUnlockProbe'
$havePlay = @($playParts | Where-Object { $impl.ContainsKey($_) })
$playWires = @('QAGame.Play', 'QAGame.Readings', 'QAUnlockMonitor.Probe' | Where-Object { -not $wires.ContainsKey($_) })
Add-QAStage 'S6' 'Play and readings' $(if ($havePlay.Count -eq $playParts.Count -and -not $playWires.Count) { 'done' } elseif ($havePlay.Count) { 'part' } else { 'todo' }) @(
    "parts: $($havePlay.Count) of $($playParts.Count) ($(if ($havePlay.Count) { $havePlay -join ', ' } else { 'none' }))"
    $(if ($havePlay.Count -and $playWires.Count) { 'the bootstrap does not set: ' + ($playWires -join ', ') })
) 'Write ILevelPlay, IGameReadings and IUnlockProbe (references/adapter.md#play-and-readings).'

# ---------------------------------------------------------------- S7 unit bindings filled (beyond the stub)
$unitFill = 'none'; $stub = $false
if ($unitB) {
    # the template stub carries the marker QA-ONBOARD-STUB until someone fills it (the trigger count says nothing: games build them differently)
    $uf = ($impl['IUnitBindings'] | Select-Object -First 1) -replace '^.*\((.*)\)$', '$1'
    $ut = Read-QAText (Join-Path $Game $uf)
    $stub = $ut -match 'QA-ONBOARD-STUB'
    $unitFill = "$uf, $(([regex]::Matches($ut, "`n")).Count) lines$(if ($stub) { ', still the template stub (QA-ONBOARD-STUB)' } else { ', filled' })"
}
Add-QAStage 'S7' 'Unit bindings filled' $(if ($unitB -and -not $stub) { 'done' } elseif ($unitB) { 'part' } else { 'todo' }) @("IUnitBindings: $unitFill") 'Bind each tracking call site, the fixtures and the unlock checks, then remove the stub marker (references/adapter.md#unit-bindings).'

# ---------------------------------------------------------------- S8 proof: the latest results
$s8 = @(); $s8Ok = 0
$unitDir = Join-Path $Game 'Automation\DebugLogs\unit'
$lastUnit = if (Test-Path $unitDir) { Get-ChildItem $unitDir -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'unit_report.json') } | Sort-Object Name -Descending | Select-Object -First 1 } else { $null }
if ($lastUnit) {
    $u = Read-QAProjectJson (Join-Path $lastUnit.FullName 'unit_report.json')
    $s8 += "code checks: $($u.result) ($($u.counts.passed) passed, $($u.counts.failed) failed, $($u.counts.known) known, controls $($u.counts.controlsMatched)/$($u.counts.controls)), $(Get-QAAge $lastUnit.LastWriteTime), commit $($u.commit)"
    if ($u.result -eq 'PASS') { $s8Ok++ }
} else { $s8 += 'code checks: never run' }
$apk = if ($id) { Get-ChildItem (Join-Path $Game 'Builds\QA') -Filter "$($id)_QA-Automation_*.apk" -ErrorAction SilentlyContinue | Where-Object { $_.Name -notmatch '_SEEDED' } | Sort-Object LastWriteTime -Descending | Select-Object -First 1 } else { $null }
$s8 += "test build: $(if ($apk) { "$($apk.Name), $(Get-QAAge $apk.LastWriteTime)" } else { 'none yet' })"
$runs = @()
$logs = Join-Path $Game 'Automation\DebugLogs'
if (Test-Path $logs) {
    $runs = @(Get-ChildItem $logs -Directory | Where-Object { $_.Name -match '^\d{4}-\d{2}-\d{2}_.+?_\d{8}-\d{6}_([a-z]+)_' } | ForEach-Object {
        $suite = ([regex]::Match($_.Name, '_\d{8}-\d{6}_([a-z]+)_')).Groups[1].Value.ToUpperInvariant()
        $r = $null; $rj = Join-Path $_.FullName 'report.json'
        if (Test-Path $rj) { try { $j = Read-QAProjectJson $rj; $r = [string]$j.run.result; if (-not $r) { $r = [string]$j.result } } catch { } }
        [pscustomobject]@{ suite = $suite; name = $_.Name; result = $r; time = $_.LastWriteTime }
    })
}
$want = 'CONTRACT', 'FLOW', 'TRK', 'REG', 'LVL'
$runLine = @(foreach ($s in $want) { $last = $runs | Where-Object { $_.suite -eq $s } | Sort-Object name -Descending | Select-Object -First 1; if ($last) { "$s $($last.result) ($(Get-QAAge $last.time))" } else { "$s never" } })
$s8 += 'phone runs: ' + ($runLine -join ', ')
$proof = Get-ChildItem (Join-Path $logs 'contract') -Filter 'contract_pc_*.json' -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1
if ($proof) { $pr = [string](Read-QAProjectJson $proof.FullName).result; $s8 += "game untouched (R0.8): $pr, $(Get-QAAge $proof.LastWriteTime)"; if ($pr -eq 'PASS') { $s8Ok++ } } else { $s8 += 'game untouched (R0.8): never proven' }
$store = $null
if ($id) { try { $store = Get-QAGameStoreDiff $Game } catch { } }
if ($store) { $s8 += "kit store (games\$id): $(if (-not $store.inKit) { 'not saved yet' } elseif ($store.same) { 'same as the game' } else { "differs: $($store.onlyGame.Count) only here, $($store.changed.Count) changed, $($store.onlyKit.Count) only in the kit$(if ($store.gameNewer) { ' (the game is newer: Save to the kit)' } elseif ($store.kitNewer) { ' (the kit is newer: Get the kit copy?)' })" })"; if ($store.inKit -and $store.same) { $s8Ok++ } }
$lessons = if ($profileDir) { Test-Path (Join-Path $profileDir 'LESSONS.md') } else { $false }
$s8 += "game lessons file: $(if ($lessons) { 'yes' } else { 'none yet' })"
Add-QAStage 'S8' 'Proven and handed over' $(if ($s8Ok -ge 3) { 'done' } elseif ($lastUnit -or $apk) { 'part' } else { 'todo' }) $s8 'Run all on the phone, the R0.8 proof, Save to the kit, lessons, commit (references/session-end.md).'

# ---------------------------------------------------------------- next step: the first stage not done
$next = $stages | Where-Object { $_.state -ne 'done' } | Select-Object -First 1
# the path (SKILL.md section 2): known game, new game, game update; a failing check is read from the stages
$moved = 0
if ($id -and $profile.gameCode.frozenAt -and (Test-Path (Join-Path $Game '.git'))) {
    $moved = [int]([string](git -C $Game rev-list --count "$($profile.gameCode.frozenAt)..HEAD" -- . ':!Automation' ':!Assets/_Automation' ':!Assets/_Automation.meta' 2>$null)).Trim()
    $global:LASTEXITCODE = 0
}
$stored = if ($package) { Find-QAStoredGame $package } else { $null }
$path = 'new game'
if ($stored) { $path = "a game the kit knows (stored as games\$stored, not added on this PC yet)" }
if ($id) { $path = 'new game, onboarding under way' }
if ($id -and $store -and $store.inKit) { $path = 'a game the kit knows' }
if ($id -and $moved -gt 0) { $path = "game update: $moved commit(s) changed game files since the expected results were frozen at $($profile.gameCode.frozenAt)" }
$result = [ordered]@{ schema = 'qa-onboard-state/1.0'; generated = (Get-Date).ToString('s'); game = $Game; id = $id; title = $(if ($profile) { $profile.title } else { $null }); kit = $kitInfo.version; path = $path; stages = @($stages); next = $(if ($next) { "$($next.id) $($next.title): $($next.next)" } else { 'every stage is done: keep it green (code checks, Run all, R0.8) and update STATUS' }) }
if ($Json) { $result | ConvertTo-Json -Depth 6; return }
$mark = @{ done = '[x]'; part = '[~]'; todo = '[ ]'; problem = '[!]' }
"Where $(if ($profile) { $profile.title } else { Split-Path $Game -Leaf }) stands ($Game), kit $($kitInfo.version); path: $path"
foreach ($s in $stages) {
    "  $($mark[$s.state]) $($s.id) $($s.title)"
    foreach ($x in $s.seen) { "        $x" }
}
''
"Next: $($result.next)"
