import AppKit
import SwiftUI
import Quartz

final class FilePreviewWindow: NSWindow, QLPreviewPanelDataSource, QLPreviewPanelDelegate {
    private var previewURLs = [URL]()
    var selectedFiles: (() -> [URL])?
    var selectedRow: (() -> QuickLookRow?)?
    var selectedURL: (() -> URL?)?
    var canSelectAllMedia: (() -> Bool)?
    var selectAllMedia: (() -> Void)?
    private var previewRow: QuickLookRow?
    private let thumbnails = NSHashTable<ThumbnailAnchorView>.weakObjects()

    func registerThumbnail(_ thumbnail: ThumbnailAnchorView) { thumbnails.add(thumbnail) }
    private var keyboardMonitor: Any?

    func enableQuickLook() {
        keyboardMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard let self, event.keyCode == 49,
                  event.modifierFlags.intersection([.command, .option, .control]).isEmpty else { return event }
            if QLPreviewPanel.sharedPreviewPanelExists(), let panel = QLPreviewPanel.shared(), event.window === panel {
                panel.orderOut(nil)
                return nil
            }
            guard event.window === self, self.attachedSheet == nil,
                  !(self.firstResponder is NSTextView), !(self.firstResponder is NSTextField) else { return event }
            let urls = self.selectedFiles?() ?? []
            guard !urls.isEmpty else { return event }
            self.showQuickLook(urls)
            return nil
        }
    }

    func showQuickLook(_ urls: [URL], from row: QuickLookRow? = nil, firstURL: URL? = nil) {
        guard !urls.isEmpty, let panel = QLPreviewPanel.shared() else { return }
        previewRow = row ?? selectedRow?()
        let focusURL = firstURL ?? selectedURL?()
        if let focusURL, urls.contains(focusURL) {
            previewURLs = [focusURL] + urls.filter { $0 != focusURL }
        } else {
            previewURLs = urls
        }
        panel.dataSource = self
        panel.delegate = self
        panel.reloadData()
        panel.currentPreviewItemIndex = 0
        panel.makeKeyAndOrderFront(nil)
    }

    private func transitionThumbnail(for item: QLPreviewItem?) -> ThumbnailAnchorView? {
        guard !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion,
              let url = item?.previewItemURL else { return nil }
        let available = thumbnails.allObjects.filter {
            $0.window === self && $0.url == url && !$0.screenFrame.isEmpty
        }
        return available.first { $0.row == previewRow }
            ?? available.first { $0.row?.originals == previewRow?.originals }
            ?? available.first
    }

    func previewPanel(_ panel: QLPreviewPanel!, sourceFrameOnScreenFor item: QLPreviewItem!) -> NSRect {
        transitionThumbnail(for: item)?.screenFrame ?? .zero
    }

    func previewPanel(_ panel: QLPreviewPanel!, transitionImageFor item: QLPreviewItem!,
                      contentRect: UnsafeMutablePointer<NSRect>!) -> Any! {
        guard let image = transitionThumbnail(for: item)?.image else { return nil }
        contentRect?.pointee = NSRect(origin: .zero, size: image.size)
        return image
    }

    override func acceptsPreviewPanelControl(_ panel: QLPreviewPanel!) -> Bool { true }
    override func beginPreviewPanelControl(_ panel: QLPreviewPanel!) {
        panel.dataSource = self
        panel.delegate = self
    }
    override func endPreviewPanelControl(_ panel: QLPreviewPanel!) {
        panel.dataSource = nil
        panel.delegate = nil
    }
    func numberOfPreviewItems(in panel: QLPreviewPanel!) -> Int { previewURLs.count }
    func previewPanel(_ panel: QLPreviewPanel!, previewItemAt index: Int) -> QLPreviewItem! { previewURLs[index] as NSURL }

    override func selectAll(_ sender: Any?) {
        selectAllMedia?()
    }

    override func validateUserInterfaceItem(_ item: NSValidatedUserInterfaceItem) -> Bool {
        if item.action == #selector(selectAll(_:)) {
            return canSelectAllMedia?() ?? false
        }
        return super.validateUserInterfaceItem(item)
    }

    deinit { if let keyboardMonitor { NSEvent.removeMonitor(keyboardMonitor) } }
}

extension Library {
    func contextTargets(id: String, originals: Bool, fallback: URL?) -> [URL] {
        let ids = originals ? originalSelection : exportSelection
        if ids.contains(id) && activeOriginals == originals { return selectedTargets }
        return fallback.map { [$0] } ?? []
    }

    func quickLook(_ urls: [URL], from row: QuickLookRow? = nil, firstURL: URL? = nil) {
        let window = NSApp.windows.compactMap { $0 as? FilePreviewWindow }.first
        window?.showQuickLook(urls, from: row, firstURL: firstURL)
    }
}

