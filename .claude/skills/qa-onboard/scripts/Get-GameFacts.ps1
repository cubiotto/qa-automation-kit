<#
.SYNOPSIS
  Read-only facts about a Unity game, for onboarding it into the QA Automation Kit, and how well the kit fits it.
.DESCRIPTION
  Reads the game folder only: ProjectSettings, Packages\manifest.json, the names and a few patterns of Assets\**\*.cs,
  folder names, and git (status, branch, commit). Writes nothing in the game. With -Out the report also goes to that
  file (put it outside the game, e.g. the kit's .state folder or your scratch folder).
  The kit (the QA-Kit folder with kit.json) is found from -Kit, then QA_KIT_ROOT, then the folders above this script and
  above the current folder. Without the kit the facts still print, minus the PC checks and the kit-store lookup.
  Never prints keys or tokens: from google-services*.json only the Firebase project ids are read.
  PowerShell 5.1, ASCII only.
.EXAMPLE
  .\Get-GameFacts.ps1 -Game "D:\Games\MyGame"
.EXAMPLE
  .\Get-GameFacts.ps1 -Game "D:\Games\MyGame" -Kit "D:\Automation Projects\QA-Kit" -Json
#>
param(
    [Parameter(Mandatory = $true)][string]$Game,
    [string]$Kit,
    [string]$Out,
    [switch]$Json
)
$ErrorActionPreference = 'Stop'
$Game = [IO.Path]::GetFullPath($Game.Trim().Trim('"').TrimEnd('\'))
if (-not (Test-Path (Join-Path $Game 'Assets') -PathType Container)) { throw "[QA][facts] $Game is not a Unity project folder (no Assets folder)" }

# ---------------------------------------------------------------- the kit (optional)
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
if ($kitRoot) { . (Join-Path $kitRoot 'tools\ProjectLib.ps1') }

# ---------------------------------------------------------------- small readers
function Read-QAText([string]$p) { if (Test-Path $p) { return [IO.File]::ReadAllText($p) } return $null }
# The value of "  <child>: value" in the block under "<key>:" of a Unity YAML file (e.g. applicationIdentifier / Android).
function Get-YamlChild([string]$Text, [string]$Key, [string]$Child) {
    if (-not $Text) { return $null }
    $lines = $Text -split "`r?`n"
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match ('^(\s*)' + [regex]::Escape($Key) + ':\s*$')) {
            $indent = $Matches[1].Length
            for ($j = $i + 1; $j -lt $lines.Count; $j++) {
                if ($lines[$j] -notmatch '^(\s*)\S') { continue }
                if ($Matches[1].Length -le $indent) { break }
                if ($lines[$j] -match ('^\s+' + [regex]::Escape($Child) + ':\s*(.*)$')) { return $Matches[1].Trim() }
            }
        }
    }
    return $null
}
function Get-YamlValue([string]$Text, [string]$Key) { if ($Text -and $Text -match ('(?m)^\s*' + [regex]::Escape($Key) + ':\s*(.+?)\s*$')) { return $Matches[1] } return $null }

$assets = Join-Path $Game 'Assets'
$ps = Read-QAText (Join-Path $Game 'ProjectSettings\ProjectSettings.asset')
$verText = Read-QAText (Join-Path $Game 'ProjectSettings\ProjectVersion.txt')
$unity = if ($verText -and $verText -match 'm_EditorVersion:\s*(\S+)') { $Matches[1] } else { $null }
$package = Get-YamlChild $ps 'applicationIdentifier' 'Android'
$backendCode = Get-YamlChild $ps 'scriptingBackend' 'Android'
$backend = switch ($backendCode) { '1' { 'IL2CPP' } '0' { 'Mono' } default { $(if ($backendCode) { "code $backendCode" } else { 'not set (Mono)' }) } }
$definesAndroid = Get-YamlChild $ps 'scriptingDefineSymbols' 'Android'

# ---------------------------------------------------------------- packages
$packages = @{}
$manifest = Read-QAText (Join-Path $Game 'Packages\manifest.json')
if ($manifest) { try { foreach ($p in ($manifest | ConvertFrom-Json).dependencies.PSObject.Properties) { $packages[$p.Name] = [string]$p.Value } } catch { } }
function Test-QAPackage([string]$Name) { return $packages.ContainsKey($Name) }

# ---------------------------------------------------------------- folders and SDK markers (names only)
function Find-QADir([string]$Pattern, [int]$Depth = 4) {
    $found = New-Object System.Collections.ArrayList
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue(@($assets, 0))
    while ($queue.Count -gt 0) {
        $item = $queue.Dequeue(); $dir = $item[0]; $lvl = $item[1]
        foreach ($d in (Get-ChildItem $dir -Directory -ErrorAction SilentlyContinue)) {
            if ($d.Name -eq '_Automation') { continue }
            if ($d.Name -match $Pattern) { [void]$found.Add($d.FullName.Substring($Game.Length + 1)) }
            if ($lvl + 1 -lt $Depth) { $queue.Enqueue(@($d.FullName, ($lvl + 1))) }
        }
    }
    return $found.ToArray()
}
$dirConsole = @(Find-QADir '^IngameDebugConsole$' 4)
$dirBeebyte = @(Find-QADir '(?i)^beebyte$' 3)
$dirFirebase = @(Find-QADir '^Firebase$' 2)
$dirAdjust = @(Find-QADir '^Adjust$' 2)
$dirMax = @(Find-QADir '^MaxSdk$' 2)
$dirLevelPlay = @(Find-QADir '^(LevelPlay|IronSource)$' 2)
$dirAdMob = @(Find-QADir '^GoogleMobileAds$' 2)
$dirLevels = @(Find-QADir '(?i)^levels?$' 6)
$newtonsoftDll = @(Get-ChildItem $assets -Recurse -Filter 'Newtonsoft.Json.dll' -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '\\_Automation\\' })
$googleServices = @(Get-ChildItem $assets -Recurse -Filter 'google-services*.json' -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '\\_Automation\\' })
$firebaseProjects = @($googleServices | ForEach-Object { try { [string]((Read-QAText $_.FullName | ConvertFrom-Json).project_info.project_id) } catch { $null } } | Where-Object { $_ } | Sort-Object -Unique)

