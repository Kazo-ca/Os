> [English version](../../../en/wasm/dev/host-desktop-windows.md)

# Fenêtres d'app sur le bureau de l'ordinateur

Chantier `host-desktop/2-desktop-window` du
[plan « fenêtres d'app sur le bureau de l'ordinateur »](plans/host-desktop-plan.md), mise en
œuvre de l'[ADR 0294](adr/0294-app-windows-on-the-host-desktop.md) §3, §4, §5 et §8, complété par le chantier
`host-desktop/4-always-on-top` (§1 : toujours au-dessus). Il s'appuie
sur les écrans hôtes du gestionnaire de fenêtres
([`window-runtime-displays.md`](window-runtime-displays.md) §8), sur les surfaces d'affichage
([`detached-display-windows.md`](detached-display-windows.md)) et sur le portail des fenêtres
([`window-portal.md`](window-portal.md)).

## 1. But

Une fenêtre principale d'une app de Kazo OS peut sortir dans sa propre fenêtre du navigateur et
vivre sur le bureau de l'ordinateur, à côté des autres programmes. C'est la même instance de
l'app : son état (texte saisi, document ouvert) la suit, rien n'est recréé. Dans la fenêtre du
navigateur, la fenêtre d'app occupe tout l'espace et n'a plus le cadre de Kazo OS : le cadre est
celui de l'ordinateur.

Le chantier 2 livre le service et un bouton du panneau de test (`--test-demo`). Les entrées de
menu, le raccourci et le bouton de la barre des tâches viennent du chantier `host-desktop/3-menus`
(§7). Le chantier 4 ajoute le mode « Toujours au-dessus » et
son propre bouton de test.

## 2. Architecture

| Pièce | Rôle |
|---|---|
| `HostDesktopWindowService` (`Platform/Kazo.Os.Platform.Blazor/Display/`) | Sort une fenêtre, la ramène, suit les deux côtés. Une instance par portée de session, enregistrée dans `EcosystemServiceCollectionExtensions`. |
| `HostWindowLayer.razor` | Rendu dans `DesktopShell`, après `ScreenLayer` : une `DisplaySurfaceContent` par fenêtre sortie, qui contient un `DesktopArea` de l'écran hôte. Démarre le service à son premier rendu (la coquille téléphone ne le démarre jamais). |
| `DisplaySurfaceService.OpenHostSurfaceAsync` | Ouvre la fenêtre du navigateur (`openHost` de `displaySurfaces.js`), à la taille retenue ou à la taille de la zone de travail de la fenêtre. |
| `displaySurfaces.js` | `openHost` (ouverture, icône, suivi de la place), `setIcon` (favicon), suivi de `screenX`/`screenY`/`innerWidth`/`innerHeight` chaque seconde vers `OnSurfaceGeometry`. |
| `WindowHost.IsHosted` | Cache le cadre de Kazo OS (barre de titre, bordures, poignées) et étend la fenêtre à toute la surface. `DesktopArea` le met sur la fenêtre principale d'un écran hôte ; une fenêtre modale qui y est ouverte garde son cadre. |
| `ScreensSettings.HostWindowsDocument` | Lit et écrit la section `[host-windows]` de `screens.config`. |

### Sortie (`ShowAsync`)

1. Refus (`Refused`) si la fenêtre n'est pas une fenêtre principale de Kazo OS : modale (`OwnerModal`
   ou propriétaire), sans bouton de barre des tâches, `canChangeScreen: false` (ADR 0263), pas sur
   un écran de l'utilisateur, ou déjà dehors. `Unavailable` si le service n'est pas démarré.
   Pour une app qui redémarre (ADR 0295), `Cancelled` si l'utilisateur refuse l'avertissement.
