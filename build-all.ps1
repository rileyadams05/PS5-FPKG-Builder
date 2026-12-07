$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

Write-Host "==> Publishing self-contained win-x64 Release build..." -ForegroundColor Cyan
$publishDir = Join-Path $root "publish\win-x64"
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }

dotnet publish (Join-Path $root "src\PS5FpkgBuilder\PS5 FPKG Builder.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -o $publishDir

if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

Write-Host "==> Building WiX v5 MSI installer..." -ForegroundColor Cyan
$outputDir = Join-Path $root "installer\output"
New-Item -ItemType Directory -Force $outputDir | Out-Null
$msiPath = Join-Path $outputDir "PS5-FPKG-Builder-1.0.3-x64.msi"

Push-Location (Join-Path $root "installer\PS5FpkgBuilder.Installer")
try {
    wix build -arch x64 -ext WixToolset.UI.wixext/5.0.2 -o $msiPath Product.wxs CustomInstallDirUI.wxs
    if ($LASTEXITCODE -ne 0) { throw "wix build failed." }
} finally {
    Pop-Location
}

Write-Host "==> Build complete: $msiPath" -ForegroundColor Green
