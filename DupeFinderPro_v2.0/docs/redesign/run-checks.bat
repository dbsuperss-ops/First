@echo off
chcp 65001 >nul
set "T=%~d0\dupe-checks-tmp"
if not exist "%T%" mkdir "%T%"
set "TMP=%T%"
set "TEMP=%T%"
cd /d "%~dp0..\..\tests\DupeFinderPro.Checks"
echo 검사 프로그램 실행 중...
dotnet run -c Debug > "%~dp0checks-log.txt" 2>&1
echo exit=%errorlevel% >> "%~dp0checks-log.txt"
