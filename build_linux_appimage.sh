#!/usr/bin/env bash
# Build the Linux x86_64 AppImage of MCintoSM64.
# Requirements: .NET 9 SDK, curl. appimagetool is downloaded when missing.
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$HERE"

echo "============================================================"
echo " MCintoSM64 - Linux AppImage build"
echo "============================================================"

echo "[1/5] build (Release)..."
dotnet build MCintoSM64.sln -c Release -v q --nologo

echo "[2/5] parity selftest..."
dotnet run --project src/MCintoSM64.Cli/MCintoSM64.Cli.csproj -c Release --no-build -- selftest

echo "[3/5] publish linux-x64 (self-contained)..."
rm -rf publish/linux-x64
dotnet publish src/MCintoSM64.App/MCintoSM64.App.csproj -c Release -r linux-x64 \
    --self-contained true -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true \
    -o publish/linux-x64

echo "[4/5] AppDir..."
rm -rf publish/appdir
mkdir -p publish/appdir/usr/bin publish/appdir/usr/share/applications \
         publish/appdir/usr/share/icons/hicolor/32x32/apps
cp -a publish/linux-x64/. publish/appdir/usr/bin/
rm -f publish/appdir/usr/bin/icon.png
# 8x8 item icons of the object palette must sit next to the binary
if [ -d assets/sm64icons ]; then cp -a assets/sm64icons publish/appdir/usr/bin/sm64icons; fi
cp src/MCintoSM64.Core/icon.png publish/appdir/usr/share/icons/hicolor/32x32/apps/mcintosm64.png
cp src/MCintoSM64.Core/icon.png publish/appdir/mcintosm64.png

cat > publish/appdir/AppRun <<'APPRUN'
#!/usr/bin/env bash
HERE="$(dirname "$(readlink -f "$0")")"
export DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1
exec "$HERE/usr/bin/MCintoSM64" "$@"
APPRUN
chmod +x publish/appdir/AppRun

cat > publish/appdir/mcintosm64.desktop <<'DESKTOP'
[Desktop Entry]
Type=Application
Name=MCintoSM64
Comment=SM64CoopDX build editor from Minecraft structures
Exec=MCintoSM64 %f
Icon=mcintosm64
Categories=Graphics;Development;
Terminal=false
MimeType=application/x-sm64proj;
DESKTOP

echo "[5/5] AppImage..."
TOOL="${APPIMAGETOOL:-appimagetool}"
if ! command -v "$TOOL" >/dev/null 2>&1; then
    echo "  appimagetool not found, downloading..."
    curl -L --fail -o /tmp/appimagetool-x86_64.AppImage \
        https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage
    chmod +x /tmp/appimagetool-x86_64.AppImage
    TOOL=/tmp/appimagetool-x86_64.AppImage
fi

ARCH=x86_64 APPIMAGE_EXTRACT_AND_RUN=1 "$TOOL" publish/appdir \
    publish/MCintoSM64-x86_64.AppImage

# A plain tarball is produced too: it works without FUSE.
tar -C publish/appdir -czf publish/MCintoSM64-linux-x64.tar.gz .

echo
echo "BUILD OK"
echo "  publish/MCintoSM64-x86_64.AppImage"
echo "  publish/MCintoSM64-linux-x64.tar.gz"
