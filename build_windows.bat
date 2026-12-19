@echo off
setlocal
cd /d "%~dp0"

echo ============================================================
echo  MCintoSM64 - Windows build
echo ============================================================

echo [1/5] restore and build (Release)...
dotnet build MCintoSM64.sln -c Release -v q --nologo
if errorlevel 1 goto fail

echo [2/5] parity selftest...
dotnet run --project src\MCintoSM64.Cli\MCintoSM64.Cli.csproj -c Release --no-build -- selftest
if errorlevel 1 goto fail

echo [3/5] publish win-x64 (self-contained single file)...
if exist publish\win64 rmdir /s /q publish\win64
dotnet publish src\MCintoSM64.App\MCintoSM64.App.csproj -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
    -o publish\win64
if errorlevel 1 goto fail
copy /y src\MCintoSM64.Core\icon.png publish\win64\icon.png >nul
if exist assets\sm64icons xcopy /y /q /s assets\sm64icons publish\win64\sm64icons\ >nul

echo [4/5] publish the headless tool (mcintosm64-cli.exe)...
if exist publish\win64-tools rmdir /s /q publish\win64-tools
dotnet publish src\MCintoSM64.Cli\MCintoSM64.Cli.csproj -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
    -o publish\win64-tools
if errorlevel 1 goto fail
xcopy /y /q publish\win64-tools\mcintosm64-cli.exe publish\win64\ >nul
rmdir /s /q publish\win64-tools

echo [5/5] zip...
if exist publish\MCintoSM64-win64.zip del /q publish\MCintoSM64-win64.zip
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "Compress-Archive -Path 'publish\win64\*' -DestinationPath 'publish\MCintoSM64-win64.zip' -Force"
if errorlevel 1 goto fail

echo.
echo BUILD OK
echo   publish\win64\MCintoSM64.exe
echo   publish\MCintoSM64-win64.zip
goto end

:fail
echo.
echo BUILD FAILED
exit /b 1

:end
endlocal
