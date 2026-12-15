> [English version](../../en/wasm/features.md)

# Kazo OS : présentation et fonctionnalités

## En bref

Kazo OS est un **système d'exploitation complet qui s'exécute dans le
navigateur**. Il offre un bureau avec ses fenêtres, une interface mobile, un
système de fichiers persistant, des comptes utilisateurs, un terminal avec un
vrai shell et plus de 70 commandes Linux, un réseau simulé avec ses propres
sites web, et une suite d'applications de base. Il fonctionne hors ligne et
s'installe comme une application, sans rien d'autre qu'un navigateur récent.

Kazo OS est aussi une **plateforme de développement**. Son SDK public, publié
sur NuGet, permet d'écrire en C# des applications fenêtrées, des commandes du
shell, des services et des sites web qui tournent dans l'OS. Le développeur
profite de tout ce que l'OS fournit déjà (fenêtres, fichiers, réseau,
sécurité, thèmes, langues, mobile) et se concentre sur son application.

Kazo OS est écrit en C# avec Blazor WebAssembly (.NET 10). La version
actuelle est la **2.2.2**. Essayez-le sur <https://os.kazo.ca/>.

## Le but de l'écosystème

L'écosystème Kazo OS veut qu'un développeur **écrive son application une
seule fois, en C#, et qu'elle tourne partout où Kazo OS tourne** : en ligne,
hors ligne, sur son propre serveur ou intégrée dans un autre produit. L'OS
fournit l'environnement complet (bureau, mobile, fichiers, terminal, réseau,
comptes), et l'application se distribue ensuite par le **Kazo OS Store**, le
magasin d'applications de Kazo OS.

L'écosystème se compose de :

- **Kazo OS**, l'OS lui-même (ce dépôt) ;
- **le SDK Kazo OS**, les paquets NuGet `Kazo.Os.*` qui permettent de
  construire sur l'OS depuis un autre dépôt ;
