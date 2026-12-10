> [English version](../../../../en/wasm/dev/adr/0294-app-windows-on-the-host-desktop.md)

# ADR 0294 : fenêtres d'app sur le bureau de l'ordinateur (fenêtre du navigateur et image dans l'image)

## Statut

Acceptée le 2026-12-10 : Benoit a répondu Q1 = C (les deux modes), Q2 = A, Q3 = A, Q5 = B
(API dans le SDK dès cette série), Q6 = A et Q9 = A (pas de capacité). Sa réponse à Q4 (apps à
iframe permises, avec un avertissement) est l'objet de
l'[ADR 0295](0295-apps-that-restart-to-change-screen.md). Série `host-desktop/base`, plan
[`host-desktop-plan.md`](../plans/host-desktop-plan.md).

- **S'appuie sur :** l'[ADR 0078](0078-detached-display-windows.md) et
  l'[ADR 0081](0081-detached-display-windows-adjustments.md) (surfaces d'affichage),
  l'[ADR 0178](0178-extended-screens-in-display-surfaces.md) (écrans du gestionnaire de fenêtres,
  portail), l'[ADR 0179](0179-per-screen-taskbars-and-other-screen-menus.md) (menus « Autre
  écran ») et l'[ADR 0180](0180-screen-service-placement-and-memory.md) (places retenues).
- **Complète :** l'[ADR 0184](0184-screens-administration-sdk.md) (écrans dans le SDK) et
  l'[ADR 0234](0234-window-styles-inspired-by-winforms.md) (options de fenêtre).

## Contexte

- Benoit (2026-12-09) veut afficher une application de Kazo OS sur le bureau de l'ordinateur,
  hors de l'onglet de l'OS : dans une nouvelle fenêtre du navigateur, ou en image dans l'image,
  si possible avec l'icône de l'application, en réutilisant le multi-moniteur.
- OpenUU (bureau à distance, licence MIT) fait les deux dans son client web : une fenêtre
  `window.open` en mode `popup` par app, et une fenêtre Document Picture-in-Picture, une à la
  fois. Sa fenêtre porte le titre de l'app et un favicon redessiné avec l'icône de l'app.
- Kazo OS a déjà le mécanisme. Une surface d'affichage est une fenêtre du navigateur de même
  origine où l'instance principale dessine (ADR 0078, ADR 0081). Le portail déplace l'élément
  d'une fenêtre dans un autre document sans recréer l'app (ADR 0178 §3). Seuls la page du
  Navigateur et les écrans secondaires s'en servent.
- Document Picture-in-Picture ouvre une fenêtre toujours au-dessus, sans barre d'adresse, une
  seule par onglet. Chrome et Edge sur ordinateur l'ont, Firefox depuis la version 151 ; Safari
  et les téléphones ne l'ont pas. Le site ne choisit pas sa place.
- Un iframe déplacé dans un autre document se recharge (ADR 0263). Ce cas est traité par
  l'[ADR 0295](0295-apps-that-restart-to-change-screen.md).

## Décision

### 1. Deux places hors du bureau

Une fenêtre d'app peut être à trois places : dans un écran de Kazo OS (comme aujourd'hui), dans
une **fenêtre du bureau** (une fenêtre du navigateur à elle seule), ou **toujours au-dessus**
(Document Picture-in-Picture). Les deux nouvelles places s'appellent ensemble « le bureau de
l'ordinateur ».

| | Fenêtre du bureau | Toujours au-dessus |
| --- | --- | --- |
| Ouverture | `window.open`, mode `popup` | `documentPictureInPicture.requestWindow` |
| Navigateurs | Tous, sur ordinateur | Ceux qui ont l'API ; l'entrée du menu est absente ailleurs |
| Nombre | Une par fenêtre d'app, sans limite fixée par l'OS | Une seule : en ouvrir une autre ramène la première dans Kazo OS |
| Icône de l'app | Oui (§4) | Non |
| Place et taille retenues | Oui (§5) | Non |

Rien de cela n'existe sur téléphone (`MobileShell`) ni dans un hôte sans JavaScript.

### 2. Un écran d'une seule fenêtre

Le gestionnaire de fenêtres modélise chaque place hors du bureau comme un **écran hôte** : un
écran de `WindowRuntime` qui porte un genre (`DisplayKind` : `Screen`, `HostWindow`,
`PictureInPicture`) et une seule fenêtre principale.

