@echo off
setlocal EnableDelayedExpansion
cd /d "%~dp0"
title Solo Player - GitHub Sync

echo ========================================================
echo               Solo Player - GitHub Sync
echo ========================================================
echo.

echo [1/3] Staging changes...
git add .

echo [2/3] Checking for commits...
git diff-index --quiet HEAD --
if errorlevel 1 (
    set /p commit_msg="Enter commit message (or press Enter for 'Update'): "
    if "!commit_msg!"=="" set commit_msg=Update
    git commit -m "!commit_msg!"
) else (
    echo No local changes to commit, proceeding to push...
)

echo.
echo [3/3] Pushing to GitHub (origin main)...
git push -u origin main

if errorlevel 1 (
    echo.
    echo ========================================================
    echo [NOTICE] If a browser window opened, click 'Authorize'.
    echo If it failed, please check your internet or login.
    echo ========================================================
) else (
    echo.
    echo ========================================================
    echo   SUCCESS: Synced successfully with your GitHub repo!
    echo ========================================================
)

echo.
pause
