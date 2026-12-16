import AppKit
import SwiftUI

struct CompareFilesPair: Identifiable {
    let id = UUID()
    let left: URL
    let right: URL
    let initialTags: [String: [String: Any]]
}

struct MediaFilterBar: View {
    @ObservedObject var library: Library
    @Environment(\.joongaAccent) private var accent
    @FocusState private var searchFocused: Bool

    var body: some View {
        HStack(spacing: 8) {
            HStack(spacing: 6) {
                Image(systemName: "magnifyingglass")
                    .font(.system(size: 11))
                    .foregroundStyle(.secondary)
                TextField("Filter filename, camera, location…", text: $library.mediaFilter.query)
                    .textFieldStyle(.plain)
                    .font(.system(size: 11.5))
                    .focused($searchFocused)
                    .onExitCommand {
                        library.mediaFilter = MediaFilter()
                        library.showFileFilter = false
                    }
                if !library.mediaFilter.query.isEmpty {
                    Button {
                        library.mediaFilter.query = ""
                    } label: {
                        Image(systemName: "xmark.circle.fill")
                            .font(.system(size: 11))
                            .foregroundStyle(.secondary)
                    }
                    .buttonStyle(.plain)
                    .help("Clear filter text")
                }
            }
            .padding(.horizontal, 8)
            .padding(.vertical, 4)
            .background(.thinMaterial, in: RoundedRectangle(cornerRadius: 6, style: .continuous))
            .overlay(RoundedRectangle(cornerRadius: 6, style: .continuous).strokeBorder(Color.primary.opacity(0.08)))

            Picker("Type", selection: $library.mediaFilter.kind) {
                ForEach(MediaKindFilter.allCases) { item in
                    Text(item.rawValue).tag(item)
                }
            }
            .labelsHidden()
            .controlSize(.small)
            .fixedSize()
            .help("Filter by media type")

            Picker("GPS", selection: $library.mediaFilter.gps) {
                ForEach(MediaGPSFilter.allCases) { item in
                    Text(item.rawValue).tag(item)
                }
            }
            .labelsHidden()
            .controlSize(.small)
            .fixedSize()
            .help("Filter by GPS availability")

            Toggle("Pending", isOn: $library.mediaFilter.pendingOnly)
                .toggleStyle(.button)
                .controlSize(.small)
                .tint(accent.tint)
                .help("Show only files with unsaved edits")

            if library.mediaFilter.isActive {
                Text("\(library.filteredMediaItems.count)/\(library.mediaItems.count)")
                    .font(.system(size: 10.5))
                    .foregroundStyle(.secondary)
                    .monospacedDigit()
            }

            Button {
                library.mediaFilter = MediaFilter()
                library.showFileFilter = false
            } label: {
                Image(systemName: "xmark")
                    .font(.system(size: 10, weight: .semibold))
                    .foregroundStyle(.secondary)
                    .frame(width: 20, height: 20)
            }
            .buttonStyle(.plain)
            .help("Clear and hide file filter")
        }
        .padding(.horizontal, 12)
        .frame(height: 36)
        .background(Color.black.opacity(0.06))
        .onAppear { searchFocused = true }
        .onChange(of: library.focusFilterTrigger) { _ in
            searchFocused = true
        }
    }
}

struct MediaGridView: View {
    @ObservedObject var library: Library
    @Environment(\.joongaAccent) private var accent
    @State private var anchorID: String?

    private var items: [MediaItem] {
        library.filteredMediaItems
    }

    private var columns: [GridItem] {
        let minWidth = max(100, CGFloat(library.mediaGridZoom))
        return [GridItem(.adaptive(minimum: minWidth, maximum: minWidth + 46), spacing: 12)]
    }

