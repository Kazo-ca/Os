> [Version française](../../../../fr/wasm/dev/adr/0293-app-file-type-icons.md)

# ADR 0293: apps provide the icons of their file types

## Status

**Accepted** on 2026-12-09: Benoit answered "4. b; for the rest I agree with
your recommendations" to the four questions recorded at the end (1 A, 2 A,
3 A, 4 B). Series `file-type-icons/base`.

- **Complements:** [ADR 0010](0010-manifest-json-and-schema.md) and
  [ADR 0047](0047-app-definition-and-generated-manifests.md) (a new optional key
  in `fileHandlers`), [ADR 0121](0121-user-file-associations.md) (the default
  app of a file type), [ADR 0203](0203-icon-packs.md) (icon packs) and
  [ADR 0232](0232-illustrated-app-icons-everywhere.md) (illustrated app icons).
- **Does not change:** how opening a file is resolved
  (`FileAssociationResolver`); a double-click opens the same file with the same
  app as before.

## Context

Benoit noticed that the File Explorer does not show the apps' icons for the
file types they open: a `.docx` keeps the generic icon although Kazo Word is
installed. Both sides were missing (checked on `main`, d5b1036a):

- **The contract.** `FileHandlerManifest` only has `mediaType`, `extensions`,
  `actions` and `priority`, and the manifest reader refuses an unknown key. An
  app cannot declare a document icon.
- **The explorer.** The file control (`FileView`, used by the explorer, the
  desktop and the file dialogs through the `kazoos.file-view` component) asks an
  `IShellIconProvider` for the icon: `DefaultShellIconProvider` (fixed
  extension → Lucide icon table) or `IconPackShellIconProvider` (the pack's
  image, else the table). Neither looks at the installed apps.
- **The apps.** No app has a document icon: Word, Spreadsheets, Pdf, Photo,
  Deck, Vector, Fig, Webamp and Chess only have `icons/app.svg`.

## Decision

1. **New `icon` key in a `fileHandler`.** Optional: the package path of an
   image declared in `assets` (`kind: image`, role `file-icon`), like
   `presentation.iconAssetPaths` for the app icon. The validator refuses an
   undeclared icon or a path outside the package. One image may serve several
   `fileHandlers`.
   - `AppDefinition`: `FileHandler` gains the optional `Icon` parameter.
   - Craft SDK: `CraftDocumentFormat` gains `Icon`; the `fileHandler` of a group
     of formats takes the icon of its first format that has one.
   - SDK: `KazoAppFileHandler` gains `IconUrl` (the image's `_content/...`
     address, like `KazoAppInfo.IconUrl`) and `Priority`.
   - The `manifest.schema.v1.json` schema stays at version 1: the key is
     optional. An app declaring it asks, through `sdkCompatibility`, for the SDK
     version that knows it, because an older OS would refuse its manifest (the
     Store already hides an app too new for the OS).

2. **Which app gives a file its icon (answer 2 A).** The app a double-click
   opens, in this order:
   1. the chosen association (Settings, `~/.config/kazoos/file-associations.json`,
      then the administrator's), read with `KazoApps.GetDefaultHandlersAsync`;
   2. else the only enabled app declaring this type for `open`;
   3. else, among several, the one whose `fileHandler` has the highest
      `priority`; on a tie, no app gives the icon.

   The extension counts first, then the file's media type when known, as for
   opening.

3. **Which image (answer 1 A).** The document icon this `fileHandler`
   declares; else the app icon (`KazoAppInfo.IconUrl`). Every installed app
   therefore changes the icon of its files at once, even without a document
   icon.

4. **Order with packs and the built-in table (answer 3 A).**
   1. the chosen icon pack's image **for this extension**;
   2. the app's image (point 3);
   3. the pack's generic "file" image;
   4. the built-in Lucide table, then the `file` icon.

   Step 3 refines the answer: a pack's generic image covers every file, so it
   would otherwise always come before the apps. A folder keeps the pack's icon
   or `folder`. An icon replaced by the item (`FileViewItem.IconOverride`,
   shortcuts) always comes first.

5. **In the explorer.** A new `AppFileTypeIconProvider` wraps the current
   provider. It caches the chosen icon per extension; it re-reads the apps and
   associations when an app is installed, removed, enabled or disabled, and
   when the associations file changes. The desktop and the file dialogs benefit
   without change, since they use the same component.

6. **The apps' document icons (answer 4 B).** The series also draws the
   document icons of Word, Spreadsheets, Pdf, Deck, Photo, Vector and Fig, in
   their repositories. They are drawn for the project, in the illustrated style
   of ADR 0232: a page with a folded corner, the app's colour and drawing, and
   the format's short name. Each app has at least one for its own documents
   (`open` and `edit` formats); the formats it only opens ("Open with") keep the
   app icon. These app PRs wait for the OS version that publishes the new key
   (point 1).

## Work items

- [ ] `file-type-icons/1-adr`: this ADR, the indexes and the memory.
- [ ] `file-type-icons/2-manifest-and-explorer`: `icon` key, validator,
  `AppDefinition`, Craft SDK, `KazoAppFileHandler`, `AppFileTypeIconProvider`,
  tests, documentation, change entry.
- [ ] One PR per app (Word, Spreadsheets, Pdf, Deck, Photo, Vector, Fig):
  document icons, declaration, `sdkCompatibility`, after the OS version.

## Consequences

- Files opened by an installed app take its icon; an `.mp3` takes Webamp's, a
  `.txt` the text editor's.
- A third-party app can give each of its formats its own icon.
- An icon pack that draws an extension keeps the last word.
- An older OS refuses a manifest declaring `icon`: the app must ask for the new
  SDK version.

## Questions asked to Benoit (2026-12-09)

1. Which icon for a file associated with an app? **A** (chosen) new `icon` key
   in each `fileHandler`, with the app icon as fallback; B only the key; C only
   the app icon.
2. Which app when several open the same extension? **A** (chosen) the
   double-click one: chosen association, else highest `priority`; B always the
   `priority`.
3. Extensions already covered by the built-in table? **A** (chosen) pack, then
   app, then Lucide table; B table first.
4. Scope of the series? A the OS only, with a `TODO` issue per app; **B**
   (chosen) the OS and the apps' document icons.
