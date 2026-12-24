# Windget

Des widgets sur le bureau Windows, simples comme sur macOS, dans le style de Windows 11.

## Lancer le prototype

```powershell
dotnet run -c Release
```

- Glisser le widget pour le déplacer, tirer un bord ou un coin pour le redimensionner.
- Clic droit sur un widget : tailles, ajout, suppression, quitter.
- Clic droit sur le bureau, « Ajouter un widget » : ouvre la galerie. À installer une fois avec
  `menu/installer.ps1`, qui demande le mode développeur de Windows ; `-Remove` l'enlève.
- Les positions sont dans `layout.json`, à côté de l'exécutable.

- Dans la galerie : cliquer pour ajouter, ou glisser le widget jusqu'à sa place.
- L'app se lance avec Windows. Ça se coupe dans le clic droit d'un widget.

## Ce qui existe

| Fichier | Rôle |
|---|---|
| `WidgetWindow.cs` | Cadre d'un widget : ancrage, déplacement, redimensionnement, flou |
| `Grid.cs` | Écrans, grille et recherche d'une case libre |
| `WidgetManager.cs` | Ajout, sauvegarde, changements d'écran, redémarrage de l'Explorateur |
| `LayoutStore.cs` | Lecture et écriture de `layout.json`, avec copie de secours |
| `UndoWindow.cs` | Bandeau « Annuler » après une suppression |
| `DesktopWatch.cs` | Dit quand personne ne voit le bureau, pour mettre les widgets en pause |
| `PanelWindow.cs`, `SettingsWindow.cs` | Cadre par-dessus le bureau, réglages d'un widget |
| `Startup.cs`, `ShellMenu.cs` | Lancement avec Windows, ancien menu clic droit |
| `GalleryWindow.cs`, `Catalog.cs` | Galerie, recherche, widgets récents |
| `Kit/` | Widgets JavaScript : moteur, affichage natif, musique en cours |
| `galerie/` | Widgets JavaScript livrés avec l'app |
| `menu/` | Entrée du menu clic droit de Windows 11 (C++) |
| `../docs/`, `CreatePage.cs` | Page du bouton « Créer un widget » et `AGENTS.md`, le guide à donner à une IA. En ligne grâce à GitHub Pages |
| `../setup/` | Installateur et désinstallateur (Inno Setup) |
| `Widgets/IWidget.cs` | Contrat entre l'app et un widget |
| `Widgets/ClockWidget.cs` | L'horloge |

**Tailles :** aucune taille en pixels n'est fixée. La grille est celle des icônes du bureau, lue
auprès de l'Explorateur (`DesktopIcons.cs`) et relue quand elle change. Une taille « 2 × 2 » veut dire
2 × 2 cases d'icône, et le contenu du widget est mis à l'échelle de la case.

**Icônes :** `IconKeeper.cs` a deux modes.
- *Rangement automatique* : Windows ne sait pas contourner un widget, donc Windget coupe son réglage
  et range à sa place, en colonnes autour des widgets. Le réglage de Windows est rétabli en quittant.
- *Placement libre* : seules les icônes recouvertes bougent, et elles reviennent quand la place se libère.

**Ancrage :** la fenêtre qui porte les icônes (`Progman`, ou un `WorkerW` sur Windows 10) est propriétaire de chaque widget, et l'app force
le widget tout en bas de la pile. Windows ne documente pas cet usage : à revérifier après
chaque grosse mise à jour.

**Disposition :** `layout.json` est remplacé d'un seul coup, et la version précédente reste dans `layout.json.bak`.
Un fichier illisible est mis de côté dans `layout.json.damaged`. Un widget absent de la galerie garde sa place et ses réglages.

**Suppression :** un bandeau propose « Annuler » pendant 8 secondes. L'app reste ouverte même sans widget.

**Écrans :** un widget retient l'identifiant de son moniteur, pas `\\.\DISPLAY2`, que Windows peut renuméroter. Écran débranché, il passe
sur l'écran principal et revient au rebranchement. Le même moniteur sur une autre prise peut compter comme un autre écran.
L'alignement avec les icônes n'est mesuré que sur l'écran principal.

