> [English version](../../../../en/wasm/dev/adr/0290-terminal-guest-program-adjustments.md)

# ADR 0290 : le Terminal affiche un programme invité, ajustements de la mise en œuvre de l'ADR 0252

## Statut

Acceptée le 2026-12-01.

- **Chantier :** `feature/26-terminal-guest-program-code` (série `feature/base`).
- **Ajuste :** l'[ADR 0252](0252-terminal-shows-a-guest-program.md) §1 (ce que le
  Terminal exécute lui-même, dépendance d'`Os-x86.Interface`, onglets de session),
  §2 (une trame plus petite ou plus grande que la fenêtre), §3 (Tab), §4 (bouton
  « Arrêter »), §5 (`CellMode`) et ses conséquences. Le reste de l'ADR 0252
  s'applique tel quel.
- **Complète :** l'[ADR 0289](0289-shell-route-adjustments.md) §3 (le Terminal
  fournit `ProgramHost`, décision 312 A) et les décisions d'Os-x86 213 A (voie pty
  avec un émulateur VT dans le Terminal), 322 A et 325 A (console de BoxedWine).
- **Décisions :** questions 330 à 339, posées avant le code. Réponse du mainteneur,
  en ses mots : « 337. pas de button arreter. Comme dans un terminal on peut faire
  ctrl+c ou fermer le terminal. », puis « pour le reste je suis daccord avec tes
  recommendations ». Donc 330 A à 336 A, **337 : autre**, 338 A et 339 A.

## Contexte

En comparant l'ADR 0252 au code (Kazo `feature/base`, Os-x86 `j0/base` `e4b774d`),
cinq points restaient ouverts :

- **La console Wine arrive en octets, pas en cellules.** La décision 213 A a choisi
  un pseudo-terminal (pty) dans l'invité, avec un émulateur VT dans le Terminal.
  `Ix86.RunProgramAsync` et `Ix86.OpenConsoleAsync` rendent donc un `IVmConsole` :
  des octets dans les deux sens, `SendInterruptAsync`, `ResizeAsync`, `Exited`. Seule
  la voie VGA de DOS (chantier 11 d'Os-x86) produit des cellules. Or
  `IFullScreenTerminalSession` ne savait ni écrire des octets ni lire le clavier en
  octets.
- **`Os-x86.Interface` n'est pas sur nuget.org** : le Terminal ne pouvait pas le
  référencer comme un paquet.
- **`RunProgramAsync` ne lance que les programmes console Windows.** Un programme
  DOS, Linux, graphique ou 64 bits lève `ProgramNotSupported`. L'ADR 0252 §1 fait
  pourtant exécuter un MZ pur et un ELF dans l'onglet.
- **BoxedWine** doit passer de sa console en mode ligne à l'émulateur VT de
  l'ADR 0252 (322 A), et `boxedwine setup.exe` tapé au Terminal doit y afficher sa
  console (325 A). Or une fenêtre lancée par son nom n'avait que les flux du shell,
  en mode ligne.
- L'ADR 0252 laissait ouverts la double forme de Tab, la place du bouton
  « Arrêter » et de l'indicateur « Échap », « couper ou centrer » une trame, et
  l'interface des onglets de session.

## Décision

### 1. Le mode flux de la session plein écran (330 A)

- `IFullScreenTerminalSession` gagne `Options` (`TerminalSessionOptions` :
  `EscapeChord`, `MinimumViewport`, `Stream`), `WriteAsync(texte)`,
  `ReadInputAsync()` et l'événement `ViewportChanged`. Ce sont des membres par
  défaut de l'interface : un rendu écrit avant l'ADR 0252 compile toujours. Il garde
  les options par défaut et refuse le mode flux (`NotSupportedException`).
- Avec `Stream = true`, le programme écrit son texte tel quel : xterm.js, déjà un
  émulateur VT (ADR 0061), interprète ses séquences. Il lit les octets du clavier
  tels qu'un xterm les envoie, Ctrl+C compris (l'octet 3). Le panneau n'ouvre pas
  d'écran alternatif : le programme l'ouvre lui-même, comme sur un pty. Les trames
  et `ReadKeyAsync` ne sont pas disponibles dans ce mode.
- À la sortie du mode flux, le panneau referme l'écran alternatif que le programme
  aurait laissé ouvert. Il coupe aussi les modes qu'il aurait laissés actifs (souris,
  collage encadré, touches d'application), remet les attributs à zéro et réaffiche le
  curseur avant de rendre l'invite. Ce que xterm.js répond aux dernières questions du
  programme n'est jamais tapé à l'invite.
- La forme à cellules (`TerminalScreenFrame.FromCells`) reste pour la voie VGA de
  DOS. `CellMode` n'est pas ajouté aux options : la trame dit elle-même si elle est
  faite de cellules (`HasCells`).

### 2. L'émulateur VT réutilisable (331 A)

