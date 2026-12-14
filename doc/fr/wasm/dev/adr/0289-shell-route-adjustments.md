> [English version](../../../../en/wasm/dev/adr/0289-shell-route-adjustments.md)

# ADR 0289 : route du shell, ajustements de la mise en œuvre de l'ADR 0251

## Statut

Acceptée le 2026-11-30.

- **Chantier :** `feature/25-shell-route-code` (série `feature/base`).
- **Ajuste :** l'[ADR 0251](0251-shell-route-to-execute-capable-apps.md) §1
  (refus au lancement), §2 (étapes 2, 3, 5 et 6) et ses conséquences. Le reste
  de l'ADR 0251 s'applique tel quel.
- **Complète :** l'[ADR 0288](0288-disable-a-feature-without-uninstalling-it.md)
  (`/etc/kazoos/features.config` gagne une section).
- **Décisions :** questions 312 à 318, posées avant le code. Réponse du
  mainteneur, en ses mots : « 317. b », puis « Pour le reste je suis d'accord
  avec tes recommendations ». Donc 312 A, 313 A, 314 A, 315 A, 316 A, **317 B**
  et 318 A. Pour 317, la recommandation était A (l'ordre des identifiants).

## Contexte

En comparant l'ADR 0251 au code, sept points restaient ouverts :

- `ProgramHost` est dans les conséquences des ADR 0251 et 0252 à la fois.
- L'ADR 0251 fait refuser une app « avant sa première fenêtre », par
  `AppLaunchResult.Refused`. Or ce type est interne à l'OS, et le code d'une
  app fenêtrée ne tourne qu'une fois sa fenêtre ouverte
  (`AppLifecycleOrchestrator.StartWindow`).
- Une association par défaut n'accepte que `open` ou `edit`, et seulement une
  app fenêtrée. `xdg-mime default` n'écrit que `open`.
- Rien ne dit quoi faire quand « Ouvrir avec » est annulée ou ne peut pas
  s'afficher.
- Un `.bat` n'est « jamais » lu comme un script, mais sans candidat la route
  revient à l'étape 7, qui lit un script.
- Le catalogue trie les apps par identifiant et ne garde pas l'ordre
  d'installation.
- La route passe avant la lecture des scripts : une app qui déclare `execute`
  pour `.sh` recevrait tous les scripts du shell.

De plus, un point d'entrée de Feature ne pouvait pas déclarer de
`FileHandlers`, alors que la commande `x86` d'Os-x86 en est un.

## Décision

### 1. Déclarations

- `FeatureDefinition.FormatDetectors` est une liste de
  `FormatDetector(Type, MediaTypes)`. Dans le manifeste, `formatDetectors`
  contient `{ "detector": "Type.Complet, Assemblage", "mediaTypes": [...] }`,
  comme le `provider` d'un fournisseur de lecteurs (ADR 0282). Seule une
  Feature en déclare (`manifest.feature.only`).
- Le générateur vérifie la classe (`KOSAPP0037`) : concrète, dans l'assemblage
  de la Feature, qui implémente `IFormatDetector` et a un constructeur public
  sans paramètre.
- `FeatureEntryPoint.FileHandlers` s'ajoute, pour qu'un point d'entrée déclare
  `execute`.
- L'action `execute` s'ajoute aux `FileHandlers` d'une app fenêtrée. Une
  commande peut déclarer des `FileHandlers` dont la seule action est
  `execute`.
- **Scripts du shell (318 A).** Le validateur refuse `execute` sur `.sh`,
  `.bash` et `.hsh`, et sur les types MIME des scripts de shell
  (`application/x-sh`, `application/x-shellscript`, `text/x-sh`,
  `text/x-shellscript`).

### 2. Détection

- L'OS crée une instance de chaque détecteur par page, à sa première
  utilisation. Il l'appelle **hors de tout contexte d'app** : les façades du
  SDK n'y trouvent aucun contexte. Le détecteur ne reçoit que les 64 premiers
  octets au plus et l'extension.
- Un détecteur qui échoue, qui prend plus de 2 secondes ou qui rend un type
  absent de ses `MediaTypes` est ignoré, avec une ligne dans `syslog`. Le
  suivant est interrogé.
- **Ordre (317 B).** Les détecteurs sont interrogés dans l'ordre
  d'installation de leur Feature. L'OS note la date de la première
  installation, en UTC, dans la section `[installed]` de
  `/etc/kazoos/features.config` (`ca.kazo.x86=2026-11-30T14:05:00Z`). Les cas
  limites suivent ce que le code fait déjà :

| Cas | Règle |
|---|---|
| Feature intégrée à l'hôte | Pas de date. Elle passe en premier : le catalogue place déjà les apps système avant les autres pour les composants. |
| Feature installée avant cette version | Pas de date, et une mise à jour n'en ajoute pas. Elle passe après les Features intégrées et avant les Features datées. |
| Mise à jour, retour à une version précédente | La date ne change pas, comme l'état « désactivée » (ADR 0288 §7). |
| Retrait du paquet | La date est oubliée avec la ligne `[disabled]`. Une nouvelle installation en donne une nouvelle. |
| Désinstallation par `apps.config` (ADR 0048) ou désactivation (ADR 0288) | Le paquet reste, donc la date aussi. La Feature n'est pas interrogée tant qu'elle ne tourne pas. |
| La date ne peut pas être écrite | L'installation échoue avant son point de validation (ADR 0214 §3.3). |
| Date illisible | Comme une Feature sans date, avec un avertissement dans `syslog`. |
| Même date, ou plusieurs Features sans date | L'ordre des identifiants. |

### 3. Route de `./chemin`

L'ordre des étapes de l'ADR 0251 §2 ne change pas. Voici ce qui s'y ajoute :

- **Avant l'étape 2, les scripts (318 A).** Un fichier qui commence par `#!`,
  ou dont l'extension est `.sh`, `.bash` ou `.hsh`, va directement à
  l'étape 7. Il n'est proposé ni à l'hôte, ni aux détecteurs, ni à une app.
  La règle suit les liens symboliques et accepte une marque d'ordre des octets
  (BOM) avant `#!`.
- **Fichier illisible.** Si l'usager ne peut pas lire les premiers octets, la
  route va à l'étape 7, qui donne la même erreur qu'aujourd'hui.
- **Étape 2, l'hôte du shell (312 A).** `KazoShellOptions.ProgramHost` et
  `IKazoShellProgramHost.TryRunAsync(KazoShellProgram, CancellationToken)` sont
  livrés ici. `KazoShellProgram` donne le chemin, les premiers octets, les
  arguments, les flux et la session plein écran. C'est un enregistrement, et
  non la liste de paramètres de l'ADR 0252 §1, pour que l'ADR 0252 puisse y
  ajouter des membres. L'appel se fait dans le contexte de l'app hôte. `null`
  veut dire « pas à moi ». Le Terminal le fournira au chantier de l'ADR 0252.
- **Étape 4, candidats.** Quand un type est connu, un candidat déclare
  `execute` pour **ce type** : l'extension ne compte plus. Un programme DOS
  nommé `.exe` ne va donc pas à l'app des `.exe` de Windows. Une app qui exige
  un rôle que l'usager n'a pas n'est pas candidate (ADR 0247 §2). S'il n'en
  reste aucune autre, le shell répond « rôle requis », code 126.
- **Étape 5, « Ouvrir avec » (315 A).** La fenêtre montre tous les candidats,
  commandes comprises. Cocher « Toujours utiliser cette app » enregistre le
  choix pour `execute`, sur le type s'il est connu, sinon sur l'extension.
  - Annulée : rien n'est lancé, code 126.
  - Impossible à afficher (script, service, pas de fenêtre) : code 126. La
    sortie d'erreur liste les candidats et donne la commande
    `xdg-mime default <app> <type>`.
- **Étape 6, aucun candidat (316 A).** Si un détecteur a reconnu le format, le
  fichier n'est jamais lu comme un script : « cannot execute binary file »,
  code 126. Le message de 242 A attend que le catalogue du Store liste les
  formats. Sans détecteur, l'étape 7 s'applique comme aujourd'hui.
- **Instance unique (241 A).** Un programme lancé par son chemin démarre
  toujours une nouvelle instance, même si l'app est à instance unique. Cette
  instance ne compte pas comme l'instance unique de l'app : un lancement
  normal ne la met jamais au premier plan. Une app qui ne l'accepte pas refuse
  le programme (§4). Aucun champ ne s'ajoute au manifeste.

### 4. Programme reçu et refus (313 A)

- Dans l'app lancée, `KazoProgram.Current` donne le `ProgramLaunch` (`Path`,
  `MediaType`, `Detail`, `Arguments`), ou `null` pour un lancement ordinaire.
