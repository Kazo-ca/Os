> [English version](../../../en/wasm/framework/terminal-api.md)

# API du terminal pour les apps et les commandes

Ce document décrit ce qu'une app ou une commande voit du terminal : le composant `TerminalPanel`, l'interface `IKazoTerminal`, la lecture d'un mot de passe sans écho et le mode plein écran. Le fonctionnement interne (xterm.js, discipline de ligne, rendu, raccourcis) est dans [`dev/terminal-emulator.md`](../dev/terminal-emulator.md).

## Composant `TerminalPanel`

`TerminalPanel` implémente `IKazoTerminal` : un hôte peut y lancer des
commandes (affichées à l'invite, après les touches déjà tapées), changer de
dossier par un `cd` visible et lire le texte affiché sans séquences de
contrôle (`TerminalAnsi.StripControlSequences`).

`TerminalPanel.PushVirtualKey` (clavier virtuel) suit le même chemin que le
clavier physique ; avec `UseVirtualKeyboard`, la zone de saisie cachée de
xterm.js reçoit `inputmode="none"`.

## Entrée standard d'une commande

Pendant qu'une ligne s'exécute, les touches vont à l'entrée standard de la commande, comme un tty en mode canonique : `read`, `cat` et `sh` interactif lisent les lignes envoyées par Entrée, Ctrl+D sur une ligne vide signale la fin d'entrée, Ctrl+C interrompt. Ce que la commande n'a pas lu revient à l'invite suivante, dans la limite de 4096 touches. Le détail de la discipline de ligne est dans [`dev/terminal-emulator.md`](../dev/terminal-emulator.md).

## Lire un mot de passe sans écho

Une commande peut couper l'écho, comme le drapeau `ECHO` de `termios` (ADR
0120 §4) : `TerminalInputReader` implémente `ITerminalInputMode`, et
`TerminalExecutionContext.ReadSecretLineAsync(invite)` met `EchoEnabled` à
`false` le temps d'une ligne, comme `getpass(3)`. La discipline de ligne
(`HandleInputKey`) n'affiche alors ni les caractères ni leur effacement
(Retour arrière, Ctrl+U) ; Entrée passe toujours à la ligne. `passwd` lit
ainsi les mots de passe.

## Commandes plein écran

Une commande plein écran utilise le contrat `IFullScreenTerminalSession` du SDK : `EnterAlternateScreenAsync` passe sur l'écran alternatif, `RenderAsync` reçoit un `TerminalScreenFrame` (lignes, curseur, libellé accessible) à chaque image, et `ReadKeyAsync` attend la prochaine touche ou le prochain redimensionnement. Une rangée peut porter des séquences de couleur ou de vidéo inverse (SGR) ; elle se termine par `ESC[0m`. Le rendu côté terminal est dans [`dev/terminal-emulator.md`](../dev/terminal-emulator.md#commandes-plein-écran).

### Touches nommées, accord Échap et options (ADR 0252, ADR 0290)

- `TerminalKey` gagne `F1` à `F12`, `Insert`, `Tab` et `Break`. Une commande qui pose `Options` (même à leurs valeurs par défaut) reçoit Tab en `TerminalKey.Tab` ; les autres le reçoivent encore en `Character` avec le texte de la tabulation, forme dépréciée. `Break` (Ctrl+Pause) n'est jamais livré : il arrête la commande (code 130).
- `IFullScreenTerminalSession.Options` (`TerminalSessionOptions`) se pose **avant** `EnterAlternateScreenAsync` :
  - `EscapeChord` : Échap puis, dans les 500 ms, une lettre donne Alt+lettre, et `1` à `9`, `0`, `-`, `=` donnent F1 à F12. Échap puis Échap donne un Échap, et Échap seul aussi après 500 ms. Le panneau affiche « Échap » en haut à droite pendant l'attente. Les touches que Kazo garde (Alt+Tab, Alt+F4, F7 à F11) arrivent ainsi au programme.
  - `MinimumViewport` : la taille dont la commande a besoin (80×25). Tant que la fenêtre est plus petite, une ligne d'avertissement s'affiche en bas du panneau. La commande décide quoi faire.
  - `Stream` : le mode flux, ci-dessous.
- `ViewportChanged` signale un redimensionnement, dans les deux modes.

### Trames à cellules (ADR 0252 §2)

