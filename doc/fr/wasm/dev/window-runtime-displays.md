> [English version](../../../en/wasm/dev/window-runtime-displays.md)

# Écrans dans le gestionnaire de fenêtres

Chantier `multi-monitor/1-window-runtime-displays` du
[plan multi-moniteur](plans/multi-monitor-plan.md), mise en œuvre de
l'[ADR 0178 §2](adr/0178-extended-screens-in-display-surfaces.md). Ce chantier ne
change rien à l'écran : sans écran secondaire, l'OS se comporte comme avant. Les
chantiers suivants (portail des fenêtres, service d'écrans) s'appuient sur lui.

## 1. Identité d'un écran

`DisplayId` (`Kazo.Os.Windowing.Abstractions`) est le numéro que voit
l'utilisateur :

| Membre | Rôle |
| --- | --- |
| `DisplayId.Primary` | L'écran 1, l'onglet principal. C'est aussi la valeur par défaut (`default(DisplayId)`). |
| `DisplayId.FromNumber(n)` | L'écran `n` (1 ou plus). |
| `Number`, `IsPrimary` | Numéro affiché, écran 1 ou non. |

`WindowRuntimeState.DisplayId` dit sur quel écran est la fenêtre (par défaut
l'écran 1). `Bounds` et `RestoreBounds` sont dans les coordonnées de cet écran.

## 2. Une zone de travail par écran

`WindowRuntime` garde une zone de travail par écran enregistré :

| Membre | Rôle |
| --- | --- |
| `WorkArea` | Zone de l'écran 1, comme avant. |
| `Displays` | Écrans enregistrés, écran 1 d'abord, puis par numéro. |
| `GetWorkArea(DisplayId)` | Zone d'un écran ; `KeyNotFoundException` s'il n'existe pas. |
| `NextDisplayId` | Le plus petit numéro libre, à donner au prochain écran (ADR 0178 §5). |

Déplacer, redimensionner, agrandir et contraindre une fenêtre se font dans la zone
de **son** écran. Il y a toujours un seul focus et un seul ordre Z pour tout l'OS.
`WindowKeyboardCommands` (ancrage, menu de fenêtre) lit aussi la zone de l'écran de la
fenêtre, et `SnapWindowCommand` (ADR 0177) contraint la moitié dans cette zone.

## 3. Commandes et événements

| Commande | Effet | Événements |
| --- | --- | --- |
| `ChangeViewportCommand(zone)` | Nouvelle zone de l'écran 1 (code existant inchangé). | `WindowViewportChangedEvent` (`DisplayId` = écran 1) |
| `ChangeViewportCommand(zone, écran)` | Nouvelle zone d'un écran ; seules ses fenêtres sont contraintes. | `WindowViewportChangedEvent` (`DisplayId` = écran) |
| `AddDisplayCommand(écran, zone)` | Enregistre un écran vide. Déjà enregistré : `InvalidOperationException`. | `DisplayAddedEvent` |
| `MoveWindowToDisplayCommand(fenêtre, écran)` | Change la fenêtre d'écran, avec sa famille modale. Même écran : aucun événement. Écran inconnu : `KeyNotFoundException`. | un `WindowDisplayChangedEvent` par fenêtre déplacée |
| `RemoveDisplayCommand(écran)` | Ramène ses fenêtres sur l'écran 1, puis retire l'écran. Écran 1 : `InvalidOperationException` ; écran inconnu : aucun événement. | `WindowDisplayChangedEvent` par fenêtre, puis `DisplayRemovedEvent` |

`WindowDisplayChangedEvent` donne l'écran quitté, le nouvel écran, les nouvelles
bornes et la géométrie de restauration. `WindowAppEventDispatcher` s'en sert pour
appeler `OnWindowResized` quand la taille de la zone client change.

## 4. Changer d'écran garde l'état

| État de la fenêtre | Sur l'écran cible |
| --- | --- |
| Agrandie | Reste agrandie et remplit la zone cible. Sa géométrie de restauration garde sa position relative. |
| Ancrée (`IsSnapped`, ou moitié gauche ou droite exacte de sa zone) | Reste ancrée du même côté, sur la moitié de la zone cible ; sa géométrie d'avant l'ancrage garde sa position relative. |
| Normale | Garde sa taille et sa position relative au coin haut-gauche, en proportion de la taille des zones, puis elle est ramenée dans la zone cible (le minimum déclaré l'emporte, ADR 0095 §2). |
| Réduite | Change d'écran et reste réduite. Si elle a été réduite depuis l'état agrandi, elle remplit la zone cible. |

Le focus et l'ordre Z ne changent pas.

L'ADR 0177 (barre de titre des fenêtres agrandies et ancrées) garde la géométrie
d'avant l'ancrage dans `RestoreBounds`. Intégrée au chantier 9, elle suit la fenêtre
comme sa géométrie de restauration : restaurer la fenêtre sur l'écran cible lui rend
cette géométrie convertie vers cet écran.

## 5. Fenêtres modales

- Une fenêtre modale (`OwnerModal`) s'ouvre sur l'écran de son propriétaire, quel
  que soit l'écran demandé.
- Déplacer une fenêtre déplace toute sa famille modale : son propriétaire (en
  remontant les liens modaux) et toutes les fenêtres modales qui en descendent. Les
  événements suivent l'ordre Z, de l'arrière vers l'avant.

## 6. Écran retiré

Quand un écran disparaît (surface fermée, perdue, moniteur débranché), le service
d'écrans (chantier 3) envoie `RemoveDisplayCommand`. Chaque fenêtre de l'écran revient
sur l'écran 1 avec les règles du §4, comme le contenu d'une surface revient sous
son ancre. Un écran retiré libère son numéro.

## 7. API publique et tests

- Les nouveaux types et membres sont dans `PublicAPI.Unshipped.txt` de
  `Kazo.Os.Windowing.Abstractions` et `Kazo.Os.Windowing.Core`. Les signatures
  existantes ne changent pas (`ChangeViewportCommand` et
  `WindowViewportChangedEvent` gardent leur constructeur et reçoivent un second
  constructeur).
- Tests : `Tests/Kazo.Os.Windowing.Core.Tests/WindowRuntimeDisplayTests.cs`
  (numéros, zones par écran, changement d'écran dans chaque état, modales, écran
  retiré).

## 8. Écrans hôtes (ADR 0294)

Chantier `host-desktop/1-host-screens` du [plan host-desktop](plans/host-desktop-plan.md),
mise en œuvre de l'[ADR 0294 §2](adr/0294-app-windows-on-the-host-desktop.md). Une fenêtre
d'app montrée sur le bureau de l'ordinateur (fenêtre du navigateur ou image dans l'image) est
dans un **écran hôte** : un écran de `WindowRuntime` qui n'est pas un écran de l'utilisateur.
Ce chantier n'a ni interface ni JavaScript : le service des fenêtres du bureau (chantier 2)
ajoute et retire les écrans hôtes.

### Genre et numéro

| Membre | Rôle |
| --- | --- |
| `DisplayKind` | `Screen` (écran de l'utilisateur), `HostWindow` (fenêtre du navigateur), `PictureInPicture` (toujours au-dessus). |
| `AddDisplayCommand(écran, zone, genre)` | Enregistre un écran du genre donné. Le constructeur à deux arguments donne `Screen`, comme avant. |
| `DisplayAddedEvent.Kind` | Le genre de l'écran ajouté. |
| `DisplayId.FirstHostNumber` (100), `DisplayId.IsHost` | Un écran hôte prend un numéro à partir de 100, un écran de l'utilisateur un numéro plus petit ; un autre mélange lève `ArgumentException`. Les numéros 2 à 9 que voit l'utilisateur ne bougent donc jamais. |
| `WindowRuntime.NextHostDisplayId` | Le plus petit numéro libre à partir de 100. |
| `WindowRuntime.GetDisplayKind(écran)` | Le genre d'un écran enregistré ; `KeyNotFoundException` sinon. |
| `WindowRuntime.GetHostedWindow(écran)` | La fenêtre principale d'un écran hôte, ou `null`. |

### Deux listes d'écrans

| Liste | Contenu | Lecteurs |
| --- | --- | --- |
| `Displays` | Tous les écrans, hôtes compris. | Le gestionnaire de fenêtres, les gestes reçus d'un écran (`DesktopShell`). |
| `UserDisplays` | Les écrans de l'utilisateur seulement. | « Autre écran » et ses raccourcis (`WindowKeyboardCommands`), l'ouverture des fenêtres (`WindowLaunchCoordinator`), `ScreenService`. |

`NextDisplayId` ne donne jamais un numéro d'écran hôte. Les écrans hôtes ne sont pas dans
`ScreenService.Screens`, donc ni dans Paramètres ▸ Écrans, ni dans le voile, ni dans la
restauration, ni dans `KazoScreens` (`ScreenControl`). Une app dont la fenêtre est sur un écran
hôte se voit sur l'écran 1 pour `KazoScreens`, et sa demande de plein écran ne fait rien. La
barre des tâches de l'écran 1 liste toujours une fenêtre d'un écran hôte, même avec le réglage
« seulement ses fenêtres » (`TaskbarScreenFilter`).

### Une seule fenêtre principale

| Cas | Effet |
| --- | --- |
| `MoveWindowToDisplayCommand` vers un écran hôte vide | La fenêtre principale de la famille modale (en remontant les liens modaux) le remplit, à l'état normal : `WindowDisplayChangedEvent`, puis `WindowVisualStateChangedEvent` si elle était agrandie ou réduite. Ses fenêtres modales suivent avec les règles du §4. |
| Vers un écran hôte qui montre une autre fenêtre | `InvalidOperationException`, rien ne bouge. |
| Fenêtre `CanChangeScreen = false` (ADR 0263) | Aucun événement, comme vers un écran de l'utilisateur. |
| Fenêtre qui redémarre pour changer d'écran (`RestartsToChangeScreen`, ADR 0295) | Aucun événement : le shell relance l'app ([`restarting-apps.md`](restarting-apps.md)). |
| `CreateWindowCommand` d'une fenêtre principale sur un écran hôte vide | Elle s'ouvre sur l'écran 1 puis entre aussitôt dans l'écran hôte : son retour la ramène sur l'écran 1 (app relancée sur le bureau de l'ordinateur, ADR 0295). |
| Nouvelle fenêtre modale de la fenêtre hébergée | Elle s'ouvre sur l'écran hôte, avec son cadre. |
| Nouvelle fenêtre non modale demandée sur un écran hôte | Elle s'ouvre sur l'écran 1. |
| `ChangeViewportCommand` d'un écran hôte | La fenêtre hébergée prend toute la nouvelle zone, même au-delà de sa taille maximale ; ses modales sont contraintes. |
| Agrandir, réduire, restaurer, ancrer, déplacer, redimensionner la fenêtre hébergée | Aucun effet, aucun événement : le navigateur et l'ordinateur s'en chargent. Ses fenêtres modales gardent ces actions. |
| Fermeture de la fenêtre hébergée | L'écran hôte reste, vide ; le service des fenêtres du bureau le retire. |

### Retour

La fenêtre hébergée garde la place, la taille, la géométrie de restauration et l'état qu'elle
avait sur l'écran quitté, avec la zone de cet écran. Elle les retrouve quand elle revient, par
`MoveWindowToDisplayCommand` vers un écran de l'utilisateur ou par `RemoveDisplayCommand` de
l'écran hôte (retour sur l'écran 1). Si l'écran visé n'est pas l'écran quitté, ou si l'écran
quitté a disparu, la place est convertie en proportion avec les règles du §4. Une fenêtre
agrandie revient agrandie ; une fenêtre réduite revient normale. Passer d'un écran hôte à un
autre garde la place d'origine.

Tests : `Tests/Kazo.Os.Windowing.Core.Tests/WindowRuntimeHostDisplayTests.cs`, et les écrans
hôtes dans `OtherScreenMenuTests` et `ScreenTaskbarTests` (`Kazo.Os.Platform.Blazor.Tests`).