struct FileContextMenu: View {
    @ObservedObject var library: Library
    let id: String
    let originals: Bool
    let url: URL?

    private var targets: [URL] { library.contextTargets(id: id, originals: originals, fallback: url) }

    var body: some View {
        Button("Quick Look") { library.quickLook(targets, from: QuickLookRow(id: id, originals: originals), firstURL: url) }.disabled(targets.isEmpty)
        Button("Open") { for url in targets { NSWorkspace.shared.open(url) } }.disabled(targets.isEmpty)
        Button("Reveal in Finder") { NSWorkspace.shared.activateFileViewerSelecting(targets) }.disabled(targets.isEmpty)
        Divider()
        Button("Copy Path") {
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(targets.map(\.path).joined(separator: "\n"), forType: .string)
        }.disabled(targets.isEmpty)
        Button("Copy Filenames") {
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(targets.map(\.lastPathComponent).joined(separator: "\n"), forType: .string)
        }.disabled(targets.isEmpty)
        Menu("Metadata") {
            Button("Adjust Timestamps…") { library.adjustTimestamps(for: targets) }
            Button("Parse Dates from Filenames…") { library.showFilenameDateParser(for: targets) }
            Button("Sync File Dates to Capture Date…") { library.syncFileDatesToCaptureDate(for: targets) }
            Button("Match GPS Track…") { library.matchGPX(for: targets) }
            Button("Resolve Missing GPS…") { library.showResolveMissingGPS(for: targets) }
            Button("Reverse Geocode Locations…") { library.reverseGeocode(for: targets) }
            Button("Set Altitude & Heading…") { library.showAltitudeAndHeading(for: targets) }
            Divider()
            Button("Batch Find & Replace…") { library.showBatchFindReplace(for: targets) }
            Button("Strip Metadata…") { library.showStripMetadata(for: targets) }
            if !library.artworkTargets(targets).isEmpty {
                Button("Set Cover Artwork…") { library.stageCoverArtwork(for: targets) }
                Button("Remove Cover Artwork") { library.removeCoverArtwork(for: targets) }
            }
            Button("Extract Cover Artwork…") { library.extractCoverArtwork(for: targets) }
            if library.canCompareSelectedFiles {
                Button("Compare Selected Files…") { library.compareSelectedFiles() }
            }
            Menu("Colour & Thumbnail") {
                Button("Assign ICC Profile…") { library.assignICCProfile(for: targets) }
                Button("Remove ICC Profile") { library.removeICCProfile(for: targets) }
                Divider()
                Button("Extract Embedded Thumbnails…") { library.extractEmbeddedThumbnails(for: targets) }
                Button("Remove Embedded Thumbnail") { library.removeEmbeddedThumbnails(for: targets) }
            }
            Divider()
            if !library.presets.isEmpty {
                Menu("Stage Saved Preset") {
                    ForEach(library.presets.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }) { preset in
                        Button(preset.name) { library.writeMetadata(preset.operations, to: targets) }
                    }
                }
                Divider()
            }
            Button("Copy XMP Tags") { if let url = targets.first { library.copyXMP(from: url) } }.disabled(targets.count != 1)
            Button("Stage Copied XMP Tags") { library.pasteXMP(to: targets) }.disabled(!library.canPasteXMP)
            Divider()
            Button("Stage Tags from XMP Sidecar…") { library.importSidecar(for: targets) }
            Button("Match Adjacent XMP Sidecars…") { library.matchSidecars(for: targets) }
            Button("Export XMP Sidecars…") { library.exportSidecars(for: targets) }
            Button("Import Metadata from CSV…") { library.importMetadataCSV(for: targets) }
            Button("Export Metadata as CSV…") { library.exportMetadataCSV(for: targets) }
        }.disabled(targets.isEmpty || library.busy || library.mediaLoading || library.exif == nil)
        Button("Copy Location") {
            guard targets.count == 1, let target = targets.first,
                  let point = library.location(for: target.path) else { return }
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(point.text, forType: .string)
        }.disabled(targets.count != 1 || targets.first.flatMap { library.location(for: $0.path) } == nil)
        Button("Paste Location") {
            if let point = library.pastedLocation() {
                library.stageLocation(point, targets: targets)
            }
        }.disabled(targets.isEmpty || library.busy || library.exif == nil)
        Button("Remove Location") {
            library.removeLocation(for: targets)
        }.disabled(targets.isEmpty || library.busy || library.exif == nil)
        Button("Apply Preset…") {
            let ids = originals ? library.originalSelection : library.exportSelection
            if !ids.contains(id) || library.activeOriginals != originals { library.updateSelection([id], originals: originals) }
            library.showWorkflows = true
        }.disabled(targets.isEmpty || library.busy)
    }
}
