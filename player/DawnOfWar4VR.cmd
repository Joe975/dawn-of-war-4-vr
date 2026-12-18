@echo off
rem Opens the Dawn of War IV VR installer window. This is a plain text file you can read in Notepad.
rem Windows marks files from a downloaded ZIP as blocked. This unblocks only this package's own
rem scripts so PowerShell's normal RemoteSigned policy runs them. The PowerShell console stays
rem open behind the window while it is open. It isn't started minimised: Windows passes that
rem to the installer window, which then opens blank.
setlocal
set "DOW4VR_APP=%~dp0app"
start "Dawn of War IV VR" powershell.exe -STA -NoProfile -ExecutionPolicy RemoteSigned -Command "Get-ChildItem -LiteralPath $env:DOW4VR_APP -File | Unblock-File; & (Join-Path $env:DOW4VR_APP 'Window.ps1')"