`Kazo.Os.AppSdk.Terminal` gagne le composant public `KazoVtConsole` : l'écran
xterm.js du Terminal, sans shell. L'app écrit du texte (`WriteAsync`) et reçoit les
octets du clavier (`OnInput`), la taille (`OnViewportChanged`) et Ctrl+Pause
(`OnBreak`). L'accord Échap y est actif par défaut. BoxedWine s'en servira pour sa
console (322 A), dans son propre dépôt.

### 3. La console d'une fenêtre lancée au Terminal (332 A)

`IAppConsoleGateway` gagne `Terminal`, et `KazoConsole.Terminal` le donne à l'app.
C'est la session plein écran du terminal qui a lancé la fenêtre, ou `null`. Le shell
la passe à une fenêtre lancée par son nom ou par la route de l'ADR 0251, aux mêmes
conditions qu'à une commande : seulement quand la fenêtre écrit dans le terminal
lui-même (ni tube ni fichier), jamais à une fenêtre lancée en arrière-plan (`&`), qui
survit à la ligne de commande et à son écran, et seulement sur le fil principal de la
page (pas dans un worker). `boxedwine setup.exe` y affiche ainsi la console de son programme
(325 A).

### 4. `Os-x86.Interface` par un flux local (333 B)

Le paquet de contrats est construit depuis un commit nommé d'Os-x86. Il est versionné
`0.1.0-alpha.<commit court>` et commité dans `wasm2/KazoOs/local-feed/`, que
`wasm2/KazoOs/nuget.config` ajoute aux sources. `local-feed/README.md` donne le commit
et la commande de reconstruction. Le Terminal ne dépend pas du paquet au sens de NuGet :
il référence la bibliothèque `OsX86.Interface.dll` et l'**embarque dans son propre paquet**
(`lib/net10.0`), comme l'ADR 0252 §1 le prévoit pour une bibliothèque partagée. Un hôte
qui prend le paquet `Kazo.Os.Apps.Terminal` n'a donc besoin de rien d'autre, et une
version publiée de Kazo n'attend pas nuget.org (une dépendance en préversion aurait fait
échouer l'empaquetage, NU5104). La copie de la Feature reste celle qui est chargée quand
Os-x86 est installé (ADR 0261 §2). Quand Os-x86 publiera le paquet sur nuget.org, le
Terminal en prendra le fichier et le dossier sera retiré.

### 5. Ce que le Terminal exécute lui-même (334 A)

- Le Terminal lit les 4 premiers Kio du fichier, la taille dont Os-x86 a besoin pour
  reconnaître un programme console. Il demande ensuite la détection à
  `Ix86.DetectProgramAsync`. Il essaie lui-même tout programme qui n'est ni une
  contradiction entre l'extension et l'en-tête, ni un format inconnu, ni une
  bibliothèque, ni un programme graphique, ni un installeur. Il lui faut aussi une
  session plein écran : pas de sortie redirigée, pas de script.
- `RunProgramAsync` décide : aujourd'hui, il accepte un programme console Windows.
  `ProgramNotSupported` arrive avant tout démarrage, et le Terminal rend alors
  `null` : la route de l'ADR 0251 continue (commande `x86` ou BoxedWine). Il en va
  de même d'un fichier de plus de 256 Mio.
- Tout ce que le Terminal n'exécute pas revient à la route : un programme graphique
  va à BoxedWine par `execute`, et non par `OpenFileAsync` comme l'écrivait
  l'ADR 0252 §1. Une contradiction est refusée par le détecteur d'Os-x86 (126).
- Le programme accepté tourne dans l'onglet, dans le mode flux du §1, avec l'accord
  Échap. Ctrl+C seul passe par `IVmConsole.SendInterruptAsync` (216 A). Un
  redimensionnement va à `ResizeAsync`, et le code de sortie est celui du programme
  (110).

### 6. Onglets « session Os-x86 » (335 A)

- `TerminalTabs` accepte un `ITerminalTabProvider`. Le bouton « + » ouvre alors un
  menu : « Shell » d'abord, puis les consoles que l'app propose. Sans fournisseur,
  « + » ouvre un shell comme avant. Ctrl+Shift+T ouvre toujours un shell.
- Le Terminal propose une console par VM de l'usager (`Ix86.GetVmsAsync`), triées par
  nom. Le titre est le nom de la VM, et le détail nomme la Feature et le type de VM
  (« Os-x86 · Linux »). L'onglet ouvre la console par `Ix86.OpenConsoleAsync` et la
  montre dans un `KazoVtConsole`. Il se ferme quand la console se termine.
- Les contrats `ITerminalTabProvider`, `TerminalTabChoice` et `ITerminalConsoleStream`
  sont dans `Kazo.Os.AppSdk.Terminal`. Une autre app qui intègre `TerminalTabs` peut
  proposer ses propres consoles.

### 7. Tab (336 A)

`TerminalKey.Tab`, avec le texte `"\t"`, n'est livré qu'à une session qui a posé ses
`Options`, même à leurs valeurs par défaut. Les autres reçoivent toujours
`Character "\t"`, la forme dépréciée, retirée à une version ultérieure (ADR 0019).
Un appui ne produit jamais deux événements.

### 8. Arrêter un programme : pas de bouton (337, autre)