2. Lecture de la place retenue pour l'app (`host-windows.<id de l'app>`).
3. Ouverture de la fenêtre du navigateur **pendant le geste** de l'utilisateur. Si le bloqueur de
   fenêtres refuse, `Blocked` et une notification ; la fenêtre reste où elle était.
4. `AddDisplayCommand(WindowRuntime.NextHostDisplayId, …, DisplayKind.HostWindow)`, puis
   `MoveWindowToDisplayCommand` et `FocusWindowCommand`. Le portail déplace l'élément de la
   fenêtre dans la couche de l'écran hôte, rendue dans la surface.

### Suivi

- `WindowTitleChangedEvent` : le titre de la fenêtre du navigateur suit (marque « * » comprise).
- `WindowIconChangedEvent` : le favicon suit l'icône de la fenêtre (`setIcon`, repli sur le favicon
  de Kazo OS, aussi quand l'image ne charge pas).
- La place de la fenêtre du navigateur est relevée chaque seconde ; à chaque changement (au moins
  200 × 150), elle est écrite dans `[host-windows]`.

### Fermeture dans les deux sens (§8)

- L'utilisateur ferme la fenêtre du navigateur : la fenêtre d'app revient sur l'écran qu'elle a
  quittée s'il existe encore, sinon sur l'écran 1, à son ancienne place ; l'écran hôte est retiré.
- L'app ferme sa fenêtre (`WindowClosedEvent`), la fenêtre change d'écran, ou l'écran hôte est
  retiré : la fenêtre du navigateur se ferme.
- L'onglet de Kazo OS se ferme : le navigateur ferme les fenêtres qu'il a ouvertes.
- `ReturnAsync` ramène la fenêtre et ferme la fenêtre du navigateur.

### Apps qui redémarrent (ADR 0295)

Une app `screenChange: "restart"` (`WindowRuntime.RestartsToChangeScreen`) ne passe pas par le
portail : son iframe se rechargerait vide. Voir [`restarting-apps.md`](restarting-apps.md).

- **Sortie** : `WindowRestartCoordinator.RestartAsync(fenêtre, destination, WindowRestartReason.HostDesktop)`.
  Après OK dans l'avertissement, la destination ouvre la fenêtre du navigateur pendant ce clic et
  ajoute un écran hôte vide ; l'app y redémarre (une fenêtre principale créée sur un écran hôte
  vide y entre aussitôt). Annuler, bloqueur ou fenêtre fermée entre-temps : l'écran vide est
  retiré, la fenêtre du navigateur fermée, l'app reste où elle était.
- **Fermeture par l'utilisateur** : la fenêtre du navigateur demande la confirmation du navigateur
  (`beforeunload`, `DisplaySurfaceService.SetCloseGuardAsync`, ADR 0295 §5) ; la fermeture par
  l'OS ne demande rien. Une fois fermée, l'écran hôte est retiré et le coordinateur relance l'app
  sur l'écran 1 sans avertissement (`ScreenClosed`).
- **Retour** (`ReturnAsync`) : `RestartAsync(…, WindowRestartReason.ReturnToDesktop)` vers l'écran
  d'origine s'il existe encore, sinon l'écran 1 ; la fermeture de l'ancienne fenêtre ferme la
  fenêtre du navigateur.

Les étapes sont mises en file une par une (`Enqueue`), pour qu'une fermeture qui arrive pendant une
ouverture ne se croise pas avec elle.

### Toujours au-dessus (ADR 0294 §1)

`ShowAsync(fenêtre, HostDesktopMode.AlwaysOnTop)` montre la fenêtre dans une fenêtre **Document
Picture-in-Picture** du navigateur : une petite fenêtre qui reste devant toutes les autres
fenêtres de l'ordinateur, sans barre d'adresse.

| | `HostDesktopMode.Window` | `HostDesktopMode.AlwaysOnTop` |
|---|---|---|
| Fenêtre du navigateur | `window.open` (`openHost`) | `documentPictureInPicture.requestWindow` (`openPip`) |
| Écran hôte | `DisplayKind.HostWindow` | `DisplayKind.PictureInPicture` |
| Taille à l'ouverture | place retenue, sinon la zone de contenu | la zone de contenu ; le navigateur peut la réduire |
| Place | retenue dans `[host-windows]` | choisie par le navigateur, pas retenue |
| Favicon | l'icône de l'app | aucun (le navigateur n'en montre pas) |
| Combien | une par fenêtre d'app | **une par onglet** |

- **Détection** : `HostWindowLayer` appelle `DetectSupportAsync` après `Start` ;
  `IsAlwaysOnTopSupported` dit alors si le navigateur a l'API (`supportsPictureInPicture` de
  `displaySurfaces.js` : Chrome et Edge sur ordinateur, Firefox 151 et plus ; ni Safari, ni les
  téléphones). Sans elle, `CanShow(fenêtre, AlwaysOnTop)` vaut `false` et `ShowAsync` répond
  `Unavailable` ; l'entrée de menu du chantier 3 est absente.
- **Une seule à la fois** (§8) : le navigateur ferme la fenêtre Picture-in-Picture précédente de
  l'onglet quand il ouvre la suivante. Le service marque la fenêtre qui y était (`AlwaysOnTop`)
  comme en fin de vie avant de demander, pour que l'événement « fermée » de cette fenêtre ne soit
  pas traité deux fois ; une fois la nouvelle ouverte, la première revient dans Kazo OS (sur l'écran
  qu'elle a quitté, à sa place). Si la nouvelle est refusée, la première reste.
- **Changer de mode** : une fenêtre déjà dehors peut passer à l'autre mode (`CanShow(fenêtre, mode)`
  vaut `true` pour le mode où elle n'est pas). La nouvelle fenêtre du navigateur s'ouvre, la fenêtre
  d'app passe sur le nouvel écran hôte, puis l'ancien écran hôte et sa fenêtre du navigateur sont
  retirés. L'écran d'où elle est d'abord partie (`Origin`) est gardé pour son retour.
- **Retour** : comme la fenêtre du navigateur. Fermer la fenêtre Picture-in-Picture (son bouton de
  fermeture, ou le bouton « retour à l'onglet » du navigateur) ramène l'app ; `ReturnAsync` la
  ferme.
- **Apps qui redémarrent** (ADR 0295) : la destination du redémarrage ouvre la fenêtre
  Picture-in-Picture pendant le clic sur OK, sur un écran hôte `PictureInPicture`.
- `requestWindow` est appelé avant toute attente dans le module (le geste de l'utilisateur doit
  encore être là). Un refus (`NotAllowedError`) donne `Blocked`, avec la notification « fenêtre
  bloquée ».

## 3. Section `[host-windows]` de `screens.config`

```ini
[host-windows]
org.kazoos.text-editor = 120,80,900,640
```

Une ligne par app : gauche, haut, largeur, hauteur de la fenêtre du navigateur sur le bureau de
l'ordinateur. Les clés étant des ids d'app, le schéma fixe de `screens` ne peut pas les lister :
le service lit et écrit par `ScreensSettings.HostWindowsDocument(ids)`, qui ajoute au schéma une
clé par id demandé. Conséquence connue : le service des écrans, qui lit `screens.config` avec le
schéma fixe, écrit dans le journal un avertissement
`unknown key 'host-windows.<id>' ignored` ; il est sans effet.

## 4. API publique

- `HostDesktopWindowService` : `Start`, `IsStarted`, `Windows`, `Find`, `CanShow` (avec ou sans
  mode), `ShowAsync` (avec ou sans mode), `ReturnAsync`, `Changed`, `DisposeAsync` ;
  `DetectSupportAsync`, `IsAlwaysOnTopSupported`, `AlwaysOnTop` (chantier 4).
- `HostDesktopMode` (`Window`, `AlwaysOnTop`).
- `HostDesktopWindow` : `WindowId`, `AppId`, `DisplayId`, `Origin`, `Surface`, `Geometry`, `Mode`.
- `HostDesktopOpenStatus` (`Opened`, `Blocked`, `Unavailable`, `Refused`, `Cancelled`) et `HostDesktopOpenResult`.
- Les apps y accèdent par le SDK (`IAppWindowGateway`, `WindowAppBase`, chantier 5) :
  [`window-model.md`](../framework/window-model.md) §8. La passerelle traduit `Refused` en `Unavailable`.
- `HostWindowLayer` (paramètre `HostContent`).
- `DisplaySurfaceService.OnSurfaceGeometry` (`[JSInvokable]`).
- `WindowHost.IsHosted`.
- `ScreensSettings.HostWindowsGroup`, `HostWindowsDocument`, `HostWindowQualifiedKey`,
  `ReadHostWindowGeometry`.

## 5. Tests

- `Kazo.Os.Platform.Blazor.Tests/Display/HostDesktopWindowServiceTests.cs` : sortie et écran hôte,
  refus, bloqueur, place retenue et écrite, titre et icône suivis, fermeture des deux côtés,
  retour sur l'écran 1 quand l'écran d'origine a disparu ; app qui redémarre : sortie, Annuler,
  bloqueur, retour, confirmation `beforeunload` ; toujours au-dessus : écran hôte
  Picture-in-Picture sans icône ni place retenue, navigateur sans l'API, module qui répond
  `unavailable`, une seule à la fois (y compris quand le navigateur ferme lui-même la première),
  deuxième fenêtre bloquée, passage d'un mode à l'autre, app qui redémarre.
- `Kazo.Os.Platform.Core.Tests/Shell/ScreensSettingsTests.cs` : aller-retour de `[host-windows]`
  dans un vrai fichier, ids d'app refusés.
- `Kazo.Os.Platform.Blazor.Tests/WindowAnimationTests.cs` : la fenêtre principale d'un écran hôte
  n'a pas de cadre.
- `Kazo.Os.UI.E2E.Tests/HostDesktopWindowTests.cs` (Chromium, `--test-demo`) : l'Éditeur de texte
  sort avec le texte saisi, sans cadre, sous son titre et avec un favicon, à la taille de sa zone
  de travail ; la saisie continue dehors ; fermer la fenêtre du navigateur le ramène avec son cadre
  et son texte. Le bouton `#btn-test-host-desktop` du panneau de test sort la fenêtre active. Un
  deuxième test l'envoie toujours au-dessus (`#btn-test-always-on-top`) : Chromium sans tête a
  Document Picture-in-Picture sur `127.0.0.1` (contexte sécurisé), donc le test vérifie la fenêtre
  seule sans cadre et sans favicon, la saisie dedans, et le retour à sa fermeture.
