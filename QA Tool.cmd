@echo off
rem QA Automation Kit: double-click to open the QA Tool. PowerShell runs with -ExecutionPolicy Bypass for this one
rem process only; no setting of this PC is changed. The window opens in Edge; this console hides itself.
powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0tools\QATool\Start-QATool.ps1"
