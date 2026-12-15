<#
.SYNOPSIS
  Packs this skill for import into another Claude: dist\qa-onboard.zip and dist\qa-onboard.skill (the same zip),
  with the skill folder at the root of the archive, as Claude expects.
.DESCRIPTION
  Checks the skill first with the same rules as the skill-creator validator: exactly one SKILL.md, allowed front matter
  keys only, a kebab-case name of 64 characters or less, a description of 1024 characters or less without angle
  brackets, a compatibility line of 500 characters or less. Leaves out evals at the skill root, __pycache__,
  node_modules, *.pyc and .DS_Store. Archive entries use forward slashes (Compress-Archive in Windows PowerShell 5.1
  writes backslashes, which other systems read as one long file name).
  Read-only for the skill folder; writes only the two files in -Out.
.EXAMPLE
  & "D:\Automation Projects\QA-Kit\.claude\skills\qa-onboard\scripts\Export-Skill.ps1"
#>
param(
    [string]$Out    # default: the dist folder of the QA-Kit this skill sits in
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$skillDir = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$skillName = Split-Path $skillDir -Leaf
if (-not $Out) {
    $kit = Split-Path (Split-Path (Split-Path $skillDir -Parent) -Parent) -Parent   # QA-Kit\.claude\skills\<name>
    $Out = Join-Path $kit 'dist'
}

# ------------------------------------------------------------------ check
$problems = New-Object System.Collections.Generic.List[string]
$skillMds = @(Get-ChildItem $skillDir -Recurse -File -Filter 'SKILL.md')
if ($skillMds.Count -ne 1) { $problems.Add("there must be exactly one SKILL.md, found $($skillMds.Count)") }
$md = [IO.File]::ReadAllText((Join-Path $skillDir 'SKILL.md'))
$m = [regex]::Match($md, '\A---\r?\n(.*?)\r?\n---', 'Singleline')
if (-not $m.Success) { $problems.Add('SKILL.md has no front matter between --- lines') }
$front = @{}
if ($m.Success) {
    foreach ($line in ($m.Groups[1].Value -split '\r?\n')) {
        $kv = [regex]::Match($line, '^([A-Za-z][A-Za-z0-9-]*):\s*(.*)$')
        if ($kv.Success) { $front[$kv.Groups[1].Value] = $kv.Groups[2].Value.Trim().Trim('"') }
    }
}
$allowed = @('name', 'description', 'license', 'allowed-tools', 'metadata', 'compatibility')
foreach ($k in $front.Keys) { if ($allowed -notcontains $k) { $problems.Add("front matter key '$k' is not allowed (allowed: $($allowed -join ', '))") } }
$name = [string]$front['name']
if ($name -notmatch '^[a-z0-9]+(-[a-z0-9]+)*$') { $problems.Add("name '$name' must be kebab-case") }
if ($name.Length -gt 64) { $problems.Add("name is $($name.Length) characters (max 64)") }
if ($name -ne $skillName) { $problems.Add("name '$name' differs from the folder name '$skillName'") }
$desc = [string]$front['description']
if (-not $desc) { $problems.Add('description is empty') }
if ($desc.Length -gt 1024) { $problems.Add("description is $($desc.Length) characters (max 1024)") }
if ($desc -match '[<>]') { $problems.Add('description must not contain angle brackets') }
$compat = [string]$front['compatibility']
if ($compat.Length -gt 500) { $problems.Add("compatibility is $($compat.Length) characters (max 500)") }
"[skill] $name : description $($desc.Length)/1024 characters, compatibility $($compat.Length)/500"
if ($problems.Count -gt 0) {
    $problems | ForEach-Object { "[skill] PROBLEM: $_" }
    throw "[skill] not exported: $($problems.Count) problem(s)"
}

# ------------------------------------------------------------------ pack
function Test-Excluded([string]$rel) {
    $parts = $rel -split '/'
    if ($parts | Where-Object { $_ -eq '__pycache__' -or $_ -eq 'node_modules' }) { return $true }
    if ($parts.Count -gt 1 -and $parts[0] -eq 'evals') { return $true }
    $leaf = $parts[-1]
    return ($leaf -eq '.DS_Store' -or $leaf -like '*.pyc')
}

New-Item -ItemType Directory -Force $Out | Out-Null
$zipPath = Join-Path $Out "$skillName.zip"
$skillPath = Join-Path $Out "$skillName.skill"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
$files = 0; $skipped = 0
$zip = [System.IO.Compression.ZipFile]::Open($zipPath, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem $skillDir -Recurse -File | Sort-Object FullName) {
        $rel = $f.FullName.Substring($skillDir.Length).TrimStart('\', '/').Replace('\', '/')
        if (Test-Excluded $rel) { $skipped++; continue }
        $entry = "$skillName/$rel"
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.FullName, $entry, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        $files++
    }
}
finally { $zip.Dispose() }
Copy-Item $zipPath $skillPath -Force

# ------------------------------------------------------------------ read it back
$check = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $names = @($check.Entries | ForEach-Object { $_.FullName })
    $bad = @($names | Where-Object { $_ -match '\\' -or -not $_.StartsWith("$skillName/") })
    if (-not ($names -contains "$skillName/SKILL.md")) { throw "[skill] the archive has no $skillName/SKILL.md" }
    if ($bad.Count -gt 0) { throw "[skill] $($bad.Count) archive entries are not under $skillName/ with forward slashes" }
}
finally { $check.Dispose() }
$kb = [math]::Round((Get-Item $zipPath).Length / 1KB, 1)
"[skill] wrote $zipPath ($files files, $kb KB, $skipped left out)"
"[skill] wrote $skillPath (the same archive)"
