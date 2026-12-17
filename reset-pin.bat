@echo off
rem For a forgotten Admin PIN: closes Condor PreFlight, removes the PIN, and opens it again.
cd /d "%~dp0"
if not exist CondorPreFlight.exe ( echo CondorPreFlight.exe is not in this folder. & pause & exit /b 1 )
taskkill /im CondorPreFlight.exe /f >nul 2>&1
start /wait "" CondorPreFlight.exe --reset-pin
start "" CondorPreFlight.exe