- `KazoProgram.RefuseAsync(raison)` refuse le programme. Il est accepté
  jusqu'à la première sortie de l'app sur les flux du shell, et au plus
  30 secondes après son lancement. Ensuite, il lève une
  `InvalidOperationException`.
  - Une commande refuse, puis se termine. Son code de sortie est ignoré.
  - Une app fenêtrée refuse pendant son initialisation, et l'OS ferme sa
    fenêtre. Cette fenêtre peut donc apparaître un instant.
- Après un refus, le shell écrit une ligne dans `syslog`, retire le candidat
  et reprend à l'étape 5. Quand il n'en reste aucun, il affiche la dernière
  raison et rend 126. Tout texte d'une app ou d'un détecteur est affiché sans
  caractère de contrôle, sur une ligne de 300 caractères au plus.
- À l'intérieur de l'OS, `AppLaunchRequest` porte le programme, et le statut
  `Refused` s'ajoute aux résultats d'un lancement. Rien de cela n'est dans le
  SDK. `KazoProgram` fonctionne aussi dans une app lancée dans un worker.

### 5. Associations (314 A)

- `KazoApps.SetDefaultHandlerAsync` accepte l'action `execute`. Pour cette
  action seulement, l'app choisie peut être une commande.
- `xdg-mime default <app> <type>` règle `open` et `execute`, pour celles de ces
  actions que l'app déclare pour ce type. `xdg-mime query default` répond
  toujours pour `open`.
