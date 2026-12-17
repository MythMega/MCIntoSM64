#!/usr/bin/env bash
# Build the macOS .app bundles (Apple silicon and Intel).
# Requirements: .NET 9 SDK on macOS (publish cross-arch works on a Mac only).
set -euo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$HERE"

VERSION="${VERSION:-0.1.0}"

echo "============================================================"
echo " POCAvalonia-GPU - macOS build"
echo "============================================================"

echo "[1/4] build (Release)..."
dotnet build PocaGpu.sln -c Release -v q --nologo

echo "[2/4] parity selftest..."
dotnet run --project src/PocaGpu.Cli/PocaGpu.Cli.csproj -c Release --no-build -- selftest

bundle() {
    local rid="$1"
    local name="$2"
    echo "[3/4] publish $rid..."
    rm -rf "publish/$rid"
    dotnet publish src/PocaGpu.App/PocaGpu.App.csproj -c Release -r "$rid" \
        --self-contained true -p:PublishSingleFile=true \
        -p:IncludeNativeLibrariesForSelfExtract=true \
        -o "publish/$rid"

    local app="publish/$name.app"
    rm -rf "$app"
    mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
    cp -a "publish/$rid/." "$app/Contents/MacOS/"
    rm -f "$app/Contents/MacOS/icon.png"
    # 8x8 item icons of the object palette must sit next to the binary
    if [ -d Assets/sm64icons ]; then cp -a Assets/sm64icons "$app/Contents/MacOS/sm64icons"; fi
    cp src/PocaGpu.Core/icon.png "$app/Contents/Resources/icon.png"

    cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key><string>POC Avalonia GPU</string>
  <key>CFBundleDisplayName</key><string>POC Avalonia GPU</string>
  <key>CFBundleIdentifier</key><string>jmd.pocavalonia.gpu</string>
  <key>CFBundleExecutable</key><string>POCAvalonia-GPU</string>
  <key>CFBundleIconFile</key><string>icon.png</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>LSMinimumSystemVersion</key><string>11.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>CFBundleDocumentTypes</key>
  <array>
    <dict>
      <key>CFBundleTypeExtensions</key><array><string>sm64proj</string></array>
      <key>CFBundleTypeName</key><string>SM64CoopDX project</string>
      <key>CFBundleTypeRole</key><string>Editor</string>
    </dict>
  </array>
</dict>
</plist>
PLIST

    chmod +x "$app/Contents/MacOS/POCAvalonia-GPU" || true
    # ad-hoc signature: no certificate needed, Gatekeeper still warns on download
    if command -v codesign >/dev/null 2>&1; then
        codesign --force --deep --sign - "$app" >/dev/null 2>&1 || true
    fi
    rm -rf "publish/$name.zip"
    (cd publish && zip -q -r "$name.zip" "$name.app")
}

bundle osx-arm64 "POCAvalonia-GPU-arm64"
bundle osx-x64 "POCAvalonia-GPU-x64"

echo
echo "BUILD OK"
echo "  publish/POCAvalonia-GPU-arm64.app"
echo "  publish/POCAvalonia-GPU-x64.app"
echo "  publish/POCAvalonia-GPU-arm64.zip"
echo "  publish/POCAvalonia-GPU-x64.zip"
