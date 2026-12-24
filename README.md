# Windget

Des widgets sur le bureau de Windows 11, simples et légers.

- Ils restent sur le bureau, alignés sur la grille des icônes, sous les autres fenêtres.
- Ils sont dessinés avec de vrais contrôles Windows : aucun navigateur n'est chargé.
- Fournis : horloge, météo, musique, batterie et système.
- La galerie liste aussi les widgets de la communauté, publiés sur GitHub avec le topic `windget-widget`.

Windget est un prototype : il n'y a pas encore d'installateur.

## Essayer

Il faut Windows 11 et le [SDK .NET 9](https://dotnet.microsoft.com/download).

```powershell
cd Windget
dotnet run -c Release
```

L'app se lance ensuite avec Windows. Ça se coupe dans le clic droit d'un widget.

## Créer un widget

Un widget est un dossier avec un `manifest.json` et un peu de JavaScript. Le plus simple est de donner
[docs/AGENTS.md](docs/AGENTS.md) à une IA et de lui dire ce qu'on veut.

## Comprendre le code

Voir [Windget/ARCHITECTURE.md](Windget/ARCHITECTURE.md).

## Licence

[MIT](LICENSE)
