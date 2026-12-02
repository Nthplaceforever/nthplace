@echo off
rem Starts the Nthplace brain with headset pairing over Wi-Fi, and opens the
rem dashboard. Double-click this file. Close the window to stop Nthplace.
rem
rem Agents from last time are started again. Extra arguments are passed on,
rem for example:  Nthplace.cmd backend=C:\code\api frontend=C:\code\web
title Nthplace
cd /d "%~dp0brain"

rem The download from nthplace.com carries its own Node in the node folder.
set "NPM_EXTRA="
if exist "%~dp0node\node.exe" (
  set "PATH=%~dp0node;%PATH%"
  set "NPM_EXTRA=--omit=dev"
)

where node >nul 2>nul
if errorlevel 1 (
  echo ------------------------------------------------------------
  echo Nthplace needs Node.js, and it is not installed on this PC.
  echo Install the current LTS version from https://nodejs.org,
  echo then close this window and double-click Nthplace.cmd again.
  echo ------------------------------------------------------------
  pause
  goto :eof
)
node preflight.mjs || goto :needs

if not exist node_modules (
  echo Downloading what Nthplace needs ^(first run only, about a minute, 400 MB^)...
  call npm install --no-audit --no-fund %NPM_EXTRA% || goto :install_failed
)
echo Starting Nthplace. The dashboard opens in your browser.
echo Keep this window open: closing it stops Nthplace.
start "" "http://127.0.0.1:4477"
node supervise.mjs --lan %*
if errorlevel 1 goto :failed
goto :eof

:needs
pause
goto :eof

:install_failed
echo.
echo Installing the brain's dependencies failed. The usual causes are no internet
echo connection, or a firewall or proxy blocking npm. The messages above say which.
echo Fix that, then double-click Nthplace.cmd again.
pause
goto :eof

:failed
echo.
echo Nthplace stopped with an error. See the messages above.
echo If it says the port is in use, Nthplace is already running in another window.
pause
