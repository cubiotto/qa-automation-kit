<#
.SYNOPSIS
  Runs the Code Scanner alone (WP-U1, RULES R16.2): the game's code and data against the owner's expectations,
  before any build. No device, no build.
.DESCRIPTION
  A thin wrapper: Invoke-UnitTests.ps1 -Filter QA.Automation.UnitTests.Scanner (UNIT-SCAN-001 and the control
  UNIT-SCAN-901), with the same safety steps (QA-Automation profile for the run, then classic Android, a plain open
  and Restore-ToolingFiles.ps1).
  Report: Automation\DebugLogs\unit\<ts>\scan\scan_report.html (every expectation with PASS / FAIL / NOT FOUND and
  the file:line in the game code), code_facts.json (every fact the scan read), scan_report.md / .json.
.EXAMPLE
  .\Invoke-CodeScan.ps1
.EXAMPLE
  .\Invoke-CodeScan.ps1 -AllowGameChanges     # after seeding a bug in the game code on purpose
#>
param(
    [switch]$AllowGameChanges,
    [switch]$RoslynProbe,
    [switch]$KeepEditorProfile
)
$ErrorActionPreference = 'Stop'
& "$PSScriptRoot\Invoke-UnitTests.ps1" -Filter 'QA.Automation.UnitTests.Scanner' -AllowGameChanges:$AllowGameChanges -KeepEditorProfile:$KeepEditorProfile -RoslynProbe:$RoslynProbe
exit $LASTEXITCODE
