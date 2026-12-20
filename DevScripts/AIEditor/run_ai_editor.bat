@echo off
rem Starts the AI Editor (Python 3 standard library only) and opens it in the browser. Ctrl+C stops it
cd /d "%~dp0"
python ai_editor.py %*
if errorlevel 1 pause
