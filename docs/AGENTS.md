# Créer un widget Windget

Ce guide est destiné à un agent IA. Il contient tout ce qu'il faut pour écrire un widget pour Windget, une app de widgets
pour le bureau de Windows 10 et 11, puis pour le publier.

## Règles

- Un widget est un dossier avec un `manifest.json` et du JavaScript. Pas de HTML, de CSS, de DOM, de npm ni de compilation.
- Le code décrit l'interface et Windget la dessine avec de vrais contrôles Windows.
- N'existent pas : `fetch`, `setTimeout`, `setInterval`, `console`, `window`, `document`, `localStorage`, `require`.
  Utilise `w.json` pour le réseau et `w.refreshIn` pour le temps.
- N'invente aucun élément, option ou icône : seuls ceux de ce guide existent.
- Un rendu doit prendre moins de 500 ms et 64 Mo. Au-delà, le widget est arrêté et l'erreur s'affiche à sa place.
- Demande le moins de permissions possible : l'utilisateur les voit avant d'installer.
- Si la demande est floue, pose une ou deux questions avant de coder : que montrer, et dans quelle taille ?

## Où mettre le widget

Crée le dossier dans `Documents\Windget Widgets\`. Le dossier Documents peut être déplacé, par exemple dans OneDrive.
Sa vraie adresse, dans PowerShell :

```powershell
Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Windget Widgets'
```

```
Documents\Windget Widgets\mon-widget\
  manifest.json
  widget.js
  apercu.png      (facultatif, pour la galerie)
```

L'utilisateur fait ensuite un clic droit sur le bureau ou sur un widget, puis « Ajouter un widget ». Une fois le widget posé, enregistrer
`widget.js` le recharge aussitôt. Après un changement de `manifest.json`, il faut rouvrir la galerie et ajouter le widget de nouveau.

Si le widget n'apparaît pas dans la galerie, son `manifest.json` est incorrect.

## manifest.json

```json
{
  "id": "monnom.compteur",
  "name": "Compteur",
  "app": "Exemple",
  "type": "script",
  "main": "widget.js",
  "sizes": { "min": [2, 2], "default": [2, 2], "max": [4, 4] },
  "permissions": [],
  "settings": [],
  "preview": "apercu.png",
  "windget": "0.2"
}
```

- `id` : unique. `name` : affiché dans la galerie. `app` : l'application ou le service concerné, pris en compte par la recherche.
- `sizes` : largeur et hauteur en cases d'icône du bureau, jamais en pixels. Il faut `min` ≤ `default` ≤ `max`.
- `permissions` : `"media"`, `"system"`, ou l'adresse exacte d'un site en HTTPS, sans chemin : `"https://api.exemple.com"`.
- `settings` : voir « Réglages ». `preview` : image PNG, JPEG ou WebP du dépôt, sans espace dans son nom.
- `windget` : première version de Windget qui a toutes les fonctions utilisées. **Obligatoire pour publier.** Tout ce guide marche dès `"0.2"`.
  Une fonction ajoutée plus tard dira sa version ici. Il n'y a pas de version de Windows à indiquer : Windget dessine le widget de la même
  façon sur Windows 10 et 11.

## widget.js

Le fichier exporte par défaut une fonction qui reçoit `w` et rend un élément. Elle est rappelée à chaque nouveau rendu :
garde l'état dans des variables du module. Il disparaît quand Windget redémarre. `import` marche entre fichiers du dossier.

```js
let n = 0;

