@echo off
cd /d "%~dp0"
set "GODOT=%LOCALAPPDATA%\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe"
start "" "%GODOT%" --rendering-driver d3d12 --editor --path "." %*
