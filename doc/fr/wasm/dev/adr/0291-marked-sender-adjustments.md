> [English version](../../../../en/wasm/dev/adr/0291-marked-sender-adjustments.md)

# ADR 0291 : expéditeur marqué, ajustements de la mise en œuvre de l'ADR 0253

## Statut

Acceptée le 2026-12-02.

- **Chantier :** `feature/27-marked-sender` (série `feature/base`).
- **Ajuste :** l'[ADR 0253](0253-marked-sender-on-launch-and-open.md) §1 (où l'app
  lit son expéditeur, comment l'OS distingue `Desktop` d'`App`, l'`AppId` des parties
  de l'OS qui ne sont pas des apps) et §2 (ce que `/var/log/syslog` reçoit, ce que le
  journal de l'usager reçoit). Le reste de l'ADR 0253 s'applique tel quel.
- **Décisions :** questions 340 à 345, posées avant le code. Réponse du mainteneur :
  « Ok, toutes A ».

## Contexte

En comparant l'ADR 0253 au code de `feature/base` (7c270b9c), six points restaient
ouverts :

- L'ADR fait lire l'expéditeur dans `IAppExecutionContext.Intent?.Sender`. Or un
  lancement simple n'a pas d'intent : `Intent` vaut `null`, et c'est documenté
  (`WindowAppBase.LaunchIntent` s'en sert). L'ADR dit aussi qu'une app lancée sans
  intent a `Sender.Kind = Desktop`.
- L'explorateur et le bureau sont des apps. Ils ouvrent un fichier ou un raccourci
  `.desktop` par le SDK, comme n'importe quelle app. Le répartiteur ne connaît que
  `CallerAppId`.
- Le menu Démarrer, la barre des tâches et l'écran d'accueil mobile ne sont pas des
  apps. Le code utilisait déjà `org.kazoos.shell` comme expéditeur des intents de
  l'hôte.
- Chaque commande tapée au terminal (`ls`, un étage de tube) est aussi un lancement.
  L'écrire « à chaque lancement » dans `syslog` remplirait le journal.
- Une app peut exécuter une ligne de commande par `ExecuteCommandIntent`, dans un
  shell non interactif (ADR 0050).
- Le journal de l'usager (ADR 0254) gardait l'id de l'expéditeur, sans la sorte.

## Décision

### 1. Où l'app lit son expéditeur (340 A)

- `IAppExecutionContext.Sender` (`KazoIntentSender?`, membre par défaut de
  l'interface) est rempli par l'OS à **chaque** lancement, même sans intent.
  `TerminalExecutionContext.Sender` le reprend pour une commande.
- `AppIntentDelivery.Sender` porte l'expéditeur de chaque intent livré : au
  lancement (`Intent`) ou à une instance déjà ouverte (`IntentReceived`, seconde
  activation comprise).
- `Intent` reste `null` pour un lancement simple.
- `AppIntentDelivery.SenderAppId` reste, et rend `Sender.AppId` dès que l'OS a marqué
  l'expéditeur (ADR 0253 §3).
- `KazoIntentSender(AppId, UserId, Kind)` et `KazoIntentSenderKind` (`App`, `Shell`,
  `Desktop`, `Notification`, `System`) sont dans `Kazo.Os.App.Abstractions`.
  `KindName` donne le nom écrit dans les journaux, et `ToString()` donne `kind:appId`.

### 2. `Desktop` ou `App` (341 A)

`AppIntentDispatcher.SurfaceAppIds` est la liste des apps de surface de l'OS :
`org.kazoos.desktop` et `org.kazoos.file-explorer`. Une demande qui vient d'elles est
`Desktop`, avec leur id. Toute autre demande par le SDK est `App`. Rien ne vient de
l'appelant : un argument `--from=` ou `--sender=` n'a aucun effet.

### 3. Les parties de l'OS qui ne sont pas des apps (342 A)

- `Desktop:org.kazoos.shell` (`KazoIntentSender.ShellAppId`) : le menu Démarrer, la
  barre des tâches, l'écran d'accueil mobile, le démarrage du bureau et le menu des
  fichiers (`FileContextMenuLauncher`).
- `System:org.kazoos.system` (`KazoIntentSender.SystemAppId`) : le démarrage
  automatique, les services, une app web réveillée par une requête, le lien
  `?autolaunch=`. C'est aussi ce que l'orchestrateur met sur toute demande arrivée
  sans expéditeur.
- `Notification` porte l'app qui a posté la notification (`Notification.SourceAppId`,
  décision 246 A).
- `Shell` porte l'app qui tient le shell : l'app qui l'a démarré par `KazoShell`,
  sinon l'app hôte (le Terminal).

### 4. Ce que `syslog` reçoit (343 A)

L'orchestrateur écrit `apps: launched <app> by <kind>:<appId> user=<id>` à chaque
lancement, ou `apps: activated …` quand une instance déjà ouverte reçoit la demande.
Il saute une commande (app `Terminal`) lancée par un shell sans programme : les
fenêtres, les services et `./x.exe` (ADR 0251) sont écrits, `ls` ne l'est pas.

### 5. `ExecuteCommandIntent` (344 A)

Les commandes de la ligne portent `Shell` avec l'id de l'app qui a demandé : celle
dont le contexte tient le shell, ou, pour un shell détaché, `request.CallerAppId`.
Comme une commande tapée au terminal, elles ne vont pas dans `syslog`.

### 6. Le journal de l'usager (345 A)

Un événement écrit par une app porte `sender` (l'id) et `sender-kind` (`app`,
`shell`, `desktop`, `notification`, `system`). Les deux clés sont réservées à l'OS.
`KazoUserEventEntry.SenderKind` les relit.

### 7. Ce qui ne change pas (ADR 0253 §2-3)

Le `Sender` n'entre dans aucune décision de permission. `apps.launch` reste la seule
permission vérifiée ; une app de surface sans `apps.launch` est refusée comme les
autres.

## Options écartées

- **340 B :** un intent sur chaque lancement. `Intent` n'aurait plus jamais été
  `null`, et une app qui le teste se serait crue appelée par un intent.
- **341 B :** tout appel par le SDK est `App`. Un double-clic dans l'explorateur aurait
  été `App:org.kazoos.file-explorer`. **341 C :** un paramètre « geste de l'usager »
  fourni par l'appelant, donc falsifiable.
- **342 B :** `Desktop:org.kazoos.desktop` pour tout ce qui vient de l'hôte, et
  `System` avec l'id de l'app lancée.
- **343 B :** chaque lancement, commandes comprises. **343 C :** les fenêtres et les
  services seulement.
- **344 B :** `App` avec l'id de l'app qui a demandé.
- **345 B :** l'id seulement.

## Conséquences

- SDK (`PublicAPI.Unshipped.txt`) : `KazoIntentSender`, `KazoIntentSenderKind`,
  `AppIntentDelivery.Sender`, `IAppExecutionContext.Sender`,
  `TerminalExecutionContext.Sender`, `KazoUserEventProperties.SenderKind`,
  `KazoUserEventEntry.SenderKind`. Ce sont des ajouts, et un membre par défaut pour
  l'interface : une app compilée avant ce changement tourne sans recompilation.
- Plateforme : `AppLaunchRequest.Sender`, `AppIntentDispatcher.SenderOf` et
  `SurfaceAppIds`, `AppLifecycleOrchestrator` (marque et journal), `ShellSession`
  (expéditeur des commandes), l'hôte Blazor (`ShellLaunchSender`), le codec des workers
  (`sd`).

## Liste des tâches

- [x] SDK : `KazoIntentSender`, `KazoIntentSenderKind`, `AppIntentDelivery.Sender`
  (`SenderAppId` en alias), `IAppExecutionContext.Sender`,
  `TerminalExecutionContext.Sender`, `sender-kind` du journal de l'usager
- [x] Répartiteur : `SenderOf`, `SurfaceAppIds`, expéditeur sur chaque lancement et
  chaque intent, démarrage d'un service
- [x] Orchestrateur : `MarkSender`, `Sender` du contexte et de l'intent, seconde
  activation, ligne `apps:` de `syslog`
- [x] Shell : `Shell` et l'app hôte sur ses lancements, shell détaché de
  `ExecuteCommandIntent`
- [x] Hôte Blazor : menu Démarrer, mobile, bureau, notifications ; menu des fichiers
- [x] Workers : l'expéditeur dans le message de démarrage et dans l'intent
- [x] Tests unitaires
- [x] Documentation fr et en, entrée de changement