- `Kazo.Os.Platform.Blazor.Tests/Display/HostDesktopMenuTests.cs` (chantier 3) : entrée présente
  pour une fenêtre principale seulement, sortie puis retour par l'entrée et par le raccourci,
  entrée grisée avec la raison (ADR 0263), icône d'avertissement (ADR 0295), bloqueur, place de
  l'entrée dans les deux menus de la barre de titre, entrées de placement désactivées dehors,
  bouton de la barre des tâches marqué et mise au premier plan de la fenêtre du navigateur.
- `HostDesktopMenuTests.AlwaysOnTop.cs` (chantier 4) : « Toujours au-dessus » seulement avec l'API,
  sa place entre l'entrée du bureau et « Autre écran », sortie toujours au-dessus puis vers une
  fenêtre à elle seule par le menu, le raccourci dans les deux sens, rien sans l'API, entrée grisée
  et refus pour `canChangeScreen: false`, icône d'avertissement pour une app qui redémarre.
- `Kazo.Os.Taskbar.Blazor.Tests/TaskbarWindowInteractionTests.cs` : un clic sur le bouton d'une
  fenêtre sortie l'active seulement.
- `HostDesktopWindowTests.The_window_menus_the_taskbar_and_the_shortcut_send_the_window_out_and_back`
  (Chromium, sans `--test-demo`) : entrée et raccourci affichés dans le menu de la fenêtre, sortie
  par le menu d'Agrandir, bouton marqué, retour par le menu du bouton, puis sortie et retour par
  `Ctrl+Alt+Shift+Up`.
