@echo off
setlocal
set "player_dir=%~dp0portable"
if not exist "%player_dir%\CV10Player.exe" (
    echo Player files are missing from the portable folder.
    pause
    exit /b 1
)

if not defined CV10_STEAMVR_VRCMD (
    for /f "tokens=2,*" %%A in ('reg query "HKLM\SOFTWARE\Khronos\OpenXR\1" /v ActiveRuntime /reg:64 2^>nul ^| findstr /i "ActiveRuntime"') do (
        for %%I in ("%%B") do if /i "%%~nxI"=="steamxr_win64.json" set "CV10_STEAMVR_VRCMD=%%~dpIbin\win64\vrcmd.exe"
    )
)

start "" /D "%player_dir%" "%player_dir%\CV10Player.exe" --main-pack "%player_dir%\player.pck" -- %*
