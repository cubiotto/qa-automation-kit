# The project profile (WP-AUTO step 1, D-066, SIGNATURE_INDEX section 12): one game's settings and where its knowledge
# lives, read by every PC tool. Dot-source it:  . (Join-Path $PSScriptRoot 'ProjectLib.ps1')
#   Get-QAProject [-Id <game>]   the profile with absolute paths and this PC's settings (local.json) merged
#   Test-QAProject [-Plant]      the profile against the project (Unity version, package, folders, this PC's tools)
#   Get-QAKnownBugs              the knowledge base's findings table as plain rows
#   Set-QALocalSettings          this PC's settings (Unity editor, adb, phones)
# PowerShell 5.1, ASCII only.


# The Projects folder, found from this file each time: the functions may be loaded from inside another function (a
# dot-source there gives them no script scope; the 2026-10-07 Sync failure "0 project profiles in :").
# WP-AUTO step 5: the game project the tools work on. QA_PROJECT_ROOT (the QA Tool sets it from its project picker, or
# you set it when running a script from the kit); otherwise the Unity project this Tools folder sits in (two levels up).
function Get-QAProjectRoot {
    if ($env:QA_PROJECT_ROOT) { return [IO.Path]::GetFullPath($env:QA_PROJECT_ROOT) }
    $kit = Get-QAKitRoot
    if ($kit) {
        # in the kit: the project picked last in the QA Tool (projects.local.json, this PC only)
        $list = Get-QAKitProjects
        if ($list.current -and (Test-Path $list.current)) { return [IO.Path]::GetFullPath($list.current) }
        throw "[QA][project] no project chosen: open the QA Tool and add or pick one (or set QA_PROJECT_ROOT to a Unity project folder)"
    }
    return (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
}
# The kit folder when these tools run from the kit (kit.json next to tools\), else $null (tools inside a game repo).
function Get-QAKitRoot {
    $k = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
    if (Test-Path (Join-Path $k 'kit.json')) { return $k }
    $k2 = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))     # from tools\QATool
    if (Test-Path (Join-Path $k2 'kit.json')) { return $k2 }
    return $null
}
# This PC's project list in the kit: { current, projects: [ { root, title } ] }.
function Get-QAKitProjects {
    $kit = Get-QAKitRoot; if (-not $kit) { return [pscustomobject]@{ current = $null; projects = @() } }
    $p = Join-Path $kit 'projects.local.json'
    if (-not (Test-Path $p)) { return [pscustomobject]@{ current = $null; projects = @() } }
    return (Read-QAProjectJson $p)
}
function Set-QAKitProjects($List) { $kit = Get-QAKitRoot; if ($kit) { Write-QAProjectJson $List (Join-Path $kit 'projects.local.json') } }
function Get-QAProjectsDir { return (Join-Path (Get-QAProjectRoot) 'Automation\Projects') }
# A line of 'git status --porcelain' that is code-editor noise, not a game change: .vsconfig, and an untracked solution or
# project file Unity writes at the project root on its first open (<folder>.sln/.slnx, *.csproj). Found in the
# installation rehearsal (2026-10-26): a fresh clone got Dino-Rehearsal.slnx and every guard refused to build.
function Test-QAIdeNoise([string]$Line) { return ($Line -match '\.vsconfig"?$' -or $Line -match '^\?\? "?[^/\\]+\.(sln|slnx|csproj)"?$') }
# The game's own automation folder under Assets\_Automation (the one next to Kit), from the profile's adapter path.
function Get-QAGameDir { $p = Get-QAProject; return (Split-Path $p.Paths.'code.adapter' -Parent) }
# The master copy of the expected results (project.json expected.master).
function Get-QASpecDir { return (Get-QAProject).Paths.'expected.master' }
function Read-QAProjectJson([string]$Path) { return ([IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) | ConvertFrom-Json) }
function Write-QAProjectJson($Obj, [string]$Path) { [IO.File]::WriteAllText($Path, ($Obj | ConvertTo-Json -Depth 8), (New-Object Text.UTF8Encoding($false))) }