# ---------------------------------------------------------------- the game code (read once, patterns only)
$csFiles = @(Get-ChildItem $assets -Recurse -Filter '*.cs' -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '\\_Automation\\' -and $_.Length -lt 1MB })
$runtimeFiles = @($csFiles | Where-Object { $_.FullName -notmatch '\\Editor\\' })
$bases = @{}; $uiBases = @{}; $cheatTypes = New-Object System.Collections.ArrayList; $saveTypes = New-Object System.Collections.ArrayList
$sinks = @{}; $cheatIfs = 0; $prefsWrites = 0; $athenaApp = $null; $iapUse = 0; $uiManagers = New-Object System.Collections.ArrayList
$reClass = New-Object regex '(?m)^\s*(?:public|internal|sealed|abstract|static|partial|\s)*class\s+(\w+)(?:<[^>{]*>)?\s*:\s*([\w.]+)'
$reClassName = New-Object regex '(?m)^\s*(?:public|internal|sealed|abstract|static|partial|\s)*class\s+(\w+)'
$reSink = New-Object regex '\.(\w*(?:Track|Log)\w*Event\w*)\s*\('
foreach ($f in $runtimeFiles) {
    $t = [IO.File]::ReadAllText($f.FullName)
    $rel = $f.FullName.Substring($Game.Length + 1)
    foreach ($m in $reClass.Matches($t)) {
        $name = $m.Groups[1].Value; $base = $m.Groups[2].Value
        $bases[$base] = 1 + [int]$bases[$base]
        if ($name -match '(UI|Popup|Screen|Panel|View|Window|Dialog)$' -and $base -notmatch '^(I[A-Z]\w*|MonoBehaviour|ScriptableObject|Editor)$') { $uiBases[$base] = 1 + [int]$uiBases[$base] }
    }
    foreach ($m in $reClassName.Matches($t)) {
        $name = $m.Groups[1].Value
        if ($name -match 'Cheat' -and $cheatTypes.Count -lt 8) { [void]$cheatTypes.Add("$name ($rel)") }
        if ($name -match '^(\w*Save\w*|UserData|PlayerData|\w*Progress\w*Data)$' -and $saveTypes.Count -lt 8) { [void]$saveTypes.Add("$name ($rel)") }
        if ($name -match '^(UIManager|\w+UIManager|PopupManager|ScreenManager)$' -and $uiManagers.Count -lt 8) { [void]$uiManagers.Add("$name ($rel)") }
        if ($name -eq 'AthenaApp' -and -not $athenaApp) { $athenaApp = $rel }
    }
    foreach ($m in $reSink.Matches($t)) { $n = $m.Groups[1].Value; $sinks[$n] = 1 + [int]$sinks[$n] }
    $cheatIfs += ([regex]::Matches($t, '#if\s+[^\r\n]*\bCHEAT\b')).Count
    $prefsWrites += ([regex]::Matches($t, 'PlayerPrefs\.Set\w+\s*\(')).Count
    if ($t.Contains('UnityEngine.Purchasing')) { $iapUse++ }
}
$topUiBases = @($uiBases.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 3 | ForEach-Object { "$($_.Key) ($($_.Value) screens)" })
$topSinks = @($sinks.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 8 | ForEach-Object { "$($_.Key) x$($_.Value)" })

