@echo off
REM ============================================================================
REM  Arcane Launcher - clear the "downloaded from the internet" mark
REM ============================================================================
REM  Windows tags files extracted from a downloaded .zip with a "Mark-of-the-Web"
REM  flag. For an unsigned build, that flag is what makes Microsoft Defender
REM  SmartScreen show the "Windows protected your PC" warning before the launcher
REM  starts.
REM
REM  This script removes ONLY that flag, and ONLY from the files in this folder.
REM  It does NOT disable SmartScreen and does NOT change any system setting.
REM  It is the scripted equivalent of right-clicking the file, opening Properties,
REM  and ticking "Unblock".
REM ============================================================================
echo Removing the downloaded-from-internet mark from this folder...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%~dp0.' -Recurse -File | Unblock-File"
echo.
echo Done. You can now run Arcane.App.exe without the SmartScreen prompt.
pause
