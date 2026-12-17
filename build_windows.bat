@echo off
setlocal
cd /d "%~dp0"

echo ============================================================
echo  POCAvalonia-GPU - Windows build
echo ============================================================

echo [1/5] restore and build (Release)...
dotnet build PocaGpu.sln -c Release -v q --nologo
if errorlevel 1 goto fail

echo [2/5] parity selftest...
dotnet run --project src\PocaGpu.Cli\PocaGpu.Cli.csproj -c Release --no-build -- selftest
if errorlevel 1 goto fail

echo [3/5] publish win-x64 (self-contained single file)...
if exist publish\win64 rmdir /s /q publish\win64
dotnet publish src\PocaGpu.App\PocaGpu.App.csproj -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
    -o publish\win64
if errorlevel 1 goto fail
copy /y src\PocaGpu.Core\icon.png publish\win64\icon.png >nul
if exist Assets\sm64icons xcopy /y /q /s Assets\sm64icons publish\win64\sm64icons\ >nul

echo [4/5] publish the headless tool (pocagpu.exe)...
if exist publish\win64-tools rmdir /s /q publish\win64-tools
dotnet publish src\PocaGpu.Cli\PocaGpu.Cli.csproj -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
    -o publish\win64-tools
if errorlevel 1 goto fail
xcopy /y /q publish\win64-tools\pocagpu.exe publish\win64\ >nul
rmdir /s /q publish\win64-tools

echo [5/5] zip...
if exist publish\POCAvalonia-GPU-win64.zip del /q publish\POCAvalonia-GPU-win64.zip
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "Compress-Archive -Path 'publish\win64\*' -DestinationPath 'publish\POCAvalonia-GPU-win64.zip' -Force"
if errorlevel 1 goto fail

echo.
echo BUILD OK
echo   publish\win64\POCAvalonia-GPU.exe
echo   publish\POCAvalonia-GPU-win64.zip
goto end

:fail
echo.
echo BUILD FAILED
exit /b 1

:end
endlocal
