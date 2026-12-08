@echo off
chcp 65001 >nul
cd /d "%~dp0..\..\src\DupeFinderPro"
echo Filewitch 빌드 후 실행합니다...
dotnet run -c Debug > "%~dp0run-log.txt" 2>&1
if errorlevel 1 (echo 실패: run-log.txt 를 확인하세요 & pause)
