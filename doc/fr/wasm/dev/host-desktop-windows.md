> [English version](../../../en/wasm/dev/host-desktop-windows.md)

# Fenêtres d'app sur le bureau de l'ordinateur

Chantier `host-desktop/2-desktop-window` du
[plan « fenêtres d'app sur le bureau de l'ordinateur »](plans/host-desktop-plan.md), mise en
œuvre de l'[ADR 0294](adr/0294-app-windows-on-the-host-desktop.md) §3, §4, §5 et §8. Il s'appuie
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

Les entrées de menu « Sur le bureau de l'ordinateur », les raccourcis et la barre des tâches
viennent au chantier `host-desktop/3-menus`. Ce chantier livre le service et un bouton du panneau
de test (`--test-demo`).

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

- `HostDesktopWindowService` : `Start`, `IsStarted`, `Windows`, `Find`, `CanShow`, `ShowAsync`,
  `ReturnAsync`, `Changed`, `DisposeAsync`.
- `HostDesktopWindow` : `WindowId`, `AppId`, `DisplayId`, `Origin`, `Surface`, `Geometry`.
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
  bloqueur, retour, confirmation `beforeunload`.
- `Kazo.Os.Platform.Core.Tests/Shell/ScreensSettingsTests.cs` : aller-retour de `[host-windows]`
  dans un vrai fichier, ids d'app refusés.
- `Kazo.Os.Platform.Blazor.Tests/WindowAnimationTests.cs` : la fenêtre principale d'un écran hôte
  n'a pas de cadre.
- `Kazo.Os.UI.E2E.Tests/HostDesktopWindowTests.cs` (Chromium, `--test-demo`) : l'Éditeur de texte
  sort avec le texte saisi, sans cadre, sous son titre et avec un favicon, à la taille de sa zone
  de travail ; la saisie continue dehors ; fermer la fenêtre du navigateur le ramène avec son cadre
  et son texte. Le bouton `#btn-test-host-desktop` du panneau de test sort la fenêtre active.

Un essai réel dans Chrome et Edge (plusieurs moniteurs, bloqueur de fenêtres) reste à faire par
Benoit.

## 6. Tâches

- [x] Ouverture pendant le geste, écran hôte ajouté, portail vers la surface.
- [x] Cadre de fenêtre caché (`WindowHost.IsHosted`).
- [x] Titre et favicon suivis.
- [x] Taille de la zone de travail à l'ouverture, place suivie et retenue dans `[host-windows]`.
- [x] Fermeture dans les deux sens.
- [x] Apps qui redémarrent : sortie et retour par `WindowRestartCoordinator`, confirmation `beforeunload`.
- [x] Tests unitaires et UI.E2E Chromium.
- [x] API du SDK (chantier 5).
- [ ] Entrées de menu, raccourcis, barre des tâches (chantier 3).