# ---------------------------------------------------------------- assembly definitions (the adapter compiles into Assembly-CSharp)
$asmdefs = @(Get-ChildItem $assets -Recurse -Filter '*.asmdef' -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '\\_Automation\\' } | ForEach-Object {
    $j = $null; try { $j = Read-QAText $_.FullName | ConvertFrom-Json } catch { }
    $auto = $true; if ($j -and $null -ne $j.autoReferenced) { $auto = [bool]$j.autoReferenced }
    $editorOnly = $j -and @($j.includePlatforms) -contains 'Editor'
    [pscustomobject]@{ name = $(if ($j) { [string]$j.name } else { $_.BaseName }); path = $_.FullName.Substring($Game.Length + 1); autoReferenced = $auto; editorOnly = [bool]$editorOnly }
})
$notAuto = @($asmdefs | Where-Object { -not $_.autoReferenced -and -not $_.editorOnly -and $_.path -notmatch '\\(Plugins|ThirdParty|AssetStore)\\' })

# ---------------------------------------------------------------- git
$git = [ordered]@{ repo = (Test-Path (Join-Path $Game '.git')); branch = $null; commit = $null; gameChanges = 0; buildsIgnored = $null }
if ($git.repo) {
    $git.branch = ([string](git -C $Game rev-parse --abbrev-ref HEAD 2>$null)).Trim()
    $git.commit = ([string](git -C $Game rev-parse --short HEAD 2>$null)).Trim()
    $dirty = @(git -C $Game status --porcelain -- . ':!Automation' ':!Assets/_Automation' ':!Assets/_Automation.meta' 2>$null | Where-Object { $_ -and $_ -notmatch '\.vsconfig"?$' -and $_ -notmatch '^\?\? "?[^/\\]+\.(sln|slnx|csproj)"?$' })
    $git.gameChanges = $dirty.Count
    $null = git -C $Game check-ignore -q 'Builds/QA/x' 2>$null; $git.buildsIgnored = ($LASTEXITCODE -eq 0)
    $global:LASTEXITCODE = 0
}

# ---------------------------------------------------------------- the kit's view
$kitInfo = [ordered]@{ found = [bool]$kitRoot; root = $kitRoot; version = $null; installedInGame = $null; storedAs = $null; profile = $null; pc = @() }
if ($kitRoot) {
    $ki = Get-QAKitInfo
    $kitInfo.version = $ki.version
    $kitInfo.installedInGame = Get-QAKitVersionIn $Game
    if ($package) { $kitInfo.storedAs = Find-QAStoredGame $package }
    $kitInfo.profile = Get-QAGameId $Game
    $kitInfo.pc = Test-QAPc $unity   # assigned, not @(): the kit returns its rows as one array
}
$kitTestedUnity = '6000.4.11f1'   # the Unity version the kit is proven on (Dino Doku, 2026); other versions: references/kit-gaps.md