    var body: some View {
        ScrollView {
            LazyVGrid(columns: columns, spacing: 12) {
                ForEach(items) { item in
                    MediaGridCard(
                        library: library,
                        item: item,
                        selected: library.mediaSelection.contains(item.id),
                        hasPending: library.hasPending(item.id),
                        hasGPS: (library.locationDrafts[item.id] != nil) ||
                            (!library.removedLocationPaths.contains(item.id) && item.pin != nil),
                        mediaKind: library.kind(item.url),
                        cardWidth: CGFloat(library.mediaGridZoom),
                        accent: accent
                    )
                    .onTapGesture(count: 2) {
                        library.mediaSelection = [item.id]
                        library.quickLook([item.url], from: QuickLookRow(id: item.id, originals: false))
                    }
                    .onTapGesture {
                        handleTap(item)
                    }
                    .contextMenu {
                        GridContextMenu(library: library, item: item)
                    }
                }
            }
            .padding(14)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .onAppear {
            library.displayedMediaOrder = items.map(\.id)
        }
        .onChange(of: items.map(\.id)) { ordered in
            library.displayedMediaOrder = ordered
        }
    }

    private func handleTap(_ item: MediaItem) {
        guard !library.busy else { return }
        let modifiers = NSEvent.modifierFlags
        if modifiers.contains(.shift) {
            let ordered = items.map(\.id)
            let startID = anchorID ?? library.mediaSelection.first
            if let startID,
               let startIndex = ordered.firstIndex(of: startID),
               let endIndex = ordered.firstIndex(of: item.id) {
                let low = min(startIndex, endIndex)
                let high = max(startIndex, endIndex)
                library.mediaSelection = Set(ordered[low...high])
                return
            }
        }
        if modifiers.contains(.command) {
            if library.mediaSelection.contains(item.id) {
                library.mediaSelection.remove(item.id)
            } else {
                library.mediaSelection.insert(item.id)
            }
            anchorID = item.id
            return
        }
        library.mediaSelection = [item.id]
        anchorID = item.id
    }
}

private struct MediaGridCard: View {
    @ObservedObject var library: Library
    let item: MediaItem
    let selected: Bool
    let hasPending: Bool
    let hasGPS: Bool
    let mediaKind: String?
    let cardWidth: CGFloat
    let accent: MacAccent

    var body: some View {
        let thumbHeight = max(76, round(cardWidth * 0.72))
        VStack(alignment: .leading, spacing: 6) {
            ZStack(alignment: .topTrailing) {
                Thumbnail(url: item.url,
                          quickLookRow: QuickLookRow(id: item.id, originals: false),
                          contentMode: .fill,
                          cornerRadius: 7,
                          thumbnailKind: .grid)
                    .frame(maxWidth: .infinity)
                    .frame(height: thumbHeight)
                    .background(Color.primary.opacity(0.05))
                    .clipShape(RoundedRectangle(cornerRadius: 7, style: .continuous))

                HStack(spacing: 4) {
                    if mediaKind == "video" {
                        badgeIcon("video.fill", color: .white)
                    } else if mediaKind == "audio" {
                        badgeIcon("music.note", color: .white)
                    }
                    if hasGPS {
                        badgeIcon("mappin", color: .white)
                    }
                    if hasPending {
                        Circle()
                            .fill(Color.orange)
                            .frame(width: 8, height: 8)
                            .overlay(Circle().stroke(Color.black.opacity(0.35), lineWidth: 1))
                    }
                }
                .padding(6)
            }

            VStack(alignment: .leading, spacing: 1) {
                Text(item.name)
                    .font(.system(size: 11.5, weight: .medium))
                    .foregroundStyle(selected ? accent.selectionText(active: true) : .primary)
                    .lineLimit(1)
                    .truncationMode(.middle)
                let subtitle = [item.fileType, item.captureDate.isEmpty ? item.folderPath : item.captureDate]
                    .filter { !$0.isEmpty }
                    .joined(separator: " · ")
                Text(subtitle)
                    .font(.system(size: 10))
                    .foregroundStyle(selected ? accent.selectionText(active: true).opacity(0.8) : .secondary)
                    .lineLimit(1)
            }
            .padding(.horizontal, 3)
            .padding(.bottom, 2)
        }
        .padding(6)
        .background(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .fill(selected ? Color(nsColor: accent.selectionBackground(active: true)) : Color.black.opacity(0.07))
        )
        .overlay(
            RoundedRectangle(cornerRadius: 10, style: .continuous)
                .strokeBorder(selected ? accent.tint.opacity(0.85) : Color.primary.opacity(0.06), lineWidth: selected ? 1.5 : 1)
        )
        .help(item.id)
    }

    private func badgeIcon(_ name: String, color: Color) -> some View {
        Image(systemName: name)
            .font(.system(size: 9, weight: .semibold))
            .foregroundStyle(color)
            .padding(4)
            .background(Color.black.opacity(0.52), in: Circle())
    }
}

private struct GridContextMenu: View {
    @ObservedObject var library: Library
    let item: MediaItem

    private var targets: [URL] {
        if library.mediaSelection.contains(item.id) {
            return library.selectedTargets
        }
        return [item.url]
    }

