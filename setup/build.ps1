# Crée dist\Windget-Setup-Windows-10.exe et -11.exe. Demande le SDK .NET 9 et Inno Setup 6 (winget install JRSoftware.InnoSetup).
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$app = Join-Path $root 'dist\app'
$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" | Where-Object { Test-Path $_ } | Select-Object -First 1
if (Test-Path $app) { Remove-Item $app -Recurse }
# Avec .NET inclus. L'app compilée dans bin\Release peut rester ouverte : le résultat passe par un autre dossier.
dotnet publish (Join-Path $root 'Windget') -c Release --self-contained true -o $app "-p:BaseOutputPath=$root\dist\bin\"
if ($LASTEXITCODE) { throw 'La compilation a échoué.' }
if (-not $iscc) { throw 'Inno Setup 6 est introuvable.' }
$version = ([xml](Get-Content (Join-Path $root 'Windget\Windget.csproj'))).Project.PropertyGroup.Version
foreach ($windows in 10, 11) {
    & $iscc /Qp "/DTarget=$windows" "/DVersion=$version" (Join-Path $PSScriptRoot 'windget.iss')
    if ($LASTEXITCODE) { throw "L'installateur n'a pas pu être créé." }
}
Get-Item (Join-Path $root 'dist\Windget-Setup-*.exe')