- Paramètres ▸ Associations montre `execute` à part, avec les commandes parmi
  les choix.
- `KazoApps.GetFileTypeAsync(chemin)` donne le type d'un fichier : les
  détecteurs d'abord, puis les `FileHandlers`. `xdg-mime query filetype` s'en
  sert, pour répondre comme le shell.

## Dépendances

- **[ADR 0252](0252-terminal-shows-a-guest-program.md) :** le Terminal comme
  hôte de programmes, et les membres ajoutés à la session plein écran.
- **[ADR 0253](0253-marked-sender-on-launch-and-open.md) :** l'expéditeur
  marqué. La route est livrée sans lui.
- **Catalogue du Store (lot 2 d'Os-x86) :** le message et la suggestion de
  242 A.

## Options écartées

- **312 B, C :** livrer `ProgramHost` avec l'ADR 0252, ou le garder interne.
  L'étape 2 et ses tests font partie de l'ADR 0251.
- **313 B :** cacher la fenêtre jusqu'à la fin de l'initialisation. Le
  gestionnaire de fenêtres devrait changer pour un cas rare.
  **313 C :** aucun refus pour les apps fenêtrées.
- **314 B, C :** une option `--action` propre à Kazo, ou `xdg-mime` inchangé.
- **315 B, C :** le code 130 après une annulation, ou le premier candidat
  choisi d'office.
- **316 B, C :** lire quand même le fichier comme un script, ou afficher dès
  maintenant le message de 242 A.
- **317 A (recommandée) :** l'ordre des identifiants, le même sur toutes les
  machines. Le mainteneur a choisi l'ordre d'installation.
  **317 C :** interroger tous les détecteurs et refuser s'ils ne s'accordent
  pas.
- **318 B, C :** protéger seulement les fichiers qui commencent par `#!`, ou
  ne rien protéger.

## Liste des tâches

- [x] Déclarations : définition, manifeste, schéma, sérialisation, validateur,
  générateur (`KOSAPP0037`), paquet
- [x] SDK : `IFormatDetector`, `FormatDetection`, `ProgramLaunch`,
  `KazoProgram`, `IKazoShellProgramHost`, `KazoApps.GetFileTypeAsync`
- [x] Date d'installation dans `features.config` et ordre des détecteurs
- [x] Détection hors de tout contexte d'app, avec un délai
- [x] Associations pour `execute`, `xdg-mime` et Paramètres
- [x] Lancement : programme reçu, refus, instance séparée, worker
- [x] Route du shell, « Ouvrir avec » et journal
- [x] Documentation fr et en, entrée de changement
