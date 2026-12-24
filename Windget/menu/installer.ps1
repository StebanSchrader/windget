# Ajoute « Ajouter un widget » au menu clic droit moderne. Demande le mode développeur de Windows.
# Pour l'enlever : .\installer.ps1 -Remove
param([switch]$Remove)
$app = Join-Path $PSScriptRoot '..\bin\Release' | Resolve-Path
$marker = Join-Path $app 'modern-menu'
Get-AppxPackage -Name Windget | Remove-AppxPackage
if ($Remove) { Remove-Item $marker -ErrorAction SilentlyContinue; "Entree retiree."; return }
Add-AppxPackage -Register (Join-Path $app 'AppxManifest.xml') -ErrorAction Stop
New-Item $marker -Force | Out-Null
Start-Process (Join-Path $app 'Windget.exe') '--unregister' -Wait  # L'ancienne entree ferait doublon.
Get-AppxPackage -Name Windget | Select-Object Name, Version, Status
