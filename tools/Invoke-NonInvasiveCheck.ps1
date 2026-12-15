<#
.SYNOPSIS
  RULES R0.8 non-invasiveness proof, PC side. Writes contract_pc.json (REPORT_FORMATS section 9).
.DESCRIPTION
  Check 1  git: no committed change to a game-owned path since the baseline, and no modified game-owned file
           in the working tree.
  Check 1b differential (optional): a plain build and an automation build changed exactly the same
           game-owned files (the *.tooling_changes.txt lists written by Build-QA.ps1).
  Check 2  plain code: in the current Editor compile, no QA.Automation.Core.dll and no "QA.Automation" string
           in Assembly-CSharp.dll. For a plain APK (optional), no "QA.Automation" or "[QA][" string in the
           IL2CPP metadata. An automation APK (optional) is the positive control and must contain them.
           Unit tests (RULES R16.5): the plain Assembly-CSharp-Editor.dll has no "QA.Automation.UnitTests" (2a),
           and the automation APK has no "QA.Automation.UnitTests" or "[QA][unit]" (2f).
  Exit code 0 = all run checks pass, 1 = a check failed.
.EXAMPLE
  .\Invoke-NonInvasiveCheck.ps1
  .\Invoke-NonInvasiveCheck.ps1 -PlainApk a.apk -AutomationApk b.apk -PlainChanges a.tooling_changes.txt -AutomationChanges b.tooling_changes.txt
