@echo off
chcp 65001 >nul
setlocal

rem ANCADLandscape: per-user installation, administrator rights are not required.
rem Copies AppData\Roaming\Autodesk\ApplicationPlugins\ANCADLandscape.bundle from the archive
rem into %APPDATA%\Autodesk\ApplicationPlugins of the current user.
rem The bundle folder is mirrored, so files of a previous version are replaced.

set "SOURCE=%~dp0AppData\Roaming\Autodesk\ApplicationPlugins\ANCADLandscape.bundle"
set "TARGET=%APPDATA%\Autodesk\ApplicationPlugins\ANCADLandscape.bundle"

if not exist "%SOURCE%\PackageContents.xml" (
    echo Не найдена папка AppData рядом с install.cmd. Распакуйте архив полностью.
    goto :fail
)

echo Установка ANCADLandscape в %TARGET% ...
robocopy "%SOURCE%" "%TARGET%" /MIR /R:1 /W:1 /NFL /NDL /NJH /NJS /NP
if errorlevel 8 (
    echo Ошибка копирования. Закройте AutoCAD и запустите install.cmd снова.
    goto :fail
)

echo.
echo Готово.
echo   AutoCAD 2020-2024: %TARGET%
echo   Запустите AutoCAD и выполните команду BUILDTIN или BUILDPROFILE.
echo Подробности - в файле INSTALL.md.
pause
exit /b 0

:fail
pause
exit /b 1