- `HostDesktopEndToEndTests` (chantier 7, Chromium, sans `--test-demo`) : tout le parcours par
  les gestes d'une personne. Sortie par `Ctrl+Alt+Shift+Up`, fenêtre du navigateur réduite à
  640 × 480, retour ; à la sortie suivante, la fenêtre s'ouvre à 640 × 480 (`[host-windows]`) ;
  « Toujours au-dessus » depuis le menu du bouton de la barre des tâches remplace la fenêtre du
  navigateur ; Kazo Paint passé toujours au-dessus par `Ctrl+Alt+Shift+Down` ramène l'Éditeur de
  texte avec son texte (une seule à la fois) ; « Fermer » dans le menu de la barre des tâches
  ferme l'app et sa fenêtre Picture-in-Picture.
- `TrimmedPublishTests.Trimmed_publish_shows_an_app_on_the_computers_desktop_and_always_on_top`
  (chantier 7, `build/publish-trimmed.sh`) : sur la publication rognée, sortie par le menu
  d'Agrandir, favicon, texte et clavier dehors, « Toujours au-dessus » du menu du bouton de la
  barre des tâches, retour à la fermeture, aucune erreur de console
  ([`trimmed-publish.md`](trimmed-publish.md)).
- Fixture de compatibilité du SDK (`Kazo.Os.SdkCompatibility.Tests`) : les apps compilées contre
  les SDK publiés se chargent toujours ; la série n'ajoute que des membres (membres d'interface
  par défaut sur `IAppWindowGateway`), sans nouvelle fixture tant que la version n'est pas
  publiée.

