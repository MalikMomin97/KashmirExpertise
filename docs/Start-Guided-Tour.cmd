@echo off
rem Plays the guided tour on a practice copy of KashmirExpertise
powershell -NoProfile -STA -ExecutionPolicy Bypass -File "%~dp0tour\tour.ps1" %*
if errorlevel 1 pause
