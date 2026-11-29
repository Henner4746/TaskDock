@echo off
rem Beendet TaskDock (falls es laeuft) und stellt die normale Windows-Taskleiste wieder her.
start "" /wait "%~dp0TaskDock.exe" --restore
echo Die Windows-Taskleiste ist wieder da.
timeout /t 3 >nul
