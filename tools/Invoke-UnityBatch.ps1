<#
.SYNOPSIS
  Runs the game's pinned Unity editor (ProjectSettings/ProjectVersion.txt) in batchmode on this project and returns its exit code.
.DESCRIPTION
  Always uses the pinned editor (RULES R0.4) and always quits. Extra Unity arguments pass straight through,
  e.g. -ExecuteMethod QA.Automation.Editor.QABuild.BuildFromCommandLine -UnityArgs '-qaProfile','QA-Automation'.
  The editor path comes from the project profile (local.json, this PC); $env:QA_UNITY_EDITOR overrides it.
.EXAMPLE
  .\Invoke-UnityBatch.ps1 -ExecuteMethod QA.Automation.Editor.QAEditorApiDump.Dump -LogFile $env:TEMP\dump.log
#>
param(
    [string]$ExecuteMethod,
    [string]$LogFile,
    [string[]]$UnityArgs = @(),
    [string]$BuildProfile,
    [string]$ProjectPath,   # e.g. a subst path without spaces (Build-QA.ps1); defaults to this repo
    [switch]$NoQuit          # for -runTests, which quits by itself
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'ProjectLib.ps1')
$projectPath = if ($ProjectPath) { $ProjectPath } else { Get-QAProjectRoot }   # WP-AUTO step 5
$editor = $env:QA_UNITY_EDITOR
if (-not $editor) { . (Join-Path $PSScriptRoot 'ProjectLib.ps1'); $editor = (Get-QAProject).Local.unityEditor }   # WP-AUTO: this PC's settings in the project profile
if (-not (Test-Path $editor)) { throw "Pinned Unity editor not found: $editor" }

$pinned = (Get-Content (Join-Path $projectPath 'ProjectSettings\ProjectVersion.txt') | Select-String '^m_EditorVersion:').ToString().Split(':')[1].Trim()
if ($editor -notmatch [regex]::Escape($pinned)) { throw "Editor '$editor' is not the pinned version $pinned (RULES R0.4)" }

if (Test-Path (Join-Path $projectPath 'Temp\UnityLockfile')) {
    $lockOpen = $true
    try { [IO.File]::Open((Join-Path $projectPath 'Temp\UnityLockfile'), 'Open', 'ReadWrite', 'None').Close(); $lockOpen = $false } catch { }
    if ($lockOpen) { throw 'The project is open in another Unity instance. Close it first.' }
}

if (-not $LogFile) { $LogFile = Join-Path $env:TEMP ("qa-unity-{0:yyyyMMdd-HHmmss}.log" -f (Get-Date)) }

# -timestamps: every log line gets a time, so slow phases (e.g. the ~10 min exit/startup stalls) can be located
$argList = @('-batchmode', '-timestamps', '-projectPath', "`"$projectPath`"", '-logFile', "`"$LogFile`"")
if (-not $NoQuit) { $argList = @('-quit') + $argList }
if ($BuildProfile) { $argList += @('-activeBuildProfile', "`"$BuildProfile`"") } else { $argList += @('-buildTarget', 'Android') }
if ($ExecuteMethod) { $argList += @('-executeMethod', $ExecuteMethod) }
$argList += $UnityArgs

Write-Host "[QA][unity] $editor $($argList -join ' ')"
$started = Get-Date
# Not -Wait: in PowerShell 5.1 it waits for the whole process tree, and after a script compile Unity leaves helper
# daemons (bee/ILPP) that idle out after ~10 min. That was the "10 min exit hang" (WP-02). Wait for Unity.exe only.
$p = Start-Process -FilePath $editor -ArgumentList $argList -PassThru -NoNewWindow
$null = $p.Handle   # keeps the handle so ExitCode is readable after the wait (PS 5.1 quirk)
$p.WaitForExit()
$secs = [int]((Get-Date) - $started).TotalSeconds
Write-Host "[QA][unity] exit=$($p.ExitCode) after ${secs}s, log: $LogFile"
exit $p.ExitCode
