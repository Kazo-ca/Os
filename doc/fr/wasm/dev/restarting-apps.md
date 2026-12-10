> [English version](../../../en/wasm/dev/restarting-apps.md)

# Apps qui redémarrent pour changer d'écran

Chantier `host-desktop/6-restarting-apps` du [plan host-desktop](plans/host-desktop-plan.md),
[ADR 0295](adr/0295-apps-that-restart-to-change-screen.md). Complète l'[ADR 0263](adr/0263-windows-that-stay-on-their-screen.md)
(fenêtres qui restent sur leur écran) et l'[ADR 0294](adr/0294-app-windows-on-the-host-desktop.md)
(fenêtres sur le bureau de l'ordinateur).

## 1. But

Une fenêtre qui change d'écran passe dans un autre document du navigateur
([`window-portal.md`](window-portal.md)) : un `<iframe>` qu'elle contient se recharge et perd tout.
Une app à iframe (les apps Craft) déclarait donc `canChangeScreen: false`. Avec
`screenChange: "restart"`, elle peut changer d'écran : l'OS la **ferme et la relance** à sa
nouvelle place, après avoir prévenu l'utilisateur, comme un gestionnaire de session relance un
client qui ne peut pas suivre un changement d'affichage.

## 2. Pour l'app

Manifeste (`AppDefinition.Window`) :

```csharp
public override WindowOptions? Window => new()
{
    ScreenChange = WindowScreenChange.Restart, // « screenChange »: « restart » ; « move » par défaut
};
```

- `screenChange` n'est écrit dans le manifeste que s'il vaut `"restart"` : un manifeste existant
  reste identique octet pour octet.
- `canChangeScreen: false` garde la priorité : la fenêtre reste sur son écran, rien ne redémarre.
- Aucune capacité : l'app ne dépose et ne relit que son propre état.

API (`WindowAppBase`, ou `IAppWindowGateway`, avec des mises en œuvre par défaut) :

| Membre | Rôle |
| --- | --- |
| `RestartContext` | `null` pour un lancement ordinaire ; sinon `WindowRestartContext(Reason, Arguments, LastOpenedFile, State)`. |
| `SetRestartStateAsync(state)` | Dépose ou remplace l'état (octets opaques, 16 Mio au plus : `WindowRestartContext.MaxStateBytes`). Vide l'efface. `false` si refusé. |
| `SetCurrentDocumentAsync(path)` | Annonce le fichier en cours (chemin absolu) ; `null` : aucun. |
| `OnRestartRequestedAsync(reason, ct)` | (`WindowAppBase`, virtuelle) appelée avant un redémarrage accepté ; l'app y dépose son état. L'OS attend 3 secondes au plus. |
| `RestartRequested` | (`IAppWindowGateway`) le même rappel, pour une app sans `WindowAppBase`. |

`WindowRestartReason` : `ScreenChange` (Autre écran), `HostDesktop` et `ReturnToDesktop`
(bureau de l'ordinateur, chantiers 2 et 3), `ScreenClosed` (écran disparu, §4).

Une app `Restart` dépose son état **quand il change**, pas seulement dans
`OnRestartRequestedAsync` : quand un écran disparaît, l'OS ne peut pas l'attendre.

## 3. Ce que voit l'utilisateur

| Action | Fenêtre `Move` | Fenêtre `Restart` |
| --- | --- | --- |
| « Autre écran ▸ Écran N », « Nouvel écran » | Déplace la fenêtre. | Entrées marquées de l'icône d'avertissement (`triangle-alert`), boîte de message de l'OS. |
| Raccourcis d'écran (`Ctrl+Alt+Shift+Gauche/Droite`) | Déplace la fenêtre. | Même boîte de message. |
| Glisser la fenêtre sur un autre écran | Déplace la fenêtre. | Refusé ; notification : « Pour envoyer « App » sur un autre écran, passez par « Autre écran » dans le menu de sa fenêtre : l'app y redémarre. » |

Boîte de message : titre = nom de l'app, icône d'avertissement, OK et Annuler,
« « App » doit redémarrer pour changer de place. Tout ce qui n'est pas enregistré sera perdu. »
Annuler (ou Échap) ne change rien. « Nouvel écran » n'ouvre l'écran qu'après OK, pendant le clic.

## 4. Redémarrage

`WindowRestartCoordinator.RestartAsync(fenêtre, destination, raison)` :

1. Fenêtre principale de l'instance ; un seul redémarrage à la fois par instance.
2. Avertissement (`IWindowRestartHost.ConfirmAsync`) ; Annuler arrête tout.
3. Destination (l'écran choisi, ou `ScreenService.OpenScreenAsync()` pendant le clic) ; un refus
   du navigateur laisse l'app ouverte.
4. `RestartRequested` de l'app, 3 secondes au plus (`RestartNoticeTimeout`) ; une exception
   est journalisée, le redémarrage continue avec le dernier état déposé.
5. Contexte noté : arguments de l'instance, dernier fichier ouvert, dernier état.
6. Fermeture sans la question « Enregistrer ? » de l'app (`WindowCloseCoordinator`).
7. Relance (`DesktopShell.LaunchAsync`) sur l'écran visé ; dès que le processus existe, le
   contexte est remis à la nouvelle instance (`WindowRestartRegistry.HandOver`).
8. La nouvelle fenêtre reprend la taille de l'ancienne, ou l'état agrandi.

Dernier fichier ouvert : celui que l'app a annoncé, sinon le dernier fichier que l'OS lui a
remis par ses dialogues Ouvrir et Enregistrer (`FileDialogCoordinator.FileGiven`) ; le plus
récent l'emporte. Il remplace le premier argument quand celui-ci est un chemin absolu (le fichier
de lancement, ADR 0050), sinon il est ajouté en tête ; déjà présent, rien ne change.

**Redémarrage forcé** : quand un écran disparaît sans passer par l'OS (fenêtre du navigateur
fermée, moniteur débranché), le runtime ramène ses fenêtres sur l'écran 1 ; le coordinateur
relance alors sur l'écran 1, **sans avertissement**, chaque app `Restart` qui y était, avec le
dernier état déposé.

## 5. Architecture

| Pièce | Rôle |
| --- | --- |
| `WindowOptions.ScreenChange`, `WindowScreenChange` (App.Abstractions) | Clé de manifeste `window.screenChange` (schéma v1). |
| `WindowFrame.RestartsToChangeScreen`, `MovesBetweenScreens` (Windowing.Abstractions) | Drapeau du cadre ; `WindowLaunchCoordinator.ToFrame` le lit dans le manifeste. |
| `WindowRuntime.RestartsToChangeScreen(id)` | Vrai si toute la famille modale peut changer d'écran et qu'une de ses fenêtres redémarre. `MoveWindowToDisplayCommand` refuse alors le déplacement. Une fenêtre principale créée sur un écran hôte vide y entre aussitôt (relance sur le bureau de l'ordinateur). |
| `WindowKeyboardCommands.MoveToScreenAsync`, `RestartOnScreen` | Le menu et les raccourcis passent par la routine de redémarrage ; sans routine, refus et notification. |
| `WindowRestartCoordinator`, `IWindowRestartHost` | Le redémarrage (§4) ; `DesktopShell` donne l'hôte (`DesktopWindowRestartHost`). |
| `WindowRestartRegistry` | Par instance : état, fichier annoncé ou remis, rappel, contexte remis. Oublie une instance quand sa dernière fenêtre se ferme. En mémoire seulement. |
| `AppWindowGatewayFactory` | Relie l'API de l'app au registre, par l'identifiant de l'instance. |

## 6. Limites

- La boîte de message de l'OS n'a pas de bouton par défaut : Échap et la fermeture valent
  Annuler, Entrée suit le focus.
- La sortie sur le bureau de l'ordinateur (`HostDesktop`, `ReturnToDesktop`) et la confirmation
  `beforeunload` de sa fenêtre sont faites par le chantier 2
  ([`host-desktop-windows.md`](host-desktop-windows.md)) ; leurs entrées de menu viennent avec le
  chantier 3.
- Les apps Craft gardent `canChangeScreen: false` jusqu'à ce que leur dépôt passe à
  `screenChange: "restart"` après la publication de l'OS (issues `TODO`).

## 7. Tests

- `Tests/Kazo.Os.App.Abstractions.Tests/Serialization/AppManifestJsonSerializerTests.cs` :
  `screenChange` écrit seulement pour `restart`, aller-retour.
- `Tests/Kazo.Os.Windowing.Core.Tests/WindowRuntimeRestartTests.cs` : déplacement refusé,
  priorité de `canChangeScreen`, modale de la famille, création sur un écran hôte vide.
- `Tests/Kazo.Os.Platform.Blazor.Tests/RestartingAppsTests.cs` : drapeau du cadre, menus et
  raccourcis, refus sans routine, « Nouvel écran » après OK seulement, Annuler, relance avec
  arguments, fichier, état et taille, état agrandi, destination refusée, délai de 3 secondes,
  redémarrage forcé, dernier fichier dans les arguments, registre (copie, limite, effacement,
  oubli, remise), passerelle.

## 8. Tâches

- [x] `WindowOptions.ScreenChange`, manifeste, `WindowFrame`, `WindowRuntime`.
- [x] Menus, boîte de message, notification du glisser.
- [x] Contexte, relance, redémarrage forcé.
- [x] API du SDK, docs, tests unitaires.
- [ ] UI.E2E avec une app de test à iframe (#668).
- [x] Apps Craft et module Craft : issues `TODO` (#662 et une issue par dépôt d'app Craft).
