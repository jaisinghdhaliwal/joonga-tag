<p align="center">
  <img src="assets/windows-icon.png" alt="Joonga Tag stacked tags" width="112">
</p>

<h1 align="center">Joonga Tag</h1>

<p align="center">
  Compare, edit, and transfer photo and video metadata on macOS and Windows.
</p>

## Downloads

Get the latest builds from [GitHub Releases](https://github.com/jaisinghdhaliwal/joonga-tag/releases).

Right-click files and open **Metadata** to stage a saved preset, copy XMP tags,
stage tags from an adjacent or chosen sidecar, export XMP sidecars, or import
and export a metadata CSV. CSV import matches selected paths in `SourceFile`
and leaves blank cells alone. Use **Save Changes** to write staged edits.

The same menu includes **Adjust Timestamps** and **Match GPX Track**. Search
the review by file or value and inspect skipped files. Use **Exclude Shown** or
**Include Shown** to change the whole filtered set, or use the checkbox beside
a single file. The footer counts all files that will be staged.
It also stages JPEG or PNG cover artwork for MP4, MOV and M4V files.
Right-click a tag in the inspector to copy, compare, paste or pin it.
On macOS, **File → Import from Photos** copies selected media into a folder
you choose and opens those copies for editing.

Connect a local AI assistant through **Settings → AI access** to inspect open files, switch workspaces, or stage metadata and GPS edits. [MCP setup and tools](docs/mcp.md)

Joonga Tag was previously called Joonga Metadata. On first launch it copies
existing settings and presets into the new app’s storage. **About Joonga Tag**
can check GitHub for newer releases and install verified updates.

| macOS | Windows |
| :---: | :---: |
| <img src="assets/macos-icon.png" alt="Joonga Tag macOS app icon" width="64"> | <img src="assets/windows-icon.png" alt="Joonga Tag Windows app icon" width="64"> |
| Apple silicon release · Universal build from source | x64 and ARM64 releases |
| [macOS setup and usage](docs/macos.md) | [Windows setup and usage](docs/windows/README.md) |

## Features

- **Metadata** sorts photos and videos, previews the selection in a collapsible inspector, groups tags for editing, and applies reusable presets. Both apps use ExifTool and share a portable preset format.
- **Map** plots saved and pending GPS coordinates. Search for a place, pick a point, or reuse a favourite or copied location. Switch between Normal, Hybrid, and Satellite views or show only selected files.
- **Transfer** matches originals to exports and copies writable metadata, including across file extensions and HDR filename variants.

Metadata and Map share a resizable file pane and selection, with separate column layouts. Manual edits, preset assignments, and map changes stay pending across files and modes until you choose **Save Changes**. ExifTool keeps backups when writing files.

## How it works

1. Drop original and exported files or folders into their respective panes. The app matches filenames across extensions and recognises HDR suffixes. If two originals share a filename, selecting folders with the same subfolder structure lets Joonga Tag distinguish them. It skips exports that still have multiple possible originals. Click a pane’s folder icon to open its location in Finder or Explorer.
2. Select files to inspect metadata differences or enter new values in the preview pane.
3. Copy metadata to matched exports or apply a saved preset. ExifTool keeps backups beside modified files.

## Build from source

| Platform | Build from the repository root | Guide |
| --- | --- | --- |
| macOS · Apple silicon and Intel | `bash macos/build.command` | [macOS setup and usage](docs/macos.md) |
| Windows x64 | `.\windows\Build.ps1 -Runtime win-x64` | [Windows setup and usage](docs/windows/README.md) |
| Windows ARM64 | `.\windows\Build.ps1 -Runtime win-arm64` | [Windows setup and usage](docs/windows/README.md) |

## Repository layout

- `macos/` contains the SwiftUI and AppKit app and its build script.
- `windows/` contains the WPF app, metadata engine, and regression tests in one [Visual Studio solution](windows/JoongaTag.slnx).
- `assets/` contains the [macOS](assets/macos-icon.png) and [Windows](assets/windows-icon.png) icon previews, plus the [macOS logo SVG](assets/joonga-tag-mac-logo.svg) and [Windows icon SVG](assets/joonga-tag-windows-icon.svg).
- `docs/` contains platform guides, testing notes, and [third-party notices](docs/windows/THIRD-PARTY-NOTICES.md).
- `.github/workflows/` contains the macOS build and the Windows build and smoke test.
