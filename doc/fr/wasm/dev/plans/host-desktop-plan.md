> [English version](../../../../en/wasm/dev/plans/host-desktop-plan.md)

# Plan : fenêtres d'app sur le bureau de l'ordinateur

Série `host-desktop/base`, lancée le 2026-12-10 à la demande de Benoit (2026-12-09). Décisions :
[ADR 0294](../adr/0294-app-windows-on-the-host-desktop.md) (fenêtre du bureau, toujours
au-dessus, API du SDK) et [ADR 0295](../adr/0295-apps-that-restart-to-change-screen.md) (apps
qui redémarrent pour changer d'écran ou de fenêtre). La série réutilise
les surfaces d'affichage et le portail du [plan multi-moniteur](multi-monitor-plan.md).

## 1. But

Une fenêtre d'app sort de l'onglet de Kazo OS et s'affiche sur le bureau de l'ordinateur : dans
une fenêtre du navigateur à elle (titre et icône de l'app), ou toujours au-dessus des autres
fenêtres (Document Picture-in-Picture). L'app continue de tourner dans l'instance principale ;
elle revient dans Kazo OS quand on ferme sa fenêtre.

## 2. Décisions de Benoit

| Question | Réponse |
| --- | --- |
| Q1 Mode | C : les deux, la fenêtre d'abord. |
| Q2 Contenu | A : le contenu de l'app seulement, sous la barre de titre du navigateur. |
| Q3 Commande | A : menu de l'icône de la fenêtre et menu du clic droit sur Agrandir, à côté de « Autre écran ▸ ». |
| Q4 Apps à iframe | B : permises, avec une icône d'avertissement dans le menu et une boîte de message Ok/Annuler (« tout ce qui n'est pas enregistré sera perdu »). L'OS note le contexte de l'app (commande, arguments, dernier fichier ouvert) et le SDK donne un espace où l'app dépose un état pour la nouvelle fenêtre. La même règle vaut pour le multi-moniteur : le menu « Autre écran » devient disponible, le glisser entre écrans reste refusé. |
| Q5 API du SDK | B : dans cette série. |
| Q6 Fermeture | A : l'app revient dans le bureau de Kazo OS. |
| Q7 Passage d'une app à iframe | B : l'OS ferme l'app et la relance à la nouvelle place, avec sa commande, ses arguments, son dernier fichier ouvert et l'état qu'elle a déposé. L'app peut déposer son état à tout moment. |
| Q8 Déclaration | B : nouvelle clé `window.screenChange: "restart"`. `canChangeScreen: false` continue de tout bloquer ; chaque app à iframe est republiée et demande le nouvel OS. |
| Q9 Capacité de l'API | A : aucune. |

## 3. Chantiers

Chaque chantier a sa branche `host-desktop/<n>-<sujet>` créée depuis `host-desktop/base`, sa PR
vers `host-desktop/base`, ses tests, sa doc dans les deux langues et son entrée de changement
(ADR 0186).

| N° | Branche | Contenu | Dépend de |
| --- | --- | --- | --- |
| 0 | `host-desktop/0-adr` | ADR 0294 et 0295, ce plan, index, mémoire. | |
| 1 | `host-desktop/1-host-screens` | `DisplayKind` et écrans hôtes dans `Kazo.Os.Windowing.Abstractions` et `WindowRuntime` : une fenêtre principale, famille modale, retour sur l'écran 1, place gardée, exclusions (menus, `KazoScreens`, restauration, voile). | 0 |
| 2 | `host-desktop/2-desktop-window` | Service des fenêtres du bureau sur `DisplaySurfaceService` et `displaySurfaces.js` : ouverture, portail vers la surface, cadre caché, titre, favicon, taille suivie, fermeture, section `[host-windows]`. | 1 |
| 3 | `host-desktop/3-menus` | Entrées des trois menus, actions de clavier, bouton de la barre des tâches (marque, clic, menu), textes français et anglais. | 2 |
| 4 | `host-desktop/4-always-on-top` | Cible Document Picture-in-Picture : détection, ouverture, une seule à la fois, retour. | 2 |
| 5 | `host-desktop/5-sdk` | `IAppWindowGateway`, `WindowAppBase`, `PublicAPI.Unshipped.txt`, référence et guide du SDK. | 2 |
| 6 | `host-desktop/6-restarting-apps` | ADR 0295 : avertissement (icône du menu, boîte de message), contexte noté, espace d'état du SDK, menu « Autre écran » pour ces apps. | 1 |
| 7 | `host-desktop/7-final` | UI.E2E de bout en bout, `publish-trimmed.sh`, fixture du SDK, `features.md`, mémoire, PR `host-desktop/base` → `main`. | 3 à 6 |

Les chantiers 3, 4 et 5 se font en parallèle après le 2. Le chantier 6 peut commencer après le 1.

Hors de ce dépôt, après la publication de l'OS : chaque app Craft remplace
`canChangeScreen: false` par `screenChange: "restart"` et demande le nouvel OS, et le module
Craft dépose l'état des apps (issues `TODO` dans leurs dépôts).

## 4. Règles de fusion

- Barre de fusion : build et tests locaux verts, suites E2E une à la fois ; les échecs connus de
  la mémoire sont nommés dans la PR.
- Les PR de chantier vont dans `host-desktop/base` une fois vertes. Seul Benoit décide de la
  fusion de `host-desktop/base` dans `main`.
- Chaque PR demande la revue de werddomain.

## 5. Limites connues

- Onglet de Kazo OS caché : l'OS et ses fenêtres du bureau ralentissent.
- Icône : l'endroit où le favicon se voit dépend du navigateur et du système ; à essayer sur un
  vrai ordinateur (Windows, Chrome et Edge) pendant le chantier 2.
- Toujours au-dessus : pas dans Safari ; une seule fenêtre ; place choisie par le navigateur.
- Rien sur téléphone.

## 6. Liste des tâches

- [x] Étude, questions 1 à 6, réponses de Benoit.
- [x] ADR 0294 et plan.
- [x] Réponses aux questions 7 à 9, ADR 0295.
- [x] Chantier 1 : écrans hôtes dans `WindowRuntime`.
- [x] Chantier 2 : fenêtre du bureau ([`host-desktop-windows.md`](../host-desktop-windows.md)).
- [x] Chantier 6 : apps qui redémarrent pour changer d'écran ([`restarting-apps.md`](../restarting-apps.md)).
- [x] Chantier 5 : API du SDK ([`window-model.md`](../../framework/window-model.md) §8).
- [x] Chantier 3 : menus, raccourci, barre des tâches ([`host-desktop-windows.md`](../host-desktop-windows.md) §7).
- [x] Chantier 4 : toujours au-dessus ([`host-desktop-windows.md`](../host-desktop-windows.md) §2 et §7).
- [x] Chantier 7 : test UI.E2E de bout en bout (`HostDesktopEndToEndTests`), test de la publication rognée (`build/publish-trimmed.sh`, 17 tests), fixture de compatibilité du SDK, `features.md`, mémoire ([`host-desktop-windows.md`](../host-desktop-windows.md) §5).