# The default settings of this PC, found where the tools have always looked.
function New-QALocalDefaults($Profile) {
    $ver = $Profile.unity.version
    $editor = @("D:\Unity\Hub\Editor\$ver\Editor\Unity.exe", "C:\Program Files\Unity\Hub\Editor\$ver\Editor\Unity.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $editor) { $editor = "C:\Program Files\Unity\Hub\Editor\$ver\Editor\Unity.exe" }
    $phones = @([pscustomobject]@{ serial = '127.0.0.1:5555'; name = 'BlueStacks' })   # the interim test device (D-021)
    return [pscustomobject][ordered]@{
        comment = 'This PC only (never committed): the Unity editor, adb and the phones the tools may use.'
        unityEditor = $editor
        adb = (Join-Path $env:LOCALAPPDATA 'Android\Sdk\platform-tools\adb.exe')
        phones = $phones
        preferredPhone = $phones[0].serial
    }
}

# The profile, with Root (the Unity project), ProfileDir, Paths (every named path made absolute) and Local merged in.
# One folder in Projects -> that one; otherwise -Id or $env:QA_PROJECT.
function Get-QAProject([string]$Id) {
    if (-not $Id) { $Id = $env:QA_PROJECT }
    $projectsDir = Get-QAProjectsDir
    $dirs = @(Get-ChildItem $projectsDir -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'project.json') })
    if (-not $Id) {
        if ($dirs.Count -ne 1) { throw "[QA][project] $($dirs.Count) project profiles in $($projectsDir): name one with -Id or QA_PROJECT" }
        $dir = $dirs[0].FullName
    } else {
        $dir = Join-Path $projectsDir $Id
        if (-not (Test-Path (Join-Path $dir 'project.json'))) { throw "[QA][project] no profile for '$Id' in $($projectsDir)" }
    }
    $p = Read-QAProjectJson (Join-Path $dir 'project.json')
    $root = [IO.Path]::GetFullPath((Join-Path $dir $p.unity.projectRoot))
    $local = $null; $localPath = Join-Path $dir 'local.json'
    if (Test-Path $localPath) { $local = Read-QAProjectJson $localPath }
    else { $local = New-QALocalDefaults $p; Write-QAProjectJson $local $localPath }
    $paths = [ordered]@{}
    foreach ($group in 'builds', 'expected', 'knowledge', 'code') {
        $node = $p.$group; if (-not $node) { continue }
        foreach ($prop in $node.PSObject.Properties) {
            if ($prop.Value -is [string] -and $prop.Value -match '[/\\]') { $paths["$group.$($prop.Name)"] = [IO.Path]::GetFullPath((Join-Path $root $prop.Value)) }
        }
    }
    if ($p.reports) { $paths['reports'] = [IO.Path]::GetFullPath((Join-Path $root $p.reports)) }
    $p | Add-Member -NotePropertyName Root -NotePropertyValue $root -Force
    $p | Add-Member -NotePropertyName ProfileDir -NotePropertyValue $dir -Force
    $p | Add-Member -NotePropertyName Paths -NotePropertyValue ([pscustomobject]$paths) -Force
    $p | Add-Member -NotePropertyName Local -NotePropertyValue $local -Force
    return $p
}

# This PC's settings: only the keys given change (unityEditor, adb, phones, preferredPhone).
function Set-QALocalSettings($Project, [hashtable]$Values) {
    $path = Join-Path $Project.ProfileDir 'local.json'
    $local = Read-QAProjectJson $path
    foreach ($k in $Values.Keys) {
        if ($k -notin @('unityEditor', 'adb', 'phones', 'preferredPhone')) { throw "[QA][project] '$k' is not a setting of this PC" }
        $local | Add-Member -NotePropertyName $k -NotePropertyValue $Values[$k] -Force
    }
    Write-QAProjectJson $local $path
    $Project.Local = $local
    return $local
}

# Does the profile match the project? Rows {check, ok, level (error|warning), detail}. -Plant: also runs the control
# PROJ-C1 (a copy of the profile with a wrong package must be caught) and reports whether it was caught.
function Test-QAProject($Project, [switch]$Plant) {
    if (-not $Project) { $Project = Get-QAProject }
    $rows = New-Object System.Collections.ArrayList
    $add = { param($check, $ok, $detail, $level) [void]$rows.Add([pscustomobject][ordered]@{ check = $check; ok = [bool]$ok; level = $(if ($level) { $level } else { 'error' }); detail = $detail }) }

    $verFile = Join-Path $Project.Root 'ProjectSettings\ProjectVersion.txt'
    $ver = if (Test-Path $verFile) { ((Get-Content $verFile | Select-String '^m_EditorVersion:').ToString().Split(':')[1]).Trim() } else { '(no ProjectVersion.txt)' }
    & $add 'Unity version' ($ver -eq $Project.unity.version) "profile $($Project.unity.version), project $ver"

    $pkg = Get-QAProjectPackage $Project.Root
    & $add 'Android package' ($pkg -eq $Project.android.package) "profile $($Project.android.package), project $pkg"

    foreach ($prop in $Project.Paths.PSObject.Properties) {
        & $add "path $($prop.Name)" (Test-Path $prop.Value) $prop.Value
    }
    foreach ($r in @($Project.gameCode.qaRoots)) { & $add "QA root $r" (Test-Path (Join-Path $Project.Root $r)) $r }
    & $add 'Unity editor on this PC' ((Test-Path $Project.Local.unityEditor) -and ($Project.Local.unityEditor -match [regex]::Escape($Project.unity.version))) $Project.Local.unityEditor 'warning'
    & $add 'adb on this PC' (Test-Path $Project.Local.adb) $Project.Local.adb 'warning'

    if ($Plant) {
        # PROJ-C1: the same checks on a copy whose package is wrong must turn red
        $bad = $Project | ConvertTo-Json -Depth 8 | ConvertFrom-Json
        $bad.android.package = 'com.planted.wrong.package'
        $pkgRow = (Test-QAProject $bad) | Where-Object { $_.check -eq 'Android package' }
        & $add 'control PROJ-C1 (planted wrong package is caught)' (-not $pkgRow.ok) $(if (-not $pkgRow.ok) { 'caught: ' + $pkgRow.detail } else { 'NOT caught: the package check is blind' })
    }
    return , $rows.ToArray()
}

