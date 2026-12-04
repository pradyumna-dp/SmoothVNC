#!/usr/bin/env bash
# Builds SmoothVNC.exe, the installer and the portable zip into dist/.
# Needs: mono (mcs), nsis (makensis), zip.   Ubuntu: sudo apt install mono-devel nsis zip
set -euo pipefail
cd "$(dirname "$0")/.."

VERSION=$(grep -oP 'AssemblyInformationalVersion\("\K[^"]+' src/SmoothVNC/Properties/AssemblyInfo.cs)
echo "Building SmoothVNC $VERSION"
rm -rf dist && mkdir -p dist

mcs -target:winexe -optimize+ -platform:anycpu \
    -win32icon:src/SmoothVNC/app.ico \
    -r:System.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll -r:System.Numerics.dll \
    -out:dist/SmoothVNC.exe \
    $(find src/SmoothVNC -name '*.cs')

cp LICENSE dist/LICENSE.txt
makensis -V2 -DVERSION="$VERSION" -DSRCDIR="$(pwd)/dist" -DOUTFILE="$(pwd)/dist/SmoothVNC-$VERSION-Setup.exe" installer/SmoothVNC.nsi

(cd dist && zip -q "SmoothVNC-$VERSION-portable.zip" SmoothVNC.exe LICENSE.txt)
(cd dist && sha256sum SmoothVNC.exe "SmoothVNC-$VERSION-Setup.exe" "SmoothVNC-$VERSION-portable.zip" > SHA256SUMS.txt)
ls -la dist