export default (w) => w.column({ align: "center", gap: 8, padding: 16 }, [
  w.spacer(),
  w.text(n, { size: 48, weight: "bold" }),
  w.button("+1", () => n++),
  w.spacer(),
]);
```

### Éléments

| Élément | Options |
|---|---|
| `w.row(options, enfants)`, `w.column(options, enfants)` | `gap`, `align` (start, center, end), `padding`, `background`, `radius` |
| `w.stack(options, enfants)` | Superpose ses enfants. `padding`, `background`, `radius` |
| `w.spacer()` | Prend la place libre |
| `w.text(valeur, options)` | `size` (14), `weight` (light, semibold, bold), `color`, `lines` (1), `align` (center, end) |
| `w.icon(nom, options)` | `size` (16), `color` |
| `w.image(fichier, options)` | Image du dossier. `fit` (cover, contain), `radius`. Donne `width` et `height` |
| `w.button(contenu, action, options)` | `label` (pour une icône seule), `disabled`, `color`, `background`, `radius`, `padding` |
| `w.progress(valeur, max, options)` | `color` |
| `w.slider(valeur, max, action, options)` | `action(valeur)` à chaque changement. `color`, `label`, `step` |
| `w.canvas(dessin, options)` | Dessin libre |

- Tous acceptent `width`, `height`, `margin`, `opacity`, `onHover: (dedans) => …`, et `grow: 1` pour occuper la place libre
  d'une ligne ou d'une colonne. `row`, `column` et `stack` acceptent aussi directement une liste d'enfants.
- `padding` et `margin` : `16`, `[horizontal, vertical]` ou `[gauche, haut, droite, bas]`.
- Couleurs : `"#rrggbb"`, `"#rrggbbaa"`, `"transparent"`, `"accent"` (celle de Windows), ou une liste pour un dégradé de haut en bas.
  `rgb()` et les noms comme `"red"` ne marchent pas.
- Un enfant `null` ou `false` est ignoré : `condition && w.text("…")`.
- Icônes : `play`, `pause`, `next`, `previous`, `music`, `add`, `remove`, `close`, `check`, `refresh`, `heart`, `star`, `search`,
  `settings`, `volume`, `volumeLow`, `mute`, `calendar`, `clock`. Pour le reste, un emoji dans `w.text`.

```js
w.canvas((c) => {
  c.circle(50, 50, 40, { fill: "#ff5a36" });              // centre x, y, rayon
  c.rect(10, 10, 30, 20, { fill: "#fff", radius: 4 });    // x, y, largeur, hauteur
  c.line(50, 50, 50, 20, { stroke: "#fff", width: 4 });   // x1, y1, x2, y2
  c.path("M 0 0 L 10 10", { stroke: "accent", width: 2 });
  c.text("12", 45, 5, { size: 12, fill: "#fff" });
}, { width: 100, height: 100 });
```

### Taille, temps et état

- `w.cols`, `w.rows` : taille en cases. `w.width`, `w.height` : taille en points. Adapte le contenu à toutes les tailles permises.
- Le widget est redessiné après chaque action. Sinon, `w.update()` tout de suite, ou `w.refreshIn(1000)` dans une seconde.
  Appelle `w.refreshIn` à chaque rendu pour continuer, et le plus rarement possible : une horloge sans secondes attend la minute suivante.
- `w.hovered` : `true` quand la souris est sur le widget.
- `w.preview` : `true` dans la galerie. Montre alors un exemple, sans contacter de site.

### Réseau

L'adresse du site doit être dans `permissions`. Les redirections ne sont pas suivies, et seules les réponses JSON sont lues.

```js
const r = w.json("https://api.exemple.com/donnees", { refresh: 900 }); // secondes, 60 au minimum
if (!r.data) return w.text(r.error ? "Pas de connexion" : "Chargement…");
```

Appelle `w.json` pendant le rendu : le widget est redessiné quand la réponse arrive. En cas de panne, `data` garde la dernière réponse.
Ne mets jamais de clé d'API dans le code, il sera public : préfère une API sans clé, ou demande la clé dans les réglages.

### Réglages

```json
"settings": [
  { "key": "ville", "label": "Ville", "placeholder": "Par exemple Lyon" },
  { "key": "unite", "label": "Unité", "choices": [{ "value": "", "label": "Celsius" }, { "value": "f", "label": "Fahrenheit" }] }
]
```

Le script lit `w.settings.ville`, un texte vide au départ. `w.openSettings()` ouvre la fenêtre de saisie. Avec `choices`, le réglage est
un sous-menu du clic droit, et la valeur vide est le choix par défaut.

### Musique, permission `"media"`

`w.media.active`, `playing`, `title`, `artist`, `cover` (à donner à `w.image`, ou `null`), `color`, `position`, `duration`, `canNext`,
`canPrevious`, `toggle()`, `next()`, `previous()`. Volume de l'application qui joue : `volume` (0 à 100, -1 si inconnu), `muted`,
`setVolume(valeur)`, `toggleMute()`.

### Système, permission `"system"`

`w.system.battery` (0 à 100, -1 sans batterie), `charging`, `cpu`, `memory` (0 à 100), et `devices`, les appareils Bluetooth connectés
(`name`, `level`, -1 si inconnu, `approximate`). Ces valeurs sont lues à chaque rendu : utilise `w.refreshIn(2000)`.

## Style

- Suis Windows 11 : peu de texte, une information principale en grand, 16 de marge, des coins arrondis.
- Sans `background`, le fond est le flou de Windows, clair ou sombre : ne force alors pas la couleur du texte.
  Avec un `background`, choisis aussi celle du texte.
- Prévois les cas vides : chargement, panne, réglage pas encore rempli.

## Avant de rendre le widget

1. `manifest.json` est du JSON valide, et `main` existe.
2. `windget` est rempli. Chaque site contacté est dans `permissions`, et aucune permission n'est inutile.
3. Le contenu tient dans la plus petite taille.
4. `w.preview` montre un exemple.
5. L'utilisateur l'a vu sur son bureau. Tu ne peux pas le vérifier à sa place : demande-lui ce qu'il voit.

## Publier

Demande toujours l'accord de l'utilisateur avant de publier : le dépôt sera public.

1. Un dépôt GitHub public par widget, avec `manifest.json` à la racine.
2. Ajoute le topic `windget-widget` au dépôt. Avec l'outil `gh` :

```powershell
gh repo edit --add-topic windget-widget
```

Le widget apparaît alors dans la partie « Communauté » de la galerie, une fois que GitHub a enregistré le topic. Avant cela,
on peut l'installer en collant l'adresse du dépôt dans la recherche de la galerie.

- Sont installés : `.js`, `.mjs`, `.json`, `.png`, `.jpg`, `.jpeg`, `.gif`, `.webp`. 200 fichiers et 20 Mo au plus. Dans les noms de
  fichiers, reste sur des lettres simples, des chiffres et des tirets.
- La permission `"server"` est interdite aux widgets de la communauté.
- La recherche de la galerie porte sur `name`, `app` et le nom du dépôt. Écris aussi une description courte sur GitHub : elle sert quand
  il y a beaucoup de widgets.
- Mettre à jour : pousse sur la branche par défaut. La galerie propose alors la mise à jour.