# The Android package the Unity project builds (ProjectSettings.asset, applicationIdentifier.Android).
function Get-QAProjectPackage([string]$Root) {
    $f = Join-Path $Root 'ProjectSettings\ProjectSettings.asset'
    if (-not (Test-Path $f)) { return '(no ProjectSettings.asset)' }
    $lines = Get-Content $f
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match '^\s*applicationIdentifier:\s*$') {
            for ($j = $i + 1; $j -lt [Math]::Min($i + 12, $lines.Count); $j++) {
                if ($lines[$j] -match '^\s+Android:\s*(\S+)') { return $Matches[1] }
                if ($lines[$j] -notmatch '^\s{4}') { break }
            }
        }
    }
    return '(not set)'
}

# Kit 0.2.0 (SIGNATURE_INDEX section 24): the QA build profiles carry the kit's SDK adapter defines
# (QABuildProfiles.SdkAdapters), so they must be made by the kit that is installed. Makes or refreshes them in a Unity
# batch run (about a minute) when a profile is missing, or when Builds\QA\profiles-kit-version.txt (written by
# QABuildProfiles.CreateOrUpdate) is not the installed kit's version; -Force always. A new game no longer needs a test
# build before its first code check. Returns plain lines. Writes only the game's BuildProfiles folder and Builds\QA.
function Update-QABuildProfiles([string]$LogDir, [switch]$Force) {
    $p = Get-QAProject
    $kitVer = Get-QAKitVersionIn $p.Root
    $marker = Join-Path $p.Root 'Builds\QA\profiles-kit-version.txt'
    $made = if (Test-Path $marker) { ([IO.File]::ReadAllText($marker)).Trim() } else { '(none)' }
    $missing = @(@($p.Paths.'builds.automation', $p.Paths.'builds.baseline') | Where-Object { $_ -and -not (Test-Path $_) })
    $why = $null
    if ($Force) { $why = 'asked' }
    elseif ($missing.Count) { $why = 'a build profile is missing' }
    elseif ($made -ne $kitVer) { $why = "they were made by kit $made, the installed kit is $kitVer" }
    if (-not $why) { return , @("[QA][build] build profiles are up to date (kit $kitVer)") }
    if (-not $LogDir) { $LogDir = Join-Path $p.Root 'Builds\QA\logs' }
    New-Item -ItemType Directory -Force $LogDir | Out-Null
    $kit = Get-QAKitRoot
    $batch = if ($kit) { Join-Path $kit 'tools\Invoke-UnityBatch.ps1' } else { Join-Path $PSScriptRoot 'Invoke-UnityBatch.ps1' }
    $log = Join-Path $LogDir 'profiles.log'
    Write-Host "[QA][build] making the build profiles ($why), about a minute"
    & $batch -ExecuteMethod 'QA.Automation.Editor.QABuildProfiles.CreateOrUpdateFromCommandLine' -LogFile $log | Out-Host
    $code = $LASTEXITCODE; $global:LASTEXITCODE = 0
    if ($code -ne 0) { throw "[QA][build] making the build profiles failed (Unity exit $code): see $log" }
    $sdk = @(Select-String -Path $log -Pattern '\[QA\]\[build\] SDK adapters: (.*)$' | ForEach-Object { $_.Matches[0].Groups[1].Value } | Select-Object -Last 1)
    return , @("[QA][build] build profiles made ($why). SDK adapters: $(if ($sdk.Count) { $sdk[0] } else { 'see ' + $log })")
}

# The findings table of the knowledge base: rows {id, severity, status, summary}. Only rows with a severity and a status
# (the main table); the short "behaviour notes" tables under it are left out.
function Get-QAKnownBugs($Project) {
    if (-not $Project) { $Project = Get-QAProject }
    $kb = $Project.Paths.'knowledge.knowledgeBase'
    if (-not $kb -or -not (Test-Path $kb)) { return , @() }
    $in = $false; $out = New-Object System.Collections.ArrayList
    foreach ($line in [IO.File]::ReadAllLines($kb, [Text.Encoding]::UTF8)) {
        if ($line.StartsWith($Project.knowledge.findingsSection)) { $in = $true; continue }
        if ($in -and $line -match '^## ') { break }
        if (-not $in -or $line -notmatch '^\| F-\d+') { continue }
        $c = @($line.Trim('|').Split('|') | ForEach-Object { $_.Trim() })
        if ($c.Count -lt 5 -or $c[1] -notmatch '^(High|Med|Low|Med-High|Low-Med)') { continue }
        $status = ($c[2] -replace '\*\*', '' -replace '\s+by the.*$', '').Trim()
        $summary = $c[3]; if ($summary.Length -gt 240) { $summary = $summary.Substring(0, 237) + '...' }
        [void]$out.Add([pscustomobject][ordered]@{ id = $c[0]; severity = $c[1]; status = $status; summary = $summary })
    }
    return , $out.ToArray()
}

