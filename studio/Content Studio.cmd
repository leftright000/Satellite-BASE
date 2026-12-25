@echo off
cd /d "%~dp0"
python st_sdk.py gui
if errorlevel 1 pause
