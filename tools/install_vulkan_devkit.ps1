# Vulkan devkit for POCAvalonia-GPU
#
# Downloads the parts of the Vulkan devkit this project needs and keeps them
# inside the repository, so a build does not depend on a system install:
#
#   bin/glslangValidator.exe   shader compiler (GLSL -> SPIR-V)
#   include/vulkan/*.h         Vulkan headers
#   VERSION.txt                what was downloaded
#
# The Vulkan loader (vulkan-1.dll on Windows, libvulkan.so.1 on Linux,
# libvulkan.1.dylib on macOS) is NOT bundled: the graphics driver installs it,
# and shipping another copy would shadow the driver one.
#
# Usage:  powershell -NoProfile -ExecutionPolicy Bypass -File tools\install_vulkan_devkit.ps1
#         add -Force to download again

param(
    [switch]$Force
)

$ErrorActionPreference = "Stop"

$projectRoot = Split-Path -Parent $PSScriptRoot
$dest = Join-Path $projectRoot "third_party\vulkan"
$binDir = Join-Path $dest "bin"
$incDir = Join-Path $dest "include"
$temp = Join-Path ([System.IO.Path]::GetTempPath()) ("vkdevkit-" + [guid]::NewGuid().ToString("N"))

$glslangVersion = "16.7.0"
$headersTag = "vulkan-sdk-1.4.363.0"

function Get-Zip([string]$url, [string]$outFile) {
    Write-Host "  download $url"
    Invoke-WebRequest -Uri $url -OutFile $outFile -UseBasicParsing
}

New-Item -ItemType Directory -Force -Path $binDir, $incDir, $temp | Out-Null

if (-not $Force -and (Test-Path (Join-Path $binDir "glslang.exe"))) {
    Write-Host "devkit already present in $dest (use -Force to download again)"
    exit 0
}

Write-Host "[1/3] glslang $glslangVersion"
$glslangZip = Join-Path $temp "glslang.zip"
Get-Zip "https://github.com/KhronosGroup/glslang/releases/download/$glslangVersion/glslang-$glslangVersion-windows-x86_64-release.zip" $glslangZip
Expand-Archive -Path $glslangZip -DestinationPath (Join-Path $temp "glslang") -Force
$validator = Get-ChildItem -Path (Join-Path $temp "glslang") -Filter "glslang*.exe" -Recurse | Select-Object -First 1
if (-not $validator) { throw "glslang.exe not found in the glslang archive" }
Copy-Item $validator.FullName (Join-Path $binDir "glslang.exe") -Force
# the archive also ships the glslang headers and static libraries
$glslangInclude = Get-ChildItem -Path (Join-Path $temp "glslang") -Directory -Filter "include" -Recurse | Select-Object -First 1
if ($glslangInclude) {
    Copy-Item $glslangInclude.FullName (Join-Path $incDir "glslang") -Recurse -Force
}

Write-Host "[2/3] Vulkan headers $headersTag"
$headersZip = Join-Path $temp "headers.zip"
Get-Zip "https://github.com/KhronosGroup/Vulkan-Headers/archive/refs/tags/$headersTag.zip" $headersZip
Expand-Archive -Path $headersZip -DestinationPath (Join-Path $temp "headers") -Force
$headerDir = Get-ChildItem -Path (Join-Path $temp "headers") -Directory | Select-Object -First 1
if (-not $headerDir) { throw "Vulkan-Headers archive is empty" }
New-Item -ItemType Directory -Force -Path (Join-Path $incDir "vulkan") | Out-Null
Copy-Item (Join-Path $headerDir.FullName "include\vulkan\*.h") (Join-Path $incDir "vulkan") -Force
Copy-Item (Join-Path $headerDir.FullName "include\vulkan\*.hpp") (Join-Path $incDir "vulkan") -Force -ErrorAction SilentlyContinue
Copy-Item (Join-Path $headerDir.FullName "include\vk_video\*.h") (Join-Path $incDir "vk_video") -Force -ErrorAction SilentlyContinue

Write-Host "[3/3] versions"
$versions = & (Join-Path $binDir "glslang.exe") --version
@(
    "glslang $glslangVersion"
    "Vulkan-Headers $headersTag"
    "loaded $(($versions | Select-Object -Last 1))"
) | Set-Content -Path (Join-Path $dest "VERSION.txt") -Encoding ASCII
Get-Content (Join-Path $dest "VERSION.txt") | ForEach-Object { Write-Host "  $_" }

Remove-Item -Recurse -Force $temp -ErrorAction SilentlyContinue
Write-Host "devkit ready: $dest"