- Déplacer la fenêtre vers un écran hôte, la ramener, et la ramener quand l'écran disparaît
  passent par les commandes existantes (`AddDisplayCommand`, `MoveWindowToDisplayCommand`,
  `RemoveDisplayCommand`). Fermer la fenêtre du navigateur retire l'écran hôte : la fenêtre
  revient donc sur l'écran 1, sans être recréée (Q6 = A).
- Un écran hôte n'est pas un écran de l'utilisateur. Il n'a pas de numéro 2 à 9, pas de bureau,
  pas de barre des tâches, pas de menu Démarrer. Il n'apparaît ni dans « Autre écran », ni dans
  Paramètres ▸ Écrans, ni dans le voile d'identification, ni dans `KazoScreens`, et il n'est pas
  restauré à la session suivante.
- Sa zone de travail est la taille intérieure de sa fenêtre du navigateur. La fenêtre d'app la
  remplit ; sa place et sa taille dans Kazo OS sont gardées pour son retour.
- La famille modale de la fenêtre (boîtes de message, dialogues) s'ouvre dans le même écran
  hôte, avec son cadre habituel. Une autre fenêtre de la même app s'ouvre sur l'écran 1.

### 3. Ce que montre la fenêtre (Q2 = A)

- Le contenu de l'app seulement. La barre de titre, les bordures et les poignées de Kazo OS
  sont cachées ; la barre de titre du navigateur les remplace.
- Le titre du document suit le titre de la fenêtre d'app.
- Agrandir, réduire, ancrer et redimensionner au clavier ne font rien sur cette fenêtre : le
  navigateur et le système de l'ordinateur s'en chargent.
- Le bouton de la fenêtre reste dans la barre des tâches de Kazo OS, avec une marque « hors du
  bureau ». Un clic dessus met la fenêtre du bureau au premier plan (sans effet pour « toujours
  au-dessus », que le navigateur garde devant). Son menu ferme l'app ou la ramène.
- La surface recopie les styles du bureau comme les surfaces existantes, donc le thème, les
  curseurs et le CSS isolé des apps installées suivent.

### 4. Icône

Le document de la fenêtre du bureau reçoit un favicon : l'icône résolue de la fenêtre d'app (la
même que la barre des tâches), tenue à jour si elle change. L'endroit où elle se voit dépend du
navigateur et du système (barre de titre, barre des tâches, changement de fenêtre). Un
navigateur qui refuse le format de l'icône garde le favicon de Kazo OS. « Toujours au-dessus »
n'a pas d'icône : le navigateur n'en montre aucune.

### 5. Place et taille

- La fenêtre du bureau s'ouvre à la taille du contenu de la fenêtre d'app. Sa place et sa taille
  sont lues comme celles des écrans (ADR 0180) et retenues par app dans la section
  `[host-windows]` de `~/.config/kazoos/screens.config` (`<id de l'app> = left,top,width,height`).
- « Toujours au-dessus » demande la taille du contenu ; le navigateur choisit la place et peut
  réduire la taille. Rien n'est retenu.

### 6. Commandes (Q3 = A)

Le menu de l'icône de la fenêtre, le menu du clic droit sur Agrandir et le menu du bouton de la
barre des tâches reçoivent, à côté de « Autre écran ▸ » :

| Entrée | Quand |
| --- | --- |
| « Afficher sur le bureau de l'ordinateur » | La fenêtre est dans un écran de Kazo OS ou toujours au-dessus. |
| « Toujours au-dessus » | Le navigateur a l'API ; la fenêtre n'y est pas déjà. |
| « Ramener dans Kazo OS » | La fenêtre est hors du bureau (menu de la barre des tâches, raccourci). |

Deux actions de clavier réglables s'ajoutent (afficher sur le bureau de l'ordinateur ou
ramener ; toujours au-dessus ou ramener). Le navigateur n'ouvre une fenêtre que pendant un
geste : une fenêtre refusée laisse l'app où elle est et publie la notification « fenêtre
bloquée » des surfaces.

Une fenêtre modale, un dialogue et une fenêtre sans bouton dans la barre des tâches n'ont pas
ces entrées : seule une fenêtre principale sort. Une fenêtre qui déclare
`canChangeScreen: false` (ADR 0263) a les entrées grisées, avec le texte de l'ADR 0263. Une
fenêtre qui déclare `screenChange: "restart"` les a avec une icône d'avertissement (ADR 0295).