# ---------------------------------------------------------------- the kit's projects (WP-AUTO step 5 phase 3)
# Used by the QA Tool's Projects page and usable by hand. They write only inside the game's QA roots
# (Assets\_Automation, Automation) and the kit's own .state folder; never a game file.
# A file's SHA256, kept in memory by path and read again only when its size or time changed (speed: the Projects page
# compares about 600 files on every visit).
if (-not $script:QAHashCache) { $script:QAHashCache = @{} }
function Get-QAHash($File) {
    $k = $File.FullName; $s = "$($File.Length)|$($File.LastWriteTimeUtc.Ticks)"
    $hit = $script:QAHashCache[$k]
    if ($hit -and $hit.s -eq $s) { return $hit.h }
    $h = (Get-FileHash $k -Algorithm SHA256).Hash
    $script:QAHashCache[$k] = @{ s = $s; h = $h }
    return $h
}
function Get-QAKitInfo {
    $kit = Get-QAKitRoot; if (-not $kit) { return $null }
    $j = Read-QAProjectJson (Join-Path $kit 'kit.json')
    return [pscustomobject][ordered]@{ root = $kit; version = [string]$j.version; unityKit = (Join-Path $kit 'unity\_Automation\Kit'); state = (Join-Path $kit '.state') }
}
# The kit version stamped in a game (Assets\_Automation\Kit\kit.version.txt); '(no stamp)' for an older copy, $null for none.
function Get-QAKitVersionIn([string]$Root) {
    $f = Join-Path $Root 'Assets\_Automation\Kit\kit.version.txt'
    if (Test-Path $f) { return ([IO.File]::ReadAllText($f).Trim()) }
    if (Test-Path (Join-Path $Root 'Assets\_Automation\Kit')) { return '(no stamp)' }
    return $null
}
function Get-QAUnityVersionIn([string]$Root) {
    $vf = Join-Path $Root 'ProjectSettings\ProjectVersion.txt'
    if (-not (Test-Path $vf)) { return $null }
    return ((Get-Content $vf | Select-String '^m_EditorVersion:').ToString().Split(':')[1]).Trim()
}
# Is this a Unity game folder the kit can work on? Rows {check, ok, required, detail}.
function Test-QAGameFolder([string]$Root) {
    $rows = New-Object System.Collections.ArrayList
    $add = { param($c, $ok, $req, $d) [void]$rows.Add([pscustomobject][ordered]@{ check = $c; ok = [bool]$ok; required = [bool]$req; detail = $d }) }
    $exists = $Root -and (Test-Path $Root -PathType Container)
    & $add 'The folder exists' $exists $true $Root
    if (-not $exists) { return , $rows.ToArray() }
    & $add 'It has an Assets folder' (Test-Path (Join-Path $Root 'Assets') -PathType Container) $true 'Assets'
    $ver = Get-QAUnityVersionIn $Root
    & $add 'It is a Unity project' ([bool]$ver) $true $(if ($ver) { "Unity $ver" } else { 'no ProjectSettings\ProjectVersion.txt' })
    $pkg = Get-QAProjectPackage $Root
    & $add 'It builds for Android' ($pkg -notmatch '^\(') $true $pkg
    $git = Test-Path (Join-Path $Root '.git')
    & $add 'It is a git repo' $git $false 'git shows what the kit added; the kit commits nothing'
    if ($git) {
        # the tools keep builds, backups and their own files in Builds\QA: a game that does not ignore Builds would see them as new files
        $null = git -C $Root check-ignore -q 'Builds/QA/x' 2>$null; $ign = ($LASTEXITCODE -eq 0); $global:LASTEXITCODE = 0
        & $add 'Its git ignores Builds' $ign $false $(if ($ign) { 'QA builds and the tools'' own files stay out of git' } else { 'add /Builds/ to the game''s .gitignore (ask the developers), or git will list Builds\QA as new files' })
    }
    return , $rows.ToArray()
}
# The kit's Unity part compared with the copy in a game: {kitVersion, gameVersion, added, changed, removed, same}.
function Get-QAKitDiff([string]$Root) {
    $kit = Get-QAKitInfo; if (-not $kit) { throw '[QA][kit] no kit here (kit.json)' }
    $dst = Join-Path $Root 'Assets\_Automation\Kit'
    $hashes = {
        param($dir)
        $h = @{}
        if (Test-Path $dir) { foreach ($f in (Get-ChildItem $dir -Recurse -File)) { $h[$f.FullName.Substring($dir.Length + 1)] = Get-QAHash $f } }
        return $h
    }
    $a = & $hashes $kit.unityKit; $b = & $hashes $dst
    $added = @($a.Keys | Where-Object { -not $b.ContainsKey($_) } | Sort-Object)
    $changed = @($a.Keys | Where-Object { $b.ContainsKey($_) -and $b[$_] -ne $a[$_] } | Sort-Object)
    $removed = @($b.Keys | Where-Object { -not $a.ContainsKey($_) } | Sort-Object)
    return [pscustomobject][ordered]@{ kitVersion = $kit.version; gameVersion = (Get-QAKitVersionIn $Root); added = $added; changed = $changed; removed = $removed
        same = ($added.Count + $changed.Count + $removed.Count -eq 0) }
}
# Puts the kit's Unity part into a game as Assets\_Automation\Kit; the old copy is kept in the kit's .state\backups first.
# Returns plain lines. Only Assets\_Automation\Kit (and Kit.meta) is written.
function Update-QAKitInProject([string]$Root) {
    $kit = Get-QAKitInfo; if (-not $kit) { throw '[QA][kit] no kit here (kit.json)' }
    $diff = Get-QAKitDiff $Root
    if ($diff.same) { return , @("The automation in this game is already the kit's version ($($kit.version)): nothing to copy.") }
    $qa = Join-Path $Root 'Assets\_Automation'; $dst = Join-Path $qa 'Kit'
    $lines = New-Object System.Collections.ArrayList
    if (Test-Path $dst) {
        $bak = Join-Path $kit.state ("backups\{0}_{1:yyyyMMdd-HHmmss}\Kit" -f (Split-Path $Root -Leaf), (Get-Date))
        New-Item -ItemType Directory -Force $bak | Out-Null
        Copy-Item (Join-Path $dst '*') $bak -Recurse -Force
        [void]$lines.Add("Kept the old copy ($($diff.gameVersion)) in $bak.")
    }
    New-Item -ItemType Directory -Force $dst | Out-Null
    $null = & robocopy $kit.unityKit $dst /MIR /R:1 /W:1 /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { throw "[QA][kit] copying the kit into $dst failed (robocopy $LASTEXITCODE)" }
    $global:LASTEXITCODE = 0
    $meta = Join-Path (Split-Path $kit.unityKit -Parent) 'Kit.meta'
    if ((Test-Path $meta) -and -not (Test-Path (Join-Path $qa 'Kit.meta'))) { Copy-Item $meta $qa }
    [void]$lines.Add("Copied the kit $($kit.version) into Assets\_Automation\Kit: $($diff.added.Count) new, $($diff.changed.Count) changed, $($diff.removed.Count) removed file(s).")
    [void]$lines.Add('Nothing outside Assets\_Automation was touched. Run the code checks next, so Unity compiles the new copy.')
    return , $lines.ToArray()
}
# Adds a game to this PC's list in the kit and makes it the current one. A game that already has a project profile is
# only added to the list. A new one gets a profile from the template, its own QA folders and the kit's Unity part.
function Add-QAKitProject([string]$Root, [string]$Title, [string]$Id) {
    $kit = Get-QAKitInfo; if (-not $kit) { throw '[QA][kit] adding a project needs the kit (kit.json)' }
    $Root = [IO.Path]::GetFullPath($Root.Trim().Trim('"').TrimEnd('\'))
    # kit 0.2.0: assign first. Test-QAGameFolder returns its rows as one array (return , rows), so piping the call itself
    # gave Where-Object the whole array as one item and this guard never refused a folder (found by the qa-onboard helpers)
    $folderRows = Test-QAGameFolder $Root
    $bad = @($folderRows | Where-Object { $_.required -and -not $_.ok })
    if ($bad.Count) { throw "[QA][kit] this is not a Unity game folder: $(($bad | ForEach-Object { $_.check + ' (' + $_.detail + ')' }) -join '; ')" }
    $lines = New-Object System.Collections.ArrayList
    $profiles = @(Get-ChildItem (Join-Path $Root 'Automation\Projects') -Directory -ErrorAction SilentlyContinue | Where-Object { Test-Path (Join-Path $_.FullName 'project.json') })
    if ($profiles.Count -ge 1) {
        $p = Read-QAProjectJson (Join-Path $profiles[0].FullName 'project.json'); $Id = $p.id; $Title = $p.title
        [void]$lines.Add("It already has a project profile ($Id): nothing in the game folder was changed.")
    } elseif ($stored = Find-QAStoredGame (Get-QAProjectPackage $Root)) {
        # 6d: the kit already has this game's automation (same Android package): get it instead of starting blank
        $Id = $stored
        foreach ($l in (Get-QAGameFromKit $Root $Id)) { [void]$lines.Add($l) }
        foreach ($l in (Update-QAKitInProject $Root)) { [void]$lines.Add($l) }
        $Title = (Read-QAProjectJson (Join-Path $Root "Automation\Projects\$Id\project.json")).title
    } else {
        if (-not $Title) { $Title = Split-Path $Root -Leaf }
        $Title = ($Title -replace '["\\]', '').Trim()
        if (-not $Id) { $Id = $Title -replace '[^A-Za-z0-9]', '' }
        if ($Id -notmatch '^[A-Za-z][A-Za-z0-9]{1,30}$' -or $Id -eq 'Kit') { throw "[QA][kit] '$Id' cannot be the game's short name: 2 to 31 letters and digits, starting with a letter, not Kit" }
        $frozen = ''
        if (Test-Path (Join-Path $Root '.git')) { $frozen = ([string](git -C $Root rev-parse --short HEAD 2>$null)).Trim(); $global:LASTEXITCODE = 0 }
        $ver = Get-QAUnityVersionIn $Root; $pkg = Get-QAProjectPackage $Root
        $t = [IO.File]::ReadAllText((Join-Path $kit.root 'templates\project\project.json'), [Text.Encoding]::UTF8)
        $t = $t.Replace('<Game title>', $Title).Replace('<Game>', $Id).Replace('<Unity version>', $ver).Replace('<android package>', $pkg).Replace('<game commit when automation started>', $frozen)
        $dir = Join-Path $Root "Automation\Projects\$Id"
        New-Item -ItemType Directory -Force $dir | Out-Null
        [IO.File]::WriteAllText((Join-Path $dir 'project.json'), $t, (New-Object Text.UTF8Encoding($false)))
        [void]$lines.Add("Wrote the project profile Automation\Projects\$Id\project.json (Unity $ver, package $pkg$(if ($frozen) { ", expected results frozen at $frozen" })).")
        foreach ($d in "Assets\_Automation\$Id\Adapter", "Assets\_Automation\$Id\BuildProfiles", "Assets\_Automation\$Id\Configs\Specs", "Automation\Docs\SpecSources\$Id", 'Automation\DebugLogs') {
            New-Item -ItemType Directory -Force (Join-Path $Root $d) | Out-Null
        }
        $docs = Join-Path $Root 'Automation\Docs'
        if (-not (Test-Path (Join-Path $docs 'KNOWLEDGE_BASE.md'))) { [IO.File]::WriteAllText((Join-Path $docs 'KNOWLEDGE_BASE.md'), "# $Title - what QA knows`r`n`r`n## 14. Findings`r`n`r`n| ID | Severity | Status | Summary | Where |`r`n|---|---|---|---|---|`r`n") }
        if (-not (Test-Path (Join-Path $docs 'DECISIONS.md'))) { [IO.File]::WriteAllText((Join-Path $docs 'DECISIONS.md'), "# $Title - decisions`r`n") }
        [void]$lines.Add("Made the game's own QA folders: Assets\_Automation\$Id (adapter, build profiles, expected results) and Automation (profile, sheets, reports, notes).")
        foreach ($l in (Update-QAKitInProject $Root)) { [void]$lines.Add($l) }
        foreach ($l in (Add-QAGitExclude $Root)) { [void]$lines.Add($l) }
        [void]$lines.Add("Next: onboard the game (game map, adapter, expected results). In Claude Code, open the kit folder and say: onboard $Title. Then Save to the kit on the Projects page.")
    }
    $list = Get-QAKitProjects
    $items = @(@($list.projects) | Where-Object { $_ -and $_.root -and ([IO.Path]::GetFullPath($_.root) -ne $Root) })
    # rehearsal 2026-10-26: a second copy of the same game shows its folder name, so the list can tell them apart
    $shown = $Title; if (@($items | Where-Object { $_.title -eq $Title }).Count) { $shown = "$Title ($(Split-Path $Root -Leaf))" }
    $items += [pscustomobject][ordered]@{ root = $Root; title = $shown }
    Set-QAKitProjects ([pscustomobject][ordered]@{ current = $Root; projects = $items })
    [void]$lines.Add("$Title is in this PC's project list and is now the current project.")
    return , $lines.ToArray()
}
# Makes a game in this PC's list the current one.
function Select-QAKitProject([string]$Root) {
    $list = Get-QAKitProjects
    $Root = [IO.Path]::GetFullPath($Root)
    if (-not (@($list.projects) | Where-Object { $_.root -and [IO.Path]::GetFullPath($_.root) -eq $Root })) { throw "[QA][kit] $Root is not in this PC's project list: add it first" }
    Set-QAKitProjects ([pscustomobject][ordered]@{ current = $Root; projects = @($list.projects) })
}
# What this PC needs for a game: rows {check, ok, detail, fix}. Nothing is installed or changed.
function Test-QAPc([string]$UnityVersion) {
    $rows = New-Object System.Collections.ArrayList
    $add = { param($c, $ok, $d, $fix) [void]$rows.Add([pscustomobject][ordered]@{ check = $c; ok = [bool]$ok; detail = $d; fix = $(if ($ok) { '' } else { $fix }) }) }
    if ($UnityVersion) {
        $roots = @('D:\Unity\Hub\Editor', "$env:ProgramFiles\Unity\Hub\Editor")
        $sec = Join-Path $env:APPDATA 'UnityHub\secondaryInstallPath.json'
        if (Test-Path $sec) { try { $s = ([IO.File]::ReadAllText($sec)).Trim().Trim('"'); if ($s) { $roots += $s } } catch { } }
        $ed = $roots | ForEach-Object { Join-Path $_ "$UnityVersion\Editor\Unity.exe" } | Where-Object { Test-Path $_ } | Select-Object -First 1
        & $add "Unity $UnityVersion" ([bool]$ed) $(if ($ed) { $ed } else { 'not found in ' + ($roots -join ', ') }) "Install Unity $UnityVersion with Android Build Support from Unity Hub."
    }
    $adb = @((Join-Path $env:LOCALAPPDATA 'Android\Sdk\platform-tools\adb.exe')) + @(Get-Command adb.exe -ErrorAction SilentlyContinue | ForEach-Object { $_.Source }) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    & $add 'adb (talks to the phone)' ([bool]$adb) $(if ($adb) { $adb } else { 'not found' }) 'Install Android SDK Platform-Tools (Android Studio, or the platform-tools zip from developer.android.com).'
    $edge = @("${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe", "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
    & $add 'Microsoft Edge (shows the QA Tool)' ([bool]$edge) $(if ($edge) { $edge } else { 'not found: the QA Tool opens in the default browser instead' }) 'Install Microsoft Edge.'
    $git = Get-Command git.exe -ErrorAction SilentlyContinue | Select-Object -First 1
    & $add 'git (gets and updates the kit)' ([bool]$git) $(if ($git) { $git.Source } else { 'not found' }) 'Install Git for Windows.'
    return , $rows.ToArray()
}

# ---------------------------------------------------------------- the kit's game store (owner review 6d, 2026-10-23)
# Each game's own automation is kept in the kit as games\<Game>, in the same layout as in the game:
#   Assets\_Automation\<Game>\ (+ .meta)   adapter, expected results, build profiles
#   Automation\                           profile, game map, sheets, notes (not the reports, not this PC's local.json)
# Save copies the game's set into the kit (then commit the kit to share it); Get copies the kit's set into the game.
# Both keep the copy they replace in the kit's .state\backups. Nothing outside these folders is written.
function Get-QAGameId([string]$Root) {
    $p = @(Get-ChildItem (Join-Path $Root 'Automation\Projects') -Directory -ErrorAction SilentlyContinue | Where-Object { Test-Path (Join-Path $_.FullName 'project.json') })
    if ($p.Count -ge 1) { return (Read-QAProjectJson (Join-Path $p[0].FullName 'project.json')).id }
    return $null
}
# The game's set as {relative path: SHA256}, from a base folder laid out like a game (the game itself, or games\<Game>).
function Get-QAGameSet([string]$Base, [string]$Id) {
    $h = @{}
    $parts = @("Assets\_Automation\$Id", 'Automation')
    foreach ($part in $parts) {
        $dir = Join-Path $Base $part
        if (-not (Test-Path $dir)) { continue }
        foreach ($f in (Get-ChildItem $dir -Recurse -File -Force)) {
            $rel = $f.FullName.Substring($Base.TrimEnd('\').Length + 1)
            if ($rel -match '^Automation\\DebugLogs\\' -or $f.Name -eq 'local.json') { continue }
            $h[$rel] = Get-QAHash $f
        }
    }
    $meta = Join-Path $Base "Assets\_Automation\$Id.meta"
    if (Test-Path $meta) { $h["Assets\_Automation\$Id.meta"] = Get-QAHash (Get-Item $meta) }
    return $h
}
# The game's set against the kit's copy: {id, inKit, same, onlyGame, onlyKit, changed, gameNewer, kitNewer, files}.
function Get-QAGameStoreDiff([string]$Root) {
    $kit = Get-QAKitInfo; if (-not $kit) { throw '[QA][kit] no kit here (kit.json)' }
    $id = Get-QAGameId $Root; if (-not $id) { throw "[QA][kit] $Root has no project profile" }
    $store = Join-Path $kit.root "games\$id"
    $g = Get-QAGameSet $Root $id; $k = Get-QAGameSet $store $id
    $onlyGame = @($g.Keys | Where-Object { -not $k.ContainsKey($_) } | Sort-Object)
    $onlyKit = @($k.Keys | Where-Object { -not $g.ContainsKey($_) } | Sort-Object)
    $changed = @($g.Keys | Where-Object { $k.ContainsKey($_) -and $k[$_] -ne $g[$_] } | Sort-Object)
    # which side was edited last, by the newest file that differs
    $t = { param($b, $list) $m = [datetime]::MinValue; foreach ($r in $list) { $p = Join-Path $b $r; if (Test-Path $p) { $w = (Get-Item $p).LastWriteTimeUtc; if ($w -gt $m) { $m = $w } } }; $m }
    $tg = & $t $Root ($onlyGame + $changed); $tk = & $t $store ($onlyKit + $changed)
    return [pscustomobject][ordered]@{ id = $id; inKit = (Test-Path $store); same = ($onlyGame.Count + $onlyKit.Count + $changed.Count -eq 0)
        onlyGame = $onlyGame; onlyKit = $onlyKit; changed = $changed; gameNewer = ($tg -gt $tk); kitNewer = ($tk -gt $tg) }
}
# Mirrors the set from one base to another (robocopy per part), keeping the replaced copy in the kit's .state\backups.
function Copy-QAGameSet([string]$From, [string]$To, [string]$Id, [string]$Label) {
    $kit = Get-QAKitInfo
    $bak = Join-Path $kit.state ("backups\{0}_{1}_{2:yyyyMMdd-HHmmss}" -f $Id, $Label, (Get-Date)); $kept = $false
    foreach ($part in @("Assets\_Automation\$Id", 'Automation')) {
        $src = Join-Path $From $part; $dst = Join-Path $To $part
        if (Test-Path $dst) { $kept = $true; New-Item -ItemType Directory -Force (Join-Path $bak $part) | Out-Null; $null = & robocopy $dst (Join-Path $bak $part) /E /XD DebugLogs /XF local.json /R:1 /W:1 /NFL /NDL /NJH /NJS /NP }
        if (-not (Test-Path $src)) { continue }
        New-Item -ItemType Directory -Force $dst | Out-Null
        # /MIR inside the set only: the reports (DebugLogs) and this PC's local.json are neither copied nor removed
        $null = & robocopy $src $dst /MIR /XD DebugLogs /XF local.json /R:1 /W:1 /NFL /NDL /NJH /NJS /NP
        if ($LASTEXITCODE -ge 8) { throw "[QA][kit] copying $part failed (robocopy $LASTEXITCODE)" }
    }
    $meta = "Assets\_Automation\$Id.meta"
    if (Test-Path (Join-Path $From $meta)) { New-Item -ItemType Directory -Force (Split-Path (Join-Path $To $meta) -Parent) | Out-Null; Copy-Item (Join-Path $From $meta) (Join-Path $To $meta) -Force }
    $global:LASTEXITCODE = 0
    return $(if ($kept) { $bak } else { $null })   # $null: there was nothing to keep
}
# Saves the game's automation into the kit's store (games\<Game>). Commit the kit repo afterwards to share it.
function Save-QAGameToKit([string]$Root) {
    $kit = Get-QAKitInfo; $d = Get-QAGameStoreDiff $Root
    if ($d.same) { return , @("The kit already has this game's automation as it is here: nothing to save.") }
    $bak = Copy-QAGameSet $Root (Join-Path $kit.root "games\$($d.id)") $d.id 'kit'
    return , @("Saved $($d.id)'s automation into the kit (games\$($d.id)): $($d.onlyGame.Count) new, $($d.changed.Count) changed, $($d.onlyKit.Count) removed file(s).$(if ($bak) { " The kit's old copy is in $bak." })",
        'To share it with the team, commit the kit repo (git) and push it when you are ready.')
}
# Gets the kit's copy of the game's automation into the game. In a game repo that does not track these folders, they are
# listed in the repo's .git\info\exclude (this PC only, never committed), so the developers' git stays clean.
function Get-QAGameFromKit([string]$Root, [string]$Id) {
    $kit = Get-QAKitInfo
    if (-not $Id) { $Id = Get-QAGameId $Root }
    if (-not $Id -or -not (Test-Path (Join-Path $kit.root "games\$Id"))) { throw "[QA][kit] the kit has no automation for '$Id'" }
    $bak = Copy-QAGameSet (Join-Path $kit.root "games\$Id") $Root $Id 'game'
    $lines = @("Copied the kit's automation for $Id into the game: Assets\_Automation\$Id and Automation. $(if ($bak) { "This game's old copy is in $bak." } else { '' })")
    foreach ($l in (Add-QAGitExclude $Root)) { $lines += [string]$l }
    return , $lines
}
# Lists the QA folders in the game repo's .git\info\exclude when the repo does not track them (a developers' repo).
function Add-QAGitExclude([string]$Root) {
    if (-not (Test-Path (Join-Path $Root '.git'))) { return , @() }
    $tracked = @(git -C $Root ls-files -- 'Assets/_Automation' 'Automation' 2>$null); $global:LASTEXITCODE = 0
    if ($tracked.Count) { return , @('This repo tracks its QA folders itself, so nothing was added to its git exclude list.') }
    $ex = Join-Path $Root '.git\info\exclude'
    $have = if (Test-Path $ex) { @(Get-Content $ex) } else { @() }
    # + the editor files Unity writes at the root on a fresh clone's first open (rehearsal 2026-10-26); tracked ones are
    # not affected by an exclude list
    $want = @('/Assets/_Automation/', '/Assets/_Automation.meta', '/Automation/', '/Builds/QA/', '/*.sln', '/*.slnx', '/*.csproj')
    $add = @($want | Where-Object { $have -notcontains $_ })
    if (-not $add.Count) { return , @() }
    New-Item -ItemType Directory -Force (Split-Path $ex -Parent) | Out-Null
    Add-Content -Path $ex -Value (@('# QA Automation Kit: QA files on this PC only (never committed)') + $add) -Encoding ascii
    return , @("The QA folders are in this repo's .git\info\exclude (this PC only), so they never show in the developers' git.")
}
# A stored game whose Android package is this one (to offer its automation when the game is added).
function Find-QAStoredGame([string]$Package) {
    $kit = Get-QAKitInfo; if (-not $kit) { return $null }
    foreach ($pj in @(Get-ChildItem (Join-Path $kit.root 'games') -Recurse -Filter 'project.json' -ErrorAction SilentlyContinue | Where-Object { $_.FullName -match '\\Automation\\Projects\\[^\\]+\\project\.json$' })) {
        $p = Read-QAProjectJson $pj.FullName
        if ($p.android.package -eq $Package) { return $p.id }
    }
    return $null
}
