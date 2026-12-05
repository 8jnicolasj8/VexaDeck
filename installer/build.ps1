$ErrorActionPreference = "Stop"

$repoRoot = (Get-Item $PSScriptRoot).Parent.FullName
Set-Location $repoRoot

$distDir = Join-Path $repoRoot "dist"
New-Item -ItemType Directory -Force -Path $distDir | Out-Null

# La versión sale del csproj para que el zip, el instalador y el panel no se desincronicen.
$versionMatch = Select-String -Path (Join-Path $repoRoot "server\src\VexaDeck.Server\VexaDeck.Server.csproj") -Pattern '<Version>([^<]+)</Version>'
if (-not $versionMatch) { throw "No se pudo leer <Version> del csproj." }
$appVersion = $versionMatch.Matches[0].Groups[1].Value

# dist/ solo conserva los binarios de la versión actual: los instaladores y
# zips viejos confunden al publicar y no deben subirse al release.
Get-ChildItem -Path $distDir -File | Where-Object {
    $_.Name -match '^(NexoDeck|OpenDeck)-' -or
    (($_.Name -match '^VexaDeck-' -and $_.Extension -in '.exe', '.zip', '.apk') -or
    $_.Name -eq 'SHA256SUMS.txt')
} | Remove-Item -Force

Write-Host "=============================================" -ForegroundColor Cyan
Write-Host " VexaDeck Build & Package Script" -ForegroundColor Cyan
Write-Host "=============================================" -ForegroundColor Cyan

# 1. Build Web PWA Frontend
Write-Host "`n1. Building Web PWA Client (Vite)..." -ForegroundColor Yellow
# Vite usa emptyOutDir=false para no borrar admin.html; limpiamos los bundles
# viejos a mano para no empaquetar dos versiones de la PWA.
$assetsDir = Join-Path $repoRoot "server\src\VexaDeck.Server\wwwroot\assets"
if (Test-Path $assetsDir) { Remove-Item -Recurse -Force $assetsDir }
npm --prefix web run build
if ($LASTEXITCODE -ne 0) { throw "Web build failed." }

# El APK embebe web/dist-native dentro del WebView; se rebuild acá para que el
# instalador y la app Android no queden con bundles de versiones distintas.
npm --prefix web run build:native
if ($LASTEXITCODE -ne 0) { throw "Native web build failed." }

# VexaDeck Studio (React + Vite) se sirve desde wwwroot\studio. Se compila
# antes del publish para que el instalador y el portable lo incluyan.
Write-Host "`n1b. Building VexaDeck Studio..." -ForegroundColor Yellow
Push-Location (Join-Path $repoRoot "studio-web")
try {
    if (-not (Test-Path "node_modules")) { npm ci; if ($LASTEXITCODE -ne 0) { throw "Studio npm ci failed." } }
    npm run build
    if ($LASTEXITCODE -ne 0) { throw "Studio build failed." }
} finally { Pop-Location }

# 2. Publish .NET Desktop Server
Write-Host "`n2. Publishing .NET Server (Release win-x64, self-contained)..." -ForegroundColor Yellow
dotnet publish server/src/VexaDeck.Server/VexaDeck.Server.csproj -c Release -r win-x64 --self-contained true
if ($LASTEXITCODE -ne 0) { throw "Dotnet publish failed." }

$publishDir = Join-Path $repoRoot "server\src\VexaDeck.Server\bin\Release\net10.0-windows10.0.19041.0\win-x64\publish"

# 3. Create Portable Zip
Write-Host "`n3. Creating Portable Package..." -ForegroundColor Yellow
$portableDir = Join-Path $repoRoot "dist\VexaDeck-portable"
if (Test-Path $portableDir) { Remove-Item -Recurse -Force $portableDir }
New-Item -ItemType Directory -Force -Path $portableDir | Out-Null

Copy-Item -Path "$publishDir\*" -Destination $portableDir -Recurse
New-Item -ItemType File -Force -Path (Join-Path $portableDir "portable.flag") | Out-Null

