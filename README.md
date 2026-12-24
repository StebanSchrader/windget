# Windget

Des widgets sur le bureau de Windows 10 et 11, simples et légers.

- Ils restent sur le bureau, alignés sur la grille des icônes, sous les autres fenêtres.
- Ils sont dessinés avec de vrais contrôles Windows : aucun navigateur n'est chargé.
- Fournis : horloge, météo, musique, batterie et système.
- La galerie liste aussi les widgets de la communauté, publiés sur GitHub avec le topic `windget-widget`.

Windget est un prototype.

## Installer

Télécharge l'installateur et lance-le :

- [Windows 11](https://github.com/StebanSchrader/windget/releases/download/v0.1.0/Windget-Setup-Windows-11.exe)
- [Windows 10](https://github.com/StebanSchrader/windget/releases/download/v0.1.0-windows10/Windget-Setup-Windows-10.exe), version 2004 ou plus récente

Il faut un Windows 64 bits (x64). L'installateur n'est pas signé : Windows peut afficher un avertissement.

Windget se lance ensuite avec Windows. Ça se coupe dans le clic droit d'un widget. Pour l'enlever : Paramètres > Applications.

## Compiler

Il faut Windows 10 ou 11 et le [SDK .NET 9](https://dotnet.microsoft.com/download).

```powershell
cd Windget
dotnet run -c Release
```

Pour créer l'installateur, avec [Inno Setup 6](https://jrsoftware.org/isinfo.php) :

```powershell
.\setup\build.ps1
```

## Créer un widget

Un widget est un dossier avec un `manifest.json` et un peu de JavaScript. Le plus simple est de donner
[docs/AGENTS.md](docs/AGENTS.md) à une IA et de lui dire ce qu'on veut.

## Comprendre le code

Voir [Windget/ARCHITECTURE.md](Windget/ARCHITECTURE.md).

## Licence

[MIT](LICENSE)
