> [English version](../../../../en/wasm/dev/adr/0293-app-file-type-icons.md)

# ADR 0293 : les apps fournissent les icônes de leurs types de fichier

## Statut

**Acceptée** le 2026-12-09 : Benoit a répondu « 4. b ; pour le reste je suis
d'accord avec tes recommandations » aux quatre questions consignées à la fin
(1 A, 2 A, 3 A, 4 B). Série `file-type-icons/base`.

- **Complète :** l'[ADR 0010](0010-manifest-json-and-schema.md) et
  l'[ADR 0047](0047-app-definition-and-generated-manifests.md) (une nouvelle clé
  facultative dans `fileHandlers`), l'[ADR 0121](0121-user-file-associations.md)
  (l'app par défaut d'un type de fichier), l'[ADR 0203](0203-icon-packs.md)
  (packs d'icônes) et l'[ADR 0232](0232-illustrated-app-icons-everywhere.md)
  (icônes d'apps illustrées).
- **Ne change pas :** la résolution de l'ouverture d'un fichier
  (`FileAssociationResolver`) ; un double-clic ouvre le même fichier avec la
  même app qu'avant.

## Contexte

Benoit a remarqué que l'explorateur ne montre pas les icônes des apps pour les
types de fichier qu'elles ouvrent : un `.docx` garde l'icône générique alors
que Kazo Word est installé. Les deux côtés manquaient (vérifié sur `main`,
d5b1036a) :

- **Le contrat.** `FileHandlerManifest` n'a que `mediaType`, `extensions`,
  `actions` et `priority`, et le lecteur du manifeste refuse une clé inconnue.
  Une app ne peut donc pas déclarer d'icône de document.
- **L'explorateur.** Le contrôle de fichiers (`FileView`, utilisé par
  l'explorateur, le bureau et les boîtes de dialogue de fichiers par le
  composant `kazoos.file-view`) demande l'icône à un `IShellIconProvider` :
  `DefaultShellIconProvider` (table fixe extension → icône Lucide) ou
  `IconPackShellIconProvider` (image du pack, sinon la table). Aucun des deux ne
  regarde les apps installées.
- **Les apps.** Aucune app n'a d'icône de document : Word, Spreadsheets, Pdf,
  Photo, Deck, Vector, Fig, Webamp et Chess n'ont que `icons/app.svg`.

## Décision

1. **Nouvelle clé `icon` dans un `fileHandler`.** Facultative : le chemin, dans
   le paquet, d'une image déclarée dans `assets` (`kind: image`, rôle
   `file-icon`), comme `presentation.iconAssetPaths` pour l'icône de l'app. Le
   validateur refuse une icône non déclarée ou un chemin hors du paquet. Une
   même image peut servir à plusieurs `fileHandlers`.
   - `AppDefinition` : `FileHandler` gagne le paramètre facultatif `Icon`.
   - SDK Craft : `CraftDocumentFormat` gagne `Icon` ; le `fileHandler` d'un
     groupe de formats prend l'icône de son premier format qui en a une.
   - SDK : `KazoAppFileHandler` gagne `IconUrl` (adresse `_content/...` de
     l'image, comme `KazoAppInfo.IconUrl`) et `Priority`.
   - Le schéma `manifest.schema.v1.json` reste à la version 1 : la clé est
     facultative. Une app qui la déclare demande, par `sdkCompatibility`, la
     version du SDK qui la connaît, car un OS plus ancien refuserait son
     manifeste (le Store cache déjà une app trop récente pour l'OS).

2. **Quelle app donne l'icône d'un fichier (réponse 2 A).** L'app qui s'ouvre
   au double-clic, dans cet ordre :
   1. l'association choisie (Paramètres, `~/.config/kazoos/file-associations.json`,
      puis celle de l'administrateur), lue par `KazoApps.GetDefaultHandlersAsync` ;
   2. sinon la seule app activée qui déclare ce type pour `open` ;
   3. sinon, parmi plusieurs, celle dont le `fileHandler` a la `priority` la
      plus haute ; à égalité, aucune app ne donne l'icône.

   L'extension compte d'abord, puis le type de média du fichier quand il est
   connu, comme pour l'ouverture.

3. **Quelle image (réponse 1 A).** L'icône de document que ce `fileHandler`
   déclare ; sinon l'icône de l'app (`KazoAppInfo.IconUrl`). Toutes les apps
   installées changent donc l'icône de leurs fichiers tout de suite, même sans
   icône de document.

4. **Ordre avec les packs et la table intégrée (réponse 3 A).**
   1. l'image du pack d'icônes choisi **pour cette extension** ;
   2. l'image de l'app (point 3) ;
   3. l'image générique « fichier » du pack ;
   4. la table Lucide intégrée, puis l'icône `file`.

   Le point 3 précise la réponse : l'image générique d'un pack couvre tous les
   fichiers, elle passerait sinon toujours avant les apps. Un dossier garde
   l'icône du pack ou `folder`. Une icône remplacée par l'élément
   (`FileViewItem.IconOverride`, raccourcis) passe toujours en premier.

5. **Dans l'explorateur.** Un nouveau `AppFileTypeIconProvider` enveloppe le
   fournisseur actuel. Il garde en mémoire, par extension, l'icône choisie ; il
   relit les apps et les associations quand une app est installée, retirée,
   activée ou désactivée, et quand le fichier des associations change. Le
   bureau et les boîtes de dialogue en profitent sans changement, car ils
   utilisent le même composant.

6. **Les icônes de document des apps (réponse 4 B).** La série dessine aussi
   les icônes de document de Word, Spreadsheets, Pdf, Deck, Photo, Vector et
   Fig, dans leurs dépôts. Elles sont dessinées pour le projet, dans le style
   illustré de l'ADR 0232 : une page au coin plié, la couleur et le dessin de
   l'app, et le nom court du format. Chaque app en a au moins une pour ses
   propres documents (formats `open` et `edit`) ; les formats qu'elle ouvre
   seulement (« Ouvrir avec ») gardent l'icône de l'app. Ces PR d'apps
   attendent la version de l'OS qui publie la nouvelle clé (point 1).

## Chantiers

- [ ] `file-type-icons/1-adr` : cette ADR, les index et la mémoire.
- [ ] `file-type-icons/2-manifest-and-explorer` : clé `icon`, validateur,
  `AppDefinition`, SDK Craft, `KazoAppFileHandler`, `AppFileTypeIconProvider`,
  tests, documentation, entrée de changement.
- [ ] Une PR par app (Word, Spreadsheets, Pdf, Deck, Photo, Vector, Fig) :
  icônes de document, déclaration, `sdkCompatibility`, après la version de l'OS.

## Conséquences

- Les fichiers ouverts par une app installée prennent son icône ; un `.mp3`
  prend celle de Webamp, un `.txt` celle de l'éditeur de texte.
- Une app tierce peut donner une icône propre à chacun de ses formats.
- Un pack d'icônes qui dessine une extension garde le dernier mot.
- Un OS plus ancien refuse un manifeste qui déclare `icon` : l'app doit
  demander la nouvelle version du SDK.

## Questions posées à Benoit (2026-12-09)

1. Quelle icône montrer pour un fichier associé à une app ? **A** (retenue)
   nouvelle clé `icon` dans chaque `fileHandler`, avec l'icône de l'app comme
   secours ; B seulement la clé ; C seulement l'icône de l'app.
2. Quelle app quand plusieurs ouvrent la même extension ? **A** (retenue)
   celle du double-clic : association choisie, sinon `priority` la plus haute ;
   B toujours la `priority`.
3. Extensions déjà couvertes par la table intégrée ? **A** (retenue) pack,
   puis app, puis table Lucide ; B table d'abord.
4. Portée de la série ? A seulement l'OS, avec une issue `TODO` par app ;
   **B** (retenue) l'OS et les icônes de document des apps.
