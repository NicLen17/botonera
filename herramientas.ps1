# Baja lo que no viene en el repositorio, siempre de su sitio oficial, y comprueba que cada archivo sea el esperado.
#   powershell -ExecutionPolicy Bypass -File herramientas.ps1            solo adb (8 MB): alcanza para usar la botonera
#   powershell -ExecutionPolicy Bypass -File herramientas.ps1 -Android   además JDK 17 y SDK (306 MB): para compilar la app
# Al usarlo aceptas la licencia del SDK de Android: https://developer.android.com/studio/terms
param([switch]$Android)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = 'Tls12'
$zips = Join-Path $PSScriptRoot 'herramientas\zip'
New-Item -ItemType Directory -Force $zips | Out-Null
$google = 'https://dl.google.com/android/repository'

function Traer($nombre, $url, $algoritmo, $suma, $destino, $listo) {
    if (Test-Path (Join-Path $destino $listo)) { "Ya estaba: $nombre"; return }
    $zip = Join-Path $zips "$nombre.zip"
    if (-not (Test-Path $zip)) { "Bajando $nombre de $url"; Invoke-WebRequest $url -OutFile $zip -UseBasicParsing }
    if ((Get-FileHash $zip -Algorithm $algoritmo).Hash -ne $suma) { Remove-Item $zip; throw "$nombre no coincide con su suma oficial. Se borro: volve a intentarlo." }
    New-Item -ItemType Directory -Force $destino | Out-Null
    & "$env:WINDIR\System32\tar.exe" -xf $zip -C $destino
    if ($LASTEXITCODE) { throw "No se pudo descomprimir $nombre." }
    "Listo: $nombre"
}

$h = Join-Path $PSScriptRoot 'herramientas'
Traer 'adb' "$google/platform-tools_r37.0.4-win.zip" SHA1 '1f41bf0a29e264e62226a9800c7e5b7c0f2b39e8' "$h\adb" 'platform-tools\adb.exe'
$adb = Join-Path $PSScriptRoot 'app\adb'
if (-not (Test-Path "$adb\adb.exe")) {
    New-Item -ItemType Directory -Force $adb | Out-Null
    'adb.exe', 'AdbWinApi.dll', 'AdbWinUsbApi.dll', 'NOTICE.txt' | ForEach-Object { Copy-Item "$h\adb\platform-tools\$_" $adb }
}
if ($Android) {
    Traer 'jdk' 'https://github.com/adoptium/temurin17-binaries/releases/download/jdk-17.0.21.1%2B2/OpenJDK17U-jdk_x64_windows_hotspot_17.0.21.1_2.zip' SHA256 'eafba0944f777abdc74d5aad16049c9b5a1275b6ce99e2939ba9f7f3e6f08c87' "$h\jdk" 'jdk-17.0.21.1+2\bin\javac.exe'
    Traer 'bt' "$google/build-tools_r34-windows.zip" SHA1 '62cfde1b6fcc3ad12a4d2ba1b537e752768bfd47' "$h\bt" 'android-14\aapt2.exe'
    Traer 'p23' "$google/platform-23_r03.zip" SHA1 '027fede3de6aa1649115bbd0bffff30ccd51c9a0' "$h\p23" 'android-6.0\android.jar'
}
