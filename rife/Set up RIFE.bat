@echo off
echo ClipGuard Media Player: set up RIFE 48p
echo Close the Media Player first. Needs the 4 vs-mlrt v15.16 files (see README).
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0rife\set-up-rife.ps1"
