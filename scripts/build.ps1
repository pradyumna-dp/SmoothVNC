# Builds SmoothVNC on Windows with the .NET 8 SDK (optional alternative to scripts/build.sh).
# The installer still needs NSIS: winget install NSIS.NSIS
$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")
$version = ([regex]'AssemblyInformationalVersion\("([^"]+)"\)').Match((Get-Content src/SmoothVNC/Properties/AssemblyInfo.cs -Raw)).Groups[1].Value
Write-Host "Building SmoothVNC $version"
Remove-Item dist -Recurse -ErrorAction SilentlyContinue
dotnet publish src/SmoothVNC/SmoothVNC.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
Copy-Item LICENSE dist/LICENSE.txt
$makensis = Get-Command makensis -ErrorAction SilentlyContinue
if (-not $makensis) { $makensis = "${env:ProgramFiles(x86)}\NSIS\makensis.exe" }
& $makensis "/DVERSION=$version" "/DSRCDIR=$(Resolve-Path dist)" "/DOUTFILE=$(Resolve-Path dist)\SmoothVNC-$version-Setup.exe" installer/SmoothVNC.nsi
