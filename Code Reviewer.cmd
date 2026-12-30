@echo off
setlocal EnableExtensions DisableDelayedExpansion
title Code Reviewer
chcp 65001 >nul

rem Works next to the program and from the Desktop.
set "AppFolder=%~dp0"
if /I "%AppFolder%"=="%USERPROFILE%\Desktop\" set "AppFolder=%USERPROFILE%\Desktop\Personal\code-reviewer\artifacts\CodeReviewer\"
if not exist "%AppFolder%CodeReviewer.exe" set "AppFolder=%~dp0artifacts\CodeReviewer\"
if not exist "%AppFolder%CodeReviewer.exe" goto missing

"%AppFolder%CodeReviewer.exe" menu
if not "%errorlevel%"=="0" goto failed
exit /b 0

:missing
echo.
echo   CodeReviewer.exe was not found. Publish it first, as README.md describes.

:failed
echo.
pause
exit /b 1
