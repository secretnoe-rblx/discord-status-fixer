@echo off
taskkill /IM StatusFixerHelper.exe /F >nul 2>&1
echo StatusFixer helper stopped.
timeout /t 2 >nul
