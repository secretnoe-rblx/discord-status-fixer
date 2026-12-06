@echo off
chcp 65001 >nul
title StatusFixer for Discord Web - helper
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-helper.ps1"
