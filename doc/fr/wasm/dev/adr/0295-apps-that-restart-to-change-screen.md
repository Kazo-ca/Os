> [English version](../../../../en/wasm/dev/adr/0295-apps-that-restart-to-change-screen.md)

# ADR 0295 : apps qui redémarrent pour changer d'écran ou de fenêtre

## Statut

Acceptée le 2026-12-10 : Benoit a répondu Q4 = B avec ses précisions (icône d'avertissement
dans le menu, boîte de message Ok/Annuler de l'OS, contexte noté, espace d'état, même règle
pour le multi-moniteur), Q7 = B (l'OS relance l'app) et Q8 = B (nouvelle clé de manifeste).
Série `host-desktop/base`, chantier 6 du [plan](../plans/host-desktop-plan.md).

- **Complète :** l'[ADR 0263](0263-windows-that-stay-on-their-screen.md) (fenêtres qui restent
  sur leur écran), sans la changer, et l'[ADR 0294](0294-app-windows-on-the-host-desktop.md)
  (fenêtres d'app sur le bureau de l'ordinateur).
- **S'appuie sur :** l'[ADR 0178](0178-extended-screens-in-display-surfaces.md) (portail),
  l'[ADR 0179](0179-per-screen-taskbars-and-other-screen-menus.md) (menu « Autre écran ») et
  l'[ADR 0183](0183-drag-a-window-between-screens.md) (glisser entre écrans).

## Contexte

- Le navigateur recharge toujours un `<iframe>` déplacé dans un autre document. Une app qui
  tourne dans un iframe (les apps Craft : Kazo Word, Spreadsheets, Pdf, Fig, Photo, Deck,
  Vector) perd alors son document ouvert et tout ce qui n'est pas enregistré.
- L'ADR 0263 a donc interdit le changement d'écran à ces apps (`window.canChangeScreen: false`) :
  l'entrée « Autre écran » est grisée.
- Avec l'ADR 0294, la même limite empêcherait ces apps de sortir sur le bureau de l'ordinateur.
  Benoit veut qu'elles le puissent, et qu'elles changent aussi d'écran par le menu, en
  prévenant l'utilisateur de ce qu'il perd.