$portableZip = Join-Path $distDir "VexaDeck-$appVersion-portable.zip"
if (Test-Path $portableZip) { Remove-Item -Force $portableZip }
Compress-Archive -Path "$portableDir\*" -DestinationPath $portableZip -CompressionLevel Optimal
Remove-Item -Recurse -Force $portableDir
# Stable name for the landing page: one URL that always points to the latest build.
Copy-Item -Path $portableZip -Destination (Join-Path $distDir "VexaDeck-Portable.zip") -Force
Write-Host "  -> Portable ZIP created: $portableZip" -ForegroundColor Green

# 4. Compile Installer with Inno Setup
Write-Host "`n4. Compiling Installer with Inno Setup..." -ForegroundColor Yellow

$isccCandidates = @(
    "iscc",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
)

$isccPath = $null
foreach ($candidate in $isccCandidates) {
    if (Get-Command $candidate -ErrorAction SilentlyContinue) {
        $isccPath = $candidate
        break
    }
    if (Test-Path $candidate) {
        $isccPath = $candidate
        break
    }
}

if ($isccPath) {
    Write-Host "  -> Found Inno Setup Compiler at: $isccPath"
    $issFile = Join-Path $repoRoot "installer\VexaDeck.iss"
    & $isccPath "/DMyAppVersion=$appVersion" $issFile
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed." }
    Copy-Item -Path (Join-Path $distDir "VexaDeck-Setup-$appVersion.exe") -Destination (Join-Path $distDir "VexaDeck-Setup.exe") -Force
    Write-Host "  -> Installer generated successfully in: $distDir" -ForegroundColor Green
} else {
    Write-Warning "Inno Setup compiler (ISCC.exe) not found. Installer generation skipped."
}

# 4b. APK nativo (si ya se compiló con Gradle)
Write-Host "`n4b. Copying Android APK..." -ForegroundColor Yellow
$apkSource = Join-Path $repoRoot "android\app\build\outputs\apk\release\app-release.apk"
if (Test-Path $apkSource) {
    Copy-Item $apkSource (Join-Path $distDir "VexaDeck-Android-$appVersion.apk") -Force
    Copy-Item $apkSource (Join-Path $distDir "VexaDeck-Android.apk") -Force
    Write-Host "  -> APK added to dist." -ForegroundColor Green
} else {
    Write-Warning "No release APK found. Run ./gradlew assembleRelease in android/ and repeat."
}

# 5. Checksums for the release assets
Write-Host "`n5. Writing SHA256SUMS.txt..." -ForegroundColor Yellow
$checksumNames = @(
    "VexaDeck-$appVersion-portable.zip",
    "VexaDeck-Portable.zip",
    "VexaDeck-Setup-$appVersion.exe",
    "VexaDeck-Setup.exe",
    "VexaDeck-Android-$appVersion.apk",
    "VexaDeck-Android.apk"
)
$checksumLines = @()
foreach ($name in $checksumNames) {
    $file = Join-Path $distDir $name
    if (-not (Test-Path $file)) { continue }
    $hash = (Get-FileHash -Path $file -Algorithm SHA256).Hash.ToLowerInvariant()
    $checksumLines += "$hash  $name"
}
if ($checksumLines.Count -eq 0) { throw "No se generaron artefactos para calcular el SHA-256." }
$checksumFile = Join-Path $distDir "SHA256SUMS.txt"
$checksumLines | Set-Content -Path $checksumFile -Encoding ascii
Write-Host "  -> Checksums written to: $checksumFile" -ForegroundColor Green

Write-Host "`n=============================================" -ForegroundColor Green
Write-Host " BUILD & PACKAGING COMPLETE!" -ForegroundColor Green
Write-Host " Artifacts in: $distDir" -ForegroundColor Green
Get-ChildItem $distDir | Select-Object Name, Length, LastWriteTime
Write-Host "=============================================" -ForegroundColor Green
