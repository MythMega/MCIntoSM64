@echo off
setlocal
cd /d "%~dp0"

echo ============================================================
echo  MCintoSM64 - fast test build (exe only)
echo ============================================================

echo Building dist\MCintoSM64.exe (Release, framework-dependent)...
dotnet publish src\MCintoSM64.App\MCintoSM64.App.csproj -c Release -o dist ^
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
    -p:DebugType=none -v q --nologo
if errorlevel 1 goto fail

echo.
echo FAST BUILD OK
echo   dist\MCintoSM64.exe
goto end

:fail
echo.
echo FAST BUILD FAILED
exit /b 1

:end
endlocal