Un essai réel dans Chrome et Edge (plusieurs moniteurs, bloqueur de fenêtres) reste à faire par
Benoit, ainsi qu'un essai de « Toujours au-dessus » dans Chrome ou Edge sur ordinateur (place et
taille choisies par le navigateur, bouton « retour à l'onglet ») et dans Firefox 151 ou plus.

## 6. Tâches

- [x] Ouverture pendant le geste, écran hôte ajouté, portail vers la surface.
- [x] Cadre de fenêtre caché (`WindowHost.IsHosted`).
- [x] Titre et favicon suivis.
- [x] Taille de la zone de travail à l'ouverture, place suivie et retenue dans `[host-windows]`.
- [x] Fermeture dans les deux sens.
- [x] Apps qui redémarrent : sortie et retour par `WindowRestartCoordinator`, confirmation `beforeunload`.
- [x] Tests unitaires et UI.E2E Chromium.
- [x] API du SDK (chantier 5).
- [x] Toujours au-dessus : Document Picture-in-Picture, détection, une seule à la fois, changement de mode, retour (chantier 4).
- [x] Entrées de menu, raccourci, barre des tâches (chantier 3, §7).

## 7. Menus, raccourci et barre des tâches (chantier 3)

Chantier `host-desktop/3-menus`, ADR 0294 §6 et la marque de §3.

### Entrée des trois menus

Le menu de la fenêtre (icône, `Alt+Space`), le menu du clic droit sur Agrandir et le menu du bouton
de la barre des tâches reçoivent une entrée juste avant « Autre écran ▸ », dans le même groupe
(`WindowMenuDefinitions.AddWindowEntries`) :

| Où est la fenêtre | Entrée (`data-menu-item`) |
| --- | --- |
| Dans un écran de Kazo OS | « Afficher sur le bureau de l'ordinateur » (`window.toggle-host-desktop`) |
| Sur le bureau de l'ordinateur | « Ramener dans Kazo OS » (`window.return-to-desktop`) |

- Seule une fenêtre principale avec un bouton dans la barre des tâches a l'entrée : pas les
  fenêtres modales, les dialogues ni les fenêtres sans bouton. Pas d'entrée non plus sans
  `HostDesktopWindowService` démarré (téléphone, hôte sans JavaScript).
- `canChangeScreen: false` (ADR 0263) : l'entrée est grisée et une ligne grisée sous elle donne le
  texte de l'ADR 0263 (`window.host-desktop-unavailable`). Une entrée grisée n'ouvre pas de
  sous-menu, d'où cette ligne. Le raccourci est refusé avec la notification de l'ADR 0263.
- `screenChange: "restart"` (ADR 0295) : l'entrée porte l'icône d'avertissement ; la choisir
  ouvre la boîte de message avant la relance.
- Dehors, le menu du bouton de la barre des tâches désactive Agrandir, Réduire, Déplacer,
  Redimensionner et Ancrer : le navigateur et le système de l'ordinateur placent la fenêtre.
  « Autre écran ▸ Écran N » ramène aussi la fenêtre, sur l'écran choisi.