# ---------------------------------------------------------------- kit fit: READY (works as is), WORK (a step for us), GAP (the kit lacks it: see kit-gaps.md)
$fit = New-Object System.Collections.ArrayList
function Add-QAFit([string]$Area, [string]$Verdict, [string]$Seen, [string]$Do) { [void]$fit.Add([pscustomobject][ordered]@{ area = $Area; verdict = $Verdict; seen = $Seen; do = $Do }) }
$unityRow = @($kitInfo.pc | Where-Object { $_.check -like 'Unity *' }) | Select-Object -First 1
if (-not $unity) { Add-QAFit 'Unity version' 'GAP' 'no ProjectSettings\ProjectVersion.txt' 'not a Unity project?' }
elseif ($unityRow -and -not $unityRow.ok) { Add-QAFit 'Unity editor' 'WORK' "Unity $unity is not installed on this PC" 'Install it with Android Build Support from Unity Hub (the kit uses only the pinned version).' }
else { Add-QAFit 'Unity editor' 'READY' "Unity $unity$(if ($unityRow) { ' installed: ' + $unityRow.detail })" '' }
if ($unity -and $unity -ne $kitTestedUnity) { Add-QAFit 'Unity version vs kit' 'WORK' "game $unity, kit proven on $kitTestedUnity" 'Expect API differences in the kit (build profiles need Unity 6): kit-gaps.md#unity-version' }
if ($package) { Add-QAFit 'Android' 'READY' "package $package, $backend" '' } else { Add-QAFit 'Android' 'GAP' 'no Android package id' 'The kit builds and tests Android only: kit-gaps.md#android-only' }
if ($git.repo) { Add-QAFit 'git' $(if ($git.gameChanges) { 'WORK' } else { 'READY' }) "branch $($git.branch) at $($git.commit), $($git.gameChanges) changed game file(s)" $(if ($git.gameChanges) { 'Game files are changed (a Unity job running now changes some for a while): the code checks and builds refuse until Restore-ToolingFiles.ps1 puts back build noise, or the developers commit real changes. Never revert a developer change yourself.' } else { '' }) }
else { Add-QAFit 'git' 'GAP' 'not a git repo' 'Code checks, builds and the R0.8 proof use git to prove the game is untouched: kit-gaps.md#no-git' }
if ((Test-QAPackage 'com.unity.nuget.newtonsoft-json') -or $newtonsoftDll.Count) { Add-QAFit 'Newtonsoft JSON' 'READY' $(if (Test-QAPackage 'com.unity.nuget.newtonsoft-json') { 'package ' + $packages['com.unity.nuget.newtonsoft-json'] } else { $newtonsoftDll[0].FullName.Substring($Game.Length + 1) }) '' }
else { Add-QAFit 'Newtonsoft JSON' 'GAP' 'not in the game' 'The kit reads and writes JSON with it; adding a package is a game change: ask the developers (kit-gaps.md#newtonsoft)' }
if (Test-QAPackage 'com.unity.test-framework') { Add-QAFit 'Unity Test Framework' 'READY' ('package ' + $packages['com.unity.test-framework']) '' }
else { Add-QAFit 'Unity Test Framework' 'GAP' 'not in Packages\manifest.json' 'Code checks and SELF run on it; adding it is a game change: ask the developers (kit-gaps.md#test-framework)' }
if (Test-QAPackage 'com.unity.ugui') { Add-QAFit 'uGUI' 'READY' ('package ' + $packages['com.unity.ugui']) '' }
else { Add-QAFit 'uGUI' 'GAP' 'not in Packages\manifest.json' 'The QA panel, the Cheat Panel entry and the console plugin are uGUI; adding it is a game change: ask the developers (kit-gaps.md#ugui)' }
if ($dirConsole.Count) { Add-QAFit 'In-game console' 'READY' $dirConsole[0] '' } else { Add-QAFit 'In-game console' 'GAP' 'no IngameDebugConsole' 'The kit Core references IngameDebugConsole.Runtime: kit-gaps.md#console' }
if ($athenaApp) { Add-QAFit 'Analytics and ads SDK' 'READY' "Athena GameOps ($athenaApp): the kit's adapter (QA_ATHENA_GAMEOPS) taps it" '' }
else { Add-QAFit 'Analytics and ads SDK' 'WORK' $(if ($topSinks.Count) { 'calls like ' + ($topSinks[0..([Math]::Min(2, $topSinks.Count - 1))] -join ', ') } else { 'no tracking calls found' }) 'No Athena GameOps: write an event tap for this SDK (kit-gaps.md#other-sdk)' }
if ($cheatTypes.Count) { Add-QAFit 'Cheat Panel' 'READY' ($cheatTypes[0] + $(if ($cheatIfs) { ", $cheatIfs #if CHEAT blocks" })) 'Write the cheat panel locator (assets/adapter); the map section cheatPanel names it.' }
else { Add-QAFit 'Cheat Panel' 'WORK' 'no class named *Cheat*' 'The QA panel opens from the Cheat Panel: find how testers open cheats, or kit-gaps.md#no-cheat-panel' }
if ($dirBeebyte.Count) { Add-QAFit 'Obfuscation' 'WORK' "Beebyte ($($dirBeebyte[0]))" 'Builds are obfuscated: read game state by compile-time reference only (generated map code); game map env.obfuscated = true.' }
else { Add-QAFit 'Obfuscation' 'READY' 'no obfuscator found' 'Game map env.obfuscated = false (or leave it out if unsure).' }
if ($topUiBases.Count) { Add-QAFit 'UI screens' 'READY' ('screens derive from ' + ($topUiBases -join ', ')) 'Game map uiController = the first one if it is the game screens base class.' }
else { Add-QAFit 'UI screens' 'WORK' 'no common UI base class found' 'Screens are told apart some other way: the screen map needs a hand-written rule (references/adapter.md).' }
if ($notAuto.Count) { Add-QAFit 'Game assemblies' 'GAP' ("not auto-referenced: " + (($notAuto | ForEach-Object { $_.name }) -join ', ')) 'The adapter in Assembly-CSharp cannot see these: kit-gaps.md#asmdef' }
if ($kitInfo.storedAs) { Add-QAFit 'Known to the kit' 'READY' "the kit has this game as games\$($kitInfo.storedAs)" 'Path: a game the kit knows (Add a game gets its automation).' }

