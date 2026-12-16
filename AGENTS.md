# Joonga Tag — contributor and agent guide

This is the maintained handoff document for people and AI agents working on
Joonga Tag. Read it before changing code, documentation, builds, release
assets or product behaviour.

## Mandatory context maintenance

At the end of **every task that changes code, documentation, build/release
configuration, product behaviour, validation status or a durable decision**,
update this file in the same change set. Do not defer the update.

Keep the record factual, dated and concise:

- update **Current state** after implementation, validation or release work;
- update **Architecture** when a component boundary, storage location,
  dependency, build path or data flow changes;
- update **Product rules** when a durable UX/product decision is made;
- update **Distribution** when versions, signing, installers, CI or release
  assets change;
- state uncertainty and untested work plainly—never turn an assumed result into
  a claim of verification.

Commit and push completed changes to the working branch after verification.
Keep unrelated pending work in a separate commit when requested.

Never put personal workflow libraries, settings, media, credentials, signing
material or local machine paths in this repository.

## Product

Joonga Tag is a native desktop app for photographers and videographers to
inspect, edit, geotag and transfer photo/video metadata without re-encoding
media. It uses ExifTool for reads and writes and supports common formats,
including DNG, AVIF, JPEG, ARW and MP4.

The intended experience is closer to Apple's Finder/Photos, MetaImage and
MetaVideo than to a command-line front-end: compact, calm, thumbnail-led and
system-native while still supporting detailed batch work.

## Branding and visual provenance