    var body: some View {
        let disabled = library.busy
        let metaAvailable = !library.busy && !library.mediaLoading && library.exif != nil && !targets.isEmpty
        Button("Quick Look") { library.quickLook(targets) }.disabled(disabled)
        Button("Open") { for url in targets { NSWorkspace.shared.open(url) } }.disabled(disabled)
        Button("Reveal in Finder") { NSWorkspace.shared.activateFileViewerSelecting(targets) }.disabled(disabled)
        Button("Copy Paths") {
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setString(targets.map(\.path).joined(separator: "\n"), forType: .string)
        }.disabled(disabled)
        if targets.count == 2 {
            Button("Compare Selected Files…") { library.compareSelectedFiles() }.disabled(disabled || library.exif == nil)
        }
        Divider()
        Button("Stage Preset…") { library.showWorkflows = true }.disabled(disabled)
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
        }
        .disabled(!metaAvailable)
        Divider()
        Button("Remove Location") { library.removeLocation(for: targets) }.disabled(!metaAvailable)
        Button("Remove from List") {
            if library.mediaSelection.contains(item.id) {
                library.removeMedia(library.mediaSelection)
            } else {
                library.removeMedia([item.id])
            }
        }.disabled(disabled)
    }
}

struct MetadataCompareSheet: View {
    @ObservedObject var library: Library
    let pair: CompareFilesPair
    @Environment(\.dismiss) private var dismiss
    @Environment(\.joongaAccent) private var accent
    @State private var differencesOnly = true
    @State private var search = ""

    private var leftTags: [String: Any] {
        library.mediaItems.first { $0.url == pair.left }?.tags
            ?? library.inspectedDocuments[pair.left.path]
            ?? pair.initialTags[pair.left.path]
            ?? [:]
    }

    private var rightTags: [String: Any] {
        library.mediaItems.first { $0.url == pair.right }?.tags
            ?? library.inspectedDocuments[pair.right.path]
            ?? pair.initialTags[pair.right.path]
            ?? [:]
    }

    private var allRows: [ComparisonRow] {
        MetadataComparison.compare(
            leftTags: leftTags,
            rightTags: rightTags,
            leftDrafts: library.drafts[pair.left.path] ?? [:],
            rightDrafts: library.drafts[pair.right.path] ?? [:]
        )
    }

    private var visibleRows: [ComparisonRow] {
        MetadataComparison.filter(allRows, differencesOnly: differencesOnly, search: search)
    }

