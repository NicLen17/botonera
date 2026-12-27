# Permite que la tablet llegue por wifi: solo Botonera.exe, solo el puerto 8770, solo la red local.
# Poner:   powershell -ExecutionPolicy Bypass -File pc\regla-wifi.ps1
# Quitar:  powershell -ExecutionPolicy Bypass -File pc\regla-wifi.ps1 -Quitar
param([switch]$Quitar, [switch]$Elevado)
$ErrorActionPreference = 'Stop'
$yo = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
$admin = $yo.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
$exe = Join-Path (Split-Path $PSScriptRoot) 'app\Botonera.exe'

if ($admin) {
    # Incluye las que Windows crea cuando se cierra su aviso: si son de bloqueo, le ganan al permiso.
    netsh advfirewall firewall delete rule name=all program="$exe" | Out-Null
    if (-not $Quitar) {
        foreach ($p in 'TCP', 'UDP') {
            netsh advfirewall firewall add rule name="Botonera ($p, red local)" dir=in action=allow program="$exe" protocol=$p localport=8770 remoteip=localsubnet profile=any | Out-Null
        }
    }
} elseif ($Elevado) {
    throw 'Hace falta permiso de administrador.'   # nunca se relanza una segunda vez
} else {
    $a = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`" -Elevado"
    if ($Quitar) { $a += ' -Quitar' }
    Start-Process powershell -Verb RunAs -WindowStyle Hidden -ArgumentList $a -Wait
}
netsh advfirewall firewall show rule name="Botonera (TCP, red local)"