### 7. API du SDK (Q5 = B)

`IAppWindowGateway` (SDK Blazor), pour la fenêtre de l'app appelante, avec des mises en œuvre
par défaut pour les anciennes passerelles :

| Membre | Rôle |
| --- | --- |
| `HostDesktopSupport` | Ce que l'hôte permet : `None`, `Window`, `AlwaysOnTop` (drapeaux). |
| `HostDesktopPlacement` | Où est la fenêtre : `Desktop`, `HostWindow`, `AlwaysOnTop`. |
| `HostDesktopPlacementChanged` | Événement à chaque changement, y compris quand l'utilisateur ferme la fenêtre du navigateur. |
| `ShowOnHostDesktopAsync(mode)` | Sort la fenêtre ; rend `Opened`, `Blocked` (pas de geste ou fenêtre refusée), `Unavailable` (hôte ou navigateur sans ce mode), `Cancelled` (l'utilisateur a refusé l'avertissement de l'ADR 0295). |
| `ReturnToDesktopAsync()` | Ramène la fenêtre dans Kazo OS. |

- **Capacité (Q9 = A) :** aucune. Une app ne sort que sa propre fenêtre, ne
  montre que ce qu'elle montre déjà (ADR 0078, « pas de capacité ») et le navigateur exige un
  clic de l'utilisateur.
- `WindowAppBase` expose les mêmes membres aux apps Blazor.
- L'API entre dans `PublicAPI.Unshipped.txt` : la prochaine publication est une version
  mineure, décidée par Benoit avec la fusion vers `main`.

### 8. Fermetures

| Cause | Effet |
| --- | --- |
| L'utilisateur ferme la fenêtre du navigateur | La fenêtre d'app revient sur l'écran 1, à sa place d'avant (Q6 = A). |
| L'app ou la barre des tâches ferme la fenêtre d'app | La fenêtre du navigateur se ferme aussi. |
| L'onglet de Kazo OS est rechargé ou fermé | Les fenêtres du bureau se ferment avec la session, comme les surfaces. |
| Une deuxième fenêtre passe « toujours au-dessus » | La première revient dans Kazo OS. |

## Conséquences

- Une app Blazor ordinaire sort et revient sans perdre son état, comme entre deux écrans.
- Si l'onglet de Kazo OS est caché, l'OS ralentit et la fenêtre du bureau avec lui : même
  limite que les écrans secondaires (ADR 0178). Le bandeau « onglet principal caché » n'est pas
  repris dans ces fenêtres ; la marque de la barre des tâches et la documentation le disent.
- Les apps à iframe suivent l'ADR 0295.
- Le service d'écrans (`ScreenService`), les surfaces et le portail gagnent un deuxième usage ;
  leurs docs sont mises à jour par les chantiers.

## Vérification

- Tests unitaires : genres d'écran et écrans hôtes dans `WindowRuntime` (aller, retour, écran
  retiré, famille modale, exclusions des menus et de `KazoScreens`), service (ouverture, fenêtre
  bloquée, une seule « toujours au-dessus », place retenue), menus, passerelle et façade du SDK.
- UI.E2E (Chromium réel) : sortir une app, vérifier son état gardé, son titre, son favicon, ses
  clics et sa saisie ; fermer la fenêtre du navigateur et retrouver l'app ; place retenue.
- « Toujours au-dessus » : module JavaScript scripté dans les tests unitaires ; essai réel
  dans Chrome par le chantier, noté dans sa doc si le navigateur de test n'a pas l'API.
- Compatibilité du SDK : `PublicAPI.Unshipped.txt`, fixture de compatibilité.

## Tâches

Voir les chantiers du [plan](../plans/host-desktop-plan.md).

- [x] ADR et plan.
- [x] Écrans hôtes dans le gestionnaire de fenêtres.
- [x] Fenêtre du bureau (surface, portail, titre, icône, place) : [`host-desktop-windows.md`](../host-desktop-windows.md).
- [x] Menus, raccourcis, barre des tâches : [`host-desktop-windows.md`](../host-desktop-windows.md) §7.
- [x] Toujours au-dessus : [`host-desktop-windows.md`](../host-desktop-windows.md) §2 et §7.
- [x] API du SDK : [`window-model.md`](../../framework/window-model.md) §8.
- [ ] Apps qui redémarrent (ADR 0295).