    private var diffCount: Int { allRows.filter(\.isDifferent).count }
    private var sameCount: Int { allRows.count - diffCount }
    private var leftReadOnly: Bool { MediaSupport.isReadOnlyAudioExtension(pair.left.pathExtension) }
    private var rightReadOnly: Bool { MediaSupport.isReadOnlyAudioExtension(pair.right.pathExtension) }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                Image(systemName: "arrow.left.arrow.right.square")
                    .font(.system(size: 16))
                    .foregroundStyle(.secondary)
                VStack(alignment: .leading, spacing: 2) {
                    Text("Compare Metadata")
                        .font(.system(size: 14, weight: .semibold))
                    Text("\(diffCount) \(diffCount == 1 ? "difference" : "differences") · \(sameCount) identical")
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                }
                Spacer()
                if !leftReadOnly {
                    Button("← Stage All") { stageAll(leftToRight: false) }
                        .disabled(diffCount == 0 || library.exif == nil)
                        .help("Copy all differing writable tags from \(pair.right.lastPathComponent) to \(pair.left.lastPathComponent)")
                }
                if !rightReadOnly {
                    Button("Stage All →") { stageAll(leftToRight: true) }
                        .disabled(diffCount == 0 || library.exif == nil)
                        .help("Copy all differing writable tags from \(pair.left.lastPathComponent) to \(pair.right.lastPathComponent)")
                }
                Button("Done") { dismiss() }
                    .keyboardShortcut(.cancelAction)
                    .buttonStyle(.borderedProminent)
                    .tint(accent.tint)
            }
            .padding(.horizontal, 18)
            .padding(.vertical, 12)
            .background(.ultraThinMaterial)

            Divider()

            HStack(spacing: 10) {
                HStack(spacing: 6) {
                    Image(systemName: "magnifyingglass").foregroundStyle(.secondary)
                    TextField("Search tags or values…", text: $search).textFieldStyle(.plain)
                    if !search.isEmpty {
                        Button { search = "" } label: { Image(systemName: "xmark.circle.fill") }
                            .buttonStyle(.plain).foregroundStyle(.secondary)
                    }
                }
                .font(.system(size: 11.5))
                .padding(.horizontal, 8)
                .padding(.vertical, 5)
                .background(.thinMaterial, in: RoundedRectangle(cornerRadius: 6))
                .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(Color.primary.opacity(0.08)))

                Toggle("Differences only", isOn: $differencesOnly)
                    .toggleStyle(.switch)
                    .controlSize(.small)
                    .tint(accent.tint)
            }
            .padding(.horizontal, 18)
            .padding(.vertical, 10)

            HStack(spacing: 12) {
                Text("Tag")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(.secondary)
                    .frame(width: 170, alignment: .leading)
                fileHeader(pair.left, readOnly: leftReadOnly)
                    .frame(maxWidth: .infinity, alignment: .leading)
                Spacer().frame(width: 54)
                fileHeader(pair.right, readOnly: rightReadOnly)
                    .frame(maxWidth: .infinity, alignment: .leading)
            }
            .padding(.horizontal, 18)
            .padding(.bottom, 8)

            Divider()

            if visibleRows.isEmpty {
                VStack(spacing: 8) {
                    Image(systemName: search.isEmpty ? "checkmark.circle" : "magnifyingglass")
                        .font(.system(size: 26, weight: .light))
                        .foregroundStyle(.secondary)
                    Text(search.isEmpty ? "All compared metadata tags match." : "No matching tags found.")
                        .font(.system(size: 12))
                        .foregroundStyle(.secondary)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
            } else {
                ScrollView {
                    LazyVStack(spacing: 0) {
                        ForEach(visibleRows) { row in
                            HStack(alignment: .top, spacing: 12) {
                                VStack(alignment: .leading, spacing: 1) {
                                    Text(readable(row.name))
                                        .font(.system(size: 11.5, weight: .medium))
                                    Text("\(row.category) · \(row.group)")
                                        .font(.system(size: 9.5))
                                        .foregroundStyle(.tertiary)
                                }
                                .frame(width: 170, alignment: .leading)
                                .help(row.id)

                                Text(row.leftValue.isEmpty ? "—" : row.leftValue)
                                    .font(.system(size: 11.5))
                                    .foregroundStyle(row.leftValue.isEmpty ? .tertiary : .primary)
                                    .textSelection(.enabled)
                                    .frame(maxWidth: .infinity, alignment: .leading)

                                HStack(spacing: 4) {
                                    if row.isDifferent, let writeTag = row.writeTag, library.exif != nil {
                                        if !leftReadOnly {
                                            Button {
                                                library.drafts[pair.left.path, default: [:]][writeTag] = row.rightValue
                                            } label: {
                                                Image(systemName: "arrow.left")
                                            }
                                            .help("Stage value to \(pair.left.lastPathComponent)")
                                        }
                                        if !rightReadOnly {
                                            Button {
                                                library.drafts[pair.right.path, default: [:]][writeTag] = row.leftValue
                                            } label: {
                                                Image(systemName: "arrow.right")
                                            }
                                            .help("Stage value to \(pair.right.lastPathComponent)")
                                        }
                                    }
                                }
                                .buttonStyle(.borderless)
                                .controlSize(.small)
                                .frame(width: 54)

                                Text(row.rightValue.isEmpty ? "—" : row.rightValue)
                                    .font(.system(size: 11.5))
                                    .foregroundStyle(row.rightValue.isEmpty ? .tertiary : .primary)
                                    .textSelection(.enabled)
                                    .frame(maxWidth: .infinity, alignment: .leading)
                            }
                            .padding(.horizontal, 18)
                            .padding(.vertical, 8)
                            .background(row.isDifferent ? Color.orange.opacity(0.06) : .clear)
                            Divider().opacity(0.5)
                        }
                    }
                }
            }

            Divider()
            HStack {
                Text("Staged copy actions stay in memory until you choose Save Changes.")
                    .font(.system(size: 10.5))
                    .foregroundStyle(.secondary)
                Spacer()
            }
            .padding(.horizontal, 18)
            .padding(.vertical, 8)
        }
        .frame(width: 820, height: 560)
    }

    private func fileHeader(_ url: URL, readOnly: Bool) -> some View {
        HStack(spacing: 8) {
            Thumbnail(url: url, contentMode: .fill, cornerRadius: 5)
                .frame(width: 28, height: 28)
            VStack(alignment: .leading, spacing: 1) {
                Text(url.lastPathComponent)
                    .font(.system(size: 11.5, weight: .semibold))
                    .lineLimit(1)
                if readOnly {
                    Text("Read-only audio format")
                        .font(.system(size: 9.5))
                        .foregroundStyle(.orange)
                }
            }
        }
        .help(url.path)
    }

    private func stageAll(leftToRight: Bool) {
        let dest = leftToRight ? pair.right : pair.left
        var stagedCount = 0
        for row in allRows where row.isDifferent {
            guard let writeTag = row.writeTag else { continue }
            let val = leftToRight ? row.leftValue : row.rightValue
            library.drafts[dest.path, default: [:]][writeTag] = val
            stagedCount += 1
        }
        library.message = "Staged \(stagedCount) tags onto \(dest.lastPathComponent)."
    }
}