$facts = [ordered]@{
    schema = 'qa-game-facts/1.0'; generated = (Get-Date).ToString('s'); game = $Game
    project = [ordered]@{ unity = $unity; package = $package; productName = (Get-YamlValue $ps 'productName'); company = (Get-YamlValue $ps 'companyName'); backend = $backend; androidDefines = $definesAndroid }
    git = $git
    packages = [ordered]@{ newtonsoft = $packages['com.unity.nuget.newtonsoft-json']; testFramework = $packages['com.unity.test-framework']; purchasing = $packages['com.unity.purchasing']; ugui = $packages['com.unity.ugui']; textmeshpro = $packages['com.unity.textmeshpro']; inputSystem = $packages['com.unity.inputsystem']; addressables = $packages['com.unity.addressables'] }
    sdks = [ordered]@{ athenaGameOps = $athenaApp; firebase = @($dirFirebase); firebaseProjects = @($firebaseProjects); adjust = @($dirAdjust); applovinMax = @($dirMax); levelPlay = @($dirLevelPlay); admob = @($dirAdMob); unityIapFiles = $iapUse; console = @($dirConsole); obfuscator = @($dirBeebyte) }
    code = [ordered]@{ csFiles = $csFiles.Count; runtimeFiles = $runtimeFiles.Count; uiBaseCandidates = @($topUiBases); uiManagers = @($uiManagers); cheatTypes = @($cheatTypes); cheatIfBlocks = $cheatIfs; saveTypes = @($saveTypes); playerPrefsWrites = $prefsWrites; trackingCalls = @($topSinks); levelFolders = @($dirLevels | Select-Object -First 6) }
    asmdefs = [ordered]@{ count = $asmdefs.Count; notAutoReferenced = @($notAuto | ForEach-Object { $_.name }) }
    kit = $kitInfo
    fit = @($fit)
}