**Pause :** session verrouillée, écrans éteints ou bureau couvert par une fenêtre, les widgets `IPausable` s'arrêtent. Si tout est caché,
la relecture de la grille aussi. Dans le doute, le bureau compte comme visible. Pour l'instant, seule l'horloge est `IPausable`.

## Kit pour développeurs

Un widget est un dossier dans `galerie/`, avec un `manifest.json` et du JavaScript. Le code décrit
l'interface et Windget la dessine avec de vrais contrôles Windows : **aucun navigateur n'est chargé**.
Enregistrer un fichier recharge le widget aussitôt. `Documents\Windget Widgets\` marche aussi, pour ses propres widgets. Un nouveau dossier
apparaît à la prochaine ouverture de la galerie. Toute évolution de ce kit doit aussi être reportée dans `../docs/AGENTS.md`.

```json
{
  "id": "exemple.compteur",
  "name": "Compteur",
  "app": "Exemple",
  "type": "script",
  "main": "widget.js",
  "sizes": { "min": [2, 2], "default": [2, 2], "max": [4, 4] },
  "permissions": [],
  "windget": "0.2"
}
```

```js
let n = 0;

export default (w) => w.column({ align: "center", gap: 8, padding: 16 }, [
  w.spacer(),
  w.text(n, { size: 48, weight: "bold" }),
  w.button("+1", () => n++),
  w.spacer(),
]);
```

Les tailles sont en cases d'icône. La recherche de la galerie porte sur `name` et `app`.

| Élément | Options |
|---|---|
| `w.row(options, enfants)`, `w.column(…)` | `gap`, `align` (start, center, end), `padding`, `background`, `radius` |
| `w.stack(options, enfants)` | Superpose ses enfants. `padding`, `background`, `radius` |
| `w.spacer()` | Prend la place libre |
| `w.text(valeur, options)` | `size`, `weight` (light, semibold, bold), `color`, `lines`, `align` |
| `w.icon(nom, options)` | `size`, `color`. Noms : voir `Kit/Renderer.cs` |
| `w.image(fichier, options)` | `fit` (cover, contain), `radius`. Image du dossier du widget |
| `w.button(contenu, action, options)` | `label`, `disabled`, `background`, `radius`, `padding` |
| `w.progress(valeur, max, options)` | `color` |
| `w.slider(valeur, max, action, options)` | Barre à glisser, `action(valeur)` à chaque changement. `color`, `label`, `step` |
| `w.canvas(dessin, options)` | Dessin libre, voir plus bas |

- **Partout :** `width`, `height`, `margin`, `opacity`, et `grow` pour occuper la place libre d'une ligne.
- **Survol :** `w.hovered` vaut `true` quand la souris est sur le widget. Sur un élément, `onHover: (dedans) => …`.
- **Couleurs :** `"#rrggbb"`, `"#rrggbbaa"`, `"accent"`, ou une liste pour un dégradé.
- **Taille du widget :** `w.cols`, `w.rows` en cases, `w.width`, `w.height` en points.
- **Redessiner :** automatique après un clic. Sinon `w.update()`, ou `w.refreshIn(1000)` pour dans une seconde.

```js
w.canvas((c) => {
  c.circle(50, 50, 40, { fill: "#ff5a36" });
  c.line(50, 50, 50, 20, { stroke: "#fff", width: 4 });
}, { width: 100, height: 100 });
```

**Musique**, avec la permission `"media"` : `w.media.active`, `playing`, `title`, `artist`, `cover` (à donner
à `w.image`), `color` (tirée de la pochette), `position`, `duration`, `canNext`, `canPrevious`, et les actions
`toggle()`, `next()`, `previous()`. Volume de l'application qui joue, et d'elle seule : `volume` (0 à 100, -1 si elle n'a pas de son ouvert), `muted`,
`setVolume(valeur)`, `toggleMute()`. Exemple complet : `galerie/musique/widget.js`.

**Réseau**, avec l'adresse de chaque site dans `permissions` (`"https://api.exemple.com"`, HTTPS seulement) :

```js
const r = w.json("https://api.exemple.com/donnees", { refresh: 900 }); // secondes, 60 au minimum
if (!r.data) return w.text(r.error ? "Pas de connexion" : "Chargement…");
```

Le widget est redessiné quand la réponse arrive, puis à chaque actualisation. En cas de panne, `data` garde
la dernière réponse.

**Réglages :** déclarés dans le manifeste, ils ajoutent « Réglages… » au clic droit. Chaque exemplaire a les siens.

```json
"settings": [{ "key": "ville", "label": "Ville", "placeholder": "Par exemple Lyon" }]
```

Avec `choices`, le réglage devient un sous-menu du clic droit, appliqué aussitôt. La valeur vide est le choix par défaut.

```json
"settings": [{ "key": "unite", "label": "Unité", "choices": [{ "value": "", "label": "Celsius" }, { "value": "f", "label": "Fahrenheit" }] }]
```

Le script les lit dans `w.settings.ville`, et `w.openSettings()` ouvre la fenêtre.

**Système**, avec la permission `"system"` : `w.system.battery` (-1 sans batterie), `charging`, `cpu`, `memory`,
et `devices`, la liste des appareils Bluetooth connectés (`name`, `level`, -1 si elle est inconnue,
`approximate`). Windows ne connaît pas la batterie des AirPods ni des manettes Xbox : voir `Kit/AirPodsBattery.cs` et `Kit/XboxBattery.cs`.

**Serveur**, avec la permission `"server"` : `w.server(w.settings.serveur)` suit un serveur Linux et rend `{ data, error }`, avec
`data.cpu`, `data.memory` et `data.processes` (`command`, `cpu`, `memory`), en pourcentage du serveur entier, plus `used`, la mémoire du processus en Mio. Le widget est redessiné
à chaque mesure, toutes les 5 secondes. L'adresse, `utilisateur@serveur` ou `utilisateur@serveur:port`, doit venir des réglages.
Windget passe par le `ssh` de Windows et les clés de l'utilisateur, sans jamais demander ni garder de mot de passe : il faut donc
s'être déjà connecté une fois à ce serveur par clé. La commande est fixe et ne fait que lire. Une ligne de commande peut contenir
des informations privées : à ne pas envoyer ailleurs.

**Galerie :** `w.preview` vaut `true` dans l'aperçu. Il vaut mieux y montrer un exemple que contacter un site.

**Sécurité :** un script n'a accès ni aux fichiers ni à .NET, et ne contacte que les sites de son manifeste. S'il plante, tourne en boucle
ou prend trop de mémoire, il est arrêté et l'erreur s'affiche dans le widget.

**Communauté** (`Kit/Community.cs`) : pas de serveur, l'app cherche elle-même les dépôts GitHub publics qui ont le topic `windget-widget`.
- À l'ouverture de la galerie : une recherche, puis le `manifest.json` de chaque dépôt, gardés 10 minutes. Sans compte, GitHub permet
  10 recherches par minute et en rend 100 par page : les 100 dépôts les plus étoilés sont lus. Au-delà de 100, la recherche de la galerie interroge aussi GitHub. Coller l'adresse d'un dépôt marche toujours.
- L'archive est téléchargée avant la demande d'accord : ce qui est accepté est exactement ce qui est installé, dans `communaute/`.
- `windget`, dans le manifeste, est la première version de l'app qui convient. Obligatoire ici : une app trop ancienne l'indique et refuse d'installer.
  En ajoutant une fonction au kit, augmenter `<Version>` et l'écrire dans `../docs/AGENTS.md`. Rien à préciser pour Windows, le rendu est le même.
- L'identifiant vient du dépôt (`github:auteur/widget`), jamais du manifeste. La permission `"server"` est refusée.
- Une mise à jour n'est jamais automatique et repasse par la demande d'accord.
- Personne ne vérifie les widgets, et il n'y a pas encore de liste noire.

**Pas encore fait :** type `"web"` (WebView2, seulement si le
développeur le demande), mise en pause des widgets cachés.
