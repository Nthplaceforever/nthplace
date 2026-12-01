@echo off
rem Starts the Nthplace brain with headset pairing over Wi-Fi, and opens the
rem dashboard. Double-click this file. Close the window to stop Nthplace.
rem
rem Agents from last time are started again. Extra arguments are passed on,
rem for example:  Nthplace.cmd backend=C:\code\api frontend=C:\code\web
title Nthplace
cd /d "%~dp0brain"
if not exist node_modules (
  echo Installing the brain's dependencies ^(first run only^)...
  call npm install || goto :failed
)
start "" "http://127.0.0.1:4477"
node supervise.mjs --lan %*
if errorlevel 1 goto :failed
goto :eof

:failed
echo.
echo Nthplace stopped with an error. See the messages above.
pause