Joonga Tag is part of the personal **Joonga** brand. Its visual language
comes from Jai Singh Dhaliwal's portfolio site,
[jaisinghdhaliwal.github.io](https://jaisinghdhaliwal.github.io), rather than
from a generic developer-tool palette.

- **Joonga coral** is the brand coral established on the portfolio site. Use it
  as a restrained accent, not as a general text colour or a substitute for
  hierarchy. The coral/system-accent rule in the design section is intentional.
- The identity is **stacked metadata tags**, not a “J” monogram. Keep that
  recognisable silhouette in macOS and Windows artwork.
- The Windows icon must have no navy square background. Its red tag must be
  visually opaque at the punched hole: do not allow the white/paper tag to show
  through it.
- The macOS icon is authored in Apple Icon Composer. Preserve the current
  editable `macos/AppIconSource/` files (`icon.json` and `Assets/`) and use
  their compiled artwork for macOS builds; do not silently fall back to a
  different generic icon.
- The product was renamed from Metadata Transfer to Joonga Metadata and then
  to Joonga Tag. The GitHub repository address is `jaisinghdhaliwal/joonga-tag`.

The design bar is “convincingly native”, not merely decorated: use Finder/Photos
and Windows 11 Settings as references for density, typography, window chrome,
focus/selection states, animation and visual restraint. Iterate visually after
changes; do not stop at a technically functional layout.

## Product rules

- Preserve media encoding. Metadata work uses ExifTool, not a transcoder.
- Stage inspector edits, presets and map changes in memory. Do not write
  media until **Save Changes** is chosen.
- Stage copied and imported XMP through the same draft pipeline. Export
  per-file sidecars as `filename.ext.xmp` and preserve existing sidecars.
- ExifTool keeps `_original` backups and preserves `FileModifyDate` (`-P`) by
  default; both options are configurable in **Settings → Saving** (`-overwrite_original`
  when backups are disabled). Surface per-file success, warnings and failure;
  retain failed pending drafts for review.
- Keep the main window uncluttered: place advanced metadata operations in the
  top-level **Metadata** menu (macOS), **More actions → Metadata** (Windows),
  and file context menus, and expose tag-aware inspector controls (keyword token
  chips with per-file delta merge, 5-star ratings, colour labels, multi-line text,
  enum pickers, searchable **Add Tag…** picker, and **Tag Visibility Profiles**
  inside the section-jump / filter menu).
- Multi-selection is first-class: Command/Ctrl-click selects non-contiguous
  rows, Shift-click selects ranges and Command/Ctrl-A selects the active list.
  A unified editable field applies its new value to every selected file.
- Different/missing selected values appear once as an orange multiple-value
  state. Do not duplicate Make/Model fields per selected file.
- Clearly distinguish editable, calculated and read-only metadata. Absent
  writable tags must remain editable.
- Presets are portable, versioned JSON user data (stored in `Workflows.json`
  with the `MetadataTransferWorkflows` archive format for compatibility).
  Their editor remains one large ExifTool-operation text field (one operation
  per line); do not ship personal presets in source or the app.
- Full source/destination paths must be discoverable in headers/tooltips and
  pane folder icons must open/select their locations.
- Quick Look/quick preview remains available from Space and the context menu.
- **Dates & Times** presents one unified **Date & Time** editor, a **Time Zone**
  UTC offset picker, and a **Daylight Saving** (`+1h`) switch, with all
  individual date/time/offset tags collapsed under the **Date & Time**
  disclosure arrow as **Advanced Options** (auto-expanded when searching).
  Changing **Time Zone** or **Daylight Saving** keeps the displayed clock time
  and stages the effective UTC offset across EXIF/XMP/QuickTime tags (`Keys:CreationDate`
  with offset and UTC-converted QuickTime/Track tags on video, plus existing
  MakerNote DST tags when present).
- Geotagging supports multi-format GPS tracks (`.gpx`, `.kml`, `.nmea`),
  missing GPS interpolation from timestamped neighbours, reverse geocoding
  (manual batch or **Auto-fill address when pinning on map** enabled by default
  via `CLGeocoder` on macOS and Photon on Windows, prioritizing street & door
  numbers), per-favourite editable address fields (so corrected door numbers or
  addresses apply automatically with saved locations), altitude/heading editing
  and compass-cone pins, and staged **Remove Location** without changing media
  until **Save Changes**.
- Audio formats (`m4a`, `m4b`, `m4p`, `aax`, `f4a`, `f4b` editable; `mp3`,
  `flac`, `wav`, `ogg`, `opus`, `aac`, `aiff`, `alac`, `ape`, `dsf`, `wv`, `wma`
  read-only) share the media workspace, inspector, quick preview/Look, and
  embedded artwork viewer/extractor; RAW/audio/video previews fall back to
  ExifTool-extracted embedded images when system thumbnails are unavailable.
- The shared file pane supports a slim collapsible filter bar (`Ctrl/Cmd+F`),
  a toggleable List / Grid thumbnail view, and two-file side-by-side metadata
  comparison with directional difference staging (`Save Changes` commits).

### Workspaces

All modes share loaded files and selection where the platform permits.

| Mode | Purpose |
| --- | --- |
| Metadata | Browse, sort, and edit categorized metadata using the shared file pane and a collapsible right inspector sidebar. |
| Map | Plot saved/pending GPS data with grouped cluster counts, search/click a place, stage coordinates, copy/paste locations and manage favourites using the shared file pane. |
| Transfer | Match originals to exports and copy writable metadata to matching export files. |

Matching is case-insensitive by filename stem across extensions. A trailing
`-HDR` suffix may match an unsuffixed original when the exact stem has no candidates.
When both panes have a selected folder and the stem is ambiguous, a unique
original in the same relative parent folder resolves the match. Loose-file
selections have no implicit root. Skip unresolved duplicates and same-path
matches. Folder scans are recursive; individual files and folders can be
dropped into either pane.

### Design direction

File table headers (`30pt` tall, vertically centered text) and alternating
stripes (`46pt` row height, `8pt` horizontal inset, `6pt` corner radius) use a
translucent dark tint over the macOS backdrop. Keep the same stripe pattern
across all modes, including borderless empty-state drop areas. Map controls use
separate native Liquid Glass pills/buttons (`GlassEffectContainer`,
`.glassEffect`, and an accent-tinted `36pt` Search pill) on macOS 26 and system
material on earlier versions, with Favourites in the window toolbar and
Copy/Paste Location in file context menus and the Edit menu. Open Settings from
the app menu or Command-comma, and open or toggle the inspector with Command-I.

**macOS:** use SwiftUI/AppKit system conventions. The reference is modern
Finder/Photos: restrained translucency, compact pane headers, subtle selection,
checkerboard list rows extending through empty space, native toolbar/menu
behaviour and thumbnail-originated quick look. Joonga coral is the fallback
brand accent only when System Settings → Accent Colour is Multicolour; an
explicit user accent takes precedence. Do not use coral for ordinary body text.
Declare `JoongaAccent` as the bundle accent in the compiled asset catalog so
native menus and controls can use the same preference as SwiftUI views.

**Windows:** use Windows 11 conventions: Mica/transparent backdrop when
available, Fluent controls, modern icon-led commands, integrated title bar and
dense but breathable file rows. Fall back gracefully where Mica, transparency,
codecs or WebView2 are unavailable; do not replace modern UI with legacy-looking
controls unnecessarily. Map pins use media thumbnails with a white frame,
inspired by Apple Photos.

## Architecture

| Path | Responsibility |
| --- | --- |
| `macos/` | Native SwiftUI/AppKit app, bundle metadata, icon sources and build script. |
| `macos/Sources/` | macOS UI, metadata reading/writing, workflows, file actions, map/location and Quick Look. |
| `windows/MetadataTransfer.Core/` | Platform-neutral models, matching, ExifTool integration and workflow persistence. |
| `windows/MetadataTransfer.Windows/` | .NET 10 WPF UI, Mica/Fluent setup, integrated uninstaller (`--uninstall`), panes, inspector, map, preview, settings and workflows. |
| `windows/MetadataTransfer.Installer/` | Single-file self-contained .NET 10 WPF Windows 11 Fluent Setup wizard (`Joonga Tag Setup.exe`). |
| `windows/MetadataTransfer.Tests/` | Dependency-free regression runner and synthetic fixtures. |
| `windows/Build.ps1` | Windows restore, pinned ExifTool verification, self-contained publish, test, portable ZIP and single-file `Setup.exe` build. |
| `assets/` | Icon previews, SVGs and Icon Composer artwork. |
| `docs/` | Platform setup, QA/validation and third-party notices. |
| `.github/workflows/` | macOS and Windows build/test CI. |

Each native UI has a `MetadataInterchange` file for the file-menu commands,
clipboard, sidecar and CSV workflows. On Windows, `ExifService` owns ExifTool
invocations for sidecars.
The timestamp and track matching logic lives in `TimeAndTrack` on each
platform. On Windows the parsing and matching code is in the core project.
The unified Dates & Times, Time Zone, and Daylight Saving staging logic lives
in `macos/Sources/UnifiedDates.swift` and `windows/MetadataTransfer.Core/UnifiedDates.cs`.
Phase 1 metadata tools (tag value/keyword normalization, searchable tag catalog,
visibility profiles, filename date parsing, strip presets, batch text
transforms and `_original` backup discovery) live in `macos/Sources/MetadataTools.swift`
and `windows/MetadataTransfer.Core/MetadataTools.cs`, with UI in
`macos/Sources/TagEditors.swift`, `macos/Sources/MetadataToolsUI.swift`, and
`windows/MetadataTransfer.Windows/MetadataToolsDialogs.cs`.
Phase 2 geotagging tools (GPX/KML/NMEA track parsing, missing-GPS
interpolation, reverse-geocoded address mapping, and altitude/heading/removal
helpers) live in `macos/Sources/GeoTools.swift` and
`windows/MetadataTransfer.Core/GeoTools.cs`, with UI in
`macos/Sources/GeoToolsUI.swift` and
`windows/MetadataTransfer.Windows/GeoToolsDialogs.cs`.
Phase 3 browser, audio, artwork, filter, grid, and comparison helpers live in
`macos/Sources/MediaBrowserTools.swift` and
`windows/MetadataTransfer.Core/MediaBrowserTools.cs`, with UI in
`macos/Sources/MediaBrowserUI.swift` and
`windows/MetadataTransfer.Windows/MediaBrowserUI.cs`.

### macOS

- Target: macOS 13 or later; SwiftUI, AppKit, Quick Look and MapKit.
- Entry point: `macos/Sources/main.swift`.
- Build with `bash macos/build.command`. It produces an ad-hoc-signed
  universal `arm64` + `x86_64` app at
  `macos/build/Joonga Tag.app`.
- The current editable Icon Composer source lives in the plain folder
  `macos/AppIconSource/` (`icon.json` and `Assets/`, avoiding macOS
  FileProvider/cloud-sync `.icon` package-bounce renames). `macos/build.command`
  stages it as a temporary `AppIcon.icon` directory during builds and falls
  back to the newest `AppIcon*.icon` containing `icon.json` if `AppIconSource/`
  is absent. `AppIcon.icns` is only a static compatibility fallback; do not
  delete, rename or revert the Icon Composer source without checking the
  current worktree and its associated artwork.
- ExifTool 13.64 (`Image-ExifTool-13.64.tar.gz`, SHA-256 verified) is bundled
  into `Contents/Resources/exiftool/` during `macos/build.command` (overridable
  via `EXIFTOOL_DIR`). The app defaults to the bundled ExifTool (falling back
  to `/opt/homebrew/bin/exiftool`, `/usr/local/bin/exiftool`, `/usr/bin/exiftool`
  only if unbundled). Settings allows configuring a custom ExifTool path
  (stored in Preferences as `CustomExifToolPath`, validated with `-ver`) and
  restoring the app-bundled ExifTool with one button.
- `Settings.json` and `Workflows.json` share
  `~/Library/Application Support/Joonga Tag/`.
  On first launch the app imports settings from `com.jaisinghdhaliwal.joongatag`
  and the older `local.codex.metadatapreview` preference domain
  and imports workflows from `~/Library/Application Support/Metadata Transfer/Workflows.json`
  when a new workflow library is missing.
- Apple Maps tiles and place search require a network connection.

### Windows

- Target: Windows 11 22H2 or later; C#/.NET 10 WPF.
- `MetadataTransfer.Core` must remain UI-agnostic.
- UI coordination: `App.xaml(.cs)`, `MainWindow.cs` and
  `WorkspaceModes.cs`. Key features: `FilePane.cs`, `Inspector.cs`,
  `MapPane.cs`, `WindowHeader.cs`, `SettingsWindow.cs`,
  `WorkflowWindow.cs`, `UninstallWindow.cs` and `WorkspaceStyles.xaml`.
- Installer (`windows/MetadataTransfer.Installer/`): embeds `Payload.zip` as a
  managed resource inside a single-file `Joonga Tag Setup.exe`, supports
  all-users (`Program Files\Joonga Tag`), current-user
  (`%LocalAppData%\Programs\Joonga Tag`), or custom folder selection, UAC
  self-elevation, Start Menu/Desktop `.lnk` shortcuts via COM `IShellLinkW`,
  `HKLM`/`HKCU` Apps & Features uninstall registration, `--install --quiet`
  automation, and `--smoke-test`. The main app handles `--uninstall` (and
  `--uninstall --quiet`) in `UninstallWindow.cs` with optional user-data
  removal (`%APPDATA%\Joonga Tag` and `%LOCALAPPDATA%\Joonga Tag`)
  and detached `cmd.exe` directory cleanup.
- `ExifService` uses UTF-8 argument files (`-charset filename=UTF8 -@`) for
  read, location, write, copy, and workspace batch invocations so non-ASCII
  Windows paths work reliably.
- Microsoft WebView2 is required only for the in-app map. Normal maps use
  OpenStreetMap; satellite/hybrid use Esri; place search uses Photon.
- Preserve Mica/Fluent fallback when transparency is disabled.
- Builds are self-contained for `win-x64` and `win-arm64`. ARM64 uses native
  .NET/WPF; official x64 ExifTool works through Windows 11 emulation.
- Persistent paths:
  - workflows: `%APPDATA%\Joonga Tag\Workflows.json`
  - settings: `%APPDATA%\Joonga Tag\Settings.json`
  - WebView2 cache: `%LOCALAPPDATA%\Joonga Tag\WebView2`
- When the destination is missing, the app copies workflows from the legacy
  `Metadata Transfer` folder and settings from LocalAppData, preferring the
  previous Joonga Tag settings over the older Metadata Transfer settings.
  The Joonga Tag installer uses its own uninstall registration.

### Metadata flow

1. Load files/folders; scan folders recursively (avoiding unsafe reparse-point
   traversal on Windows).
2. Read metadata through ExifTool.
3. Present categorized selected-file values, consolidating aliases such as
   Make/Model.
4. Stage edits, workflows and location coordinates in memory.
5. On **Save Changes**, invoke ExifTool with literal arguments—not a shell.
   Empty editable values remove a tag.
6. Keep backups and per-file results. Transfer mode also preserves modification
   times and copies only writable metadata.

## Build and validation

| Platform | Build | Minimum verification |
| --- | --- | --- |
| macOS | `bash macos/build.command` | Verify `Assets.car`, bundled `Contents/Resources/exiftool/exiftool`, both slices with `lipo`, and strict code-sign verification. |
| Windows x64 | `.\\windows\\Build.ps1 -Runtime win-x64` | Build verifies ExifTool, publishes self-contained app and runs core tests. |
| Windows ARM64 | `.\\windows\\Build.ps1 -Runtime win-arm64` | Same core checks; confirm native visual/runtime behaviour on ARM hardware. |

### Current state (2026-12-16)

- Implemented **Phase 3** (Audio, Embedded Artwork, Filtering, Grid View,
  Comparison & RAW/Audio Thumbnails) plus reverse-geocoding & saved-location
  address usability improvements across macOS and Windows:
  - **Audio formats & read-only guardrails:** added audio extension recognition
    across `Metadata`, `Map`, and `Transfer` modes, an **Audio & Music**
    visibility profile, audio TagCatalog entries (`AlbumArtist`, `DiskNumber`,
    `Lyrics`, `TrackNumber`, `Composer`, etc.), writable tags/cover artwork on
    MP4-container audio (`m4a`/`m4b`/`m4p`/`aax`), and a calm read-only banner
    disabling edit inputs on non-ExifTool-writable audio formats (`mp3`, `flac`,
    `wav`, `ogg`, `opus`, etc.).
  - **Embedded artwork card, extractor & preview fallback:** added a single-file
    **Cover Artwork** card in Inspector (`CoverArtwork.swift` / `Inspector.cs`),
    **Extract Cover Artwork…** batch/single export via ExifTool binary stream
    extraction (`ExifService.ExtractBinaryTagAsync`), Windows `PreviewWindow`
    audio playback with embedded artwork fallback, and ExifTool embedded preview
    fallback (`PreviewImage`/`JpgFromRaw`/`CoverArt`/`Picture`/`Artwork`) in
    `ThumbnailStore` (macOS) and `Thumbnails` (Windows).
  - **File filter bar, Grid/Gallery view & Side-by-side Comparison:** added an
    unobtrusive filter bar (`Cmd/Ctrl+F` for text, type, GPS state, and pending
    edits), a List ↔ Grid thumbnail toggle with persistent zoom slider and
    `Cmd+A` / Shift / Cmd selection, and a modal **Compare Selected Files…**
    diff viewer with directional `←` / `→` staging into pending drafts.
  - **Default auto-reverse-geocode & editable saved-location addresses:**
    enabled **Auto-fill address when pinning on map** by default (`true`),
    prioritized street + house/door numbers in `CLPlacemark` (`subThoroughfare` +
    `thoroughfare`) and Photon reverse parsing, and upgraded **Save / Edit
    Favourite Location** dialogs (`FavouriteLocationSheet` on macOS,
    `MapPane.SaveFavouriteAt` on Windows) to auto-populate and store editable
    address fields (`SubLocation`, `City`, `State`, `Country`, `CountryCode`)
    so applying a favourite writes any corrected door number or address alongside
    its coordinates.
  - Verified locally on macOS: universal `arm64` + `x86_64` build (`Assets.car`,
    ExifTool `13.64`, strict `codesign` pass), 13 Phase 3 Swift + ExifTool
    checks (extension classification, JPEG/PNG/WebP/TIFF header detection,
    `MediaFilter`, `MetadataComparison`, `ResolvedAddress` door-number overwrite,
    and M4A tag + `-ItemList:CoverArt<=` / `-b -CoverArt` round-trip), plus 14
    Phase 2 and 39 Phase 1 regression checks (66 total Swift checks passing).
    GitHub Actions **Windows build and tests** passed for `6025faf` (run
    `49839366666`, covering `win-x64` and `win-arm64` builds, `MetadataTransfer.Tests`,
    UI `--smoke-test`, and installer verification). GitHub Actions **macOS build**
    (`49839366731`) remained queued due to GitHub hosted macOS arm64 runner
    capacity after local macOS verification passed. Interactive desktop GUI QA
    and native ARM64 hardware runtime QA remain open.

### Current state (2026-12-14)

- Implemented Phase 2 of MetaImage/MetaVideo feature parity (Geotagging & Map
  Suite) across macOS and Windows, keeping map and menu UI uncluttered:
  - **Multi-format GPS tracks & altitude:** extended track matching to parse
    GPX (`<ele>`), KML (`<gx:Track>` / `<Placemark>`), and NMEA (`$GPRMC` /
    `$GPGGA`) logs, staging coordinates and optional altitude (`GPSAltitude` /
    `Keys:GPSCoordinates`).
  - **Missing GPS interpolation & reverse geocoding:** added **Resolve Missing
    GPS…** (timestamp-weighted interpolation from neighbouring geotagged files
    within a configurable max gap), **Reverse Geocode Selected/Locations…**
    (batch preview writing IPTC/XMP City, State/Province, Country, Country
    Code, and Location; `CLGeocoder` on macOS, Photon reverse API on Windows),
    and a Settings + Map Options toggle **Auto-fill address when pinning on map**.
  - **Altitude, heading & location removal:** added **Set Altitude & Heading…**
    (writing 3D coordinates and `EXIF:GPSImgDirection#` on images /
    `XMP-exif:GPSImgDirection#` on videos), rotated directional heading wedges
    on single-file map pins (`CAShapeLayer` on macOS, CSS conic cone on
    Windows), and staged **Remove Location** across Map Options, Edit,
    Metadata, and file context menus.
  - Verified locally on macOS: universal `arm64` + `x86_64` build (`Assets.car`,
    ExifTool `13.64`, strict `codesign` pass), 14 Phase 2 Swift unit +
    ExifTool round-trip checks (KML, NMEA, interpolation, reverse-geocode tag
    mapping, JPEG/MP4 3D GPS & heading, location removal), and 39 Phase 1
    Swift regression checks. GitHub Actions CI passed for `b1c6e99` on macOS
    (run `49339787267`) and Windows (run `49339787251`, covering `win-x64`
    and `win-arm64` jobs). Interactive desktop GUI QA and native ARM64 runtime
    verification remain open.

- Implemented Phase 1 of MetaImage/MetaVideo feature parity across macOS and
  Windows while keeping the workspace chrome minimal:
  - **Tag-aware Inspector controls:** keyword token chips (preserving unique
    per-file keywords during multi-selection edits), 5-star ratings
    (`XMP-xmp:Rating`), colour labels (`XMP-xmp:Label`), multi-line caption/
    description editors (written via UTF-8 temp `-Tag<=` files), enum pickers
    (`Orientation`, `WhiteBalance`, `MeteringMode`, `ExposureProgram`,
    `ColorSpace`, `Flash`), a searchable **Add Tag…** catalog dialog replacing
    inline raw fields, and **Tag Visibility Profiles** (`All Metadata`,
    `Photography Essentials`, `Video & QuickTime`, `Editorial (IPTC & XMP)`,
    `Minimal`, plus custom profiles saved from pinned tags) inside the
    inspector filter/jump menu.
  - **Menu-driven batch, privacy, date & colour tools:** top-level macOS
    **Metadata** menu, Windows **More actions → Metadata** submenu, and file
    context menus now expose **Strip Metadata…**, **Parse Dates from Filenames…**,
    **Sync File Dates to Capture Date…**, **Batch Find & Replace…** (replace,
    regex, append, prepend), **Colour & Thumbnail** (**Assign/Remove ICC Profile**,
    **Extract/Remove Embedded Thumbnails**), and **Clean Up `_original` Backups…**.
  - **Saving options & build tooling:** added **Settings → Saving** toggles for
    `PreserveFileModifyDate` (`-P`) and `KeepOriginalBackups` (`-overwrite_original`),
    normalized ExifTool JSON array readback as comma-separated text, and updated
    `macos/build.command` to resolve Xcode `DEVELOPER_DIR` before `swiftc`,
    touch the `.app` bundle directory timestamp, and clear FileProvider
    extended attributes before ad-hoc signing.
- Verified locally on macOS: universal `arm64` + `x86_64` build (`Assets.car`,
  ExifTool `13.64`, strict `codesign` pass), and 39 standalone Swift unit +
  ExifTool round-trip checks (including keywords, multi-line descriptions,
  ratings, labels, selective GPS stripping, and `-overwrite_original` vs
  backup retention on JPEG and MP4). GitHub Actions CI passed on macOS
  (`c24ca79`: run `49295614623`) and Windows (`7dd0ad2`: run `49296203114`,
  covering `win-x64` and `win-arm64` builds, `MetadataTransfer.Tests`, UI
  `--smoke-test`, and installer silent install/uninstall verification).
  Interactive desktop GUI QA remains open.

### Current state (2026-12-04)

- The macOS workspace switcher is an AppKit `NSSegmentedControl` hosted
  directly by `NSToolbarItem`. AppKit draws the selection and its Liquid
  Glass material. Supply the resolved accent via `selectedSegmentBezelColor`.
  Keep toolbar, menu and MCP mode changes synchronized through the library.
  The inspector and batch review continue to use the inline segment style.

### Current state (2026-12-02)

- The optional MCP server in `mcp/joonga_tag.py` ships as `joonga_tag.py`
  inside macOS bundle resources and beside the Windows executable. Settings →
  AI access copies a stdio configuration for uv and opts the current running
  instance in for one session. Configuration and examples are in
  [MCP setup](docs/mcp.md).
- The official Python MCP SDK handles protocol negotiation. The adapter sends
  bounded length-prefixed JSON over authenticated IPv4 loopback to the live
  native workspace. Each enable creates a fresh endpoint and token. The local
  descriptor lives in the Joonga Tag user cache on macOS and local app data
  on Windows. Keep tokens out of settings, logs and source control.
- Tools list workspace files with pagination, read cached tags and drafts,
  switch modes and stage descriptive XMP or GPS values on explicitly named
  loaded media. Validate the whole target list before staging. Save Changes
  in the desktop app commits edits.
- The official MCP client exercised all five tools against the macOS native
  bridge with a disposable fixture, including access revocation, invalid
  credentials, paging, atomic batch rejection and unchanged media bytes.
  Verified again after integrating the 0.9.6 dates editor. All 76 core checks
  passed. Commit `606494e` passed macOS CI (run `46860405630`) and Windows CI
  (run `46860405627`), including x64 native bridge staging, readback and
  unchanged-media checks, x64 installer smoke tests, and the ARM64 build.
  A third-party Windows MCP client and native ARM64 runtime remain untested.

### Current state (2026-12-01)

- Redesigned the **Dates & Times** inspector section on both macOS and Windows
  around three camera-style controls: a single unified **Date & Time** field
  (`YYYY:MM:DD HH:MM:SS`, also accepting ISO `-`/`T` separators), an easily
  editable **Time Zone** UTC offset selector, and a **Daylight Saving** (`+1h`)
  switch. Clicking the disclosure arrow beside **Date & Time** expands
  **Advanced Options** with every underlying date/time/offset tag (and search
  auto-expands them). Changing Time Zone or Daylight Saving preserves the
  displayed local clock time, converts QuickTime/Track UTC container tags on
  video while writing `Keys:CreationDate`, updates `ExifIFD:OffsetTime*` and
  existing XMP inline zones, and updates already-present MakerNote DST tags
  (`Canon:DaylightSavings`, `Nikon:DaylightSavings`, `Pentax:HometownDST`/
  `DestinationDST`). Moved QuickTime playback-head positions (`CurrentTime`,
  `PosterTime`, `PreviewTime`, `SelectionTime`) into **Video**, added `Track 1`/
  `Track 2` group subtitles for duplicate tag names, and prioritized
  `Keys:CreationDate` over `QuickTime:CreateDate` for video capture dates.
- Verified locally on macOS: universal `arm64` + `x86_64` build with Xcode
  toolchain (`Assets.car`, ExifTool `13.64`, strict `codesign`), 29 native
  Swift unit + ExifTool round-trip checks across JPEG, PNG, and MP4 (including
  `Keys:CreationDate` + UTC QuickTime/Track conversion and offset clearing),
  and offscreen dark/light inspector snapshots. GitHub Actions CI passed on
  both macOS and Windows (`26967e0`: runs `46743354357` and `46743354438`;
  `v0.9.6` commit `6e9c0e3`: runs `46744245922` and `46744246527`, including
  new `MetadataTransfer.Tests` checks, UI `--smoke-test`, and installer silent
  install/uninstall verification). Interactive desktop GUI QA remains open.


### Current state (2026-11-30)

- Transfer resolves repeated filenames in mirrored folder trees on both
  platforms. The macOS matcher lives in `TransferMatching.swift`. Appending
  individual files to a folder-backed Mac pane preserves its scanned files.
- Verified folder drops followed by loose-file appends in both Mac panes,
  six native Swift matching scenarios, 64 core checks, clean Windows
  x64/ARM64 cross-builds and the universal macOS build with strict signature
  verification. Windows desktop interaction remains untested.

- Both batch reviews support including or excluding every eligible visible file.
  Filtering preserves hidden selections. The visible count follows the search
  and status filters while the staging count covers the entire batch.
- CSV import rejects field-count mismatches and headers without supported tags
  before staging. Compare decoded cell values with existing tags so removing
  a literal leading apostrophe from a formula-like value works.
- Verified filtered exclusion with the native macOS review harness, universal
  build and strict signature check, 59 core checks with bundled ExifTool, and
  Windows x64 and ARM64 cross-builds. Windows interaction remains unverified.

- Timestamp, GPX, CSV and adjacent sidecar reviews show searchable file lists
  and per-file details. Users can exclude individual files before staging.
  Tag comparisons use the same browser in read-only mode. Metadata reads run
  in batches of 60 for these timestamp, CSV and comparison workflows and
  retain readable rows when selected files are missing. GPX checks EXIF
  subseconds and CSV import rejects duplicate column names.
  The macOS review filters, workspace switcher and inspector segments share
  the resolved coral/system accent. An isolated macOS visual test verified
  search, skipped-file details, per-file exclusion and coral filter selection.
  The Windows review was cross-built for x64 and ARM64. Native interaction
  testing on Windows remains open.

- The inspector on both platforms has tag context menus for copying the
  name/value, staging clipboard or other-pane values, and comparing one
  tag across selected files. Pinned tags persist in Settings.json.
  File context menus stage JPEG/PNG cover artwork or removal for MP4,
  MOV and M4V. The chosen artwork file must remain available until Save Changes.
  On macOS, File > Import from Photos uses the system picker to copy
  individual photos and videos into a user-chosen folder for editing.
  Photos library assets remain read-only to Joonga Tag.
  The core suite passed 57 checks, including MP4 cover artwork round-trip.
  Interactive macOS Photos picker and tag-menu checks are still open.

- Both apps preview CSV imports matched by exact selected paths and import
  supported scalar fields only. Empty cells leave existing tags unchanged.
  Adjacent sidecar matching prefers `filename.ext.xmp` and falls back to
  `filename.xmp` when the selected files are unambiguous. XMP copy and
  sidecar import preserve list items, language variants and structures
  using ExifTool's serialization. Writes still go through Save Changes.

- Both file menus preview timestamp offsets and GPX matches per file before
  staging. Time correction handles common EXIF, XMP and QuickTime fields.
  GPX uses capture timestamps with an explicit fallback UTC offset,
  interpolates within track segments up to five minutes apart, and leaves
  unmatched files unchanged.

- The macOS build compiles `Appearance.xcassets` and declares its
  `JoongaAccent` color as the native bundle accent. CI verifies the plist
  registration. The universal static-icon build passed asset and signature
  checks locally. Local Icon Composer compilation failed; native menu
  highlighting still needs visual verification.

- File menus across Metadata, Map and Transfer stage saved presets directly
  and expose metadata interchange:
  copy and stage XMP tags, stage from one selected XMP sidecar for the
  selected files, export sidecars without replacing existing files, and export
  a CSV report. Import and paste go through the existing Save Changes workflow.
  CSV export protects formula-like fields.
  The universal macOS build passed strict signature verification with a
  previously compiled Icon Composer catalog. Windows x64 and ARM64
  compiled without warnings. All 48 core checks passed with bundled ExifTool
  13.64. Native menu interactions remain to be verified.

- Settings and Operation Results sheets' default **Done** buttons now use the
  resolved Joonga accent (`.borderedProminent` + `accent.tint`) instead of the
  system blue under Multicolour. System `NSAlert`/SwiftUI `.alert` default
  buttons remain macOS-controlled. Type-checked only; not visually verified.

- The macOS window now uses a transparent full-size-content titlebar with a
  `.headerView` vibrancy strip over the toolbar area (matching the footer), and
  the file-table column header tint is slightly more transparent (alpha `0.72`).
  `arm64`/`x86_64` Swift compilation passed; the result is **not visually
  verified** (screen capture was unavailable), so interactive GUI QA is open.

- Moved the macOS Icon Composer source from `macos/AppIcon 13.icon` to the
  plain folder `macos/AppIconSource/` and updated `macos/build.command` to
  stage a temporary `AppIcon.icon` directory during builds, preventing macOS
  FileProvider/Nextcloud `.icon` package-bounce renames; verified `actool`
  compilation produces non-empty `Assets.car` with `CFBundleIconName` =
  `AppIcon`.

- Adjusted the macOS Favourites toolbar item (`FavouriteToolbar.swift`) to use
  balanced horizontal pill padding, 28pt-tall hit targets, and native-weight
  star/chevron sizing; verified via offscreen dark/light toolbar renders and
  `arm64`/`x86_64` Swift compilation (interactive GUI/popover QA remains open).

- About allows cancellation during update checks and downloads on both
  platforms. Windows shows download percentage and verifies before installer
  handoff. Preset search ignores surrounding whitespace on both platforms.

- The macOS preset sidebar uses the shared native row renderer so selection
  follows Joonga coral under Multicolour and explicit macOS accents otherwise.

- Renamed user-facing "Workflow" / "Workflows" UI strings, menus, dialogs,
  and documentation to "Preset" / "Presets" across macOS and Windows while
  preserving `Workflows.json` storage paths and the `MetadataTransferWorkflows`
  JSON archive format for backwards compatibility. Local `bash macos/build.command`
  succeeded (`Assets.car`, ExifTool `13.64`, `x86_64` + `arm64`, strict
  `codesign`); Windows compilation/smoke CI runs on push.

- Right-clicking the workspace map opens a save-to-favourites action in both
  apps. Saving uses the clicked coordinate without staging file edits.

- The Windows title bar lets Mica show through in light and dark modes.
  Primary buttons and focus outlines use the Windows accent, selected file
  text uses the theme foreground, and workspace tabs commit on click release.
  About and application dialogs use themed WPF windows. The preview toggle
  depicts a right sidebar.

- Added the Windows 11 Fluent installer (`windows/MetadataTransfer.Installer/`)
  and integrated Fluent uninstaller (`UninstallWindow.cs`, `--uninstall`).
  `windows/Build.ps1` now produces both the portable ZIP and a self-contained
  single-file `Setup.exe` for `win-x64` and `win-arm64`.
- Fixed a pre-existing Windows Unicode-path failure in `ExifService.cs` by
  switching `ReadAsync`, `LocationAsync`, `WriteAsync`, and `CopyAsync` to
  UTF-8 argument files (`-charset filename=UTF8 -@`) with UTF-8 stdio
  decoding, matching `ReadWorkspaceBatchAsync`.
- Verified `0.9.5` (commit `19f15911bbd3dce17175f90dc94be932d6986a6d`):
  - macOS: `bash macos/build.command` succeeded (`AppIcon 13.icon` compiled to
    `Assets.car`, ExifTool `13.64` bundled, `lipo -archs` confirmed
    `x86_64` + `arm64`, strict `codesign` passed, `CFBundleShortVersionString`
    `0.9.5`), and GitHub Actions `macOS build` passed (run `45836658317`).
  - Windows: GitHub Actions `Windows build and tests` passed for both
    `win-x64` and `win-arm64` (run `45836658479`), including
    `MetadataTransfer.Tests`, native app `--smoke-test`, installer
    `--smoke-test`, and end-to-end silent install (`--quiet --install`),
    Start Menu shortcut / `HKCU` uninstall registry verification, and silent
    uninstall (`--uninstall --quiet --remove-data`). Interactive UAC/all-users
    `Program Files` install, Mica composition on desktop, interactive
    in-app updater restart, and manual Windows 11 / macOS GUI QA remain open.

- macOS uses compact list/map thumbnails and a separate larger inspector
  preview cache, with decoded-byte and count limits. Duplicate Quick Look
  thumbnail requests share the result and each cache limits concurrent work.

- SwiftUI controls inherit Joonga's resolved accent. The map favourites arrow
  opens an app-owned popover with accent-aware hover highlights. System menus
  and dialogs still use macOS-controlled highlighting.

- Transfer's Originals and Exports use the same AppKit row selection drawing
  as Metadata, including during mouse tracking. Export match indicators
  remain visible.

- Adjacent selections in the macOS media table form a continuous accent
  highlight with rounded outer edges. Separate selections form separate groups.

- The macOS window uses one unified native toolbar above the workspace.
  Content starts below the toolbar so the file table and inspector cannot
  show through it or overlap it.

- The macOS file-table header uses a persistent translucent tint with separate
  light and dark values and redraws on attachment and layout. Its normal state stays
  distinct from the file rows before hover.

- The map star adds a favourite and its arrow opens the saved list, including removal.
  Cluster counts sit at the top right without a border. Map search uses an icon.
  Metadata opens with a compact inspector. The pending count opens a list of
  affected filenames, and the file grid marks edits beside the filename.

- Functional parity across platforms is a product requirement. Use the
  platform's native UI conventions for equivalent controls and compare both
  implementations during feature work.
- Windows now shares the Metadata/Map file grid and selection, retains its
  WebView2 map between modes, and has a resizable shared pane, collapsible
  thumbnail inspector, reorderable per-mode column sets, file removal and
  clear actions. Batches of 60 show progressive file metadata and GPS reads.
  Map options and toolbar favourites complement location commands in file
  context menus and Ctrl+Shift+C/V. Nearby photo pins group with count badges
  and support zooming and individual or group selection. ExifTool Settings
  validates a typed or chosen custom path and can restore the bundled tool.
- Windows parity changes were cross-built on macOS with .NET 10. The core
  regression runner passed 42 checks with ExifTool, including partial batch
  reads of JPEG and MP4 GPS data. A headless Chromium test with a simulated
  WebView2 bridge exercised clustered pins, zoom, file selection and map
  clicks. Native Windows testing of the splitter, Mica, Shell thumbnails and
  WebView2 is still open. The native smoke test now covers Metadata loading,
  inspector collapse and file removal.

- `macos/build.command` bundles pinned ExifTool 13.64 into
  `Contents/Resources/exiftool/` and compiles the newest valid
  `AppIcon*.icon` directory (`macos/AppIcon 7.icon` in the latest build).
- macOS Settings (**Tools and data → ExifTool**) supports entering or choosing
  a custom ExifTool executable path, validating it with `-ver`, and restoring
  the app-bundled ExifTool via **Use Bundled ExifTool**. Settings is opened via
  the app menu or `⌘,` (no window toolbar button).
- macOS UI merges `Preview` and `Metadata` into a unified `Metadata` workspace
  with a collapsible right inspector (Finder-style `210pt` preview thumbnail,
  title/kind-size header, inline section jumper, flat virtualized `LazyVStack`
  rows, and toolbar/`⌘I` collapse toggle), sharing a single persistent
  `MediaTable` file pane
  and a `ZStack`-retained `MKMapView` (`WorkspaceMap`) across `Metadata` and
  `Map` inside one `HSplitView` alongside `Transfer`. Translucent `30pt` table
  headers with vertically centered text, MetaImage-style `Filename` rows
  (`42×34` filled thumbnails, abbreviated folder path, `46pt` row height),
  alternating checkerboard stripes (`8pt` inset, `6pt` radius), and borderless
  empty drop prompts sit over stable `.underWindowBackground` vibrancy extending
  into the transparent unified titlebar.
- macOS media tables (`Metadata`, `Map`) load folders immediately as
  placeholder rows with a `2.5pt` accent loading progress bar along the top
  header edge and stream ExifTool metadata in batches of 60 via `readBatch`
  (`runJSON` isolates `stdout` from `stderr` with single-pass GPS extraction
  and precomputed `MediaItem` fields). `MediaTable` uses version-gated sorting/
  reloading (`mediaItemsVersion`/`pendingVersion`) and in-place column
  preservation across mode switches; media tables and map pins use pure AppKit
  reusable views (`MediaTableCell`/`MediaThumbnailView`,
  `PhotoMapAnnotationView`, and `PhotoClusterAnnotationView` for grouped map
  thumbnails with a corner count badge) alongside async multi-file inspection
  to keep workspace switching smooth, support per-mode customizable and
  reorderable columns (including Road/Location, City, State/Region, Country,
  Altitude, Camera/Exposure fields, or Filename-only) persisted in Preferences,
  and support Clear All Files (`trash` toolbar button + File menu) and
  right-click / File-menu removal of selected files.
- macOS window chrome hides the visible titlebar title (`titleVisibility =
  .hidden`), aligns file-pane toolbar controls on the left next to the traffic
  lights (`originals`, `clear`, `exports`, `refresh`), keeps Previous/Next File
  navigation in the View menu (`⌥⌘[` / `⌥⌘]`), centers the workspace switcher
  (`workspace`), and groups right-pane toolbar controls on the right
  (`workflows`, `favourites`, `inspector`).
- macOS Map workspace separates a `36pt` search field pill, an accent-tinted
  `36pt` Liquid Glass Search button, and a `36pt` Map Options pill inside
  `GlassEffectContainer` (macOS 26+ with `.regularMaterial` fallback), moves
  Favourites into an `NSMenuToolbarItem` in the right toolbar group, moves
  Copy/Paste Location into file context menus (and Edit menu shortcuts `⇧⌘C` /
  `⇧⌘V` across modes), and maps `⌘I` to toggle the collapsible
  inspector/preview across workspaces.
- Verified on macOS (`0.9.1`, commit `81037b8`): `bash macos/build.command`
  succeeded, `Assets.car` is non-empty, bundled ExifTool reported `13.64`,
  `lipo -archs` confirmed `x86_64` and `arm64`, `codesign --verify --strict
  --all-architectures` passed, and `Info.plist` reports `0.9.1`. Interactive
  GUI visual QA of the unified `Metadata`/`Map` shared file pane, Finder-style
  inspector, toolbar layout (without prev/next toolbar buttons), and clustered
  map pin badges remains open.

For metadata/workflow work, also test disposable JPEG and MP4 files, inspect
ExifTool output and confirm backup behaviour. For map work, test search, click
staging, save, copy/paste, favourites, batch selection and no-network states.
For icon work, inspect small and large Finder/Explorer/taskbar representations.

The x64 Windows workflow includes a native UI smoke-test path. The current
Windows visual treatment still requires manual Windows 11 QA for Mica, title-bar
controls, DPI, file dialogs, shell thumbnails, codecs, WebView2 and keyboard/
mouse behaviour. Do not claim this has been visually verified solely because a
cross-build succeeds.

## Distribution

Settings → Uninstall removes the current Joonga Tag installation and current
user app data after confirmation. macOS deletes the running bundle and known
app data after exit. Windows packages carry a manifest so uninstall removes
only the installed files, matching shortcuts, registration, and app data.
Previous Joonga Metadata installations and user media are outside that scope.

New release assets must use the Joonga Tag prefix, including
`Joonga-Tag-<version>-macOS.zip` and
`Joonga-Tag-<version>-Windows-<architecture>-Setup.exe`. Published Joonga
Metadata releases retain their original asset names.

Both apps expose Check for Updates in About. They read the latest stable
GitHub release and verify the matching asset against its GitHub SHA-256 digest.
Keep versioned macOS ZIPs and per-architecture Windows Setup assets in each
release. macOS stages beside the app, verifies the replacement bundle and
signature, and swaps it after exit. Windows Setup accepts `--update`, waits
for open instances to exit, installs to the existing app folder, and relaunches.
It retains backups of overwritten files until the update completes. Portable
Windows copies update in place without creating an uninstall registration.
Updates require saved work, a writable macOS bundle parent, or administrator
approval for system-wide Windows installations.

Updater verification covered a live v0.9.2 lookup, an equal-version skip,
macOS archive download, SHA-256, signature and staging, and x64/ARM64 Windows
app and installer compilation. Interactive install and restart checks are open.

Use GitHub CLI for release maintenance from the terminal. If GitHub CLI has
no separate login, use the existing Git credential helper to supply
`GH_TOKEN` for the command process. Keep credentials out of logs and files.
Read access to the current release and repository push permission were
verified with this setup on 2026-11-25.

Current public version: **0.9.7** (`v0.9.7`, commit
`5ac43aa06678b5b2e80226e92497fa6d020393d3`). The release page is:
<https://github.com/jaisinghdhaliwal/joonga-tag/releases/tag/v0.9.7>

Published assets for that release (all built from commit
`5ac43aa06678b5b2e80226e92497fa6d020393d3`):

- `Joonga-Tag-0.9.7-Windows-x64-Setup.exe`: self-contained Windows 11
  x64 Fluent Setup wizard from CI run `47816621723` (installer `--smoke-test`
  and silent install/uninstall verification passed on CI).
- `Joonga-Tag-0.9.7-Windows-arm64-Setup.exe`: self-contained Windows 11
  ARM64 Fluent Setup wizard from CI run `47816621723`.
- `Joonga-Tag-0.9.7-Windows-x64.zip`: self-contained Windows 11 x64
  portable build from CI run `47816621723` (core tests + `--smoke-test` UI
  check passed on CI; verified `joonga_tag.py` and `tools/exiftool.exe`).
- `Joonga-Tag-0.9.7-Windows-arm64.zip`: self-contained Windows 11 ARM64
  portable build from CI run `47816621723` (core tests passed on CI; verified
  `joonga_tag.py` and `tools/exiftool.exe`).
- `Joonga-Tag-0.9.7-macOS.dmg`: universal (`arm64` + `x86_64`)
  drag-to-install DMG containing `Joonga Tag.app` plus an Applications
  shortcut, packaged from CI run `47816621453`.
- `Joonga-Tag-0.9.7-macOS.zip`: universal (`arm64` + `x86_64`) portable
  app bundle archive from CI run `47816621453`.
- `SHA256SUMS.txt`: SHA-256 checksums for all release archives.

Validation status for `v0.9.7`: macOS CI (`47816621453`) and Windows CI
(`47816621723`) passed; extracted `Joonga-Tag-0.9.7-macOS.zip` and mounted
`Joonga-Tag-0.9.7-macOS.dmg` verified `CFBundleShortVersionString` `0.9.7`,
`CFBundleVersion` `9.7.0`, `NSAccentColorName` `JoongaAccent`,
`CFBundleIconName` `AppIcon` (in the ZIP), non-empty `Assets.car`, bundled
`joonga_tag.py`, bundled ExifTool `13.64`, `lipo -archs` (`x86_64` + `arm64`),
strict `codesign`, `Applications` symlink, and `shasum -a 256 -c SHA256SUMS.txt`.
Interactive macOS GUI visual QA, manual Windows 11 desktop QA (including
interactive UAC `Program Files` install/uninstall, interactive updater restart,
Mica, Shell thumbnails, and WebView2), a third-party Windows MCP client, and
native Windows ARM64 runtime remain open.

The repository CI produces portable Windows ZIPs, Windows `Setup.exe`
installers, and the macOS portable ZIP; DMG packaging and GitHub Release
creation remain manual. macOS artifacts are ad-hoc signed and not notarized;
Windows artifacts are not Authenticode-signed. Do not describe either as
signed, notarized or reputation-clean.

## Release checklist

1. Bump all app/version metadata and create a matching immutable tag.
2. Build from that exact commit on clean environments.
3. Run tests and manual platform QA.
4. Package ZIP/DMG/setup assets and verify SHA-256 hashes.
5. Mount/install each final artifact and launch it.
6. Upload assets and checksums to that exact GitHub Release.
7. Update this document with the version, commit, artifacts, validation and
   signing/notarization status.