- Dans un vrai système, une app qui ne peut pas suivre un changement (de session graphique, de
  carte d'affichage) est fermée puis relancée avec ses arguments ; les gestionnaires de session
  lui laissent enregistrer un état avant et le lui rendent après.

## Décision

### 1. Une nouvelle déclaration (Q8 = B)

- `WindowOptions.ScreenChange` (`window.screenChange` dans `manifest.json`), de type
  `WindowScreenChange` : `Move` (valeur par défaut, non écrite : la fenêtre est déplacée par le
  portail) ou `Restart` (`"restart"` : l'app doit redémarrer pour changer d'écran ou de fenêtre
  du navigateur).
- `window.canChangeScreen: false` garde le sens de l'ADR 0263 : la fenêtre ne change jamais
  d'écran, et elle ne sort pas non plus sur le bureau de l'ordinateur (entrées grisées avec le
  même texte). Il l'emporte sur `screenChange`.
- Une ancienne version de l'OS refuse un manifeste qui contient une clé inconnue : une app qui
  déclare `screenChange` demande la version de l'OS qui l'apporte
  (`sdkCompatibility.minimumVersion`). Les sept apps Craft restent donc bloquées jusqu'à leur
  nouvelle publication, où elles remplacent `canChangeScreen: false` par
  `screenChange: "restart"`.
- La déclaration se change aussi pendant l'exécution par `IAppWindowGateway.SetOptionsAsync`,
  comme les autres options de l'ADR 0234.

### 2. Quand la règle s'applique

Pour une fenêtre `Restart`, tout changement de document est un redémarrage :

| Chemin | Comportement |
| --- | --- |
| Menu « Autre écran ▸ Écran N », « Nouvel écran » | Permis, avec l'avertissement (§3). |
| « Afficher sur le bureau de l'ordinateur », « Toujours au-dessus », « Ramener dans Kazo OS » | Permis, avec l'avertissement. |
| Raccourcis d'écran et de bureau de l'ordinateur | Permis, avec l'avertissement. |
| Les mêmes demandes par le SDK (`ShowOnHostDesktopAsync`, `ReturnToDesktopAsync`) | Permises, avec l'avertissement ; `Cancelled` si l'utilisateur refuse. |
| Glisser la fenêtre vers un autre écran | Refusé, comme dans l'ADR 0263 : pas de contour sur l'autre écran, et la notification dit de passer par le menu. |
| Lancement depuis le menu Démarrer d'un écran secondaire | La fenêtre s'ouvre directement sur cet écran : rien n'est déplacé. |
| Écran fermé, moniteur débranché, fenêtre du navigateur fermée | Redémarrage forcé sur l'écran 1, sans avertissement possible (§5). |

Une fenêtre `Move` ne change en rien.

### 3. Avertissement (Q4 = B)

- Dans les menus, chaque entrée qui redémarre l'app porte une icône d'avertissement.
- Un clic ouvre une boîte de message de l'OS, modale à la fenêtre, avec l'icône
  d'avertissement et les boutons **OK** et **Annuler** (Annuler par défaut) :
  « <App> doit redémarrer pour changer de place. Tout ce qui n'est pas enregistré sera perdu. »
- **Annuler** ne fait rien. **OK** lance le redémarrage (§4). Le clic sur OK est le geste que
  le navigateur exige pour ouvrir une fenêtre : la fenêtre de destination est ouverte pendant ce
  clic, avant de fermer l'app. Si le navigateur la refuse, l'app reste ouverte et la
  notification « fenêtre bloquée » est publiée.

### 4. Redémarrage (Q7 = B)

1. L'OS prévient l'app (`RestartRequested`) et lui laisse 3 secondes pour déposer son état
   (§6). Une app qui ne répond pas est redémarrée quand même.
2. L'OS note le **contexte** de l'app : son identifiant et son point d'entrée, ses arguments de
   lancement, son dernier fichier ouvert et le dernier état déposé.
   - Le dernier fichier ouvert est celui que l'app a annoncé (`SetCurrentDocumentAsync`), sinon
     le dernier fichier que l'OS lui a remis : un fichier passé au lancement (« Ouvrir avec »),
     ou choisi dans une boîte Ouvrir ou Enregistrer de l'OS.
3. L'OS ferme l'instance, sans sa question « enregistrer ? » : l'utilisateur a déjà accepté.
4. L'OS relance l'app à la nouvelle place, avec la taille de son ancienne fenêtre :
   - avec ses arguments de lancement ;
   - si le dernier fichier ouvert n'est pas déjà dans ces arguments, avec ce fichier à la place
     du fichier d'origine, comme un « Ouvrir avec ». Une app qui ne fait rien de particulier
     rouvre ainsi son dernier fichier ;
   - avec un `WindowRestartContext` lisible par la nouvelle instance (§6).
5. Si la relance échoue, l'OS affiche l'erreur de lancement habituelle ; l'app est fermée.

### 5. Redémarrage forcé

Quand l'écran ou la fenêtre du navigateur disparaît sans passer par l'OS, l'app est relancée
sur l'écran 1 avec son contexte et le **dernier état déposé** ; l'OS ne peut pas l'attendre.
Pour limiter les pertes :

- une app `Restart` dépose son état quand il change, pas seulement à la demande ;
- la fenêtre du bureau d'une app `Restart` demande la confirmation du navigateur à sa fermeture
  (`beforeunload`), là où le navigateur le permet. « Toujours au-dessus » ne le permet pas.

### 6. API du SDK

Sur `IAppWindowGateway` (et `WindowAppBase`), avec des mises en œuvre par défaut :

| Membre | Rôle |
| --- | --- |
| `SetRestartStateAsync(state)` | Dépose ou remplace l'état de la fenêtre (octets opaques). Vide ou `null` l'efface. À tout moment. |
| `SetCurrentDocumentAsync(path)` | Annonce le fichier en cours ; `null` : aucun. |
| `RestartRequested` | Rappel asynchrone avant un redémarrage accepté, avec sa raison ; l'app y dépose son état. |
| `RestartContext` | `null` pour un lancement ordinaire ; sinon `WindowRestartContext(Reason, Arguments, LastOpenedFile, State)`. |

- `WindowRestartReason` : `ScreenChange`, `HostDesktop`, `ReturnToDesktop`, `ScreenClosed`.
- L'état est gardé en mémoire seulement, jamais écrit sur le disque, limité à 16 Mio (un état
  plus gros est refusé et l'ancien reste). Il est effacé quand l'app se ferme normalement et à
  la fin de la session. Il n'est remis qu'à l'instance relancée de la même app.
- Aucune capacité : l'app ne dépose et ne relit que son propre état.
- L'API entre dans `PublicAPI.Unshipped.txt` avec celle de l'ADR 0294.

## Conséquences

- Une app à iframe publiée avec `screenChange: "restart"` change d'écran et sort sur le bureau
  de l'ordinateur ; sans autre travail, elle rouvre son dernier fichier. Avec l'API, elle peut
  rendre un document non enregistré.
- Le module Craft ([ADR 0259](0259-shared-craft-app-host-module.md)) peut déposer l'état pour
  toutes les apps Craft ; c'est un travail de son dépôt et des dépôts des apps, suivi par des
  issues `TODO`, après la publication de l'OS.
- Le texte de la notification du glisser refusé change pour les fenêtres `Restart`.
- La doc de l'ADR 0263 (`other-screen-menus.md`, guide du SDK, guide de portage Craft) est mise
  à jour par le chantier 6.

## Vérification

- Tests unitaires : lecture et écriture de `window.screenChange`, priorité de
  `canChangeScreen`, entrées de menu (icône, grisé), boîte de message (OK, Annuler), contexte
  noté (arguments, fichier annoncé, fichier remis par l'OS), relance avec le dernier fichier,
  état (dépôt, remplacement, limite, effacement), redémarrage forcé, passerelle par défaut.
- UI.E2E : une app de test à iframe change d'écran par le menu, l'avertissement s'affiche,
  Annuler ne change rien, OK relance l'app sur l'écran 2 avec son fichier et son état ; écran 2
  fermé, l'app revient sur l'écran 1 avec le dernier état déposé.
- Compatibilité du SDK : `PublicAPI.Unshipped.txt`, fixture de compatibilité.

## Tâches

- [x] ADR.
- [x] `WindowOptions.ScreenChange`, manifeste, `WindowFrame`, `WindowRuntime`.
- [x] Menus, boîte de message, notification du glisser.
- [x] Contexte, relance, redémarrage forcé.
- [x] API du SDK, docs, tests (chantier 6, [`restarting-apps.md`](../restarting-apps.md)).
- [ ] Issues `TODO` dans les dépôts des apps Craft et du module Craft.