#>
param(
    [string]$Baseline,   # default: the profile's gameCode.frozenAt
    [string]$OutDir,
    [string]$PlainApk,
    [string]$AutomationApk,
    [string]$PlainChanges,
    [string]$AutomationChanges
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
. (Join-Path $PSScriptRoot 'ProjectLib.ps1'); $repo = Get-QAProjectRoot   # WP-AUTO step 5
if (-not $Baseline) { $Baseline = [string](Get-QAProject).gameCode.frozenAt }   # per game, not Dino Doku's 32176a6
if (-not $Baseline) { throw '[QA][contract] no frozen commit: set gameCode.frozenAt in the project profile, or pass -Baseline' }
$qaPaths = @(':!Automation', ':!Assets/_Automation', ':!Assets/_Automation.meta')
$checks = New-Object System.Collections.ArrayList

function Add-Check([string]$id, [string]$title, [bool]$ok, $details, [switch]$Skipped) {
    $mark = if ($Skipped) { 'SKIPPED' } elseif ($ok) { 'PASS' } else { 'FAIL' }
    [void]$checks.Add([ordered]@{ id = $id; title = $title; result = $mark; details = $details })
    Write-Host "[QA][contract] $mark $id $title"
}

function Read-Lines([string]$path) {
    # Plain strings only (Get-Content adds PS metadata that ConvertTo-Json would serialize); strip any BOM.
    return @([IO.File]::ReadAllLines($path) | ForEach-Object { ([string]$_).Trim([char]0xFEFF).Trim() } | Where-Object { $_ } | Sort-Object)
}

function Get-FileHits([byte[]]$bytes, [string[]]$needles) {
    $text = [Text.Encoding]::GetEncoding(28591).GetString($bytes)   # Latin-1: one char per byte
    $hits = [ordered]@{}
    foreach ($n in $needles) {
        $count = 0; $i = 0
        while (($i = $text.IndexOf($n, $i, [StringComparison]::Ordinal)) -ge 0) { $count++; $i += $n.Length }
        $hits[$n] = $count
    }
    return $hits
}

function Get-ApkAssetHits([string]$apk, [string]$needle) {
    # D-026: baked specs end up in Unity's serialized asset files under assets/; count the marker in all of them
    $zip = [IO.Compression.ZipFile]::OpenRead($apk)
    try {
        $total = 0; $where = @()
        foreach ($entry in @($zip.Entries | Where-Object { $_.FullName -like 'assets/*' -and $_.Length -gt 0 -and $_.Length -lt 400MB })) {
            $ms = New-Object IO.MemoryStream
            $s = $entry.Open(); $s.CopyTo($ms); $s.Close()
            $c = (Get-FileHits $ms.ToArray() @($needle))[$needle]
            if ($c -gt 0) { $total += $c; $where += "$($entry.FullName)x$c" }
        }
        return @{ count = $total; entries = $where }
    }
    finally { $zip.Dispose() }
}

function Get-ApkMetadataHits([string]$apk) {
    $zip = [IO.Compression.ZipFile]::OpenRead($apk)
    try {
        $entry = $zip.Entries | Where-Object { $_.FullName -like '*Metadata/global-metadata.dat' } | Select-Object -First 1
        if (-not $entry) { throw "no IL2CPP global-metadata.dat in $apk" }
        $ms = New-Object IO.MemoryStream
        $s = $entry.Open(); $s.CopyTo($ms); $s.Close()
        $hits = Get-FileHits $ms.ToArray() @('QA.Automation', '[QA][', 'QA.Automation.UnitTests', '[QA][unit]')
        $hits['entry'] = $entry.FullName
        return $hits
    }
    finally { $zip.Dispose() }
}

Push-Location $repo
try {
    # Check 1: git
    $committed = @(git diff --name-only $Baseline HEAD -- . @qaPaths | Where-Object { $_ })
    $working = @(git status --porcelain -- . @qaPaths | Where-Object { $_ -and -not (Test-QAIdeNoise $_) })
    Add-Check 'R0.8-1' "no game-owned change since $Baseline (committed + working tree)" (($committed.Count + $working.Count) -eq 0) ([ordered]@{
            head = (git rev-parse --short HEAD).Trim(); committed = $committed; workingTree = $working })

    # Check 1b: differential build changes
    if ($PlainChanges -and $AutomationChanges) {
        $a = Read-Lines $PlainChanges
        $b = Read-Lines $AutomationChanges
        $diff = @(Compare-Object $a $b | ForEach-Object { "$($_.SideIndicator) $($_.InputObject)" })
        Add-Check 'R0.8-1b' 'plain and automation builds change the same game-owned files' ($diff.Count -eq 0) ([ordered]@{
                plain = $a; automation = $b; difference = $diff })
    }

    # Check 2: current Editor compile (meaningful when classic Android, i.e. no QA_AUTOMATION, is active)
    $sa = Join-Path $repo 'Library\ScriptAssemblies'
    if (Test-Path $sa) {
        $core = Test-Path (Join-Path $sa 'QA.Automation.Core.dll')
        $acs = Join-Path $sa 'Assembly-CSharp.dll'
        $acsHits = if (Test-Path $acs) { (Get-FileHits ([IO.File]::ReadAllBytes($acs)) @('QA.Automation'))['QA.Automation'] } else { -1 }
        $qaDlls = @(Get-ChildItem $sa -Filter 'QA.Automation*.dll' | Select-Object -ExpandProperty Name)
        # the unit tests compile into Assembly-CSharp-Editor only with QA_AUTOMATION (RULES R16.5, WP-U0)
        $ace = Join-Path $sa 'Assembly-CSharp-Editor.dll'
        $unitHits = if (Test-Path $ace) { (Get-FileHits ([IO.File]::ReadAllBytes($ace)) @('QA.Automation.UnitTests'))['QA.Automation.UnitTests'] } else { 0 }
        Add-Check 'R0.8-2a' 'plain Editor compile has no automation runtime code or unit tests' ((-not $core) -and $acsHits -eq 0 -and $unitHits -eq 0) ([ordered]@{
                unitTestHitsInEditorAssembly = $unitHits
                qaAssemblies = $qaDlls; note = 'QA.Automation.Editor.dll is editor-only and never enters a player build'
                coreAssemblyPresent = $core; assemblyCSharpHits = $acsHits })
    }

    if ($PlainApk) {
        $h = Get-ApkMetadataHits $PlainApk
        Add-Check 'R0.8-2b' 'plain APK contains no automation code (IL2CPP metadata)' (($h['QA.Automation'] + $h['[QA][']) -eq 0) ([ordered]@{
                apk = (Split-Path $PlainApk -Leaf); hits = $h })
        $s = Get-ApkAssetHits $PlainApk 'qa-spec/1.0'
        Add-Check 'R0.8-2d' 'plain APK contains no QA specs or test manifest (D-026)' ($s.count -eq 0) ([ordered]@{
                apk = (Split-Path $PlainApk -Leaf); marker = 'qa-spec/1.0'; hits = $s.count; entries = $s.entries })
    }
    if ($AutomationApk) {
        $h = Get-ApkMetadataHits $AutomationApk
        $runtimeCodeExists = Test-Path (Join-Path $repo 'Assets\_Automation\Kit\Core')
        Add-Check 'R0.8-2c' 'positive control: automation APK does contain automation code' (($h['QA.Automation'] + $h['[QA][']) -gt 0) ([ordered]@{
                apk = (Split-Path $AutomationApk -Leaf); hits = $h
                note = $(if ($runtimeCodeExists) { 'proves the scan can see our strings' } else { 'skipped: no runtime QA code exists yet (Assets/_Automation/Kit/Core arrives in WP-02)' }) }) -Skipped:(-not $runtimeCodeExists)
        Add-Check 'R0.8-2f' 'automation APK contains no unit-test code (RULES R16.5)' (($h['QA.Automation.UnitTests'] + $h['[QA][unit]']) -eq 0) ([ordered]@{
                apk = (Split-Path $AutomationApk -Leaf); needles = 'QA.Automation.UnitTests, [QA][unit] (literals survive obfuscation)'; hits = ($h['QA.Automation.UnitTests'] + $h['[QA][unit]']) })
        $s = Get-ApkAssetHits $AutomationApk 'qa-spec/1.0'
        $specsExist = Test-Path (Get-QASpecDir)
        Add-Check 'R0.8-2e' 'positive control: automation APK does contain the baked specs' ($s.count -gt 0) ([ordered]@{
                apk = (Split-Path $AutomationApk -Leaf); marker = 'qa-spec/1.0'; hits = $s.count; entries = $s.entries }) -Skipped:(-not $specsExist)
    }
}
finally { Pop-Location }

$failed = @($checks | Where-Object { $_.result -eq 'FAIL' }).Count
$report = [ordered]@{
    schema = 'qa-contract-pc/1.0'; generatedAt = (Get-Date).ToUniversalTime().ToString('o')
    baseline = $Baseline; result = $(if ($failed -eq 0) { 'PASS' } else { 'FAIL' }); checks = $checks
}
if (-not $OutDir) { $OutDir = Join-Path $repo 'Automation\DebugLogs\contract' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$path = Join-Path $OutDir ("contract_pc_{0:yyyyMMdd-HHmmss}.json" -f (Get-Date))
[IO.File]::WriteAllText($path, ($report | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding($false)))
Write-Host "[QA][contract] $($report.result) -> $path"
if ($failed -gt 0) { exit 1 } else { exit 0 }
