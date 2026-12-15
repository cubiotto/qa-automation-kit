<#
.SYNOPSIS
  Builds one QA Build Profile to an APK and restores the tooling rewrites afterwards (EXECUTION_PLAN WP-01).
.DESCRIPTION
  1. Refresh both QA profiles from the game's global Player Settings (classic Android active).
  2. Build with -activeBuildProfile, so editor scripts compile with the profile's defines.
  3. Re-activate classic Android, so the Editor is back to the game's own defines.
  4. Record which game-owned files the build changed (<apk>.tooling_changes.txt), then restore them.
  Output goes to <repo>\Builds\QA by default (git-ignored). Nothing is committed or uploaded.
  Do not use -SkipRefresh for builds that feed the differential proof (R0.8-1b): the refresh step also absorbs
  the Firebase desktop-JSON regeneration left by the previous build, so skipping it makes the lists differ.
  -AllowGameChanges (WP-V4): build with the owner's seeded bug in the game code, to check that the Live Validator
  catches it on a device. The modified game files are listed as seeds (console, <apk>.seeds.txt, and the APK name
  gets _SEEDED) and are never reverted by this script: revert them yourself (git checkout -- <file>).
.EXAMPLE
  .\Build-QA.ps1 -Profile QA-Baseline-Dev
  .\Build-QA.ps1 -Profile QA-Automation -OutDir D:\QABuilds
  .\Build-QA.ps1 -Profile QA-Automation -AllowGameChanges
#>
param(
    [Parameter(Mandatory = $true)][ValidateSet('QA-Baseline-Dev', 'QA-Automation')][string]$Profile,
    [string]$OutDir,                                                 # default <project>\Builds\QA, git-ignored by the game's /Builds/ rule (D-024)
    [switch]$SkipRefresh,
    [switch]$AllowGameChanges
)

$ErrorActionPreference = 'Stop'
$tools = $PSScriptRoot
. (Join-Path $tools 'ProjectLib.ps1'); $repo = Get-QAProjectRoot   # WP-AUTO step 5
if (-not $OutDir) { $OutDir = Join-Path $repo 'Builds\QA' }
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'

