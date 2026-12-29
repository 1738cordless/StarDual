@echo off
rem Double-click to build, check, upload and publish the current version of Valley Duo.
rem It asks before anything goes public.
cd /d "%~dp0"
powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\publish-release.ps1"
echo.
pause
