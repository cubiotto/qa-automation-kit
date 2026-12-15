<#
.SYNOPSIS
  Restores the game-owned files that Unity and the game's own build tooling rewrite (EXECUTION_PLAN section 7).
.DESCRIPTION
  Restores only the known list and removes Unity's untracked .vsconfig. Any OTHER modified game-owned file
  is reported as UNEXPECTED and left untouched (exit code 2), so it can be investigated rather than hidden.
  -ListFile writes the changed game-owned files (before restoring) to a file, for the differential proof.
.EXAMPLE
  .\Restore-ToolingFiles.ps1 -WhatIf
  .\Restore-ToolingFiles.ps1 -ListFile $env:LOCALAPPDATA\QAAutomation\DinoDoku\Builds\x.tooling_changes.txt
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param([string]$ListFile)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ProjectLib.ps1'); $repo = Get-QAProjectRoot   # WP-AUTO step 5

# EXECUTION_PLAN section 7. Keep in sync with the table there.
$known = @(
    'Assets/google-services.json',
    'Assets/Plugins/Android/FirebaseApp.androidlib/res/values/google-services.xml',
    'Assets/StreamingAssets/google-services-desktop.json',
    'Assets/StreamingAssets/google-services-desktop.json.meta',
    'Assets/Plugins/Android/mainTemplate.gradle',
    'Assets/Plugins/Android/gradleTemplate.properties',
    'Assets/Plugins/Android/settingsTemplate.gradle',
    'ProjectSettings/AndroidResolverDependencies.xml',
    'ProjectSettings/GvhProjectSettings.xml',
    'Packages/packages-lock.json',
    # Re-saved during every Android build (WP-01). Byte-identical files are only reported as modified because Unity
    # writes LF and core.autocrlf=true.
    'Assets/MaxSdk/AppLovin/Editor/Dependencies.xml',                                 # AppLovin integration manager
    'Assets/Plugins/IngameDebugConsole/Sprites/IngameDebugConsoleSpriteAtlas.spriteatlas', # sprite atlas packing
    'Assets/Plugins/Android/FirebaseCrashlytics.androidlib/res/values/crashlytics_build_id.xml' # new Crashlytics build id per build
)

# Game-specific: the project's own solution files (named after its folder), and the files this game's own build tooling
# rewrites, from its profile (project.json gameCode.toolingFiles). For Dino Doku: its game-version asset.
$known += @("$(Split-Path $repo -Leaf).sln", "$(Split-Path $repo -Leaf).slnx")
$prof = Get-QAProject
if ($prof.gameCode -and $prof.gameCode.toolingFiles) { $known += @($prof.gameCode.toolingFiles | ForEach-Object { [string]$_ }) }

# Untracked files that build tooling creates and normally deletes itself. A failed build leaves them behind.
$leftovers = @(
    'Assets/Resources/PerformanceTestRunInfo.json',        # com.unity.test-framework.performance TestRunBuilder
    'Assets/Resources/PerformanceTestRunInfo.json.meta',
    'Assets/Resources/PerformanceTestRunSettings.json',
    'Assets/Resources/PerformanceTestRunSettings.json.meta'
)

Push-Location $repo
try {
    $changed = @(git status --porcelain -- . ':!Automation' ':!Assets/_Automation' ':!Assets/_Automation.meta' |
        Where-Object { $_ -and $_.Length -gt 3 -and -not (Test-QAIdeNoise $_) } |
        ForEach-Object { $_.Substring(3).Trim('"') } |
        Where-Object { $_ -ne '.vsconfig' })
    $changed = @($changed | Sort-Object)

    if ($ListFile) {
        $dir = Split-Path $ListFile -Parent
        if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Force $dir | Out-Null }
        [IO.File]::WriteAllLines($ListFile, [string[]]$changed, (New-Object Text.UTF8Encoding($false)))   # no BOM
        Write-Host "[QA][restore] wrote $($changed.Count) changed path(s) to $ListFile"
    }

    $toRestore = @($changed | Where-Object { $known -contains $_ })
    $toDelete = @($changed | Where-Object { $leftovers -contains $_ })
    $unexpected = @($changed | Where-Object { $known -notcontains $_ -and $leftovers -notcontains $_ })

    foreach ($f in $toRestore) {
        if (-not $PSCmdlet.ShouldProcess($f, 'git checkout')) { continue }
        # Another git client (IDE, desktop app) can hold .git/index.lock for a moment: retry briefly, never delete it.
        for ($try = 1; $try -le 10; $try++) {
            # PowerShell 5.1 with 'Stop' turns git's stderr (2>&1) into a terminating error before the retry can run
            $eap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
            try { $out = (& git checkout -- $f 2>&1 | Out-String) } finally { $ErrorActionPreference = $eap }
            if ($LASTEXITCODE -eq 0) { break }
            if ($out -notmatch 'index\.lock') { throw "[QA][restore] git checkout $f failed: $out" }
            Start-Sleep -Milliseconds 500
        }
        if ($LASTEXITCODE -ne 0) { throw "[QA][restore] $f : .git/index.lock stayed locked for 5 s" }
        Write-Host "[QA][restore] restored $f"
    }
    foreach ($f in $toDelete) {
        if ((git ls-files -- $f) -or -not (Test-Path $f)) { continue }   # never delete a tracked file
        if ($PSCmdlet.ShouldProcess($f, 'delete build leftover')) { Remove-Item $f -Force; Write-Host "[QA][restore] deleted leftover $f" }
    }
    if (Test-Path '.vsconfig') {
        if ($PSCmdlet.ShouldProcess('.vsconfig', 'delete')) { Remove-Item '.vsconfig' -Force; Write-Host '[QA][restore] removed .vsconfig' }
    }
    foreach ($f in $unexpected) { Write-Warning "[QA][restore] UNEXPECTED change, left as is: $f" }

    if ($unexpected.Count -gt 0) { exit 2 }
    Write-Host "[QA][restore] clean ($($toRestore.Count) restored)"
    exit 0
}
finally { Pop-Location }
