> [English version](../../../en/wasm/framework/programs.md)

# Exécuter un programme par son chemin

`./setup.exe` ou `./a.out`, tapé dans un shell, est confié à l'app qui sait
l'exécuter. Ce document décrit ce qu'une app ou une Feature déclare et les API
qu'elle utilise ([ADR 0251](../dev/adr/0251-shell-route-to-execute-capable-apps.md),
[ADR 0289](../dev/adr/0289-shell-route-adjustments.md)).

Rien ne change pour un double-clic, « Ouvrir avec » dans l'Explorateur de
fichiers, `xdg-open` et `KazoApps.OpenFileAsync` : ils utilisent l'action
`open`.

## La route de `./fichier`

Le shell suit ces étapes avant de vérifier le bit d'exécution et de lire le
fichier comme un script. La première qui prend le fichier décide.

1. **Script du shell.** Un fichier qui commence par `#!`, ou dont l'extension
   est `.sh`, `.bash` ou `.hsh`, reste toujours au shell.
2. **L'app qui a démarré le shell**, si elle a donné un `ProgramHost`. Un
   script lancé dans ce shell n'utilise pas cet hôte. Le Terminal de Kazo en donne
   un (`X86ProgramHost`, [ADR 0290](../dev/adr/0290-terminal-guest-program-adjustments.md) §5) :
   il exécute dans l'onglet ce qu'Os-x86 accepte (un programme console Windows
   aujourd'hui) et laisse le reste à la suite de la route.
3. **Le format.** Les détecteurs des Features reçoivent les 64 premiers octets
   et l'extension. Si aucun ne répond, le type vient des `FileHandlers` des
   apps installées. Si l'extension contredit l'en-tête, le fichier est refusé
   (126).
4. **Les apps et les commandes** qui déclarent `execute` pour ce type ou, si
   le type est inconnu, pour l'extension.
5. **Le choix** : l'app par défaut de l'utilisateur, puis celle de la machine,
   sinon la seule candidate, sinon la fenêtre « Ouvrir avec ». Le shell ne pose
   jamais la question au terminal.
6. **Le lancement**, comme enfant du shell et avec ses flux. Le shell attend la
   fin de l'app. Ctrl+C l'arrête (130).

| Situation | Résultat |
|---|---|
| « Ouvrir avec » est fermée sans choix | rien n'est lancé, 126 |
| « Ouvrir avec » ne peut pas s'afficher (script, app sans fenêtre) | liste des candidats, commande `xdg-mime default`, 126 |
| toutes les candidates refusent le programme | la dernière raison, 126 |
| un détecteur a reconnu le format, mais aucune app ne l'exécute | « impossible d'exécuter le fichier binaire », 126 ; jamais lu comme un script |
| les seules candidates exigent un rôle que l'usager n'a pas | « rôle requis », 126 |
| rien n'a reconnu le fichier | comme avant : bit d'exécution, `#!`, script |

`syslog` garde chaque décision : `exec route=host`, `exec route=execute` ou
`exec route=refused`, avec la raison.

## Déclarer qu'une app exécute un programme

Ajoutez l'action `execute` (`FileHandlerActions.Execute`) à vos
`FileHandlers` :

```csharp
public override IReadOnlyList<FileHandler> FileHandlers =>
    [new("application/vnd.microsoft.portable-executable", [".exe"], ["open", "execute"])];
```

- Une app fenêtrée peut combiner les actions.
- Une commande peut déclarer des `FileHandlers`, mais avec la seule action
  `execute`.
- Le point d'entrée d'une Feature les déclare dans
  `FeatureEntryPoint.FileHandlers`.
- Aucune app ne peut déclarer `execute` pour les scripts du shell
  (`manifest.fileHandler.execute.script`).

Utilisez un type MIME de freedesktop ou de l'IANA. L'ADR 0251 §3 fixe ceux des
programmes Windows, DOS et Linux.

## Recevoir le programme, ou le refuser

L'app reçoit le chemin du programme, puis ses arguments, comme un
interpréteur. `KazoProgram.Current` donne aussi son type ; il vaut `null` pour
un lancement ordinaire.

```csharp
if (KazoProgram.Current is { } program && !CanRun(program))
{
    await KazoProgram.RefuseAsync("Ce programme demande un processeur plus récent.");
    return 126;
}
```

- Après un refus, le shell essaie la candidate suivante.
- On peut refuser jusqu'à la première sortie sur les flux du shell, et au plus
  30 secondes après le lancement. Ensuite, `RefuseAsync` lève une
  `InvalidOperationException`.
- Une app fenêtrée refuse pendant son initialisation, et l'OS ferme sa fenêtre.
  Cette fenêtre peut apparaître un instant.
- Chaque programme a sa propre instance, même dans une app à instance unique.
  Un lancement ordinaire ne la trouve jamais.
- Cela fonctionne aussi dans un worker.

## Reconnaître un format

Seule une Feature déclare des détecteurs :

```csharp
public override IReadOnlyList<FormatDetector> FormatDetectors =>
    [new(typeof(ProgramDetector), ["application/x-dosexec", "application/x-executable"])];

public sealed class ProgramDetector : IFormatDetector
{
    public ValueTask<FormatDetection?> DetectAsync(
        ReadOnlyMemory<byte> header, string? extension, CancellationToken cancellationToken) =>
        ValueTask.FromResult(
            header.Span.StartsWith("\u007fELF"u8)
                ? FormatDetection.Of("application/x-executable", ProgramDetail.Elf)
                : null);
}
```

- `null` veut dire « pas à moi » : le détecteur suivant est interrogé.
  `FormatDetection.Mismatch(raison)` refuse un fichier dont l'extension
  contredit l'en-tête.
- La classe est concrète, dans l'assemblage de la Feature, avec un constructeur
  public sans paramètre (`KOSAPP0037`). L'OS en crée une instance par page.
- Le détecteur tourne **hors de tout contexte d'app** : les façades du SDK n'y
  fonctionnent pas. Sa réponse ne dépend que de ce qu'il reçoit. Deux shells
  peuvent appeler la même instance en même temps : ne gardez aucun état.
- Un détecteur qui échoue, prend plus de 2 secondes ou rend un type qu'il ne
  déclare pas est ignoré, avec une ligne dans `syslog`. Une boucle sans `await`
  ne peut pas être interrompue : le navigateur n'a qu'un fil.
- Les détecteurs sont interrogés dans l'ordre d'installation de leur Feature.
  Les Features intégrées à l'hôte passent en premier, puis celles qui n'ont pas
  de date. L'OS garde la date dans la section `[installed]` de
  `/etc/kazoos/features.config`. Une mise à jour la garde, et le retrait du
  paquet l'oublie. L'ADR 0289 §2 donne tous les cas.

## Exécuter les programmes soi-même

Une app qui démarre un shell (`shell.host`) peut exécuter elle-même les
programmes tapés dedans, par exemple dans un onglet de terminal :

```csharp
await using IKazoShell shell = await KazoShell.StartAsync(new KazoShellOptions { ProgramHost = this });

// IKazoShellProgramHost
public async ValueTask<int?> TryRunAsync(KazoShellProgram program, CancellationToken cancellationToken) =>
    IsConsoleProgram(program.Header.Span) ? await RunInThisTabAsync(program, cancellationToken) : null;
```

- `null` laisse l'OS chercher une autre app. Un nombre est le code de sortie.
- L'appel se fait dans le contexte de l'app qui a démarré le shell.
- Si l'hôte lève une exception, le shell affiche l'erreur et rend 1. Aucune
  autre app ne reçoit le programme, car il a peut-être déjà démarré.
- `KazoShellProgram.FullScreen` vaut `null` quand la sortie est redirigée.

## Choisir l'app par défaut

`execute` a sa propre app par défaut, qui peut être une commande :

- Paramètres ▸ Associations de fichiers, ligne « Exécuter au terminal » ;
- « Toujours utiliser cette app » dans la fenêtre « Ouvrir avec » du shell ;
- `xdg-mime default <app> <type>`, qui règle `open` et `execute`, pour celles
  de ces actions que l'app déclare ;
- `KazoApps.SetDefaultHandlerAsync(type, app, "execute")`.

`KazoApps.GetFileTypeAsync(chemin)` donne le type d'un fichier comme le fait
le shell, avec les droits de l'app. `xdg-mime query filetype` s'en sert. Voir
[`file-associations-api.md`](file-associations-api.md).

## Architecture

| Élément | Projet | Rôle |
|---|---|---|
| `FormatDetector`, `AppFormatDetectorManifest`, `FileHandlerActions`, `AppManifestValidator.Programs.cs` | `App.Abstractions` | Déclarations, manifeste (`formatDetectors`) et validation |
| `IFormatDetector`, `FormatDetection`, `ProgramLaunch`, `KazoProgram`, `IKazoShellProgramHost` | `AppSdk` | Ce que les apps et les Features utilisent |
| `ProgramFormatService` | `Platform.Core/Programs` | Ordre des détecteurs, appel hors de tout contexte, délai, type déclaré |
| `AppProgramGateway` | `Platform.Core/Programs` | Programme d'une instance et refus ; observe la première sortie |
| `ShellProgramServices`, `IProgramChooser` | `Platform.Core/Programs` | Ce que le shell utilise ; `OpenWithProgramChooser` (`Platform.Blazor`) affiche « Ouvrir avec » |
| `ShellInterpreter.Programs.cs` | `Platform.Core/Shell` | La route |
| `FileAssociationResolver.GetProgramHandlersAsync` | `Platform.Core/Intents` | Candidates et app par défaut |
| `FeaturesConfigDocument` (`[installed]`) | `Platform.Core/Apps` | Date d'installation d'une Feature |

## Tests

- `ProgramManifestTests`, `FormatDetectorInspectorTests` et les exemples du
  schéma couvrent les déclarations.
- `ProgramFormatServiceTests` couvre l'ordre, l'isolation et les pannes des
  détecteurs.
- `ShellInterpreterTests.Programs` couvre la route, les scripts, l'hôte et les
  refus.
- `AppProgramGatewayTests` et `AppLifecycleOrchestratorTests` couvrent le
  moment du refus, l'instance séparée et la fenêtre refusée.
- `FeatureInstallDatesTests` et `AppPackageGatewayTests.FeatureDisable`
  couvrent la date d'installation.
- `XdgMimeCommandTests`, `FileAssociationsPanelTests`,
  `DialogCoordinatorTests` et `ProgramLaunchCodecTests` couvrent le reste.

La liste des tâches est dans
l'[ADR 0289](../dev/adr/0289-shell-route-adjustments.md#liste-des-tâches).
