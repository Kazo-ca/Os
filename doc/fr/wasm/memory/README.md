> [English version](../../../en/wasm/memory/README.md)

# Mémoire du projet Kazo OS

État du projet et conventions de travail au **2026-10-31**. Ce dossier sert de
point de reprise : un nouveau contributeur (humain ou agent) y trouve ce qui
est fait, comment on travaille et ce qu'il ne faut pas refaire. Il est mis à
jour à la fin de chaque série ou quand une convention change.

## Où en est le projet

- **Code actif** : `wasm2/KazoOs/` (OS simulé en Blazor WebAssembly, .NET 10,
  solution `Kazo.Os.sln`). `src/` est l'ancienne version, gardée comme
  référence.
- **Série `host-desktop/base`** (ADR 0294, 0295, plan [`host-desktop-plan.md`](../dev/plans/host-desktop-plan.md)) :
  chantiers 0 à 7 faits le 2026-12-10 ; PR #661 vers `main` prête pour revue, Benoit décide de la
  fusion et du numéro de version (nouvelle API du SDK dans `PublicAPI.Unshipped.txt`, donc une
  version mineure). Une fenêtre d'app sort sur le bureau de l'ordinateur (fenêtre du navigateur ou
  Document Picture-in-Picture « Toujours au-dessus ») ; une app `window.screenChange: "restart"`
  redémarre pour changer d'écran. Restent à Benoit : l'essai réel dans Chrome, Edge et Firefox 151+
  (icône dans la barre des tâches de Windows, plusieurs moniteurs, bloqueur). Suivis : test UI.E2E
  d'une app à iframe qui redémarre (#668), module Craft qui dépose l'état (#662), chaque app Craft
  déclare `screenChange: "restart"` après la publication de l'OS (issues `TODO` de leurs dépôts).
- **Version 3.8.0** (branche `fix/terminal-osx86-interface-publish`, 2026-12-15, choix de Benoit) :
  la série `host-desktop` (ADR 0294, 0295, API versée) et le correctif de l'issue #678. Publié
  sous Linux avec le workload `wasm-tools`, l'OS 3.7.0 n'avait pas `OsX86.Interface` dans
  `_framework` : le Terminal ne s'ouvrait pas sur os.kazo.ca ni dans `kazoos-wasm-3.7.0.zip`.
  L'Ecosystem garde la recherche des dépendances (`_ResolveReferenceDependencies`) et sa
  publication échoue quand une `KazoOsRequiredPublishedAssembly` manque. Trouvé par
  `build/publish-trimmed.sh` lancé sous Ubuntu WSL ; sous Windows, sans le workload, tout passait
  ([`pitfalls.md`](../dev/pitfalls.md)). Après la sortie : PR `main` → `beta` vers `3.9.0-preview.1`.
- **Version 3.7.0** (chantier `feature/29-main-sync-and-release-3-7-0`, puis PR `feature/base` →
  `main`, 2026-12-08), lot 1 de la série `feature/base` dans `main` (réponses 360 à 366) : section
  « Fonctionnalités » des Paramètres et désactivation d'une Feature (ADR 0249, 0285, 0288), route du
  shell (ADR 0251, 0289), programme invité dans le Terminal (ADR 0252, 0290), expéditeur marqué
  (ADR 0253, 0291), événements par usager (ADR 0254) et identités de flux au relais (ADR 0255,
  0292). Le paquet du Terminal embarque `OsX86.Interface.dll` `0.1.0-alpha.e4b774d` de
  `local-feed/` (333 B, 365 A) jusqu'à ce qu'Os-x86 publie son paquet. Après la sortie, une PR
  `main` → `beta` passe `beta` à `3.8.0-preview.1` (364 B). Les 132 échecs unitaires locaux sous
  Windows sont suivis par une issue `TODO` (362 B).
- **Version 3.6.1** (branche `fix/642-feature-dependencies`, 2026-11-30), correctif (Os#642,
  décision 321 A) : une app qui a une dépendance obligatoire se lance, comme un enfant d'une
  Feature qui en a une, et le générateur accepte la permission d'une Feature dont l'app dépend.
  Une dépendance vraiment absente reste refusée. Pas de changement d'API du SDK. Correctif
  reporté vers `feature/base`.
- **Version 3.6.0** (branche `release/3.6.0`, 2026-11-24), version mineure choisie par Benoit sans
  changement d'API du SDK : le banc commun des tests d'apps installe et ouvre aussi une app sur
  téléphone (export `SHELLS`, Os#638, ADR 0281 §5). La 3.6.0 stable laisse le robot du SDK déplacer
  le sous-module des apps (IRC, Webamp, Word, Chess), dont les tests passent alors sur l'OS rogné.
- **Version 3.5.2** (branche `fix/625-feature-service-autostart`, 2026-11-18), correctif : les
  services automatiques démarrent à la connexion avant le chargement de leur code, dont ceux des
  Features (Os#625) ; un enfant de Feature règle les services de sa Feature ; `kazowebd` devient
  un service manuel (ADR 0286, décision 295 C). Le reste de 295 est en issues `TODO` : onglet
  Services de System Monitor (#626), service d'une app ordinaire (#627), applications de
  démarrage (#628). Pas de changement d'API du SDK. Correctif reporté vers `feature/base`.
- **Version 3.5.1** (branche `fix/621-feature-child-discovery`, 2026-11-17), correctif : les
  points d'entrée d'une fonctionnalité démarrent de nouveau ; le registre de chargement différé
  découvrait un enfant sans sa Feature (`catalog.feature.parent.missing`, Os#621). Contient aussi
  la fenêtre de connexion qui nomme le serveur d'un fournisseur (ADR 0284 §2). Pas de changement
  d'API du SDK. Os-x86 s'épingle ensuite sur 3.5.1 (décision 291 B).
- **Version 3.5.0** (série `drive-providers/base`, chantier 9, 2026-11-17) : fournisseurs de
  lecteurs tiers (ADR 0282, ADR 0284). Les types des lecteurs cloud passent dans le paquet
  `Kazo.Os.Platform.CloudDrives` et `CloudOAuthProvider.Identity` devient nullable ; nouveaux paquets
  `Kazo.Os.Platform.CloudDrives` et `Kazo.Os.AppSdk.Testing`. Publiée par la fusion de
  `drive-providers/base` dans `main` (PR #615).
- **Version 3.4.3** : Kazo OS et le SDK passent en **3.4.3** (branche
  `release/3.4.3`, 2026-11-17) : elle publie la surface d'API de l'OS rogné
  dans `Kazo.Os.App.Build` et le contrôle d'API de `KazoOsPack` (ADR 0277,
  série `todo-wins/base`, fusionnée après la publication de 3.4.2), pour que
  la CI du Store vérifie les apps soumises (Os-AppMarketPlace#58) ; avec elle
  les séries `todo-wins/base` et `known-failures/base`. Un correctif par choix
  de Benoit (2026-11-17), même si `PublicAPI.Unshipped.txt` n'est pas vide
  (ADR 0278) : les apps ne sont pas republiées ; l'API non livrée sera intégrée
  à la prochaine version mineure.
- **Version 3.4.2** (branche `release/3.4.2`, 2026-11-17, publiée), correctif : la publication garde
  `System.Linq`, `System.Text.RegularExpressions` et
  `System.Threading.Channels` entières (ADR 0280, Os#595), pour que Kazo AI
  s'installe depuis le Store ; Kazo AI doit ensuite être recompilée sur 3.4.2
  pour déclarer 3.4.2 comme version minimale. Pas de changement d'API du SDK.
- **Version 3.4.1** (branche `release/3.4.1`, 2026-11-15, publiée), correctif : « Ouvrir » sur une sélection
  multiple de l'Explorateur garde l'ordre choisi après un rafraîchissement
  (Os#569). Il débloque la mise à jour de Webamp, dont le test d'ordre
  échouait avec 3.4.0. Pas de changement du SDK.
- **Version 3.4.0** stable (2026-11-15, publiée), après les préversions
  3.4.0-preview.1 à 4 publiées depuis `beta`. Contenu : canal bêta et mises à jour des apps
  (ADR 0271), apps de type fonctionnalité, bibliothèques et services
  (ADR 0260 à 0262), lecteurs cloud (ADR 0267, 0269, 0270), Store dans
  l'Accès rapide (ADR 0268), stockage plus léger (ADR 0272 à 0275) et
  assistant de bienvenue (ADR 0276). API publique repliée dans
  `PublicAPI.Shipped.txt`, `changes/3.4.0.json` ; 9 apps ont reçu leur mise à jour du SDK et sont au Store.
- **Version 3.3.4** (2026-11-13, publiée). Benoit a choisi un numéro correctif bien que l'API publique
  grandisse (comme la 3.3.3). Contenu : les exports d'une app Craft arrivent
  dans sa fenêtre (ADR 0264, série `craft-exports/base`, pour Kazo Pdf), le
  lien direct survit au redémarrage pour une mise à jour (ADR 0265, série
  `app-link-reload/base`) et le nouveau Kazo OS Store, accueil, fiche,
  progression d'installation et téléphone (ADR 0266, série `store-ux/base`,
  surcharge `InstallAsync` avec `IProgress`). 65 lignes d'API repliées dans
  `PublicAPI.Shipped.txt`, 9 entrées dans `changes/3.3.4.json` ; publiée
  quand la PR arrive dans `main`. Ensuite : Kazo Pdf dans le Store, Kazo
  Photo (ouvrir et enregistrer des fichiers, puis le Store).
- **Série `cloud-drives/base`** (ADR 0267, 0269, 0270) : terminée le
  2026-11-15 et envoyée dans `main` avec l'accord de Benoit, pour un essai en
  bêta. Dropbox, OneDrive et S3 comme lecteurs réseau ; vue d'ensemble et
  essais réels dans `dev/cloud-drives.md`. Benoit a essayé OneDrive et Dropbox
  sur `https://localhost:5000` ; restent Dropbox tout le stockage, OneDrive
  professionnel et la PWA sur iOS. Il a permis les marques des services
  (polices d'icônes déjà livrées) dans « Lecteurs réseau ».
- **Canal bêta** (série `release-channels/base`, ADR 0271, plan
  [`release-channels-plan.md`](../dev/plans/release-channels-plan.md)) :
  chantier 1 fait (`release-channels/1-prerelease-from-beta`). `release.yml`
  publie aussi depuis la branche permanente `beta` (préversion nuget.org, tag,
  GitHub Release « pre-release ») et `build/tools/check-release-channel.sh`
  refuse un suffixe sur `main` et son absence sur `beta`. Rien n'est actif
  avant que la série arrive dans `main` (`workflow_run` lit le workflow de
  `main`) ; la branche `beta` n'existe pas encore : sa création et la
  première préversion sont l'essai du chantier 8. Chantier 2 fait
  (`release-channels/2-beta-site`, [`beta-site.md`](../dev/beta-site.md)) :
  `deploy-beta-site.yml` déploie `beta` sur Cloudflare Pages
  (`os-beta.kazo.ca`, projet `kazo-os-beta`, secrets `CLOUDFLARE_API_TOKEN`
  et `CLOUDFLARE_ACCOUNT_ID` à créer par Benoit), `os.kazo.ca/beta` redirige,
  pastille « Bêta » et liens entre canaux lus de la version.
- **Version 3.3.3** (2026-11-13, publiée). Benoit a choisi un numéro correctif bien que l'API publique
  grandisse (comme la 2.2.1) ; la 3.4.0 reste réservée au SDK en préversion
  (TODO #456). Contenu : lien direct `?autolaunch=<appId>` (ADR 0258, série
  `app-link/base`, PR #490), module commun des apps Craft
  `Kazo.Os.AppSdk.Craft` (ADR 0259, série `craft-host/base`, PR #491),
  fenêtres qui restent sur leur écran (ADR 0263, PR #484) et apps du Store
  proposées pour un fichier (ADR 0257, PR #488). 450 lignes d'API repliées
  dans `PublicAPI.Shipped.txt`, 11 entrées dans `changes/3.3.3.json`.
  Ensuite : Kazo Word 0.1.1
  (`canChangeScreen`), chantier Store de Kazo Spreadsheets, liens « Essayer »
  des README.
- **Version 3.3.2** (2026-11-13, publiée), une version corrective : un fichier peut faire 128 Mio au lieu
  de 16 Mio, écrit et lu par lots de 16 Mio (ADR 0245, PR #455) ; Kazo Word
  s'installe dans l'OS publié. 1 ligne d'API d'Infrastructure.Browser repliée,
  1 entrée dans `changes/3.3.2.json`.
- **Version 3.3.1** (2026-11-13, publiée), une version corrective : le service worker publié sert la page
  d'une app installée chargée dans une iframe (ADR 0243, PR #451) et les
  fenêtres gardent leur place dans la page, un iframe ne se recharge plus quand
  sa fenêtre passe devant (ADR 0244, PR #452). 3 lignes d'API de Windowing.Core
  repliées (`WindowDocumentOrder`), 2 entrées dans `changes/3.3.1.json`.
- **Version 3.3.0** (2026-11-11, publiée) : numéro de build et état de la version à la connexion (ADR 0236),
  démarrage sur la dernière version et remplacement d'un worker plus ancien
  (ADR 0237, 0239, 0241), la panne d'une app reste dans sa fenêtre (ADR 0238),
  page d'erreur détaillée (ADR 0240), « Autoriser pour la machine » retire le
  refus de l'utilisateur (PR #428), CoreLib entière et contrôle exact des API
  pour les apps installées (ADR 0242). 115 lignes d'API repliées (ajouts au SDK
  dans App Abstractions et AppSdk.Blazor, d'où la version mineure), 7 entrées
  dans `changes/3.3.0.json`.
- **Version 3.2.1** (2026-11-08, publiée), une version corrective : la migration du renommage de 3.0.0 écrit
  le nouveau hash des fichiers de configuration réécrits, et une réparation unique
  au démarrage (`RenamedContentRepair`, [`rename-migration.md`](../dev/rename-migration.md))
  rend les fichiers que 3.0.0 à 3.2.0 laissaient sur un contenu supprimé
  (`ProviderFailure`, approbation d'IRC bloquée ; PR #422), et le Store relit le
  catalogue officiel dont la migration avait réécrit l'adresse en
  `KazoOs-AppMarketPlace` (`RenamedAppRepositories`, PR #424). 17 lignes d'API
  d'Infrastructure.Browser repliées, aucun changement du SDK, 2 entrées dans
  `changes/3.2.1.json`.
- **Version 3.2.0** (2026-11-07, publiée) : l'accord du vrai réseau émis par le
  serveur avec ses ports (ADR 0233), 68 lignes d'API de Platform Core et Server
  Contracts repliées, 1 entrée dans `changes/3.2.0.json`. Elle a débloqué le
  chantier IRC-3 de l'app IRC.
- **Version précédente** : Kazo OS et le SDK passent en **3.1.0** (`build/Versions.props`),
  préparée le 2026-11-07 par le chantier `os-3-1/7-release-3-1-0` de la série
  `os-3-1/base` ; elle est publiée (tag `v3.1.0`, GitHub Release, nuget.org)
  quand `os-3-1/base` arrive dans `main`. Elle replie 366 lignes d'API dans
  `Shipped` (styles de fenêtre WinForms, fenêtres enfants, vrai réseau des apps
  de discussion, ADR 0231 à 0235) et regroupe 15 entrées dans `changes/3.1.0.json`. La 3.0.0 (2026-11-05, publiée,
  renommage en Kazo OS) n'avait pas regroupé ses 15 entrées : elles sont rangées
  après coup dans `changes/3.0.0.json`. La 2.2.2 (2026-11-01) compile la clé publique du catalogue officiel dans l'OS
  (`AppPackageDefaults.OfficialCatalogSigningKey`, PR #349) : tout paquet du Kazo
  Store doit porter la signature du catalogue. La 2.2.1 (2026-11-01, publiée) a un numéro de correctif choisi par Benoit bien que l'API grandisse : elle
  verse dans `Shipped` 190 lignes d'API (boutons Précédent/Suivant de la
  souris, menus de fichier par écran…) et regroupe 11 entrées dans
  `changes/2.2.1.json`. Elle apporte ce que les apps tierces attendent pour le
  Kazo OS Store : ADR 0219 (signature des auteurs), 0221 (toutes les ressources
  statiques dans le paquet, CSS isolé) et 0222 (satellites des apps
  installées). Le catalogue doit demander le `manifest.json` du paquet
  (issue Kazo-ca/Os-AppMarketPlace#6). La 2.2.0 (2026-10-31) a versé
  dans `Shipped` les 3020 lignes d'API ajoutées depuis la 2.1.0 (Kazo OS Store,
  modèle `kazoos-solution`, thèmes…). Le SDK 2.0.0 a retiré `Kazo.Os.AppSdk.FileView` et
  refuse les apps 1.x
  ([ADR 0161](../dev/adr/0161-sdk-2-0-implementation-adjustments.md)).
  La 2.1.0 (2026-10-26) est la première version publiée automatiquement
  (tag, GitHub Release, nuget.org ; ADR 0173) ; elle a versé dans `Shipped`
  tous les ajouts depuis la 2.0.
- **Séries terminées et fusionnées dans `main`** :

| Série | Contenu | Bilan |
| --- | --- | --- |
| Refonte, phases 1 à 4 | API fichier `Kazo*`, manifeste en classe C#, réglages et journaux en fichiers, `/proc` et `/dev`, shell POSIX, corbeille, capacités dangereuses, apps de base sur le SDK public | [`ecosystem-rebuild-plan.md`](../dev/plans/ecosystem-rebuild-plan.md) |
| Phase 5 | Mesure CPU et mémoire, « Not responding », arrêt propre, processus en Web Workers | [`execution-isolation-plan.md`](../dev/plans/execution-isolation-plan.md) |
| Phase web | ASP.Kazo (MVC, vues `.razor`/`.cshtml`), sites Blazor, sites statiques, rendu HTML du navigateur, fenêtres détachées | [`asp-kazo-plan.md`](../dev/plans/asp-kazo-plan.md) |
| V3 (`v3/1` à `v3/16`) | Fin de la migration wasm v3, SDK 1.0 gelé, publication trimmée | [`wasm-v3-final-status.md`](../dev/plans/wasm-v3-final-status.md) |
| V3.1 | Géométrie et titre des fenêtres, SDK 1.1 | [`v3-1-series-plan.md`](../dev/plans/v3-1-series-plan.md) |
| EXEC (`exec/*`) | Limites de processus, OOM killer, passerelles distantes, boîte « ne répond pas », `KazoBackground`, OS servi par `Kazo.Os.Server`, isolation cross-origin, SDK 1.2 | [`execution-followups-plan.md`](../dev/plans/execution-followups-plan.md) |
| DESK (`desk/0` à `desk/6`) | Contrôle de fichiers fourni par l'OS, menu contextuel central, entrées de menu des apps, bureau, SDK 2.0 | [`desktop-and-context-menu-plan.md`](../dev/plans/desktop-and-context-menu-plan.md) |
| Multi-moniteur (`multi-monitor/0` à `multi-monitor/9`) | Bureau étendu : un écran par surface d'affichage, `DisplayId` et zone de travail par écran, fenêtres déplacées par portail, service d'écrans (Chrome/Edge, repli ailleurs), une barre des tâches par écran, menus « Autre écran » et voile d'identification, Paramètres ▸ Écrans, glisser entre écrans ; aucun changement du SDK des apps | [`multi-monitor-plan.md`](../dev/plans/multi-monitor-plan.md) |
| File Explorer (`explorer/1` à `explorer/9`) | Barre latérale redimensionnable, état vide dans la liste, glisser vers l'ordinateur, raccourcis, lecteurs réseau suivis, erreurs en `MessageBox` ; le `.zip` ouvert comme dossier est fait dans `todo/base` (`todo/10-zip-as-folder`, issue #241) | [ADR 0185](../dev/adr/0185-file-explorer-improvements.md), [`file-explorer.md`](../dev/file-explorer.md) |
| Invité (`guest/*`) | Démarrage en invité quand aucun compte n'existe, élévation par simple confirmation, « Créer mon compte » (migrer ou supprimer l'invité), crédits à la connexion | [ADR 0187](../dev/adr/0187-guest-start-and-sign-in-credits.md), [`guest-account.md`](../dev/guest-account.md) |

- **Depuis DESK** (sur `main`, octobre 2026) : redémarrage proposé quand le
  build change sous la page (ADR 0162), aperçu local du déplacement des
  fenêtres (ADR 0163), icônes des apps et menu de l'icône de fenêtre
  (ADR 0164), accueil et tiroir mobiles (ADR 0165, 0166), publication GitHub
  Pages combinée PWA + legacy (ADR 0167), paquets NuGet mis à jour.
- **Clés d'accès et comptes** (octobre 2026, PR vers `main`) : connexion par
  clé d'accès WebAuthn et trousseau format 2 à emplacements (ADR 0168,
  [`passkeys.md`](../dev/passkeys.md)), ajout et suppression de comptes par un
  administrateur (ADR 0169). Ajouts au SDK dans `PublicAPI.Unshipped.txt`
  (prochaine mineure).
- **Explorateur mobile** (octobre 2026, PR #212 vers `main`) : point d'entrée
  mobile des apps honoré, explorateur de fichiers mobile, dialogues en plein
  écran sur mobile, un toucher ouvre (`KazoFileView.OpenOnTap`) (ADR 0171).
- **Depuis le multi-moniteur** (sur `main`, 28 au 30 octobre 2026) : dossier de
  l'ordinateur monté comme lecteur réseau (ADR 0181), `kazopkg install` depuis
  GitHub (ADR 0182), présentation des fonctionnalités `features.md` (ADR 0192),
  heure locale et fuseau horaire (ADR 0193, chantier 2 de l'issue #242),
  menus contextuels de la barre des tâches (ADR 0194, chantier 4 de #242).
  Les ADR du Kazo OS Store (0188 à 0190) sont acceptées, rien n'est codé (issues
  `TODO` #246 à #257). Le serveur local installable (ADR 0191, issue #267) est
  codé dans la série `todo/base` (chantier `todo/14-installable-server`,
  [`installable-server.md`](../dev/installable-server.md)) ; restent à essayer
  en vrai les scripts Windows et macOS et l'image Docker.
- **Bouton Marche/arrêt dans le menu Démarrer** (ADR 0195, PR #291, fusionnée
  le 2026-10-30) : « Changer d'utilisateur » reste grisé, choix de
  Benoit le 2026-10-30 (ADR 0201, issue #290 ; prototype non fusionné sur la
  branche `switch-user/simultaneous-sessions-prototype`).
- **Thèmes de curseurs** (ADR 0205, série `todo/base`, chantier
  `todo/9-cursor-themes`, issue #257) : dossiers `cursor.theme` de PNG dans
  `/etc/kazoos/cursors/` et `~/.config/kazoos/cursors/`, `cursors.config`,
  thèmes intégrés Système (défaut), Kazo OS Néon et Gothique Pourpre,
  appliqués à toute la surface par `cursorTheme.js`, apps comprises. Fusionné
  dans `todo/base` (PR #301) ; Benoit a confirmé le 2026-10-31 le thème par
  défaut Système et la portée partout.
- **Série `todo/base`** (2026-10-30, toutes les issues `TODO` en parallèle,
  une PR finale vers `main`, branches `todo/<n>-<sujet>`, ADR 0197 à 0211
  réservées) : chantier 1 du Kazo OS Store fait, modèle
  `kazoos-solution` et workflow de publication vers le catalogue (ADR 0207,
  [`app-repository.md`](../framework/app-repository.md), issue #246). Le
  dépôt `Os-AppTemplate` ne sera régénéré qu'avec un sous-module sur la
  release qui contient ce modèle, la 2.2.0 (PR en brouillon dans ce dépôt).
  Fonds d'écran en image faits aussi ([ADR 0202](../dev/adr/0202-desktop-wallpaper-images.md),
  issue #254, [`wallpapers.md`](../dev/wallpapers.md)).
  L'ADR 0206 est prise par l'issue #247 (`wwwroot/` des apps installées servi
  par le service worker, [ADR 0206](../dev/adr/0206-serve-installed-app-assets.md)).
- **Packs d'icônes** (ADR 0203, issue `TODO` #255, série `todo/base`) : packs
  PNG pour les apps et les fichiers dans `/usr/share/icons` et
  `~/.local/share/icons`, choisis dans Paramètres ▸ Apparence (document de
  réglages `icons`, clé `iconPackId`) ; le pack Néon intégré est installé
  d'office. Voir [`icon-packs.md`](../dev/icon-packs.md).
- **Kazo OS Store 3, sources de confiance** (ADR 0208, issue `TODO` #248, série
  `todo/base`) : installation pour soi dans `~/.local/share/kazoos/apps`,
  liste noire `/etc/kazoos/app-policy.config`, validation en deux étapes
  (`AppInstallApprovalOverlay`), `kazopkg --user/--system`, `sources add/remove`,
  `policy`, Paramètres ▸ Sources et liste noire. Le catalogue charge au
  démarrage les apps personnelles de tous et les masque par session (question
  posée à Benoit). Voir [`app-installation.md`](../dev/app-installation.md).
- **Kazo OS Store 5, l'app** (ADR 0212, issue `TODO` #249, série `todo/base`,
  branche `todo/5-hackstore-app`) : app système `org.kazoos.store`
  (`Kazo.Os.Apps.Store`), source `catalog:<nom>/<appId>@<version>`,
  `kazopkg install <appId>`, `AppUpdateMonitor` et notification, épinglage par
  défaut (`defaultPinsApplied` de `start-menu.json`). Réponses de Benoit
  (2026-10-31) : Q1 A redémarrage sans administrateur, Q2 A source
  `catalog:official/<appId>`, Q3 C notification seulement (pas de badge),
  Q4 B appId listé par plusieurs catalogues refusé (`apps.package.ambiguous`) ;
  Q3 et Q4 dans l'ADR 0215 (branche `todo/5b-hackstore-no-badge`). Voir
  [`app-installation.md`](../dev/app-installation.md#le-kazo-os-store-et-les-catalogues).
- **Kazo OS Store v2, packs de thèmes** (ADR 0213, issue `TODO` #253, série
  `todo/base`, branche `todo/18-theme-packs`) : format `.kazotheme`
  (`ThemePack.Read`), `kind: "theme-pack"` dans `catalog.json`, pack déballé
  tel quel dans `theme-packs/<id>/` et lu en place par les thèmes, fonds,
  icônes, sons et curseurs, onglet Thèmes du Store. Quatre questions posées à
  Benoit (fichiers lus en place, CI du catalogue, rien appliqué après
  l'installation, pas de badge), réponses A pour les quatre (2026-10-31). CI du catalogue :
  issue `TODO` AppMarketPlace #4.
- **Kazo OS Store, étapes suivantes** (ADR 0214, issue `TODO` #251, série
  `todo/base`, branche `todo/19-hackstore-later`) : ajout sans redémarrage
  (catalogue vivant `AppCatalog.Changed`), signatures ECDSA P-256
  (`[signing-keys]`, `KazoOsAppSigningKeys`), journal `.transaction`,
  `kazopkg rollback`/`repair`, `AppDataGuard`. Cinq questions posées à Benoit,
  réponse A à chacune. La clé du catalogue officiel a été créée par Benoit le
  2026-11-01 (`keygen`, secret `KAZO_STORE_SIGNING_KEY` du catalogue) ; sa clé
  publique est dans `AppPackageDefaults.OfficialCatalogSigningKey` ; outil pour les auteurs :
  issue `TODO` #321.
- **Bulles de notification** (ADR 0197, chantier 1 de #242, série
  `todo/base`) : bulles des notifications et « Update ready » en
  notification persistante avec « Redémarrer ». Voir
  [`notification-toasts.md`](../dev/notification-toasts.md).
- **Animations des fenêtres** (ADR 0198, chantier 3 de #242, branche
  `todo/12-window-animations` vers `todo/base`) : ouvrir, fermer, minimiser vers
  la barre de son écran, restaurer, agrandir, snap ; variables
  `--kos-window-anim-*` ([`window-animations.md`](../dev/window-animations.md)).
- **Sons du système** (ADR 0204, issue #256, série `todo/base`, branche
  `todo/8-os-sounds`) : jeux de sons freedesktop.org dans `/usr/share/sounds`
  (jeux intégrés `kazoos` et `soft` écrits par `FileSystemSeeder`) et
  `~/.local/share/sounds`, `sound.config`, Paramètres ▸ Sons. Pas d'API SDK pour
  jouer un son (question Q2 à Benoit). Voir [`system-sounds.md`](../dev/system-sounds.md).
- **Aperçus de la barre des tâches** (ADR 0199, chantier 5 de l'issue #242,
  série `todo/`, branche `todo/13-taskbar-previews` vers `todo/base`) : copie
  réduite en direct d'une fenêtre au survol de son bouton, et peek. Numéro 0199
  pris dans la réserve 0197 à 0205 de la série `todo/`.
- **Vrais sites dans le navigateur** (ADR 0210, série `todo/base`, issue #266) :
  le Navigateur est une app système avec `network.real.access` ; avec un
  serveur connecté, il ouvre les vrais sites par le proxy, cookies compris.
  Restent le proxy public et la Wayback Machine.
- **Point des notifications non lues à côté de l'horloge** (ADR 0196, PR #294,
  fusionnée sur `main` le 2026-10-31) : remplace la pastille du menu Démarrer des
  nouveautés ; ramenée dans `todo/base` par la fusion de `main`.
- **ADR** : 0001 à 0171 et 0173 à 0196 existent sur `main` (quelques numéros sautés ;
  0141 et 0172 n'ont pas servi). Repères récents : 0173 publication automatique,
  0174 annonce de nouvelle version, 0175 « Nouveau dossier » des dialogues, 0176
  dépôt template d'apps, 0177 barre de titre des fenêtres agrandies, 0178 à 0180,
  0183 et 0184 multi-moniteur, 0181 lecteur réseau, 0182 `kazopkg`, 0185 File
  Explorer, 0186 nouveautés ([`change-list.md`](../dev/change-list.md)), 0187
  invité et crédits, 0188 à 0190 Kazo OS Store ([`kazoos-store.md`](../dev/plans/kazoos-store.md)),
  0191 serveur local installable, 0192 `features.md` et exception à l'ADR 0135,
  0193 heure locale, 0194 menus de la barre des tâches, 0195 bouton
  Marche/arrêt du menu Démarrer, 0196 point des notifications non lues ; série `todo/base` : 0197 bulles de
  notification, 0201 « Changer d'utilisateur » reste grisé, 0203 packs d'icônes, 0207 modèle `kazoos-solution`, 0208 sources de confiance du Kazo OS Store, 0212 app Kazo OS Store, 0213 packs de thèmes, 0214 Kazo OS Store sans redémarrage, signature et transactions, 0215 réponses du Kazo OS Store (pas de badge, appId ambigu refusé) (les
  autres numéros jusqu'à 0211 sont réservés par ses chantiers ; 0216 à 0219 par le lot 3 : 0216 mode « Ne pas déranger », 0217 fond d'écran de l'accueil mobile, 0218 « Définir comme fond d'écran » dans le menu des images, 0219 outil de signature des auteurs d'apps) ; 0220 boutons Précédent et Suivant de la souris, série `mouse-back/base` ; 0221 toutes les ressources statiques d'une app dans son paquet et CSS isolé d'une app installée (branche `app-assets/static-web-assets`) ; 0222 traductions des apps installées, assemblages satellites (#337, branche `app-assets/satellite-assemblies`) ; 0223 redémarrer sur la nouvelle version (série `version-cache/base`) ; 0224 réessayer le démarrage après une erreur du serveur (branche `boot/retry-server-errors`) ; 0225 servir les fichiers des apps installées à chaque page (branche `installed-apps/serve-uncontrolled-page`) ; 0226 mot de passe oublié, réinitialiser depuis la connexion (branche `login/forgot-password-factory-reset`) ; 0227 la réinitialisation efface tout le navigateur (branche `login/factory-reset-erase-everything`) ; 0228 HackerOS devient Kazo OS (série `rename/base`) ; 0229 « Kazo OS » avec une espace, dépôts `Os-App-*`, redirection vers os.kazo.ca ; 0230 migration du renommage selon la version précédente ; 0231 les lecteurs réseau de l'utilisateur comptent comme ses fichiers personnels (#381, ADR dans `docs/network-drive-app-access`, code dans `network-drives/app-access`, pour l'app Webamp) ; 0232 icônes d'apps illustrées (série `icons/base`) ; 0233 le serveur émet l'accord du vrai réseau avec ses ports (série `real-network/base`, chantier 4 ; l'ADR prévue au départ pour ce numéro a été versée dans l'ADR 0219) ; 0234 styles de fenêtre inspirés de WinForms (série `os-3-1/base`, version 3.1.0) ; 0235 le vrai réseau pour les apps de discussion (WebSocket dans le SDK, TLS par le relais, ports demandés ; #395, ADR dans `docs/real-network-for-chat-apps`, code dans la série `real-network/base`, pour l'app IRC) ; 0236 numéro de build et état de la version sur l'écran de connexion (branche `login-version/build-number-and-status`) ; 0237 activer le worker d'une page plus récente, 0238 la panne d'une app reste dans sa fenêtre, 0239 démarrer sur la dernière version (branche `apps/failure-in-window-and-newer-worker`) ; 0240 page d'erreur détaillée avec les secrets masqués (branche `error-page/more-details`) ; 0241 remplacer un worker plus ancien au démarrage (PR #429, branche `service-worker/replace-older-worker-at-boot`) ; 0242 l'API .NET qu'une app installée trouve dans l'OS publié, CoreLib entière et vérification exacte des signatures (branche `apps/framework-api-for-installed-apps`) ; 0243 la page d'une app installée chargée dans une iframe est servie par le service worker publié (branche `fix/installed-app-iframe-page`, pour Kazo Word) ; 0244 garder l'ordre des fenêtres stable dans la page, un iframe ne se recharge plus quand sa fenêtre passe devant (branche `windows/stable-dom-order`) ; 0245 un fichier peut faire 128 Mio, écriture et lecture par lots de 16 Mio (branche `files/raise-max-file-size`, pour Kazo Word, version 3.3.2) ; 0246 à 0256 et 0260 à 0262 sont pris par les séries en cours (`feature/base` et d'autres) ; 0257 app du Store proposée pour un fichier, 0258 lien direct de lancement, 0259 module commun des apps Craft et 0263 fenêtres qui restent sur leur écran sont dans `main` (version 3.3.3) ; 0264 exports des apps Craft, 0265 le lien direct survit au redémarrage et 0266 nouvel accueil et nouvelle fiche du Kazo OS Store sont dans `main` (version 3.3.4) ; 0267 lecteurs cloud (série `cloud-drives/base`) ; 0268 le Store dans l'Accès rapide du menu Démarrer (série `store-quick-access/base`) ; 0269 comptes cloud (série `cloud-drives/base`). 0270 comptes cloud dans le SDK (série `cloud-drives/base`) ; 0271 canal bêta et mises à jour automatiques des apps (acceptée le 2026-11-14 par Benoit ; série `release-channels/base`, plan [`release-channels-plan.md`](../dev/plans/release-channels-plan.md)) ; 0272 à 0275 stockage (série `storage/base`) ; 0276 assistant de bienvenue (série `first-run-theme/base`) ; 0277 vérifier les API de l'OS rogné avant de publier une app (#346, série `todo-wins/base`) ; 0278 une app réseau sait si le relais du serveur Kazo marche (#418, série `todo-wins/base`) ; 0279 série `known-failures/base` ; 0280 Linq, Regex et Channels entières pour les apps installées (branche `apps/keep-regex-linq-channels-whole`) ; 0281 tests de bout en bout des apps sur l'OS rogné publié (série `trimmed-e2e/base`) ; 0282 fournisseurs de fichiers tiers et connecteurs livrés désactivables à la publication (acceptée le 2026-11-17, série `drive-providers/base`, plan [`drive-providers-plan.md`](../dev/plans/drive-providers-plan.md), aucun code avant le feu vert de Benoit) ; 0283 ajustements de l'ADR 0247, `IsInRole` et rôles `<Feature>:<rôle>` (série `feature/base`, chantier 20, PR #604, dans `main`) ; 0284 hôtes d'un fournisseur de lecteur permis par `drives.provide` et adresse de serveur tapée (acceptée le 2026-11-17, chantier `drive-providers/7-developer-kit`) ; 0285 ajustements de l'ADR 0249, section « Fonctionnalités » des Paramètres (série `feature/base`, chantier 21) ; 0286 services automatiques démarrés avant le chargement de leur code et `kazowebd` manuel (correctif #625, version 3.5.2) ; 0287 déposer des fichiers de l'explorateur dans une app (#380, série `todo-wins/base`, pas encore dans `main`) ; 0288 désactiver une Feature sans la désinstaller (série `feature/base`, chantier 23, réponses 283 B et 306 à 311 A, d'abord numérotée 0287) ; 0289 route du shell, ajustements de l'ADR 0251 (série `feature/base`, chantier 25, réponses 312 à 318, dont 317 B) ; 0290 le Terminal affiche un programme invité, ajustements de l'ADR 0252 (série `feature/base`, chantier 26, réponses 330 à 339, dont 337 : pas de bouton « Arrêter ») ; 0291 expéditeur marqué, ajustements de l'ADR 0253 (série `feature/base`, chantier 27, réponses 340 à 345, toutes A) ; 0292 identités de flux d'une Feature au relais, ajustements de l'ADR 0255 (série `feature/base`, chantier 28, réponses 350 à 359, toutes A). **Prochain numéro libre :
  0296.** 0293 icônes de types de fichier fournies par les apps (série `file-type-icons/base`, dans `main` depuis le 2026-12-10, publiée avec 3.7.0) ; 0294 fenêtres d'app sur le bureau de l'ordinateur et 0295 apps qui redémarrent pour changer d'écran ou de fenêtre (`window.screenChange: "restart"`), série `host-desktop/base`, plan [`host-desktop-plan.md`](../dev/plans/host-desktop-plan.md). Avant d'en
  prendre un, vérifier `dev/adr/` sur `main`, les PR ouvertes et toutes les
  branches distantes (une série `*/base` peut en avoir déjà fusionné un : 0287).

## Conventions de travail

Les règles de travail avec Benoit (langue, questions, issues `TODO`, noms de
branche, fusion vers `main`, numéros d'ADR, entrées de changement) sont dans la
section **IV** de [`AGENTS.md`](../../../../AGENTS.md), que Claude Code lit par
[`CLAUDE.md`](../../../../CLAUDE.md). En résumé :

- **Langue** : on répond à Benoit en français.
- **À faire** : « ajouter à la liste des choses à faire » = une issue GitHub
  avec le label `TODO` et une section « Dépendances » ; « qu'est-ce qu'il reste
  à faire » = les issues `TODO` ouvertes d'abord, puis la doc.
- **Aucun jeu sur ce repository** ([ADR 0135](../dev/adr/0135-no-game-in-this-repository.md)) :
  ni code, ni mention dans la doc, les plans, les ADR ou la mémoire.
- **Branches** : noms descriptifs (`taskbar/4-context-menus`), jamais
  `claude/project-thread-…`. Une branche d'intégration `<série>/base` par série, une branche
  `<série>/<n>-<sujet>` par chantier, PR vers la branche d'intégration. Les ADR
  d'une phase sont écrits avant son code.
- **`main`** : seul Benoit fusionne dans `main` et décide quand une branche
  d'intégration y va.
- **Questions** : on peut les noter dans un ADR, mais on les pose toujours à
  Benoit directement, avec des choix, le contexte et les implications.
- **Documentation** : écrite en français dans `doc/fr/`, traduite en anglais dans `doc/en/` (mêmes dossiers, mêmes noms de fichiers, en anglais) ; chaque changement met à jour les deux langues. Les readme à la racine : `readme.md` en anglais, `readme-fr.md` en français, chacun avec un lien vers l'autre en première ligne. `dev/` pour le
  développement de l'OS, `framework/` pour créer des apps et des sites,
  `memory/` pour ce dossier. Chaque changement met à jour la doc touchée et
  l'index [`../README.md`](../README.md) ; les docs remplacées vont dans
  `dev/old/`. Un ADR n'est jamais modifié : un nouvel ADR le remplace.
- **Barre de fusion** : build et tests locaux verts (suites E2E une à la fois),
  `build/publish-trimmed.sh` et la compatibilité du SDK
  (`Tests/fixtures/sdk-compat`) quand ils sont concernés. Les GitHub Actions
  tournent de nouveau depuis le 2026-10-24 et vérifient chaque PR vers `main`
  et `*/base` (tests en échec relancés une fois ; Playwright chaque nuit sur `main`
  si `main` a changé, un échec ouvre une issue) : [`../dev/ci-workflows.md`](../dev/ci-workflows.md).
- **SDK** : l'API publique est suivie par `PublicAPI.Shipped.txt` /
  `PublicAPI.Unshipped.txt` ; un ajout passe par `Unshipped` jusqu'à la
  publication suivante (`build/tools/ship-public-api.sh`).
- **Publier** : changer `KazoOsVersion` dans `build/Versions.props` et
  fusionner dans `main` ; le workflow `Release Kazo OS` crée le tag, la
  Release GitHub et pousse sur nuget.org ([`releases.md`](../dev/releases.md),
  ADR 0173).

## Décisions et contexte hors du code

| Note | Contenu |
| --- | --- |
| [`decisions-not-built.md`](decisions-not-built.md) | Décisions prises par Benoit en discussion et pas encore codées ni écrites ailleurs : fenêtres et barre des tâches (chantiers restants de #242), vrais sites dans le navigateur (#266 : proxy public et Wayback restants), apps tierces portées, apps hébergées par le serveur, idées tirées de daedalOS, éditeurs, stockage dans le navigateur (#537, #538, série `storage/base`). |
| Renommage (2026-11-04) | HackerOS devient Kazo OS ([ADR 0228](../dev/adr/0228-rename-to-kazoos.md), [ADR 0229](../dev/adr/0229-kazo-os-display-name-and-new-address.md), [ADR 0230](../dev/adr/0230-rename-migration-by-previous-version.md)) : série `rename/base` en cours, chantiers 2 à 8 listés dans l'ADR. Benoit renomme lui-même le dépôt en `Kazo-ca/Os`. Dépôts d'apps renommés `Os-App-*`, `Os-AppTemplate`, `Os-AppMarketPlace`. Le site passe à `os.kazo.ca` ; `hackos.kazo.ca` est redirigé par un Worker Cloudflare (PR #362), sans récupération des données. Chantiers 3 et 4 réunis (SDK 3.0.0, paquets `Kazo.Os.*`, types `Kazo*`) : l'enregistrement `HackIcon` devient `KazoSurfaceIcon`, car le composant `HackerIcon` prend le nom `KazoIcon`. Benoit (2026-11-04) : le magasin s'appelle « Kazo OS Store » (chantier 5). Les badges NuGet du readme visent `Kazo.Os.AppSdk` et `Kazo.Os.Templates`. Chantier 5 fait (branche `rename/5-system-names`) : commandes `kazopkg` et `kazobackup` (les anciens noms restent des alias qui avertissent), extensions `.kazoapp` et `.kazotheme` (les anciennes restent lues), chemins `/etc/kazoos`, `~/.config/kazoos`, `/etc/kazoweb`..., ASP.Kazo, « Kazo OS Store », Kazo Paint, section de configuration `KazoOs` et préfixe `KAZOOS_` (les anciens restent lus, `KazoOsConfigurationNames`), serveur `kazoos-server`, modèles `kazoos-*`. Portée élargie le 2026-11-04 (Benoit : « On modifie aussi ce qui est inscrit sur le disque. Plus aucune mention de HackOs. ») : les noms enregistrés sont renommés aussi, `org.kazoos.*`, `pub.kazoos`, capacités `kazoos.*`, bases `kazoos*`/`kazoweb.*` et clés de stockage, identifiants de thèmes et de sons, `--kazoos-*`, `data-kazo-menu*`, `blazor.kazo.js`, branche `kazoos-packages`, `external/KazoOs`, `IKazo*` ; les données enregistrées sous les anciens noms sont migrées par le chantier 6. Chantier 6 fait (branche `rename/6-storage-migration`, [`rename-migration.md`](../dev/rename-migration.md)) : au démarrage, avant que l'OS ouvre sa base, les bases `hackeros*`/`hackweb.*` sont copiées sous leurs nouveaux noms puis supprimées, les anciennes clés de stockage renommées, les anciens caches supprimés, les chemins système, fichiers de configuration et ids enregistrés réécrits (jamais les documents) ; la version qui a écrit les données est maintenant gardée dans `localStorage` (`kazoos.osVersion`), les sauvegardes portent `osVersion`, une sauvegarde d'avant 3.0.0 est migrée à la restauration, le serveur renomme `hackeros.db` en `kazoos.db`. Les fixtures IndexedDB restent `hackeros`. Chantier 7 fait (branche `rename/7-new-address`) : le `CNAME` de Pages (`assemble-pages.ps1`) vaut `os.kazo.ca`, l'avis « version d'origine » de `ProjectInformation` s'affiche sur `os.kazo.ca`, readmes et docs pointent vers `https://os.kazo.ca/` ; `hackos.kazo.ca` ne reste que là où il est question de l'ancienne adresse et de sa redirection. Gardés : sites simulés `.hack`, `hacker-grid`, `hackos.kazo.ca`, sel `hackeros-server-account`, secrets `HACKEROS_APP_SIGNING_KEY` et `HACK_STORE_*`. Chantier 9 (branche `rename/9-kos-short-names`, Benoit 2026-11-04) : les préfixes courts « HOS » deviennent « KOS » par un script : `.kosbak` (`.hosbak` encore proposé à la restauration), codes de diagnostic `KOSAPP*`, `KOSSDK*`, `KOSWEB*`, `KOSBG*`, `KOSCHG*`, variables CSS `--kos-*` (un fichier `.theme` en `--hos-*` est encore lu ; thèmes et réglages enregistrés réécrits par `RenamedNames`), `data-kos-*`, classes `kos-*` ; les ADR acceptés, les listes de changements publiées et les fixtures de compatibilité SDK gardent `HOS`. Liste complète : [`sdk-packages.md`](../framework/sdk-packages.md#noms-du-système-chantier-5), [noms courts](../framework/sdk-packages.md#noms-courts-chantier-9). |
| Canal bêta et mises à jour des apps (2026-11-14) | [ADR 0271](../dev/adr/0271-beta-channel-and-automatic-app-updates.md), série `release-channels/base`. Chantier 5 (branche `release-channels/5-template-workflows`) : workflows réutilisables `kazoos-ci`, `kazoos-publish-to-store`, `kazoos-publish-packages`, `kazoos-tag-release`, `kazoos-sdk-update` dans le modèle `kazoos-solution`, écrits seulement avec `--templateRepository true` (sortie = `Os-AppTemplate`) ; les apps les appellent `@v1`. Contrats pour les autres chantiers : secrets d'organisation de la GitHub App `KAZO_AUTOMATION_APP_ID` et `KAZO_AUTOMATION_APP_KEY` (chantier 6) ; `repository_dispatch` de type `kazoos-sdk-released`, charge `version` et `channel` (chantier 6) ; version avec suffixe = PR vers la branche `beta` du catalogue, branche de soumission `submit/<appId>_<version>` dans le catalogue quand l'app est là (chantier 4) ; commits de l'automate préfixés `Kazo OS SDK`, branche `kazoos-sdk/<version>` gardée comme marque. Le tag `v1` de `Os-AppTemplate` est posé par Benoit (les fils cloud ne poussent pas de tag). Chantier 6 (branche `release-channels/6-notify-app-repositories`) : le job `notify-apps` de `release.yml` attend les paquets sur nuget.org, puis `build/tools/notify-app-repositories.sh` envoie le dispatch à `build/app-repositories.txt` ; sans secrets de l'App, un avertissement seulement. Benoit crée l'App (étapes dans `dev/releases.md`). |
| Contenus orphelins (2026-11-15) | Os#537 corrigé selon l'[ADR 0273](../dev/adr/0273-short-orphan-content-retention.md) (Benoit : 1 jour, 5 minutes si l'espace est faible) : la passe de `IndexedDbFileSystemMaintenance` tourne quand le bureau s'affiche, toutes les heures, après une suppression dans la corbeille et quand l'espace devient faible ; âge = date du bloc 0. Le chantier 4 de la série `storage/base` attend ce correctif. Détails : [`browser-infrastructure.md`](../dev/browser-infrastructure.md). |
| Série `storage/base` (2026-11-15) | Chantiers 1 (contenu binaire, base v5, conversion au premier démarrage), 3 (lecture partielle, `ChunkedContentReadStream`), 4 (une seule copie des fichiers d'app, magasin `servedFiles`, base v6) et 6 (écriture en flux, `IStagedFileContent`) fusionnés ; Benoit a demandé le passage de `storage/base` dans `main` le 2026-11-15 pour l'essai bêta. Restent les chantiers 5 (adresse de fichier) et 7 (docs et version). `KazoFile.WriteAllBytesAsync` ne copie plus le tableau reçu. |
| Série `drive-providers/base` (2026-11-17) | [ADR 0282](../dev/adr/0282-third-party-drive-providers.md), [ADR 0284](../dev/adr/0284-drive-provider-hosts-and-typed-server-address.md), plan [`drive-providers-plan.md`](../dev/plans/drive-providers-plan.md). Chantier 7 (branche `drive-providers/7-developer-kit`) : suite de conformité publique, modèle `kazoos-drive-provider`, guide [`drive-providers.md`](../framework/drive-providers.md), exemple WebDAV et test partiel sur l'OS rogné (installation de la Feature, `mount` connaît le type). Benoit (2026-11-17, « 1a 2a ») : la fixture de compatibilité SDK d'un fournisseur et le parcours complet sur l'OS rogné (connexion par le formulaire, écriture, relecture contre un serveur WebDAV de test) vont au chantier 9, après le passage du SDK à 3.5.0. Chantier 9 (branche `drive-providers/9-final`) : SDK 3.5.0, fixture `Contoso.Sdk35DriveProvider` (fournisseur compilé contre 3.5.0, suite de conformité courante), parcours complet WebDAV sur l'OS rogné contre un serveur répondu par Playwright. Le chantier 8 (Os-AppMarketPlace) reste hors de cette PR. |
| Série `trimmed-e2e/base` (2026-11-17) | [ADR 0281](../dev/adr/0281-app-end-to-end-tests-on-the-trimmed-os.md). Chantier 1 : l'ADR (#597). Chantier 2 : banc commun `wasm2/KazoOs/build/app-e2e/` (`kazoos-app-e2e.mjs` démarre l'OS rogné publié `kazoos-wasm-<version>.zip`, installe l'app avec `kazopkg` ; `smoke.mjs` test court) (#599). PR `trimmed-e2e/base` → `main` ouverte le 2026-11-18 à la demande de Benoit ; il l'approuve. Reste après une version qui embarque le banc : chantier 4, les `host.mjs` d'IRC, Webamp, Word et Chess utilisent le banc quand `KAZOOS_E2E_*` est défini, et Benoit déplace le tag `v1` d'Os-AppTemplate. |
| Série `feature/base`, chantier 26 (2026-12-01) | [ADR 0252](../dev/adr/0252-terminal-shows-a-guest-program.md), [ADR 0290](../dev/adr/0290-terminal-guest-program-adjustments.md). Le Terminal référence `Os-x86.Interface`, pas encore sur nuget.org : le paquet construit depuis un commit d'Os-x86 est commité dans `wasm2/KazoOs/local-feed/` (333 B, commande dans son `README.md`). Le Terminal embarque `OsX86.Interface.dll` dans son propre paquet au lieu d'en dépendre (une dépendance en préversion fait échouer l'empaquetage, NU5104) : une version de Kazo n'attend donc pas nuget.org. Quand Os-x86 publiera le paquet, le flux local sera retiré. Le manifeste du Terminal déclare la dépendance facultative `ca.kazo.x86` et les permissions `x86.programs.launch` et `x86.vm.use`. BoxedWine doit encore passer à `KazoVtConsole` (322 A) et `KazoConsole.Terminal` (325 A), dans son dépôt. |
| Série `feature/base`, chantier 27 (2026-12-02) | [ADR 0253](../dev/adr/0253-marked-sender-on-launch-and-open.md), [ADR 0291](../dev/adr/0291-marked-sender-adjustments.md). L'expéditeur est lu dans `IAppExecutionContext.Sender` (340 A), pas seulement dans l'intent. Les apps de surface (`org.kazoos.desktop`, `org.kazoos.file-explorer`) sont listées dans `AppIntentDispatcher.SurfaceAppIds` : en ajouter une change ce que le journal dit d'elle, jamais ses permissions. Un lancement sans `Sender` devient `System:org.kazoos.system` dans `AppLifecycleOrchestrator.MarkSender` : tout nouveau chemin de lancement de l'OS doit poser son `Sender`. |
| Série `feature/base`, chantier 28 (2026-12-07) | [ADR 0255](../dev/adr/0255-relay-identities-and-decisions-of-a-feature.md), [ADR 0292](../dev/adr/0292-relay-feature-identities-adjustments.md). L'OS ne garde aucune décision d'identité (351 A) : la Feature renvoie ses règles sur `4004`, et `RealNetworkGrantReconciler` n'y touche pas. Les décisions vivent dans `SyncRecords` sous le domaine `proxy-identities`, que `SyncService` ne connaît pas et que `ProxyGrantAuthority` ne lit pas : ne jamais l'ajouter aux domaines synchronisés, un `Deny` y deviendrait un accord. Le serveur ne sait pas qu'une app est une Feature : c'est `AppNetworkGateway.IsFeature` (posé par `AppExecutionContextFactory` d'après le genre du manifeste) qui le vérifie. |
| Série `feature/base`, chantier 29 (2026-12-08) | Synchro de `main` (3.6.1) et version 3.7.0 (réponses 360 à 366) : API publique versée (1042 entrées), `changes/3.7.0.json`, les 10 lignes des Features déplacées dans « Fonctionnalités disponibles » de [`features.md`](../features.md) avec leur version (3.5.0 ou 3.7.0). La série se termine par la PR `feature/base` → `main`, que Benoit fusionne ; la publication est automatique. |
| [`known-test-failures.md`](known-test-failures.md) | Échecs de tests préexistants connus (à nommer dans une PR, pas à cacher) et astuces d'environnement récentes. |

## Environnement et pièges

Les contournements de build (NuGet, conteneur Linux, Playwright) et les tests
instables connus sont regroupés dans [`../dev/pitfalls.md`](../dev/pitfalls.md)
et [`../dev/building-and-testing.md`](../dev/building-and-testing.md).

## Notes historiques

Notes écrites pendant les premières phases ; les chemins et nombres qu'elles
citent datent de leur écriture.

| Note | Contenu |
| --- | --- |
| [`blazor-window-manager-bugs.md`](blazor-window-manager-bugs.md) | Leçons de l'ancien gestionnaire de fenêtres Blazor (appel de base oublié dans `OnAfterRenderAsync`, état de la solution v3 en août 2026). |
| [`manifest-serializer-notes.md`](manifest-serializer-notes.md) | Sérialiseur strict de `AppManifest` et fixture canonique. |
| [`p2-idb-008-filesystem-repository.md`](p2-idb-008-filesystem-repository.md) | Analyse des transactions du dépôt de fichiers IndexedDB (phase 2). |