- **le dépôt modèle** [Os-AppTemplate](https://github.com/Kazo-ca/Os-AppTemplate),
  point de départ d'une nouvelle application ;
- **le catalogue** [Os-AppMarketPlace](https://github.com/Kazo-ca/Os-AppMarketPlace),
  la liste relue des applications que le Kazo OS Store propose (en cours de
  développement) ;
- **les applications** elles-mêmes, chacune dans son propre dépôt.

## Pourquoi développer pour ou avec Kazo OS

- **Une API familière.** L'API fichier ressemble à `System.IO` (`KazoFile`,
  `KazoDirectory`, `KazoPath`…) et une application se décrit par une simple
  classe C# (`[AppManifest]`). Un développeur .NET est à l'aise tout de suite.
- **Tout est déjà fourni.** Fenêtres, menus contextuels, dialogues de
  fichiers, presse-papiers, notifications, thèmes, traduction anglais et
  français, accessibilité, clavier virtuel, interface mobile : l'application
  les reçoit sans rien coder.
- **Aucun serveur à maintenir.** L'OS et ses applications tournent entièrement
  dans le navigateur de l'utilisateur, y compris hors ligne. Un serveur
  optionnel ajoute la synchronisation et l'accès au vrai réseau quand on le
  veut.
- **Sécurité par conception.** Chaque application déclare les capacités dont
  elle a besoin (réseau réel, fichiers d'autres utilisateurs…). Les capacités
  sensibles demandent l'accord d'un administrateur, comme sur un vrai système.
- **Un comportement de vrai Linux.** Tout est fichier : réglages dans `/etc`
  et `~/.config`, journaux dans `/var/log`, processus dans `/proc`. Une
  application s'intègre avec le shell, les permissions et les outils existants.
- **Un SDK stable et versionné.** Les paquets suivent une version unique, la
  surface publique est contrôlée à chaque build, et la compatibilité des
  applications est vérifiée par des tests.
- **Des outils de développement complets.** Modèles `dotnet new`, dépôt
  modèle, débogage dans Visual Studio, tests unitaires et de bout en bout,
  publication automatique.
- **Une distribution intégrée.** Une application s'installe depuis son dépôt
  GitHub en une commande, ou en un clic depuis le Kazo OS Store.

## Façons d'utiliser et de déployer Kazo OS

| Usage | Pour qui | Description |
| --- | --- | --- |
| **En ligne** | Tout le monde | Ouvrir <https://os.kazo.ca/>. Kazo OS s'installe comme une application (PWA) et fonctionne ensuite hors ligne. |
| **Site statique hébergé chez soi** | Organisations, enseignants | Chaque version publie une archive `kazoos-wasm-<version>.zip` dans les [GitHub Releases](https://github.com/Kazo-ca/Os/releases). Elle se dépose sur n'importe quel hébergement statique (GitHub Pages, serveur web). Voir [`github-pages-deployment.md`](dev/github-pages-deployment.md). |
| **Avec le serveur Kazo OS** | Organisations, utilisateurs avancés | Le serveur ASP.NET Core optionnel sert l'OS et ajoute les comptes synchronisés entre appareils et le relais vers le vrai réseau. Voir [`server-hosting.md`](dev/server-hosting.md). |
| **Intégré dans son propre produit** | Développeurs, entreprises | Les paquets NuGet et le modèle `dotnet new kazoos-host` permettent de composer son propre hôte avec ses propres applications. Voir [`building-on-kazoos.md`](framework/building-on-kazoos.md). |
| **Développer des applications** | Développeurs | Paquets NuGet du SDK, modèles `dotnet new`, dépôt modèle, puis installation au terminal avec `kazopkg`. Voir [`sdk-developer-guide.md`](framework/sdk-developer-guide.md). |
| **Serveur local installable** | Utilisateurs avancés | Chaque version publie le serveur Kazo OS pour Windows, Linux et macOS (`kazoos-server-<version>-<système>`) et l'image Docker `ghcr.io/kazo-ca/kazoos-server`. Il s'installe comme service sur son ordinateur ou sur une machine du réseau local, sans être exposé à internet, et l'OS en ligne s'y relie par un code d'appairage (Paramètres > Connexion au serveur > Serveur local). Voir [`installable-server.md`](dev/installable-server.md). |

## Fonctionnalités disponibles

Cette section liste ce qui est publié dans la branche `main` et en ligne.

### Bureau et fenêtres

- **Bureau** avec icônes, raccourcis et menus contextuels, comme sur un OS de
  bureau. ([`desktop.md`](dev/desktop.md))
- **Fenêtres** déplaçables, redimensionnables, agrandies ou ancrées sur les
  bords de l'écran, avec des animations sobres pour ouvrir, fermer, minimiser
  vers la barre, agrandir et ancrer, coupées par « Réduire les animations ».
  ([`window-model.md`](framework/window-model.md), [`window-animations.md`](dev/window-animations.md))
  Une fenêtre qui passe devant ne bouge pas dans la page : une app dans un
  cadre (iframe), comme Kazo Word ou le navigateur, garde sa page, aussi sur
  mobile quand on change d'app. ([ADR 0244](dev/adr/0244-stable-window-order-in-the-page.md))
- **Fenêtres qui restent sur leur écran** (version 3.3.3) : une app peut
  empêcher sa fenêtre de changer d'écran (`window.canChangeScreen: false`).
  Les apps Craft dans un iframe (Kazo Word et les suivantes) restent sur leur
  écran avec l'avertissement « problème connu, une solution est en cours » :
  changer d'écran rechargeait l'iframe et faisait perdre le document. La vraie
  solution prévue : compiler nous-mêmes une version WebAssembly de chaque app
  Craft, sans iframe. ([ADR 0263](dev/adr/0263-windows-that-stay-on-their-screen.md), [#482](https://github.com/Kazo-ca/Os/issues/482))
- **Styles de fenêtre inspirés de WinForms** (version 3.1.0) : une app choisit
  le style `Normal`, `Tool` (fermer seulement, celui des dialogues de l'OS) ou
  `None` (zone cliente seule, transparente : un clic là où l'app ne dessine rien
  atteint le bureau), et les options `ShowIcon`, `Resizable`, `MaximizeBox`,
  `MinimizeBox`, `ShowInTaskbar` et `Modal`, dans son manifeste ou pendant
  l'exécution. Elle ouvre ses propres fenêtres et dialogues modaux
  (`ShowWindowAsync`, `ShowDialogAsync`) et réduit, agrandit, déplace ou
  redimensionne sa fenêtre. ([ADR 0234](dev/adr/0234-window-styles-inspired-by-winforms.md),
  [`window-model.md`](framework/window-model.md))
- **Barre des tâches et menu Démarrer** avec les applications épinglées et les
  fenêtres ouvertes. Un clic droit sur la barre donne le menu de la fenêtre,
  « Nouvelle fenêtre », le gestionnaire des tâches, « Afficher le bureau » et
  les fenêtres en cascade ou en mosaïque. ([`taskbar-context-menus.md`](dev/taskbar-context-menus.md))
  Survoler le bouton d'une fenêtre montre un aperçu en direct ; s'y attarder
  montre la fenêtre seule (« peek »). ([`taskbar-window-previews.md`](dev/taskbar-window-previews.md))
- **Boutons Précédent et Suivant de la souris** : le bouton Précédent, Alt+←
  et le Retour du téléphone (bouton ou geste Android, glissement iOS) reculent
  dans l'app active (File Explorer, navigateur, Paramètres, Kazo OS Store) au lieu
  de faire reculer l'onglet et de quitter Kazo OS ; le bouton Suivant et Alt+→
  avancent. ([ADR 0220](dev/adr/0220-mouse-back-forward-buttons.md))
  Le menu Démarrer montre l'utilisateur connecté et son bouton Marche/arrêt :
  se déconnecter ou redémarrer. ([ADR 0195](dev/adr/0195-start-menu-power-button.md))
  Un point à côté de l'horloge signale les notifications non lues, avec leur
  nombre au survol. ([ADR 0196](dev/adr/0196-unread-notifications-dot.md))
- **Bulles de notification** : chaque notification de l'OS ou d'une app
  s'affiche quelques secondes au-dessus de la barre (en haut sur téléphone),
  puis reste dans le panneau de l'horloge. Une mise à jour prête y arrive avec
  son bouton « Redémarrer ». ([`notification-toasts.md`](dev/notification-toasts.md))
  Le mode **Ne pas déranger** (panneau de l'horloge ou Paramètres ▸ Notifications)
  coupe les bulles et les sons des notifications sans les perdre ; une lune le
  signale à côté de l'horloge. ([ADR 0216](dev/adr/0216-do-not-disturb.md))
- **Plusieurs écrans** : chaque écran supplémentaire s'ouvre dans sa propre
  fenêtre du navigateur, avec sa barre des tâches, et l'OS s'en souvient. On
  glisse une fenêtre d'un écran à l'autre. ([`screen-service.md`](dev/screen-service.md),
  [`per-screen-taskbars.md`](dev/per-screen-taskbars.md),
  [`drag-between-screens.md`](dev/drag-between-screens.md))
- **Fenêtres détachées** : une application peut afficher son contenu dans une
  vraie fenêtre séparée du navigateur. ([`detached-display-windows.md`](dev/detached-display-windows.md))
- **App sur le bureau de l'ordinateur** : une fenêtre d'app sort de l'onglet de
  Kazo OS dans une fenêtre du navigateur à elle, avec le titre et l'icône de
  l'app, ou reste toujours au-dessus des autres fenêtres (image dans l'image),
  par le menu de la fenêtre, le bouton de la barre des tâches ou
  `Ctrl+Alt+Maj+Haut`/`Bas` ; fermer la fenêtre du navigateur la ramène. Une app
  à iframe y va en redémarrant, après un avertissement, et peut aussi changer
  d'écran par le menu. Les apps y accèdent par le SDK.
  ([`host-desktop-windows.md`](dev/host-desktop-windows.md),
  [`restarting-apps.md`](dev/restarting-apps.md),
  [ADR 0294](dev/adr/0294-app-windows-on-the-host-desktop.md),
  [ADR 0295](dev/adr/0295-apps-that-restart-to-change-screen.md))

### Interface mobile

- **Écran d'accueil façon téléphone** avec pages de raccourcis, dock et tiroir
  d'applications. ([`mobile-home-screen.md`](dev/mobile-home-screen.md))
- **Applications adaptées au tactile**, dont l'explorateur de fichiers et des
  dialogues en plein écran.
- **Clavier virtuel** fourni par l'OS.

### Fichiers

- **Système de fichiers persistant** gardé dans le navigateur, avec dossiers
  personnels, permissions et propriétaires comme sous Linux. Un fichier peut
  faire jusqu'à 128 Mio (version 3.3.2). ([`project-overview.md`](dev/project-overview.md#système-de-fichiers),
  [ADR 0245](dev/adr/0245-raise-the-maximum-file-size.md))
- **Explorateur de fichiers** avec vues, recherche, glisser-déposer,
  téléversement et téléchargement. ([`file-explorer.md`](dev/file-explorer.md))
- **Explorateur amélioré** : panneau de gauche redimensionnable, bulles au
  survol, taille totale des dossiers, aperçu du contenu des dossiers, menu
  Compresser, Télécharger, Copier le chemin et Envoyer vers, glisser hors du
  navigateur pour télécharger (Chrome et Edge), lecteurs réseau rafraîchis
  tout seuls. ([ADR 0185](dev/adr/0185-file-explorer-improvements.md))
- **Archive `.zip` ouverte comme un dossier** dans l'explorateur, en lecture
  seule : un fichier ouvert est extrait dans `/tmp`, glisser hors de l'archive
  extrait. ([ADR 0185](dev/adr/0185-file-explorer-improvements.md),
  [`file-explorer.md`](dev/file-explorer.md))
- **Corbeille** avec restauration. ([`trash.md`](dev/trash.md))
- **Applications par défaut** par type de fichier, propres à chaque
  utilisateur. ([`user-file-associations.md`](dev/user-file-associations.md))
- **App du Store proposée pour un fichier** : ouvrir un fichier qu'aucune app
  installée ne prend en charge propose les apps du Store qui déclarent ce type
  (par exemple Kazo Word pour un `.docx`) dans l'Explorateur et « Ouvrir
  avec », avec « Voir dans le Store » ; le fichier s'ouvre après
  l'installation. `open` dans le terminal affiche la commande `kazopkg
  install`. ([ADR 0257](dev/adr/0257-offer-a-store-app-for-an-unsupported-file.md))
- **Recherche et catégories dans « Ouvrir avec »** : la boîte de l'Explorateur
  filtre les apps installées par nom, identifiant ou description, et par
  catégorie ; chaque ligne garde son nom et son identifiant dans sa bordure,
  sur ordinateur comme sur téléphone. ([`file-explorer.md`](dev/file-explorer.md))
- **Dossier de l'ordinateur monté comme lecteur réseau** : un vrai dossier de
  l'ordinateur apparaît dans l'OS (Chrome et Edge sur ordinateur).
  ([ADR 0181](dev/adr/0181-host-folder-mounted-as-a-network-drive.md))
- **Lecteurs réseau lisibles par les apps** : une app qui a
  `filesystem.user-home.*` lit et écrit les lecteurs réseau de l'utilisateur
  comme ses fichiers personnels, sans capacité dangereuse ; le lecteur d'un
  autre utilisateur et `/mnt` restent des fichiers du système.
  ([ADR 0231](dev/adr/0231-network-drives-count-as-personal-files.md))
- **Stockage cloud comme lecteur réseau** : l'utilisateur connecte son
  Dropbox, son OneDrive (personnel ou professionnel) ou un stockage compatible
  S3 et le retrouve dans `/mnt`, dans l'Explorateur de fichiers, Paramètres ▸
  Réseau ▸ Comptes cloud et `mount -t`. Tout se passe dans le navigateur, sans
  serveur ; il choisit entre tout son stockage et un dossier réservé à
  Kazo OS. Les apps passent par le SDK derrière `cloud-accounts.manage`.
  ([ADR 0267](dev/adr/0267-cloud-drives-as-network-drives.md),
  [ADR 0269](dev/adr/0269-cloud-tokens-stay-on-the-device.md),
  [ADR 0270](dev/adr/0270-cloud-drives-in-the-app-sdk.md),
  [`cloud-drives.md`](dev/cloud-drives.md))
- **Fournisseurs de lecteurs réseau tiers** : une fonctionnalité du Store peut ajouter
  un type de lecteur réseau (par exemple WebDAV) ; il apparaît sans redémarrage dans la
  fenêtre « Connecter un lecteur réseau », Paramètres ▸ Comptes cloud et `mount -t`,
  marqué « Fourni par <fonctionnalité> ». L'OS mène la connexion (OAuth avec PKCE ou
  formulaire), garde les jetons et les secrets scellés sur l'appareil, et ne prête au
  fournisseur que ce qui sert au lecteur ouvert. L'administrateur qui installe la
  fonctionnalité approuve `drives.provide` sur un écran qui nomme les hôtes joints. Un
  lecteur dont le fournisseur a été retiré reste grisé avec **Installer le fournisseur**.
  Dropbox, OneDrive et S3 restent livrés et peuvent être retirés à la publication
  (`KazoOsDropboxDrives`, `KazoOsOneDriveDrives`, `KazoOsS3Drives`, paquet
  `Kazo.Os.Platform.CloudDrives`) ou masqués sans republier (`KazoOs:CloudDrives:Disabled`).
  ([ADR 0282](dev/adr/0282-third-party-drive-providers.md),
  [ADR 0284](dev/adr/0284-drive-provider-hosts-and-typed-server-address.md),
  [`drive-providers.md`](framework/drive-providers.md))
- **Confidentialité et conditions d'utilisation** : `os.kazo.ca/privacy.html` et
  `terms.html`, en français et en anglais, disent ce que Kazo OS fait des
  données (rien sur un serveur de l'éditeur ; tiers listés) ; liées depuis
  l'écran de connexion et Paramètres ▸ À propos.
  ([`legal-pages.md`](dev/legal-pages.md))
- **Fichiers plus rapides et moins lourds** : le contenu est gardé en binaire au lieu
  de base64 (environ 25 % d'espace en moins, enregistrement de 52,5 Mio de 3,4 s à 1,0 s
  dans Chromium), chaque bloc de 256 Kio vérifié par son empreinte à la lecture ; l'ancien
  contenu est converti une fois au premier démarrage, derrière un écran d'attente.
  ([ADR 0272](dev/adr/0272-binary-file-content.md))
- **Gros fichiers lus et écrits par morceaux** : au-delà de 16 Mio, un fichier s'ouvre en
  flux qui ne charge que les blocs lus, et s'enregistre par lots passés au navigateur, ce
  qui réduit de moitié la mémoire prise. ([ADR 0275](dev/adr/0275-partial-read-and-file-address.md) §1, 2 et 4)
- **Une seule copie des fichiers d'une app installée** : le service worker sert les
  fichiers d'une app depuis son dossier, sans copie dans un cache ; une app de 64 Mio dont
  la version précédente est gardée prend 128 Mio au lieu de 236 Mio.
  ([ADR 0274](dev/adr/0274-single-copy-of-app-files.md))
- **Espace récupéré après une réécriture ou une suppression** : l'ancien contenu est
  effacé après 1 jour, ou après 5 minutes quand l'espace manque.
  ([ADR 0273](dev/adr/0273-short-orphan-content-retention.md))
- **Icônes des types de fichier fournies par les apps** : un fichier prend l'icône
  de l'app qui l'ouvre, ou l'icône de document qu'elle déclare (`icon` dans un
  `fileHandler`), dans l'explorateur, sur le bureau et dans les boîtes de dialogue.
  ([ADR 0293](dev/adr/0293-app-file-type-icons.md))
- **Sauvegarde et restauration** de toute la machine dans une archive
  téléchargée. ([`system-backup.md`](dev/system-backup.md))

### Terminal et shell

- **Terminal** complet, avec couleurs et copier-coller.
  ([`terminal-emulator.md`](dev/terminal-emulator.md))
- **Shell POSIX** : variables, tuyaux, redirections, scripts, conditions et
  boucles. ([`shell-interpreter.md`](dev/shell-interpreter.md))
- **Plus de 70 commandes Linux** : `ls`, `cp`, `grep`, `nano`, `sudo`, `ps`,
  `top`, `systemctl`, `zip`, `curl`, `ping`, `nmap` et bien d'autres.
  ([`linux-commands.md`](dev/linux-commands.md))

### Applications de base

- **Éditeur de texte** et **éditeur de code** avec coloration syntaxique.
  ([`text-editor.md`](dev/text-editor.md), [`code-editor.md`](dev/code-editor.md))
- **Navigateur web** pour les sites du réseau simulé et, avec un serveur
  Kazo OS connecté, les vrais sites par son proxy (cookies et connexion aux
  comptes compris) ; une icône de la barre d'adresse dit d'où vient la page.
  ([`browser-html-rendering.md`](dev/browser-html-rendering.md), [ADR 0210](dev/adr/0210-browser-real-sites-through-the-proxy.md))
- **Paramètres** : comptes, apparence, écrans, langue, accessibilité, système.
  ([`settings-app.md`](dev/settings-app.md))
- **Gestionnaire des tâches** et moniteur système (processus, mémoire,
  processeur). ([`task-manager.md`](dev/task-manager.md))
- **KazoPaint** (dessin), **Calculatrice**, **Éditeur de thèmes**,
  **Visionneuse d'icônes**, **Journal des erreurs**, **Diagnostic** et
  **Gestionnaire de serveur web**. ([`kazo-paint.md`](dev/kazo-paint.md),
  [`theme-editor.md`](dev/theme-editor.md))

### Réseau et web

- **Réseau simulé** avec noms de domaine, ports, `ping` et HTTP.
  ([`sdk-network.md`](framework/sdk-network.md))
- **Sites web internes** en `.hack`, servis depuis l'OS : sites statiques,
  sites ASP.Kazo (contrôleurs, vues Razor) et sites Blazor.
  ([`static-sites.md`](dev/static-sites.md),
  [`asp-kazo-developer-guide.md`](framework/asp-kazo-developer-guide.md),
  [`blazor-sites.md`](framework/blazor-sites.md))
- **Accès au vrai réseau** par le serveur optionnel, pour les applications
  autorisées. ([`server-network-relay.md`](dev/server-network-relay.md))
- **Vrai réseau pour les apps de discussion** : `KazoClientWebSocket` joint un
  vrai serveur WebSocket par le navigateur, sans serveur Kazo OS ; par le
  relais, TLS vers la cible (`KazoTcpConnectOptions { UseTls = true }`,
  certificat vérifié par le serveur) et ports déclarés par l'app dans son
  manifeste, approuvés dans l'OS puis émis par le serveur, sauf `BlockedPorts`.
  ([`server-network-relay.md`](dev/server-network-relay.md),
  [ADR 0235](dev/adr/0235-real-network-for-chat-apps.md),
  [ADR 0233](dev/adr/0233-server-issued-real-network-grants.md))
- **Serveur local installable** : le serveur Kazo OS s'installe comme service
  (Windows, Linux, macOS, Docker) sur son ordinateur ou sur une machine du
  réseau local en HTTPS, et l'OS, même en ligne sur GitHub Pages, s'y relie
  par un code d'appairage. ([`installable-server.md`](dev/installable-server.md),
  [ADR 0191](dev/adr/0191-installable-local-server.md))

### Comptes et sécurité

- **Plusieurs comptes** avec mot de passe, administrateurs et `sudo`. Un
  administrateur ajoute et retire des utilisateurs.
  ([ADR 0169](dev/adr/0169-administrator-adds-and-removes-users.md))
- **Démarrer en invité** : essayer l'OS sans créer de compte, puis
  « Créer mon compte » en gardant ou non les fichiers de l'invité ; crédits
  sur l'écran de connexion. ([`guest-account.md`](dev/guest-account.md),
  [ADR 0187](dev/adr/0187-guest-start-and-sign-in-credits.md))
- **Clés d'accès (passkeys)** : connexion par empreinte, visage, NIP de
  l'appareil ou clé de sécurité. ([`passkeys.md`](dev/passkeys.md))
- **Mot de passe oublié** : depuis l'écran de connexion, effacer la machine
  et recommencer, après confirmation ; désactivable au déploiement. Toute
  réinitialisation efface tout ce que l'OS garde dans le navigateur.
  ([`sign-in-factory-reset.md`](dev/sign-in-factory-reset.md),
  [ADR 0226](dev/adr/0226-forgot-password-factory-reset.md),
  [ADR 0227](dev/adr/0227-factory-reset-erases-everything.md))
- **Capacités des applications** et approbation des capacités sensibles par un
  administrateur. ([`capabilities.md`](framework/capabilities.md),
  [`dangerous-capability-approval.md`](dev/dangerous-capability-approval.md))
- **Réglages sensibles** protégés et chiffrés.
  ([`sensitive-settings.md`](dev/sensitive-settings.md))
- **Synchronisation entre appareils** quand l'OS est connecté au serveur
  optionnel. ([`synchronization.md`](dev/synchronization.md))

### Système

- **Processus** avec priorités, limites et signaux ; les commandes tournent
  dans des Web Workers pour ne pas bloquer l'interface.
  ([`worker-processes.md`](dev/worker-processes.md),
  [`process-limits.md`](dev/process-limits.md))
- **Mesure du processeur et de la mémoire** par processus, et OOM killer quand
  la mémoire manque. ([`resource-accounting.md`](dev/resource-accounting.md),
  [`oom-killer.md`](dev/oom-killer.md))
- **Fenêtres qui ne répondent plus** détectées, avec l'offre de les fermer.
- **Une app qui plante reste dans sa fenêtre** : la fenêtre affiche « « App » a
  rencontré un problème » avec l'erreur, *Réessayer* et *Fermer l'application* ;
  le reste de l'OS continue.
  ([ADR 0238](dev/adr/0238-an-app-failure-stays-in-its-window.md))
  ([`process-priority-and-unresponsive-windows.md`](dev/process-priority-and-unresponsive-windows.md))
- **Page d'erreur détaillée** : l'app et la méthode en cause, l'exception, son
  message, la pile repliable, « Copier les détails » et « Recharger », avec
  mots de passe et jetons masqués.
  ([ADR 0240](dev/adr/0240-detailed-error-page.md))
- **`/proc` et `/dev`** virtuels, journaux dans `/var/log`.
  ([`virtual-proc-and-dev.md`](dev/virtual-proc-and-dev.md),
  [`logging.md`](dev/logging.md))
- **Annonce des nouvelles versions** : une session ouverte apprend qu'une
  nouvelle version est disponible ; elle se télécharge en arrière-plan et
  « Redémarrer pour mettre à jour » l'ouvre dans tous les onglets.
  ([ADR 0174](dev/adr/0174-announce-a-new-version-to-open-sessions.md),
  [ADR 0223](dev/adr/0223-restart-onto-the-new-version.md))
- **Aperçu de partage** : un lien vers `os.kazo.ca` partagé sur Facebook,
  LinkedIn ou X montre l'image de Kazo OS, son titre et sa description.
  ([`github-pages-deployment.md`](dev/github-pages-deployment.md#aperçu-de-partage-facebook-linkedin-x))
- **Numéro de build et état de la version sur l'écran de connexion** : à côté
  de « Kazo OS 3.3.3 », le numéro de build (nombre de commits, le même pour le
  site, la Release et le serveur) et une pastille « À jour », « Obsolète : … »
  ou « État inconnu (hors ligne) », vérifiée dès le démarrage.
  ([ADR 0236](dev/adr/0236-build-number-and-version-status-at-sign-in.md))
- **Toujours sur la dernière version** : quand une nouvelle version est
  déployée, Kazo OS affiche « Mise à jour de Kazo OS » au démarrage et redémarre
  dessus ; une app ne s'ouvre pas sur une copie obsolète (une boîte « Mise à
  jour requise » propose le redémarrage) ; une app installée trouve ses fichiers
  juste après un déploiement, même après Ctrl+F5 ; un Ctrl+F5 remplace aussi
  le service worker d'une ancienne version, et le F5 suivant reste sur la
  dernière.
  ([ADR 0237](dev/adr/0237-activate-the-worker-of-a-newer-page.md),
  [ADR 0239](dev/adr/0239-start-on-the-latest-version.md),
  [ADR 0241](dev/adr/0241-replace-an-older-worker-at-boot.md))
- **Nouveautés depuis la dernière visite** : la page Paramètres ▸ Nouveautés liste
  les changements par version avec un badge **Nouveau** ; une notification après la
  connexion signale ce qui n'a pas été vu.
  La même liste écrit les notes de la GitHub Release, des paquets NuGet et
  [`CHANGELOG-fr.md`](../../../CHANGELOG-fr.md).
  ([`change-list.md`](dev/change-list.md), [ADR 0186](dev/adr/0186-whats-new-change-list.md))

### Personnalisation

- **Icônes d'apps illustrées** : les apps système ont des icônes en couleur
  qui montrent ce que fait chaque app, et le menu Démarrer, le bureau et
  l'explorateur affichent l'icône propre de chaque app, y compris installée.
  ([ADR 0232](dev/adr/0232-illustrated-app-icons-everywhere.md))
- **Assistant de bienvenue** : à la première connexion, l'utilisateur choisit
  sa langue, son thème, son fond d'écran et son fuseau horaire avant le
  bureau ; chaque choix s'applique tout de suite et l'assistant peut être
  passé. ([`welcome-wizard.md`](dev/welcome-wizard.md),
  [ADR 0276](dev/adr/0276-welcome-wizard-at-first-sign-in.md))
- **Thèmes** de l'OS, et éditeur pour créer les siens.
  ([`theme-files.md`](framework/theme-files.md))
- **Fonds d'écran en image** : une image PNG, JPEG ou WebP (4 livrées avec
  l'OS, les siennes ou celles d'un dossier partagé), pour tous les écrans ou
  un écran à la fois, et une image à part pour l'écran d'accueil mobile, dans
  Paramètres ▸ Apparence ; « Définir comme fond d'écran » dans le menu d'une
  image change celle du bureau.
  ([ADR 0202](dev/adr/0202-desktop-wallpaper-images.md), [ADR 0217](dev/adr/0217-mobile-home-wallpaper.md), [ADR 0218](dev/adr/0218-set-as-wallpaper-file-menu.md), [`wallpapers.md`](dev/wallpapers.md))
- **Anglais et français**, la langue suit la locale de l'utilisateur.
  ([`localization.md`](framework/localization.md))
- **Accessibilité** : préférences d'affichage et d'animation, navigation au
  clavier. ([`accessibility.md`](dev/accessibility.md))
- **Heure locale et fuseau horaire** : l'horloge, `date`, `ls -l` et les apps
  affichent l'heure dans le fuseau de l'utilisateur, automatique ou choisi dans
  Paramètres ▸ Date et heure. ([`time-zone.md`](framework/time-zone.md))
- **Thèmes de curseurs** : pointeur de tout l'OS en images PNG, Système,
  Kazo OS Néon, Gothique Pourpre ou vos propres thèmes, choisi dans
  Paramètres ▸ Apparence ▸ Curseurs. ([`cursor-themes.md`](framework/cursor-themes.md))
- **Packs d'icônes** : des images PNG remplacent les icônes des applications,
  des dossiers et des fichiers partout dans l'OS, choisies dans Paramètres ▸
  Apparence ; pack d'exemple « Néon » fourni. ([`icon-packs.md`](dev/icon-packs.md),
  [ADR 0203](dev/adr/0203-icon-packs.md))
- **Sons du système** : notifications, avertissements, erreurs, ouverture et
  fermeture de session. Deux jeux intégrés (Kazo OS et Doux), ses propres jeux
  en OGG ou MP3, volume et coupure dans Paramètres ▸ Sons.
  ([`system-sounds.md`](dev/system-sounds.md), [ADR 0204](dev/adr/0204-os-event-sounds.md))

### Pour les développeurs

- **SDK public sur NuGet** (`Kazo.Os.*`, version 2.2.2) : API fichier,
  fenêtres, terminal, réseau, tâches de fond, presse-papiers, dialogues,
  composants Blazor. ([`sdk-reference.md`](framework/sdk-reference.md),
  [`sdk-packages.md`](framework/sdk-packages.md))
- **Module commun des apps Craft** (version 3.3.3) : `Kazo.Os.AppSdk.Craft`,
  livré et servi par l'OS, réunit le cadre de l'iframe (proxy, sélecteur de
  fichiers, raccourcis, réglages par utilisateur) et la logique des documents
  des apps Craft (Kazo Word, Kazo Spreadsheets…), écrits une fois au lieu d'une
  copie par app. ([ADR 0259](dev/adr/0259-shared-craft-app-host-module.md),
  [`craft-apps.md`](framework/craft-apps.md))
- **Exports des apps Craft dans Kazo OS** (version 3.3.4) : les exports d'une
  app Craft (Exporter, Imprimer en PDF, OCR… de Kazo Pdf) passent par le
  dialogue d'enregistrement de l'OS au lieu des téléchargements du navigateur,
  et s'enregistrent comme copies.
  ([ADR 0264](dev/adr/0264-craft-app-exports-reach-the-window.md))
- **Modèles `dotnet new`** pour une application fenêtrée, une commande, un
  service, un site, un hôte complet ou un dépôt d'application entier, visibles
  dans Visual Studio et Rider.
  ([`sdk-developer-guide.md`](framework/sdk-developer-guide.md))
- **Publication d'une application sur sa branche `kazoos-packages`** : le
  workflow `publish-packages.yml` du modèle publie le paquet, non signé ; les
  applications sont signées seulement dans le dépôt du Kazo OS Store.
  ([ADR 0219](dev/adr/0219-app-authors-signing-tool.md),
  [`app-repository.md`](framework/app-repository.md))
- **Installation d'une application depuis son dépôt GitHub** avec la commande
  `kazopkg`. ([ADR 0182](dev/adr/0182-install-apps-from-github.md),
  [`app-installation.md`](dev/app-installation.md)) Ses images, scripts et Web
  Workers sont servis à la même adresse que pour une application compilée dans
  l'OS : une application qui enveloppe un projet JavaScript marche une fois
  installée, aussi après un Ctrl+F5 ou une installation faite dans un autre onglet.
  ([ADR 0206](dev/adr/0206-serve-installed-app-assets.md),
  [ADR 0225](dev/adr/0225-serve-installed-app-files-to-every-page.md)) Son paquet
  contient toutes ses ressources statiques (scripts collocalisés compris) et
  l'OS charge son CSS isolé : installée, elle a la même apparence que compilée
  dans l'OS. ([ADR 0221](dev/adr/0221-pack-all-static-web-assets-of-an-app.md))
  Ses traductions (assemblages satellites des `.resx` par culture) sont dans son
  paquet et chargées par l'OS : installée, elle parle français comme compilée
  dans l'OS. ([ADR 0222](dev/adr/0222-installed-app-satellite-assemblies.md))
  Elle trouve toute la bibliothèque de base de .NET (`System.Private.CoreLib`
  n'est pas élaguée), et l'installation refuse avec la méthode exacte une app
  qui appelle une méthode que l'OS publié n'a pas, au lieu de la laisser
  planter. ([ADR 0242](dev/adr/0242-framework-api-for-installed-apps.md))
  LINQ, les expressions régulières et les canaux (`System.Linq`,
  `System.Text.RegularExpressions`, `System.Threading.Channels`) sont aussi
  entiers. ([ADR 0280](dev/adr/0280-keep-linq-regex-channels-whole.md))
  Elle peut afficher ses propres pages HTML dans une iframe, avec des paramètres
  dans l'adresse, aussi une fois l'OS publié et hors ligne.
  ([ADR 0243](dev/adr/0243-serve-installed-app-pages.md))
- **Sources de confiance et installation pour soi** : une application d'une
  source de confiance s'installe pour soi sans administrateur ; une source non
  fiable, une application de la liste noire ou une installation pour tous
  passent par une validation en deux étapes (connexion d'un administrateur puis
  fenêtre qui montre l'application, sa source et ses capacités). Sources et
  liste noire dans Paramètres ▸ Sources et liste noire et `kazopkg sources` /
  `kazopkg policy`. Les applications du Kazo OS Store officiel sont signées par le
  catalogue et vérifiées par l'OS : un paquet non signé ou modifié est refusé.
  ([ADR 0189](dev/adr/0189-app-sources-trust-and-per-user-install.md),
  [ADR 0208](dev/adr/0208-hack-store-sources-trust-build.md),
  [ADR 0214](dev/adr/0214-hack-store-hot-add-signing-transactions.md))
- **Kazo OS Store** : le magasin d'applications de Kazo OS, dans l'Accès rapide
  du menu Démarrer ([ADR 0268](dev/adr/0268-store-in-start-menu-quick-access.md)),
  sur le bureau et le mobile. Accueil par catégories,
  recherche, fiche (captures, description, taille, licence, capacités,
  confiance), installation pour soi ou pour tous, ouverture, mise à jour,
  désinstallation, onglet Installées et « Redémarrer pour terminer ». Il
  vérifie les mises à jour à l'ouverture de session puis toutes les 6 heures,
  et le signale par une notification ; `kazopkg install <appId>` lit les mêmes
  catalogues et demande de choisir quand plusieurs listent l'app. Depuis la
  version 3.3.4 : app « à la une », grille filtrée par catégorie, bouton
  « Installer » sur les cartes, visionneuse de captures, fiche avec une barre
  qui reste en haut et les capacités en langage clair, progression
  d'installation, et sur le téléphone des onglets en bas et des cibles
  tactiles de 44 px ([ADR 0266](dev/adr/0266-store-ux-refresh.md)).
  ([ADR 0188](dev/adr/0188-hack-store-and-app-catalog.md),
  [ADR 0212](dev/adr/0212-hack-store-app-build.md),
  [ADR 0215](dev/adr/0215-hack-store-answers-notification-and-ambiguous-app-id.md))
- **Lancer une app par un lien direct** (version 3.3.3) : le lien
  `https://os.kazo.ca/?autolaunch=<appId>` démarre Kazo OS en invité s'il n'y
  a aucun compte, installe l'app depuis le catalogue officiel signé et la
  lance ; avec un compte, il ouvre le Store à la page de l'app. Le lien survit
  au redémarrage pour une mise à jour (version 3.3.4, [ADR 0265](dev/adr/0265-direct-link-survives-update-restart.md)).
  ([ADR 0258](dev/adr/0258-direct-app-launch-link.md), [`app-launch-link.md`](dev/app-launch-link.md))
- **Installations sans redémarrage et sûres** : une application installée ou
  mise à jour s'ouvre tout de suite si elle n'était pas déjà chargée. Les
  paquets d'une source qui a une clé sont signés et vérifiés, l'installation
  est transactionnelle (rien de cassé après une coupure, `kazopkg repair`),
  la version précédente est gardée pour « Revenir à » (`kazopkg rollback`) et
  les données de l'application sont sauvegardées avant sa première ouverture
  dans une nouvelle version. ([ADR 0214](dev/adr/0214-hack-store-hot-add-signing-transactions.md))
- **Packs de thèmes** : l'onglet Thèmes du Kazo OS Store installe des packs
  `.kazotheme` (thèmes, fonds d'écran, icônes, sons et curseurs), pour soi sans
  administrateur ou pour tous avec la validation en deux étapes. Un pack ne
  contient aucun code (pas de SVG, aucune adresse distante, tailles limitées)
  et ses parties apparaissent dans Paramètres ▸ Apparence.
  ([ADR 0190](dev/adr/0190-theme-packs.md),
  [ADR 0213](dev/adr/0213-theme-packs-build.md))
- **Modèle de dépôt d'application `kazoos-solution`** : application, hôte
  et tests prêts à lancer, sous-module de l'OS pour le débogage dans ses
  sources, paquets NuGet en production, CI et soumission au catalogue du Kazo
  Store par un tag. ([ADR 0176](dev/adr/0176-app-repository-template.md),
  [ADR 0207](dev/adr/0207-solution-template-implementation.md),
  [`app-repository.md`](framework/app-repository.md))
- **Versions publiées automatiquement** : GitHub Release, paquets NuGet et
  archive de l'OS à chaque nouvelle version. ([`releases.md`](dev/releases.md))
- **Tests navigateur chaque nuit** : les suites Playwright tournent la nuit sur
  `main` quand il a changé ; un échec ouvre une issue.
  ([`ci-workflows.md`](dev/ci-workflows.md#tests-navigateur-chaque-nuit))
- **Fonctionnalités installables (type « Feature »)** : une fonctionnalité facultative de l'OS installée pour toute la machine par un administrateur, avec ses points d'entrée enfants. ([ADR 0260](dev/adr/0260-feature-app-type.md), [`app-installation.md`](dev/app-installation.md#fonctionnalités-adr-0260))
- **Bibliothèques d'app et versions partagées** : un paquet emporte les bibliothèques de l'app, et une bibliothèque partagée (`KazoOsSharedLibrary`) est chargée une seule fois, dans sa version compatible la plus récente. ([ADR 0261](dev/adr/0261-app-libraries-and-shared-versions.md), [ADR 0256](dev/adr/0256-app-libraries-implementation-adjustments.md))
- **Services des Features** : une app demande une interface qu'une Feature fournit, avec `KazoFeatures.GetServiceAsync<T>()`, sans dépendance dans son binaire. Un service automatique d'une Feature démarre à la connexion, avant tout lancement d'un autre enfant, et un enfant règle le démarrage des services de sa Feature (version 3.5.2). ([ADR 0262](dev/adr/0262-feature-service-registry-and-async-resolution.md), [ADR 0286](dev/adr/0286-lazy-services-start-and-manual-kazowebd.md), [`feature-services.md`](framework/feature-services.md))
- **Fournisseurs de lecteurs réseau et accès web direct** (version 3.5.0) : une Feature déclare un type de lecteur et dérive `KazoDriveProvider` ; le modèle `dotnet new kazoos-drive-provider`, la suite de conformité publique `KazoDriveProviderTests` (paquet `Kazo.Os.AppSdk.Testing`) et l'exemple WebDAV par formulaire montrent comment. `KazoDirectHttpClient` envoie des requêtes au web directement depuis le navigateur, sans le serveur Kazo, vers les hôtes déclarés (`network.direct.access`, `directNetworkHosts`). ([ADR 0282](dev/adr/0282-third-party-drive-providers.md), [ADR 0284](dev/adr/0284-drive-provider-hosts-and-typed-server-address.md), [`drive-providers.md`](framework/drive-providers.md))

### Fonctionnalités installables (Features)

Les points d'extension que l'OS offre aux Features (lot 1 de la série
`feature/base`, ADR 0246 à 0256 et 0260 à 0262) ; Os-x86 et BoxedWine s'en
servent. Une ligne par ADR, avec la version de Kazo OS qui l'a livrée.

| Fonctionnalité | Description | ADR | Version |
| --- | --- | --- | --- |
| Permissions déclarées par une Feature | Une Feature déclare ses propres permissions, dangereuses comprises ; elles suivent les règles du catalogue de l'OS et ne sont jamais accordées en silence. Code livré par le chantier `feature/17` (`ProvidedCapabilities`, préfixe réservé, catalogue des capacités `ICapabilityCatalog`, semeur qui n'accorde que le connu et permissions sujet dangereuses, issue #432, `Covers`, `Caller.Require`, fenêtre sécurisée même depuis le terminal ; [`capabilities.md`](framework/capabilities.md#permissions-déclarées-par-une-feature-adr-0246)). | [0246](dev/adr/0246-provider-declared-permissions.md) | 3.5.0 |
| Rôles déclarés par une Feature | Une Feature déclare des rôles qu'un administrateur attribue ; chaque opération sensible passe par l'authentification de l'OS. Code livré par le chantier `feature/20` (`FeatureDefinition.Roles`, `RequiresRole`, `/etc/kazoos/roles.config`, rôles implicites des administrateurs, point d'entrée absent et code 126 sans le rôle, colonne des rôles dans Paramètres ▸ Utilisateurs, `kazorole`, `KazoFeatureAuthentication` et billets liés à l'opération, entrées `feature.*` et `role.*` d'`auth.log` ; `KazoUser.Current.IsInRole("x86:vm-manager")` et rôle de l'OS `admin`, ajustés par l'[ADR 0283](dev/adr/0283-feature-roles-isinrole-adjustments.md) ; [`system-administration.md`](framework/system-administration.md#rôles-des-features-adr-0247-ajustée-par-ladr-0283)). | [0247](dev/adr/0247-feature-declared-roles.md), [0283](dev/adr/0283-feature-roles-isinrole-adjustments.md) | 3.5.0 |
| Résolution des dépendances | Le Store et `kazopkg` installent les dépendances déclarées dans le manifeste, avec un seul consentement ; retirer un paquet avertit et désactive les apps dépendantes. Code livré par le chantier `feature/18` (plan `BuildPlanAsync`, transaction sur le plan, `dependency-unresolved` et `dependency-conflict`, `kazopkg --yes`, plan dans la fenêtre de validation avec les permissions des Features, dépendances sur la fiche du Store, `KazoApps.RequestInstallAsync`, `dependencies` de `catalog.json` ; [`app-installation.md`](dev/app-installation.md#dépendances-entre-paquets-adr-0248)). | [0248](dev/adr/0248-store-and-kazopkg-dependency-resolution.md) | 3.5.0 |
| Section « Fonctionnalités » des Paramètres | Paramètres liste les Features installées et affiche les pages qu'elles fournissent, selon le rôle de l'usager. Code livré par le chantier `feature/21` (groupe « Fonctionnalités » et page « Fonctionnalités installées », point d'entrée `SettingsPage`, `KazoSettingsPageBase`, page dans son propre processus sous Paramètres, `KazoApps.ShowSettingsPageAsync` ; [`feature-settings-pages.md`](framework/feature-settings-pages.md)). Désactiver une Feature ne la désinstalle plus : un administrateur l'arrête et la cache pour toute la machine, avec ses enfants et les apps qui en dépendent, par Paramètres ou `sudo kazopkg disable`, puis la réactive (chantier `feature/23`). | [0249](dev/adr/0249-settings-features-section.md), [0285](dev/adr/0285-settings-features-section-adjustments.md), [0288](dev/adr/0288-disable-a-feature-without-uninstalling-it.md) | 3.7.0 |
| Persistance et éviction du stockage | L'OS demande au navigateur de ne pas effacer son stockage, affiche le quota et avertit quand le navigateur a tout de même effacé des données. Code livré par le chantier `feature/19` (`KazoStorage`, `persist()` une fois par origine, détection d'éviction avant l'ouverture des bases, témoins des Features, Paramètres ▸ Système ▸ Stockage, `df` ; [`system-administration.md`](framework/system-administration.md#stockage-du-navigateur-kazostorage-adr-0250)). | [0250](dev/adr/0250-storage-persistence-and-eviction.md) | 3.5.0 |
| Route du shell vers les apps à capacité d'exécution | `./programme.exe` au terminal est typé par le détecteur de format d'une Feature puis confié à l'app qui déclare `execute` pour ce type MIME, sans bit d'exécution ni lecture comme script. Code livré par le chantier `feature/25` (`FormatDetectors`, `KazoProgram`, `KazoShellOptions.ProgramHost`, app par défaut d'`execute`, scripts du shell protégés ; [`programs.md`](framework/programs.md)). | [0251](dev/adr/0251-shell-route-to-execute-capable-apps.md), [0289](dev/adr/0289-shell-route-adjustments.md) | 3.7.0 |
| Le Terminal affiche un programme invité | Un programme console d'une Feature (shell Linux, programme DOS texte) s'affiche dans le Terminal de Kazo : couleurs par cellule, touches de fonction, Ctrl+C au programme. Code livré par le chantier `feature/26` : mode flux de la session plein écran, `KazoVtConsole`, F1 à F12, Insert et accord Échap, Ctrl+Pause, `./programme.exe` console lancé dans l'onglet par Os-x86, onglets de session Os-x86 ([`terminal-api.md`](framework/terminal-api.md)). | [0252](dev/adr/0252-terminal-shows-a-guest-program.md), [0290](dev/adr/0290-terminal-guest-program-adjustments.md) | 3.7.0 (OS publié : 3.8.0, [#678](https://github.com/Kazo-ca/Os/issues/678)) |
| Expéditeur marqué | Une app lancée ou un fichier ouvert par une autre app connaît l'expéditeur, marqué par l'OS, pour son journal. Code livré par le chantier `feature/27` : `IAppExecutionContext.Sender` à chaque lancement, `AppIntentDelivery.Sender`, sortes `App`, `Shell`, `Desktop`, `Notification` et `System`, ligne `apps: launched` de `/var/log/syslog`, `sender-kind` dans le journal de l'usager ([`app-intents.md`](framework/app-intents.md)). | [0253](dev/adr/0253-marked-sender-on-launch-and-open.md), [0291](dev/adr/0291-marked-sender-adjustments.md) | 3.7.0 |
| Événements par usager | Un journal d'événements par usager (permission accordée, mise à jour, conflit résolu), visible par l'usager et les administrateurs. Code livré par le chantier `feature/22` (`/var/log/users/<id>/events.log` en `0600` dans un dossier `0711`, `KazoEvents.Write` et `ReadAsync` avec la capacité normale `events.write`, sujet par événement, événements écrits par l'OS pour une permission accordée ou refusée, un rôle, une app installée pour soi et un conflit de synchronisation et une opération de Feature authentifiée (`AuthenticateAsync(opération, portée, sujet)`), débit limité comme journald, journal supprimé avec le compte, `KazoUserAccounts.ReadEventsAsync` pour un administrateur (une authentification par processus, `events.read-other` dans `auth.log`), onglet « Mes événements » de l'Error Log Viewer avec un sélecteur d'usager pour un administrateur ; [`app-log-files.md`](framework/app-log-files.md#événements-dusager-adr-0254)). | [0254](dev/adr/0254-per-user-events.md) | 3.7.0 |
| Relais : identités et décisions d'une Feature | Le relais du serveur accepte d'une Feature une identité par flux, une décision et des limites, et journalise par identité. Code livré par le chantier `feature/28` : `KazoTcpConnectOptions.FlowIdentity`, `KazoRelayIdentities.DecideAsync` et `RevokeAsync`, refus `4003`/`4004` (`RelayIdentityDenied`, `RelayIdentityUndecided`), UDP 53 et IPv6 refusés, limites par identité, `KazoRelayAudit.ReadAsync` et `GET /api/proxy/audit` ([`server-network-relay.md`](dev/server-network-relay.md#identités-de-flux-dune-feature-adr-0255-adr-0292)). | [0255](dev/adr/0255-relay-identities-and-decisions-of-a-feature.md), [0292](dev/adr/0292-relay-feature-identities-adjustments.md) | 3.7.0 |

## En cours de développement

Cette section liste les fonctionnalités prévues, avec leur décision
d'architecture (ADR) et leur issue de suivi. Quand une ADR n'est pas encore
dans `main`, le lien mène à sa PR.

### Bureau, fenêtres et fichiers

| Fonctionnalité | Description | ADR | Issue |
| --- | --- | --- | --- |
| Changer d'utilisateur | Ouvrir une autre session sans fermer la première. Reste grisé dans le menu Marche/arrêt par choix de Benoit : une session à la fois, Se déconnecter pour changer de compte. | [0195](dev/adr/0195-start-menu-power-button.md), [0201](dev/adr/0201-switch-user-stays-greyed.md) | [#290](https://github.com/Kazo-ca/Os/issues/290) |
| Adresse de fichier servie à la demande | Une app reçoit une adresse pour lire un gros fichier (audio, vidéo) sans le copier en mémoire, avec lecture partielle pour avancer dans un morceau. Série `storage/base` ; la lecture partielle est faite (chantier 3), l'adresse reste à faire. | [0275](dev/adr/0275-partial-read-and-file-address.md) | [#379](https://github.com/Kazo-ca/Os/issues/379) |
| Glisser des fichiers vers une app | Contrat public du SDK pour recevoir des fichiers glissés depuis l'explorateur ou le bureau. | À écrire | [#380](https://github.com/Kazo-ca/Os/issues/380) |
| Icônes de document des apps | Word, Spreadsheets, Pdf, Deck, Photo, Vector et Fig déclarent une icône de document pour leurs types de fichier, après la version de l'OS qui publie la clé `icon`. | [0293](dev/adr/0293-app-file-type-icons.md) | — |

### Réseau

| Fonctionnalité | Description | ADR | Issue |
| --- | --- | --- | --- |
| État du relais du serveur Kazo pour les apps | Une app qui a accès au vrai réseau sait, sans essayer, si le relais du serveur Kazo est prêt (aucun serveur, relais arrêté, autorisation en attente), et un échec de connexion dit la vraie raison. Série `todo-wins/base`. | [0278](dev/adr/0278-real-network-relay-state-for-apps.md) | [#418](https://github.com/Kazo-ca/Os/issues/418) |

### Kazo OS Store

| Fonctionnalité | Description | ADR | Issue |
| --- | --- | --- | --- |
| Catalogue des applications | Format du catalogue, vérification et publication des applications proposées. | [0188](dev/adr/0188-hack-store-and-app-catalog.md) | [AppMarketPlace #1](https://github.com/Kazo-ca/Os-AppMarketPlace/issues/1) |
| Contrôle des API avant publication | Le build d'une app (`KazoOsPack`) et la CI du Store refusent une app qui appelle une API que l'OS publié a retirée, avec la liste des membres manquants, au lieu de la refuser seulement à l'installation. Série `todo-wins/base`. | [0277](dev/adr/0277-trimmed-api-check-before-publishing.md) | [#346](https://github.com/Kazo-ca/Os/issues/346) |
| Tests des apps sur l'OS rogné | La CI de chaque app installe son paquet avec `kazopkg` dans l'OS rogné publié de sa version (le build de os.kazo.ca), lance un test court, puis les tests de bout en bout de l'app sur cet OS au lieu de `dotnet run`. Le banc commun (`build/app-e2e/`) et le test court arrivent avec cette série ; le banc sait aussi installer et ouvrir une app sur téléphone (Kazo OS 3.6.0). Les dépôts des apps (IRC, Webamp, Word, Chess) y passent leurs tests dès que leur sous-module embarque le banc ; d'ici là, leurs tests gardent `dotnet run`. Série `trimmed-e2e/base`. | [0281](dev/adr/0281-app-end-to-end-tests-on-the-trimmed-os.md) | — |
| Canal bêta et mises à jour automatiques des apps | Une version bêta de Kazo OS en ligne (`os-beta.kazo.ca`), le SDK en préversion sur nuget.org, et chaque app qui se reconstruit et propose sa mise à jour quand le SDK sort. Côté OS, c'est fait : la branche `beta`, le site bêta avec sa pastille « Bêta », le catalogue bêta et les workflows réutilisables des apps. Les préversions 3.4.0-preview.1 à 4 sont sorties le 2026-11-15, chaque dépôt d'app est aligné (chantier 7) et les apps ont proposé leur version bêta d'elles-mêmes ; la 3.4.0 stable suit. Reste l'essai des mises à jour des apps pour la 3.4.0 stable (chantier 8). | [0271](dev/adr/0271-beta-channel-and-automatic-app-updates.md), [plan](dev/plans/release-channels-plan.md) | [#456](https://github.com/Kazo-ca/Os/issues/456) |

### Personnalisation

| Fonctionnalité | Description | ADR | Issue |
| --- | --- | --- | --- |
| Vérification des packs de thèmes par le catalogue | La CI du catalogue vérifie les entrées `kind: "theme-pack"` comme l'OS à l'installation. | [0213](dev/adr/0213-theme-packs-build.md) | [AppMarketPlace #4](https://github.com/Kazo-ca/Os-AppMarketPlace/issues/4) |

### Services et démarrage

| Fonctionnalité | Description | ADR | Issue |
| --- | --- | --- | --- |
| Onglet Services de System Monitor | Lister les services avec leur état et leur type de démarrage, les démarrer, les arrêter et changer leur type de démarrage, comme la console Services de Windows. | À écrire | [#626](https://github.com/Kazo-ca/Os/issues/626) |
| Service d'une app ordinaire | Une app qui n'est pas une Feature fournit son propre service et le contrôle, même avant le chargement de son code. | À écrire | [#627](https://github.com/Kazo-ca/Os/issues/627) |
| Applications de démarrage | Des apps lancées à l'ouverture de session, choisies par l'utilisateur, comme les applications de démarrage de Windows. | À écrire | [#628](https://github.com/Kazo-ca/Os/issues/628) |

### Nom du projet

| Fonctionnalité | Description | ADR | Issue |
| --- | --- | --- | --- |
| HackerOS devient Kazo OS | Le nom HackerOS est déjà pris par une distribution Linux. Tout est renommé : nom affiché, espaces de noms et paquets `Kazo.Os.*` (SDK 3.0.0), préfixe `Kazo` au lieu de `Hack`, commandes, extensions et chemins ; les données des utilisateurs sont migrées au premier démarrage. | [0228](dev/adr/0228-rename-to-kazoos.md), [0229](dev/adr/0229-kazo-os-display-name-and-new-address.md), [0230](dev/adr/0230-rename-migration-by-previous-version.md) | Série `rename/base` |

### Fonctionnalités installables (Features) et Os-x86

Os-x86 ([Os-x86](https://github.com/Kazo-ca/Os-x86)) est une fonctionnalité
facultative de l'OS, installée au niveau système par un administrateur, qui
fait tourner des machines virtuelles x86 dans le navigateur (Linux, FreeDOS,
programmes Windows par Wine) ; l'app BoxedWine en est l'interface. Les points
d'extension qu'elle demande à l'OS (lot 1, série `feature/base`, ADR 0246 à
0256 et 0260 à 0262) sont livrés : voir
[Fonctionnalités installables (Features)](#fonctionnalités-installables-features)
dans les fonctionnalités disponibles.

### Applications optionnelles portées

Des applications open source connues, adaptées à Kazo OS, chacune dans son
propre dépôt. Elles ne font pas partie de l'OS : elles s'installeront à part,
par `kazopkg` puis par le Kazo OS Store.

| Application | Description | Dépôt | Issue |
| --- | --- | --- | --- |
| Chess | Échecs, basés sur chess.js ; première application prévue du catalogue. | [Os-App-Chess](https://github.com/Kazo-ca/Os-App-Chess) | [#2](https://github.com/Kazo-ca/Os-App-Chess/issues/2), [#3](https://github.com/Kazo-ca/Os-App-Chess/issues/3) |
| Webamp | Lecteur de musique dans le style de Winamp, associé aux fichiers audio, aux listes `.m3u`/`.pls` et aux skins `.wsz` ; ouvre aussi les fichiers des lecteurs réseau (ADR 0231). Plan en discussion. | [Os-App-Webamp](https://github.com/Kazo-ca/Os-App-Webamp) | [#1](https://github.com/Kazo-ca/Os-App-Webamp/issues/1), [#381](https://github.com/Kazo-ca/Os/issues/381) |
| IRC | Client de discussion IRC natif (C# et Blazor) pour les vrais réseaux IRC, ordinateur et mobile : WebSocket sans serveur, et TCP avec TLS par le relais quand le serveur est connecté ([ADR 0235](dev/adr/0235-real-network-for-chat-apps.md)). **Disponible dans le Kazo OS Store** (version 1.0.1, Kazo OS 3.2.0 ou plus ; `kazopkg install Kazo-ca/Os-App-IRC`). | [Os-App-IRC](https://github.com/Kazo-ca/Os-App-IRC) | [#395](https://github.com/Kazo-ca/Os/issues/395), [#393](https://github.com/Kazo-ca/Os/issues/393), [#394](https://github.com/Kazo-ca/Os/issues/394) |
| Kazo Word | Traitement de texte pour les documents `.docx` et `.odt`, basé sur WordCraft de l'équipe ArtCraft (MIT ou Apache-2.0), affiché dans une fenêtre de Kazo OS et associé aux fichiers de documents (double-clic, « Ouvrir avec »). Version 0.1.0, en alpha comme WordCraft : orthographe en anglais seulement, polices asiatiques limitées, WebGPU ou WebGL 2 nécessaire. Kazo OS 3.3.2 ou plus ([ADR 0243](dev/adr/0243-serve-installed-app-pages.md), [ADR 0244](dev/adr/0244-stable-window-order-in-the-page.md), [ADR 0245](dev/adr/0245-raise-the-maximum-file-size.md)). **Disponible dans le Kazo OS Store** (version 0.1.0 ; `kazopkg install Kazo-ca/Os-App-Word`). | [Os-App-Word](https://github.com/Kazo-ca/Os-App-Word) | [Plan](https://github.com/Kazo-ca/Os-App-Word/blob/main/doc/fr/plan.md) |
| EmulatorJS | Émulateur de consoles rétro. | [Os-App-EmulatorJS](https://github.com/Kazo-ca/Os-App-EmulatorJS) | À venir |
| BoxedWine | Exécuter d'anciens programmes Windows dans l'OS. | [Os-App-BoxedWine](https://github.com/Kazo-ca/Os-App-BoxedWine) | À venir |
| Kazo Spreadsheets | Tableur pour les classeurs `.xlsx` et `.ods` (et `.csv`), basé sur GridCraft de l'équipe ArtCraft (MIT ou Apache-2.0), compilé depuis les sources, affiché dans une fenêtre de Kazo OS par le module commun des apps Craft et associé aux fichiers de classeurs (double-clic, « Ouvrir avec »), selon le [guide de portage des apps Craft](dev/craft-app-port-guide.md). Version 0.1.0, en alpha comme GridCraft ; WebGPU ou WebGL 2 nécessaire. Kazo OS 3.3.3 ou plus ([ADR 0259](dev/adr/0259-shared-craft-app-host-module.md), [ADR 0263](dev/adr/0263-windows-that-stay-on-their-screen.md)). **Disponible dans le Kazo OS Store** (version 0.1.0 ; `kazopkg install Kazo-ca/Os-App-Spreadsheets`). | [Os-App-Spreadsheets](https://github.com/Kazo-ca/Os-App-Spreadsheets) | [Plan](https://github.com/Kazo-ca/Os-App-Spreadsheets/blob/main/doc/fr/plan.md) |
| Kazo Pdf | Lecteur et éditeur de PDF (annoter, remplir et créer des formulaires, signer, organiser les pages, reconnaissance de texte), basé sur PdfCraft de l'équipe ArtCraft (MIT ou Apache-2.0), compilé depuis les sources avec ses modèles OCR (CC-BY-SA-4.0), affiché dans une fenêtre de Kazo OS par le module commun des apps Craft et associé aux fichiers `.pdf` (double-clic), selon le [guide de portage des apps Craft](dev/craft-app-port-guide.md). Ses exports passent par le dialogue « Enregistrer une copie » de l'OS. Version 0.1.0, en alpha comme PdfCraft ; WebGL 2 nécessaire. Kazo OS 3.3.4 ou plus ([ADR 0259](dev/adr/0259-shared-craft-app-host-module.md), [ADR 0263](dev/adr/0263-windows-that-stay-on-their-screen.md), [ADR 0264](dev/adr/0264-craft-app-exports-reach-the-window.md)). **Disponible dans le Kazo OS Store** (version 0.1.0 ; `kazopkg install Kazo-ca/Os-App-PDF`). | [Os-App-PDF](https://github.com/Kazo-ca/Os-App-PDF) | [Plan](https://github.com/Kazo-ca/Os-App-PDF/blob/main/doc/fr/plan.md) |
| Kazo Fig | Design d'interfaces et prototypage pour les fichiers `.figcraft` (et `.fig`, `.sketch`, `.penpot`, `.jam`), basé sur FigCraft de l'équipe ArtCraft (MIT ou Apache-2.0), compilé depuis les sources, affiché dans une fenêtre de Kazo OS par le module commun des apps Craft et associé aux fichiers de design (double-clic, « Ouvrir avec »), chaque onglet lié à son propre fichier, selon le [guide de portage des apps Craft](dev/craft-app-port-guide.md). Version 0.1.0, en alpha comme FigCraft ; WebGPU ou WebGL 2 nécessaire. Kazo OS 3.3.3 ou plus ([ADR 0259](dev/adr/0259-shared-craft-app-host-module.md), [ADR 0263](dev/adr/0263-windows-that-stay-on-their-screen.md)). **Disponible dans le Kazo OS Store** (version 0.1.0 ; `kazopkg install Kazo-ca/Os-App-Fig`). | [Os-App-Fig](https://github.com/Kazo-ca/Os-App-Fig) | [Plan](https://github.com/Kazo-ca/Os-App-Fig/blob/main/doc/fr/plan.md) |
| Kazo Deck | Éditeur de présentations (masques et dispositions, thèmes, formes, tableaux, graphiques, images, transitions, animations, diaporama), basé sur DeckCraft de l'équipe ArtCraft (MIT ou Apache-2.0), compilé depuis notre fork sans modification, affiché dans une fenêtre de Kazo OS par le module commun des apps Craft et associé aux fichiers `.pptx`, `.ppsx`, `.potx` et `.deckcraft` (double-clic, « Ouvrir avec » pour `.txt`, `.md`, `.rtf`), une présentation par fenêtre liée à son fichier, selon le [guide de portage des apps Craft](dev/craft-app-port-guide.md). Diaporama en plein écran du navigateur (F5, Maj+F5, « Present »), mode présentateur coupé pour l'instant ; exports par le dialogue « Enregistrer une copie » de l'OS. Version 0.1.0, en alpha comme DeckCraft, interface en anglais ; WebGPU ou WebGL 2 nécessaire. Kazo OS 3.3.4 ou plus ([ADR 0259](dev/adr/0259-shared-craft-app-host-module.md), [ADR 0263](dev/adr/0263-windows-that-stay-on-their-screen.md), [ADR 0264](dev/adr/0264-craft-app-exports-reach-the-window.md)). **Disponible dans le Kazo OS Store** (version 0.1.0 ; `kazopkg install Kazo-ca/Os-App-Deck`). | [Os-App-Deck](https://github.com/Kazo-ca/Os-App-Deck) | [Plan](https://github.com/Kazo-ca/Os-App-Deck/blob/main/doc/fr/plan.md) |
| Kazo Vector | Dessin vectoriel (plume et courbes de Bézier, formes, opérations exactes sur les tracés, dégradés, effets en direct, texte, plans de travail, calques, symboles), basé sur VectorCraft de l'équipe ArtCraft (MIT ou Apache-2.0), compilé depuis notre fork avec son mode hébergé, affiché dans une fenêtre de Kazo OS par le module commun des apps Craft et associé aux fichiers `.svg`, `.svgz`, `.ai`, `.eps`, `.dxf`, `.emf`, `.wmf` et `.vectorcraft` (double-clic, « Ouvrir avec » pour `.pdf` et `.afdesign`), chaque onglet lié à son propre fichier, selon le [guide de portage des apps Craft](dev/craft-app-port-guide.md). Ses exports passent par le dialogue « Enregistrer une copie » de l'OS ; pas de récupération après un arrêt brutal pour l'instant. Version 0.1.0, en alpha comme VectorCraft ; WebGPU ou WebGL 2 nécessaire. Kazo OS 3.3.4 ou plus ([ADR 0259](dev/adr/0259-shared-craft-app-host-module.md), [ADR 0263](dev/adr/0263-windows-that-stay-on-their-screen.md), [ADR 0264](dev/adr/0264-craft-app-exports-reach-the-window.md)). **Disponible dans le Kazo OS Store** (version 0.1.0 ; `kazopkg install Kazo-ca/Os-App-Vector`). | [Os-App-Vector](https://github.com/Kazo-ca/Os-App-Vector) | [Plan](https://github.com/Kazo-ca/Os-App-Vector/blob/main/doc/fr/plan.md) |
| Kazo Photo | Éditeur d'images à calques (calques de réglage, masques, styles, sélections, filtres, texte, formes), basé sur PhotoCraft de l'équipe ArtCraft (MIT ou Apache-2.0), compilé depuis notre fork avec son mode hébergé, affiché dans une fenêtre de Kazo OS par le module commun des apps Craft et associé aux fichiers `.psd`, `.psb`, RAW, Krita, GIMP, OpenRaster… (double-clic, « Ouvrir avec » pour PNG, JPEG, WebP…), chaque onglet lié à son propre fichier, selon le [guide de portage des apps Craft](dev/craft-app-port-guide.md). Ses exports passent par le dialogue « Enregistrer une copie » de l'OS ; une quinzaine de familles de polices OFL livrées avec l'app. Version 0.1.0, en alpha comme PhotoCraft ; WebGPU ou WebGL 2 nécessaire. Kazo OS 3.3.4 ou plus ([ADR 0259](dev/adr/0259-shared-craft-app-host-module.md), [ADR 0263](dev/adr/0263-windows-that-stay-on-their-screen.md), [ADR 0264](dev/adr/0264-craft-app-exports-reach-the-window.md)). **Disponible dans le Kazo OS Store** (version 0.1.0 ; `kazopkg install Kazo-ca/Os-App-Photo`). | [Os-App-Photo](https://github.com/Kazo-ca/Os-App-Photo) | [Plan](https://github.com/Kazo-ca/Os-App-Photo/blob/main/doc/fr/plan.md) |
| Kazo Design | Mise en page, portage de [DesignCraft](https://github.com/storytold/designcraft) (équipe ArtCraft) selon le [guide de portage des apps Craft](dev/craft-app-port-guide.md). Planifiée. | [Os-App-Design](https://github.com/Kazo-ca/Os-App-Design) | [#1](https://github.com/Kazo-ca/Os-App-Design/issues/1) |

## Garder ce document à jour

Toute PR vers `main` qui livre, modifie ou planifie une fonctionnalité met à
jour ce document **dans les deux langues** :

- une fonctionnalité livrée passe de « En cours de développement » à
  « Fonctionnalités disponibles » ;
- une nouvelle issue `TODO` ou une nouvelle ADR de fonctionnalité ajoute une
  ligne dans « En cours de développement » ;
- le lien vers la PR d'une ADR est remplacé par le lien vers l'ADR une fois
  celle-ci fusionnée.

Le modèle de PR ([`.github/pull_request_template.md`](../../../.github/pull_request_template.md))
contient une case pour le rappeler.