**Il n'y a pas de bouton « Arrêter ».** Comme dans un terminal, on arrête un
programme par Ctrl+C (envoyé au programme, qui s'arrête de lui-même), par Ctrl+Pause
(le Terminal annule la commande, code 130), ou en fermant l'onglet ou la fenêtre
(la console se ferme et Os-x86 arrête le programme). Fermer pendant un programme ne
demande aucune confirmation, comme fermer un onglet où tourne une commande
aujourd'hui. Les claviers sans touche Pause et le téléphone gardent Ctrl+C et la
fermeture de l'onglet.

L'indicateur « Échap » de l'accord s'affiche dans le panneau, en haut à droite. Il
marche aussi dans le terminal intégré de l'éditeur de code, qui n'a pas d'onglets.

### 9. Trame et fenêtre de tailles différentes (338 A)

- Une trame faite de cellules plus petite que la fenêtre est centrée, sur fond noir.
- Une trame plus grande est coupée, et garde son coin en haut à gauche.
- Tant que la fenêtre est plus petite que `MinimumViewport`, une ligne
  d'avertissement s'affiche en bas du panneau : « Agrandis la fenêtre : 80×25
  requis ». La commande décide quoi faire.
- Les trames de texte (`htop`, `nano`) ne changent pas.
- Un redimensionnement redessine toute la trame. Ensuite, seules les rangées qui
  changent sont réécrites. Deux trames arrivées pendant un même rendu fusionnent :
  la dernière gagne.

### 10. Vérification (339 A)

Les tests unitaires utilisent un faux `Ix86`. Un test Playwright vérifie l'OS sans
Os-x86 : la route de l'ADR 0251, Ctrl+C avec une sélection, Ctrl+Pause. L'essai réel
avec Os-x86 se fait dans le dépôt d'Os-x86, après une version publiée de Kazo.

## Dépendances

- **Os-x86 :** publier `Os-x86.Interface` sur nuget.org, pour retirer le flux local
  (§4). Ses chantiers 10 et 11 (suite) attendent la version de Kazo qui contient ce
  code.
- **BoxedWine :** passer sa console à `KazoVtConsole` (322 A) et à
  `KazoConsole.Terminal` (325 A), dans le dépôt `Os-App-BoxedWine`.
- **[ADR 0253](0253-marked-sender-on-launch-and-open.md) :** l'expéditeur marqué.

## Options écartées

- **330 B :** un émulateur VT en C# qui convertit le flux en trames. Ce serait un
  deuxième émulateur à maintenir, et plus lent.
  **330 C :** le mode flux réservé au Terminal ; `x86 shell` serait resté en mode
  ligne.
- **331 B, C :** un xterm.js propre à BoxedWine, ou plus tard.
- **332 B, C :** seul `./setup.exe` dans le Terminal, ou plus tard.
- **333 A :** attendre nuget.org, ce qui bloquait ce chantier. **333 C :** un
  sous-module Os-x86 dans Kazo, circulaire puisqu'Os-x86 contient Kazo en
  sous-module. **333 D :** une copie du code source des contrats, qui risquait de
  s'écarter de l'original.
- **334 B :** l'ADR à la lettre (`OpenFileAsync` pour un programme graphique,
  contradiction refusée par le Terminal). **334 C :** DOS et Linux dans une VM par
  `OpenConsoleAsync`.
- **335 B, C :** pas d'interface, ou une option de ligne de commande seulement.
- **336 B, C :** toujours `Key = Tab`, ce qui casse les commandes qui testent
  `Character` ; deux événements par appui, ce qui donne un double Tab.
- **337 A, B, C (dont la recommandation A) :** un bouton « Arrêter » dans le panneau
  ou dans la barre d'onglets. Le mainteneur n'en veut pas.
- **338 B, C :** toujours en haut à gauche, ou une coupe centrée.
- **339 B, C :** un essai réel local avant la PR, ou un test Playwright avec Os-x86
  dans Kazo.

## Liste des tâches

- [x] SDK : `TerminalKey.F1`…`F12`, `Insert`, `Tab`, `Break` ; `TerminalCell`,
  `TerminalColor`, `TerminalCellStyle`, `TerminalScreenFrame.FromCells` ;
  `TerminalSessionOptions`, `Options`, `WriteAsync`, `ReadInputAsync`,
  `ViewportChanged` ; `KazoConsole.Terminal`
- [x] Décodeur (F-touches, Insert, modificateurs), encodeur, accord Échap avec délai
- [x] Panneau : mode flux, rendu des cellules par rangées changées et placement,
  avertissement de taille, indicateur « Échap », Ctrl+C sans copie, Ctrl+Insert,
  Ctrl+Pause
- [x] `KazoVtConsole`, onglets de console (`ITerminalTabProvider`)
- [x] Shell et orchestrateur : l'écran du terminal pour une fenêtre (332 A)
- [x] App Terminal : `X86ProgramHost`, `X86TabProvider`, dépendance facultative et
  permissions d'Os-x86, flux local
- [x] Tests unitaires et Playwright
- [x] Documentation fr et en, entrée de changement