if ($Json) { $text = $facts | ConvertTo-Json -Depth 6 }
else {
    $L = New-Object System.Collections.ArrayList
    function Add-QALine([string]$s) { [void]$L.Add($s) }
    function Show-QAList($a) { $x = @($a | Where-Object { $_ }); if ($x.Count) { return ($x -join '; ') } return '-' }
    Add-QALine "Game facts (read only): $Game"
    Add-QALine "  Unity           $unity    Android package $package    $backend"
    Add-QALine "  Product name    $($facts.project.productName)    Android defines: $(if ($definesAndroid) { $definesAndroid } else { '-' })"
    Add-QALine "  git             $(if ($git.repo) { "branch $($git.branch) at $($git.commit); $($git.gameChanges) changed game file(s); Builds ignored: $($git.buildsIgnored)" } else { 'not a git repo' })"
    Add-QALine "  Packages        Newtonsoft $(if ($facts.packages.newtonsoft) { $facts.packages.newtonsoft } else { '-' }); Test Framework $(if ($facts.packages.testFramework) { $facts.packages.testFramework } else { '-' }); IAP $(if ($facts.packages.purchasing) { $facts.packages.purchasing } else { '-' }); uGUI $(if ($facts.packages.ugui) { $facts.packages.ugui } else { '-' })"
    Add-QALine "  SDKs            Athena GameOps: $(if ($athenaApp) { $athenaApp } else { '-' }); Firebase: $(Show-QAList $dirFirebase) (projects: $(Show-QAList $firebaseProjects)); Adjust: $(Show-QAList $dirAdjust); MAX: $(Show-QAList $dirMax); LevelPlay: $(Show-QAList $dirLevelPlay); AdMob: $(Show-QAList $dirAdMob)"
    Add-QALine "  Console         $(Show-QAList $dirConsole)    Obfuscator: $(Show-QAList $dirBeebyte)"
    Add-QALine "  Code            $($csFiles.Count) .cs files ($($runtimeFiles.Count) outside Editor folders); $($asmdefs.Count) asmdef(s)$(if ($notAuto.Count) { ', not auto-referenced: ' + (($notAuto | ForEach-Object { $_.name }) -join ', ') })"
    Add-QALine "  UI              base: $(Show-QAList $topUiBases)    managers: $(Show-QAList $uiManagers)"
    Add-QALine "  Cheat Panel     $(Show-QAList $cheatTypes)    #if CHEAT blocks: $cheatIfs"
    Add-QALine "  Save            $(Show-QAList $saveTypes)    PlayerPrefs writes: $prefsWrites"
    Add-QALine "  Tracking calls  $(Show-QAList $topSinks)"
    Add-QALine "  Level folders   $(Show-QAList ($dirLevels | Select-Object -First 6))"
    if ($kitRoot) { Add-QALine "  Kit             $($kitInfo.version) at $kitRoot; in this game: $(if ($kitInfo.installedInGame) { $kitInfo.installedInGame } else { 'not installed' }); profile: $(if ($kitInfo.profile) { $kitInfo.profile } else { 'none' }); stored in the kit as: $(if ($kitInfo.storedAs) { $kitInfo.storedAs } else { 'no' })" }
    else { Add-QALine '  Kit             not found: pass -Kit <QA-Kit folder> or set QA_KIT_ROOT for the PC checks and the kit store' }
    Add-QALine ''
    Add-QALine 'Kit fit (READY works as is, WORK a step for us, GAP the kit lacks it):'
    foreach ($r in $fit) { Add-QALine ("  {0,-5} {1,-22} {2}{3}" -f $r.verdict, $r.area, $r.seen, $(if ($r.do) { "`r`n" + (' ' * 30) + 'do: ' + $r.do } else { '' })) }
    foreach ($r in @($kitInfo.pc | Where-Object { -not $_.ok })) { Add-QALine ("  WORK  {0,-22} {1}`r`n{2}do: {3}" -f $r.check, $r.detail, (' ' * 30), $r.fix) }
    $text = $L -join "`r`n"
}
if ($Out) { [IO.File]::WriteAllText([IO.Path]::GetFullPath($Out), $text, (New-Object Text.UTF8Encoding($false))) }
$text