# Step 4b-f (2026-10-22): a game map changed after its generated code was written would build an app that silently
# lacks the change (only the code checks regenerate it). Refuse, in plain words.
foreach ($map in @(Get-ChildItem (Join-Path $repo 'Automation\Projects') -Recurse -Filter 'game_map.json' -ErrorAction SilentlyContinue)) {
    $game = Split-Path (Split-Path $map.FullName -Parent) -Leaf
    $gen = Join-Path $repo "Assets\_Automation\$game\Adapter\Generated\${game}GameMap.g.cs"
    if ((Test-Path $gen) -and $map.LastWriteTimeUtc -gt (Get-Item $gen).LastWriteTimeUtc) {
        throw "[QA][build] $game's game map changed after its generated code was written: run Code checks (Invoke-UnitTests.ps1) first, so the build has the change."
    }
}
$commit = (git -C $repo rev-parse --short HEAD).Trim()
$dirty = @(git -C $repo status --porcelain -- . ':!Automation' ':!Assets/_Automation' ':!Assets/_Automation.meta' | Where-Object { $_ -and -not (Test-QAIdeNoise $_) })
$seeds = @()
if ($dirty.Count -gt 0) {
    if (-not $AllowGameChanges) { throw "[QA][build] game-owned files are already modified; run Restore-ToolingFiles.ps1 first (or -AllowGameChanges for a seeded bug):`n$($dirty -join "`n")" }
    $seeds = @($dirty | ForEach-Object { $_.Substring(3).Trim() })
    foreach ($s in $seeds) { Write-Host "[QA][build] SEEDED game change (built in, never reverted by this script): $s" }
}
$name = "$((Get-QAProject).id)_${Profile}_${stamp}_${commit}" + $(if ($seeds.Count -gt 0) { '_SEEDED' } else { '' })
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path $OutDir).Path
$apk = Join-Path $OutDir "$name.apk"
$logs = Join-Path $OutDir 'logs'
New-Item -ItemType Directory -Force $logs | Out-Null

function Invoke-Step([string]$label, [scriptblock]$body) {
    Write-Host "[QA][build] === $label"
    & $body
    if ($LASTEXITCODE -ne 0) { throw "[QA][build] step '$label' failed with exit code $LASTEXITCODE" }
}

if ($seeds.Count -gt 0) { [IO.File]::WriteAllText((Join-Path $OutDir "$name.seeds.txt"), ($seeds -join "`r`n") + "`r`n", (New-Object System.Text.UTF8Encoding($false))) }

# The game's settingsTemplate.gradle builds a file:/// URI from the project path, and Gradle rejects a path
# with a space ("Cannot convert URI ... to a file"). If the repo path has one, Unity is given a temporary
# subst drive mapped to the parent folder instead. Same files on disk; the mapping is removed afterwards.
$unityProject = $repo
$substDrive = $null
if ($repo -match ' ') {
    $leaf = Split-Path $repo -Leaf
    $parent = Split-Path $repo -Parent
    if ($leaf -match ' ') { throw "[QA][build] the repo folder name '$leaf' has a space; Gradle can't build from it" }
    $letter = @('Q', 'R', 'S', 'T', 'U', 'V', 'W', 'X', 'Y', 'Z') | Where-Object { -not (Test-Path "${_}:\") } | Select-Object -First 1
    if (-not $letter) { throw '[QA][build] no free drive letter for subst' }
    $substDrive = "${letter}:"
    subst $substDrive $parent
    if ($LASTEXITCODE -ne 0) { throw "[QA][build] subst $substDrive failed" }
    $unityProject = Join-Path "$substDrive\" $leaf
    Write-Host "[QA][build] project path has a space; Unity uses $unityProject (subst $substDrive -> $parent)"
}

try {
    if (-not $SkipRefresh) {
        Invoke-Step 'refresh profiles' { & "$tools\Invoke-UnityBatch.ps1" -ProjectPath $unityProject -ExecuteMethod 'QA.Automation.Editor.QABuildProfiles.CreateOrUpdateFromCommandLine' -LogFile "$logs\$name.1-refresh.log" }
        & "$tools\Restore-ToolingFiles.ps1" | Out-Host   # the refresh itself may regenerate IDE files
    }
    Invoke-Step "build $Profile" {
        & "$tools\Invoke-UnityBatch.ps1" -ProjectPath $unityProject -BuildProfile "Assets/_Automation/$((Get-QAProject).id)/BuildProfiles/$Profile.asset" `
            -ExecuteMethod 'QA.Automation.Editor.QABuild.BuildFromCommandLine' `
            -UnityArgs @('-qaProfile', $Profile, '-qaOut', "`"$($apk.Replace($repo, $unityProject))`"") -LogFile "$logs\$name.2-build.log"
    }
}
finally {
    # Always try to leave the Editor on the game's own defines and the tree restored.
    & "$tools\Invoke-UnityBatch.ps1" -ProjectPath $unityProject -ExecuteMethod 'QA.Automation.Editor.QABuildProfiles.ActivateClassicAndroidFromCommandLine' -LogFile "$logs\$name.3-classic.log" | Out-Host
    # the switch applies at the next compile: one plain open recompiles without QA defines (R0.8 check 2a)
    & "$tools\Invoke-UnityBatch.ps1" -ProjectPath $unityProject -LogFile "$logs\$name.4-plain.log" | Out-Host
    if ($substDrive) { subst $substDrive /D; Write-Host "[QA][build] removed subst $substDrive" }
    # D-026: the baked specs normally disappear after the build; a failed build can leave them (QA-owned path)
    $baked = Join-Path (Get-QAGameDir) 'Configs\Resources'
    if (Test-Path $baked) { Remove-Item $baked -Recurse -Force; Remove-Item "$baked.meta" -Force -ErrorAction SilentlyContinue; Write-Host '[QA][build] removed leftover baked specs' }
    & "$tools\Restore-ToolingFiles.ps1" -ListFile (Join-Path $OutDir "$name.tooling_changes.txt") | Out-Host
    $restoreExit = $LASTEXITCODE
}

if (-not (Test-Path $apk)) { throw "[QA][build] no APK produced; see $logs\$name.2-build.log" }
Write-Host "[QA][build] APK: $apk"
Write-Host "[QA][build] build info: $([IO.Path]::ChangeExtension($apk, '.build_info.json'))"
Write-Host "[QA][build] tooling changes: $(Join-Path $OutDir "$name.tooling_changes.txt")"
if ($restoreExit -ne 0 -and $seeds.Count -gt 0) {
    # the restore leaves the seeds in place (they are not tooling files): only other leftovers are unexpected
    $left = @(git -C $repo status --porcelain -- . ':!Automation' ':!Assets/_Automation' ':!Assets/_Automation.meta' | Where-Object { $_ -and -not (Test-QAIdeNoise $_) } | ForEach-Object { $_.Substring(3).Trim() })
    $other = @($left | Where-Object { $seeds -notcontains $_ })
    if ($other.Count -eq 0) { $restoreExit = 0; Write-Host "[QA][build] SEEDED build: $($seeds.Count) seed(s) left in place, as asked. Revert with: git checkout -- $($seeds -join ' ')" }
}
if ($restoreExit -ne 0) { Write-Warning '[QA][build] unexpected game-owned changes were left in place; investigate before committing.'; exit 2 }
exit 0
