# Compila Botonera.exe con el compilador que ya trae Windows y arma la carpeta app\.
$ErrorActionPreference = 'Stop'
$raiz = Split-Path $PSScriptRoot
$app = Join-Path $raiz 'app'
$net = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$md = "$env:WINDIR\System32\WinMetadata"
New-Item -ItemType Directory -Force "$app\ui" | Out-Null

$fuentes = Get-ChildItem "$PSScriptRoot\src\*.cs" | ForEach-Object { $_.FullName }
$refs = 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Web.Extensions.dll', 'System.Security.dll', 'System.Core.dll', 'Microsoft.CSharp.dll',
    'System.Runtime.dll', 'System.Threading.Tasks.dll', 'System.Runtime.InteropServices.WindowsRuntime.dll' |
    ForEach-Object { "/r:$net\$_" }
& "$net\csc.exe" /nologo /optimize /unsafe /platform:x64 /target:winexe "/win32icon:$PSScriptRoot\icono.ico" /codepage:65001 "/out:$app\Botonera.exe" $refs "/r:$md\Windows.Media.winmd" "/r:$md\Windows.Foundation.winmd" "/r:$md\Windows.UI.winmd" "/r:$md\Windows.ApplicationModel.winmd" "/r:$md\Windows.Data.winmd" $fuentes
if ($LASTEXITCODE) { throw 'Hubo errores de compilacion.' }

Copy-Item "$PSScriptRoot\ui\*" "$app\ui" -Recurse -Force
Copy-Item "$PSScriptRoot\Botonera.exe.config", "$PSScriptRoot\icono.ico" $app -Force
if (-not (Test-Path "$app\config.json")) { Copy-Item "$PSScriptRoot\config.ejemplo.json" "$app\config.json" }
"Listo: $app\Botonera.exe"