- Le chantier 4 ajoute, juste après, « Toujours au-dessus » (`window.toggle-always-on-top`) quand
  le navigateur a Document Picture-in-Picture (`HostDesktopWindowService.IsAlwaysOnTopSupported`),
  dans Kazo OS ou depuis une fenêtre à elle seule. Une fenêtre toujours au-dessus a à la place
  « Afficher sur le bureau de l'ordinateur » (`window.leave-always-on-top`), qui la passe dans une
  fenêtre à elle seule, et la première entrée devient « Ramener dans Kazo OS ». Mêmes règles :
  grisée pour `canChangeScreen: false` (la ligne de raison au-dessus dit déjà pourquoi), icône
  d'avertissement pour une app qui redémarre. Sans l'API, pas d'entrée.

### Raccourci

Deux actions réglables dans `keybindings.config` (ADR 0095), `WindowKeyboardAction.ToggleHostDesktop` et `WindowKeyboardAction.ToggleAlwaysOnTop` :

| Clé | `[linux]` | `[fallback]` |
| --- | --- | --- |
| `toggle-host-desktop` | `Super+Shift+Up` | `Ctrl+Alt+Shift+Up` |
| `toggle-always-on-top` | `Super+Shift+Down` | `Ctrl+Alt+Shift+Down` |

`toggle-host-desktop` sort la fenêtre active, ou la ramène quand elle est déjà dehors.
`toggle-always-on-top` (`WindowKeyboardAction.ToggleAlwaysOnTop`, chantier 4) la garde toujours
au-dessus, ou la ramène quand elle l'est déjà ; sans l'API, elle ne fait rien. La touche est un geste : le
navigateur accepte d'ouvrir la fenêtre pendant son traitement. Les apps Craft réservent ces
touches (`ReservedKeys.OsChords`) pour que l'OS les reçoive aussi depuis leur iframe.

Limite du navigateur (vue au chantier 7) : `toggle-always-on-top` pressé **dans une fenêtre du
bureau de l'ordinateur** ne peut pas ouvrir la fenêtre Picture-in-Picture. Le navigateur demande
le geste dans l'onglet qui l'ouvre (`requestWindow` exige une activation de l'onglet de Kazo OS),
et la fenêtre Picture-in-Picture se fermerait avec la fenêtre du navigateur qui l'aurait ouverte.
La demande est refusée (`Blocked`) et la fenêtre reste où elle est ; « Toujours au-dessus » du
menu du bouton de la barre des tâches, dans l'onglet, la fait passer. `toggle-host-desktop` pressé
dehors marche : ramener une fenêtre n'ouvre rien.

### Bouton de la barre des tâches

- `TaskbarWindowItem.IsOnHostDesktop` (vrai pour une fenêtre d'un écran hôte) : classe
  `is-on-host-desktop` (bordure pointillée), marque `external-link` à droite du titre, nom
  accessible complété par « sur le bureau de l'ordinateur ».
- Clic : la fenêtre n'est jamais réduite ; `TaskbarCommandDispatcherAdapter.Activate` lui donne le
  focus et met sa fenêtre du navigateur au premier plan (`IDisplaySurface.FocusAsync`). Le
  navigateur peut refuser ; rien d'autre ne change alors.

### API (`PublicAPI.Unshipped.txt`)

- `WindowKeyboardCommands.HostDesktop` (donné par `DesktopShell`), `GetHostDesktopMenuItem`,
  `ToggleHostDesktopAsync`, et `WindowHostDesktopMenuItem` (`BringsBack`, `Label`, `Shortcut`,
  `IsEnabled`, `RestartsApp`, `MustStayOnScreen`).
- `WindowKeyboardAction.ToggleHostDesktop`.
- `TaskbarWindowItem.IsOnHostDesktop`.
- Chantier 4 : `WindowKeyboardCommands.GetAlwaysOnTopMenuItem`, `SwitchAlwaysOnTopAsync` (l'entrée
  de menu), `ToggleAlwaysOnTopAsync` (le raccourci), `WindowAlwaysOnTopMenuItem`
  (`LeavesAlwaysOnTop`, `Label`, `Shortcut`, `IsEnabled`, `RestartsApp`, `MustStayOnScreen`), et
  `WindowKeyboardAction.ToggleAlwaysOnTop`.