`TerminalScreenFrame.FromCells(cells, curseur, libellé)` reçoit une grille `TerminalCell[rangée, colonne]` (`Glyph`, `Foreground` et `Background` parmi les 16 `TerminalColor`, `Style` : `Bold`, `Underline`, `Inverse`, `Blink`). La grille est copiée ; `Lines` contient les mêmes rangées en texte SGR. Le panneau ne réécrit que les rangées qui changent. Une trame plus petite que la fenêtre est centrée sur fond noir, une plus grande est coupée et garde son coin en haut à gauche. Deux trames reçues pendant un même rendu fusionnent : la dernière gagne.

### Mode flux (ADR 0290, réponse 330 A)

Avec `Options = new TerminalSessionOptions { Stream = true }`, la commande parle comme un programme sur un pseudo-terminal :

- `WriteAsync(texte)` écrit le texte tel quel, avec ses séquences de contrôle. xterm.js les interprète, et le texte ne subit aucune traduction des fins de ligne.
- `ReadInputAsync()` rend ce que le clavier envoie, comme un xterm l'envoie, Ctrl+C compris (l'octet 3).
- Le panneau n'ouvre pas d'écran alternatif : le programme l'ouvre lui-même. À la sortie, le panneau referme celui que le programme aurait laissé ouvert, coupe la souris, le collage encadré et les touches d'application, remet les attributs à zéro et réaffiche le curseur.
- `RenderAsync` et `ReadKeyAsync` lèvent `InvalidOperationException` dans ce mode.

Un rendu antérieur à l'ADR 0252 (une implémentation tierce de l'interface) garde les options par défaut. Il refuse le mode flux avec `NotSupportedException`.

### Ctrl+C, Ctrl+Pause et la copie

En plein écran comme en mode flux, Ctrl+C va au programme, même quand du texte est sélectionné. Ctrl+Shift+C et Ctrl+Insert copient. Ctrl+Pause arrête la commande (code 130), comme Ctrl+C à l'invite. Fermer l'onglet ou la fenêtre arrête aussi ce qui y tourne. Il n'y a pas de bouton « Arrêter » (ADR 0290, 337).

## Console d'une fenêtre lancée au Terminal (ADR 0290, réponse 332 A)

`KazoConsole.Terminal` donne à une app fenêtrée l'écran du terminal qui l'a lancée (`boxedwine setup.exe`), ou `null`. L'app pose ses `Options` (souvent `Stream`), entre dans l'écran et en sort avant de se fermer. Le terminal attend la fenêtre comme aujourd'hui. L'écran n'est donné que si la fenêtre écrit dans le terminal lui-même (ni tube ni fichier), n'est pas lancée en arrière-plan (`&`) et tourne sur le fil principal de la page.

## Composant `KazoVtConsole` (ADR 0290, réponse 331 A)

Un écran xterm.js sans shell, pour montrer la console d'un programme dans sa propre fenêtre :

```razor
<KazoVtConsole @ref="_console" AppContext="AppContext"
               OnInput="data => _guest.WriteInputAsync(data, default).AsTask()"
               OnViewportChanged="size => _guest.ResizeAsync(size, default).AsTask()"
               OnBreak="StopAsync" />
```

`WriteAsync(texte)` écrit la sortie du programme ; `OnInput` reçoit les octets du clavier, Ctrl+C compris. `EscapeChord` est vrai par défaut. `Viewport` donne la taille courante.

## Onglets de console (ADR 0290, réponse 335 A)

`TerminalTabs` accepte `TabProvider` (`ITerminalTabProvider`) : le bouton « + » ouvre alors un menu, « Shell » d'abord, puis les `TerminalTabChoice` de l'app. Un choix ouvre un onglet qui montre un `ITerminalConsoleStream` (sortie, entrée, taille, `Completion`) dans un `KazoVtConsole`. L'onglet se ferme quand la console se termine, et fermer l'onglet ferme la console. `TerminalTabs.ProgramHost` et `TerminalPanel.ProgramHost` donnent au shell de chaque onglet l'hôte de programmes de l'app ([`programs.md`](programs.md)). Le Terminal de Kazo s'en sert pour Os-x86 ([ADR 0290](../dev/adr/0290-terminal-guest-program-adjustments.md)).

## IKazoTerminal

`IKazoTerminal` (fichier `Shared/Kazo.Os.AppSdk/Components/IKazoTerminal.cs`) a pour membres `RunCommandAsync(commandLine)`, `SetWorkingDirectoryAsync(path)`, `SendInputAsync(text)`, `ReadOutput(maxCharacters)` (65 536 caractères par défaut), `ClearAsync()` et `FocusAsync()`.

Les commandes envoyées par un hôte (`IKazoTerminal.RunCommandAsync`) ne sont
jamais continuées.

