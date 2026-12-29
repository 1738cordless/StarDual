@echo off
rem Double-click to build a signed Valley Duo APK into the "out" folder.
rem Uses the version number in src\ValleyDuo.Android\ValleyDuo.Android.csproj. Nothing is uploaded.
setlocal
cd /d "%~dp0"
for /f "tokens=3 delims=<>" %%v in ('findstr "<ApplicationDisplayVersion>" "src\ValleyDuo.Android\ValleyDuo.Android.csproj"') do set VER=%%v
if not exist out mkdir out
echo Building Valley Duo %VER%. This takes a few minutes...
powershell -NoProfile -ExecutionPolicy Bypass -File "scripts\build-release.ps1" -Version "%VER%" > "out\build-log.txt" 2>&1
if errorlevel 1 (
  echo.
  echo BUILD FAILED. The details are in out\build-log.txt
) else (
  echo.
  echo Done: out\ValleyDuo-%VER%.apk
)
echo.
pause
