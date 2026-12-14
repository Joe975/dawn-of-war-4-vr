@echo off
rem Opens the Dawn of War IV VR installer window. This is a plain text file you can read in Notepad.
start "" powershell.exe -STA -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%~dp0app\Window.ps1"
