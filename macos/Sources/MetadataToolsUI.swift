import AppKit
import SwiftUI
import UniformTypeIdentifiers

private final class ToolsModalWindowDelegate: NSObject, NSWindowDelegate {
    func windowWillClose(_ notification: Notification) { NSApp.stopModal() }
}

private func runModalSheet<Content: View>(title: String, width: CGFloat, height: CGFloat, @ViewBuilder content: (@escaping () -> Void) -> Content) {
    let panel = NSPanel(
        contentRect: NSRect(x: 0, y: 0, width: width, height: height),
        styleMask: [.titled, .closable],
        backing: .buffered,
        defer: false
    )
    panel.title = title
    panel.isReleasedWhenClosed = false
    let delegate = ToolsModalWindowDelegate()
    panel.delegate = delegate
    panel.contentView = NSHostingView(rootView: content { NSApp.stopModal() }.modifier(MacAccentModifier()))
    panel.center()
    _ = withExtendedLifetime(delegate) { NSApp.runModal(for: panel) }
    panel.delegate = nil
    panel.orderOut(nil)
}

private struct StripMetadataSheet: View {
    let count: Int
    let finish: (MetadataStripOptions?) -> Void
    @Environment(\.joongaAccent) private var accent
    @State private var options = MetadataStripOptions(gpsAndLocation: true)

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Strip Metadata").font(.title3.weight(.semibold))
            Text("Stage metadata removal for \(count) selected \(count == 1 ? "file" : "files"). Nothing is written until you choose Save Changes.")
                .font(.caption)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)

            VStack(alignment: .leading, spacing: 8) {
                Toggle("Strip all metadata (-all=)", isOn: $options.stripAll)
                    .fontWeight(.medium)
                Divider()
                Group {
                    Toggle("GPS & location tags", isOn: $options.gpsAndLocation)
                    Toggle("Camera, lens, serial numbers & MakerNotes", isOn: $options.cameraAndMakerNotes)
                    Toggle("Dates & timestamps", isOn: $options.datesAndTimes)
                    Toggle("Descriptive tags (title, caption, keywords, author, rating)", isOn: $options.descriptive)
                    Toggle("Embedded EXIF thumbnail", isOn: $options.embeddedThumbnail)
                    Toggle("ICC colour profile", isOn: $options.iccProfile)
                }
                .disabled(options.stripAll)
            }
            .toggleStyle(.checkbox)
            .tint(accent.tint)

            Spacer(minLength: 4)
            HStack {
                Spacer()
                Button("Cancel") { finish(nil) }.keyboardShortcut(.cancelAction)
                Button("Stage Removal") { finish(options) }
                    .buttonStyle(.borderedProminent)
                    .tint(accent.tint)
                    .keyboardShortcut(.defaultAction)
                    .disabled(!options.hasSelection)
            }
        }
        .padding(20)
        .frame(width: 440, height: 340)
    }
}

private struct FilenameDateSheet: View {
    let sampleFilenames: [String]
    let finish: ((defaultTime: String, customFormat: String, utcOffset: String)?) -> Void
    @Environment(\.joongaAccent) private var accent
    @State private var defaultTime = "12:00:00"
    @State private var customFormat = ""
    @State private var utcOffset = ""

    private var validTime: Bool { FilenameDateParser.normalizedTime(defaultTime) != nil }
    private var validOffset: Bool {
        let trimmed = utcOffset.trimmingCharacters(in: .whitespacesAndNewlines)
        return trimmed.isEmpty || (trimmed != "Z" && CaptureTimestamp.offset(trimmed) != nil)
    }

    private var previewMatches: [(name: String, parsed: String?)] {
        sampleFilenames.prefix(3).map { name in
            (name, FilenameDateParser.parse(filename: name, defaultTime: defaultTime, customFormat: customFormat))
        }
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Parse Dates from Filenames").font(.title3.weight(.semibold))
            Text("Automatically detects YYYYMMDD_HHMMSS, YYYY-MM-DD HH.MM.SS, and date-only filenames, or uses a custom format.")
                .font(.caption)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)

            Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 8) {
                GridRow {
                    Text("Custom format (optional)").font(.caption).foregroundStyle(.secondary)
                    TextField("Auto-detect (e.g. yyyyMMdd_HHmmss)", text: $customFormat)
                        .textFieldStyle(.roundedBorder)
                }
                GridRow {
                    Text("Default time (if date only)").font(.caption).foregroundStyle(.secondary)
                    TextField("12:00:00", text: $defaultTime)
                        .textFieldStyle(.roundedBorder)
                        .frame(width: 110, alignment: .leading)
                }
                GridRow {
                    Text("UTC offset (optional)").font(.caption).foregroundStyle(.secondary)
                    TextField("e.g. +01:00 or -05:00", text: $utcOffset)
                        .textFieldStyle(.roundedBorder)
                        .frame(width: 150, alignment: .leading)
                }
            }

            if !previewMatches.isEmpty {
                VStack(alignment: .leading, spacing: 4) {
                    Text("Sample Preview").font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                    ForEach(previewMatches, id: \.name) { item in
                        HStack {
                            Text(item.name).lineLimit(1).truncationMode(.middle)
                            Spacer()
                            Text(item.parsed ?? "No date found")
                                .foregroundStyle(item.parsed == nil ? Color.secondary : Color.primary)
                                .monospacedDigit()
                        }
                        .font(.caption)
                    }
                }
                .padding(10)
                .background(.quaternary.opacity(0.35), in: RoundedRectangle(cornerRadius: 7))
            }

            Spacer(minLength: 4)
            HStack {
                Spacer()
                Button("Cancel") { finish(nil) }.keyboardShortcut(.cancelAction)
                Button("Review Matches") {
                    finish((defaultTime.trimmingCharacters(in: .whitespacesAndNewlines),
                            customFormat.trimmingCharacters(in: .whitespacesAndNewlines),
                            utcOffset.trimmingCharacters(in: .whitespacesAndNewlines)))
                }
                .buttonStyle(.borderedProminent)
                .tint(accent.tint)
                .keyboardShortcut(.defaultAction)
                .disabled(!validTime || !validOffset)
            }
        }
        .padding(20)
        .frame(width: 470, height: 325)
    }
}

private struct BatchFindReplaceSheet: View {
    let availableTags: [String]
    let finish: ((tag: String, mode: BatchTextTransform.Mode, find: String, replacement: String, caseSensitive: Bool, regex: Bool)?) -> Void
    @Environment(\.joongaAccent) private var accent
    @State private var tag = "XMP-dc:Description"
    @State private var mode: BatchTextTransform.Mode = .replace
    @State private var find = ""
    @State private var replacement = ""
    @State private var caseSensitive = false
    @State private var regex = false

    private var canReview: Bool {
        let cleanTag = tag.trimmingCharacters(in: .whitespacesAndNewlines)
        guard cleanTag.range(of: #"\A[A-Za-z][A-Za-z0-9:#_-]*\z"#, options: .regularExpression) != nil else { return false }
        if mode == .replace { return !find.isEmpty }
        return !replacement.isEmpty
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Batch Find & Replace").font(.title3.weight(.semibold))
            Text("Transform text across a metadata tag in the selected files.")
                .font(.caption)
                .foregroundStyle(.secondary)

            HStack(spacing: 8) {
                Text("Tag").font(.caption).foregroundStyle(.secondary).frame(width: 72, alignment: .leading)
                TextField("Tag e.g. XMP-dc:Title", text: $tag)
                    .textFieldStyle(.roundedBorder)
                Menu {
                    ForEach(availableTags, id: \.self) { candidate in
                        Button(candidate) { tag = candidate }
                    }
                } label: {
                    Image(systemName: "chevron.down.circle")
                }
                .menuStyle(.borderlessButton)
                .fixedSize()
                .help("Choose a common tag")
            }

            AccentSegments(label: "Operation", options: BatchTextTransform.Mode.allCases.map { ($0, $0.rawValue) }, selection: $mode)

            if mode == .replace {
                HStack(spacing: 8) {
                    Text("Find").font(.caption).foregroundStyle(.secondary).frame(width: 72, alignment: .leading)
                    TextField("Text or pattern to match", text: $find).textFieldStyle(.roundedBorder)
                }
            }
            HStack(spacing: 8) {
                Text(mode == .replace ? "Replace" : mode == .append ? "Append" : "Prepend")
                    .font(.caption).foregroundStyle(.secondary).frame(width: 72, alignment: .leading)
                TextField("Text", text: $replacement).textFieldStyle(.roundedBorder)
            }

            if mode == .replace {
                HStack(spacing: 16) {
                    Toggle("Case sensitive", isOn: $caseSensitive)
                    Toggle("Regular expression", isOn: $regex)
                }
                .toggleStyle(.checkbox)
                .tint(accent.tint)
            }

            Spacer(minLength: 4)
            HStack {
                Spacer()
                Button("Cancel") { finish(nil) }.keyboardShortcut(.cancelAction)
                Button("Review Changes") {
                    finish((tag.trimmingCharacters(in: .whitespacesAndNewlines), mode, find, replacement, caseSensitive, regex))
                }
                .buttonStyle(.borderedProminent)
                .tint(accent.tint)
                .keyboardShortcut(.defaultAction)
                .disabled(!canReview)
            }
        }
        .padding(20)
        .frame(width: 470, height: 315)
        .onAppear {
            if let first = availableTags.first, !availableTags.contains(tag) { tag = first }
        }
    }
}

extension Library {
    func stageKeywordDelta(_ tag: String, add: [String], remove: [String]) {
        guard !busy, exif != nil, !editingTargets.isEmpty else { return }
        for url in editingTargets {
            let existingRaw: String
            if let draft = drafts[url.path]?[tag] {
                existingRaw = draft
            } else if let stored = inspectedDocuments[url.path]?[tag] {
                existingRaw = TagValueSupport.formatExifValue(stored)
            } else {
                existingRaw = ""
            }
            let currentList = TagValueSupport.parseKeywords(existingRaw)
            let updated = TagValueSupport.mergeKeywordDelta(existing: currentList, add: add, remove: remove)
            drafts[url.path, default: [:]][tag] = TagValueSupport.joinKeywords(updated)
        }
        message = "Staged \(TagValueSupport.tagName(tag)) for \(editingTargets.count) files."
    }

    var allTagProfiles: [TagProfile] {
        TagProfile.builtIn + customTagProfiles
    }

    var activeTagProfile: TagProfile {
        allTagProfiles.first { $0.id == activeTagProfileID } ?? TagProfile.builtIn[0]
    }

    func selectTagProfile(_ id: String) {
        activeTagProfileID = id
        JoongaTagStorage.set(id, forKey: "ActiveTagProfile")
    }

    func saveCustomTagProfile(from pinned: Set<String>) {
        let sorted = pinned.sorted()
        guard !sorted.isEmpty else {
            message = "Pin one or more tags first to save a custom profile."
            return
        }
        let alert = NSAlert()
        alert.messageText = "Save Tag Profile"
        alert.informativeText = "Create a visibility profile containing your \(sorted.count) pinned tags."
        let input = NSTextField(string: "")
        input.placeholderString = "Profile name"
        input.frame = NSRect(x: 0, y: 0, width: 260, height: 24)
        alert.accessoryView = input
        alert.addButton(withTitle: "Save")
        alert.addButton(withTitle: "Cancel")
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        let name = input.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty else { return }
        let profile = TagProfile(id: "custom-" + UUID().uuidString, name: name, tags: sorted, isBuiltIn: false)
        customTagProfiles.append(profile)
        persistCustomTagProfiles()
        selectTagProfile(profile.id)
    }

    func deleteCustomTagProfile(_ id: String) {
        customTagProfiles.removeAll { $0.id == id }
        persistCustomTagProfiles()
        if activeTagProfileID == id { selectTagProfile(TagProfile.allID) }
    }

    private func persistCustomTagProfiles() {
        if let data = try? JSONEncoder().encode(customTagProfiles),
           let array = try? JSONSerialization.jsonObject(with: data) {
            JoongaTagStorage.set(array, forKey: "TagProfiles")
        }
    }

    func showStripMetadata(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        var choice: MetadataStripOptions?
        runModalSheet(title: "Strip Metadata", width: 440, height: 340) { close in
            StripMetadataSheet(count: urls.count) { selected in
                choice = selected
                close()
            }
        }
        guard let choice, choice.hasSelection else { return }
        let ops = choice.operations()
        writeMetadata(ops, to: urls)
        message = "Staged metadata removal for \(urls.count) \(urls.count == 1 ? "file" : "files")."
    }

    func showFilenameDateParser(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        var options: (defaultTime: String, customFormat: String, utcOffset: String)?
        runModalSheet(title: "Parse Dates from Filenames", width: 470, height: 325) { close in
            FilenameDateSheet(sampleFilenames: urls.map(\.lastPathComponent)) { selected in
                options = selected
                close()
            }
        }
        guard let options else { return }
        let existingDrafts = drafts
        let existingDST = dateDSTPreferences
        let existingZone = pendingZoneOverrides
        busy = true
        message = "Reading current dates…"
        DispatchQueue.global(qos: .userInitiated).async {
            let metadata = self.readReviewBatch(urls)
            let zoneOverride = options.utcOffset.isEmpty ? nil : options.utcOffset
            let rows = urls.map { url -> (URL, [String: String], [String]) in
                guard let parsed = FilenameDateParser.parse(
                    filename: url.lastPathComponent,
                    defaultTime: options.defaultTime,
                    customFormat: options.customFormat
                ) else {
                    return (url, [:], ["No date pattern matched filename."])
                }
                let stored = metadata[url.path] ?? [:]
                let draft = existingDrafts[url.path] ?? [:]
                guard let edits = UnifiedDateSupport.stageUnifiedDate(
                    parsed,
                    for: url,
                    stored: stored,
                    currentDraft: draft,
                    dstOverride: existingDST[url.path],
                    zoneOverride: zoneOverride ?? existingZone[url.path]
                ) else {
                    return (url, [:], ["Parsed date \(parsed) was not valid."])
                }
                let details = edits.keys.sorted().compactMap { key -> String? in
                    guard let value = edits[key] else { return nil }
                    let before = draft[key] ?? stored[key].map { TagValueSupport.formatExifValue($0) } ?? "Not set"
                    return "\(key)\n\(before) → \(value)"
                }
                return (url, edits, details)
            }
            DispatchQueue.main.async {
                self.busy = false
                self.message = ""
                let selected = self.reviewBatch("Review Parsed Dates", rows: rows.map { url, edits, details in
                    BatchReviewRow(url: url, details: details, canStage: !edits.isEmpty)
                })
                guard !selected.isEmpty else { return }
                var pending = self.drafts
                for (url, edits, _) in rows where selected.contains(url) {
                    pending[url.path, default: [:]].merge(edits) { _, updated in updated }
                }
                self.drafts = pending
                self.dateResetVersion += 1
                self.message = "Staged filename dates for \(selected.count) of \(urls.count) files."
            }
        }
    }

    func syncFileDatesToCaptureDate(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        let existingDrafts = drafts
        let defaultZoneMinutes = TimeZone.current.secondsFromGMT() / 60
        let displayFormatter = DateFormatter()
        displayFormatter.locale = Locale(identifier: "en_US_POSIX")
        displayFormatter.dateFormat = "yyyy:MM:dd HH:mm:ss"

        busy = true
        message = "Reading capture timestamps…"
        DispatchQueue.global(qos: .userInitiated).async {
            let metadata = self.readReviewBatch(urls, fields: CaptureTimestamp.trackFields + [
                "ExifIFD:OffsetTimeOriginal", "ExifIFD:OffsetTimeDigitized"
            ])
            let rows = urls.map { url -> (URL, Date?, [String]) in
                guard let document = metadata[url.path] else {
                    return (url, nil, ["Could not read metadata."])
                }
                let tags = document.merging(existingDrafts[url.path] ?? [:]) { _, draft in draft }
                guard let instant = CaptureTimestamp.instant(tags, defaultZone: defaultZoneMinutes, correction: 0) else {
                    return (url, nil, ["No capture timestamp found."])
                }
                let attrs = try? FileManager.default.attributesOfItem(atPath: url.path)
                let currentCreate = (attrs?[.creationDate] as? Date).map { displayFormatter.string(from: $0) } ?? "Unknown"
                let currentModify = (attrs?[.modificationDate] as? Date).map { displayFormatter.string(from: $0) } ?? "Unknown"
                let targetText = displayFormatter.string(from: instant)
                if currentCreate == targetText && currentModify == targetText {
                    return (url, nil, ["File dates already match \(targetText)."])
                }
                return (url, instant, [
                    "Created: \(currentCreate) → \(targetText)",
                    "Modified: \(currentModify) → \(targetText)"
                ])
            }
            DispatchQueue.main.async {
                self.busy = false
                self.message = ""
                let selected = self.reviewBatch(
                    "Sync File Dates to Capture Date",
                    rows: rows.map { BatchReviewRow(url: $0.0, details: $0.2, canStage: $0.1 != nil) },
                    detail: "Updates file system creation and modification dates directly without modifying media bytes.",
                    confirmTitle: "Update File Dates"
                )
                guard !selected.isEmpty else { return }
                var updatedCount = 0
                var logs = [String]()
                for (url, targetDate, _) in rows where selected.contains(url) {
                    guard let targetDate else { continue }
                    do {
                        try FileManager.default.setAttributes(
                            [.creationDate: targetDate, .modificationDate: targetDate],
                            ofItemAtPath: url.path
                        )
                        updatedCount += 1
                    } catch {
                        logs.append("\(url.path): \(error.localizedDescription)")
                    }
                }
                self.message = "Updated file dates for \(updatedCount) of \(selected.count) files."
                if !logs.isEmpty { self.report = logs.joined(separator: "\n") }
                self.refreshMedia(Array(selected.map(\.path)))
            }
        }
    }

    func showBatchFindReplace(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        let commonTags = [
            "XMP-dc:Title", "XMP-dc:Description", "XMP-dc:Subject", "IPTC:Keywords",
            "EXIF:Artist", "EXIF:Copyright", "EXIF:ImageDescription", "EXIF:UserComment",
            "XMP-photoshop:City", "XMP-photoshop:State", "XMP-photoshop:Country",
            "Keys:Title", "Keys:Description", "ItemList:Title", "ItemList:Comment"
        ]
        var params: (tag: String, mode: BatchTextTransform.Mode, find: String, replacement: String, caseSensitive: Bool, regex: Bool)?
        runModalSheet(title: "Batch Find & Replace", width: 470, height: 315) { close in
            BatchFindReplaceSheet(availableTags: commonTags) { selected in
                params = selected
                close()
            }
        }
        guard let params else { return }
        let existingDrafts = drafts
        busy = true
        message = "Reading \(params.tag)…"
        DispatchQueue.global(qos: .userInitiated).async {
            let metadata = self.readReviewBatch(urls, fields: [params.tag])
            let rows = urls.map { url -> (URL, String?, [String]) in
                guard let document = metadata[url.path] else {
                    return (url, nil, ["Could not read metadata."])
                }
                let current: String
                if let draft = existingDrafts[url.path]?[params.tag] {
                    current = draft
                } else if let raw = document[params.tag] {
                    current = TagValueSupport.formatExifValue(raw)
                } else {
                    current = ""
                }
                guard let updated = BatchTextTransform.apply(
                    current: current,
                    mode: params.mode,
                    find: params.find,
                    replacement: params.replacement,
                    caseSensitive: params.caseSensitive,
                    regex: params.regex
                ) else {
                    return (url, nil, ["Unchanged (\(current.isEmpty ? "Not set" : current))."])
                }
                return (url, updated, ["\(params.tag)\n\(current.isEmpty ? "Not set" : current) → \(updated)"])
            }
            DispatchQueue.main.async {
                self.busy = false
                self.message = ""
                let selected = self.reviewBatch("Review Find & Replace", rows: rows.map {
                    BatchReviewRow(url: $0.0, details: $0.2, canStage: $0.1 != nil)
                })
                guard !selected.isEmpty else { return }
                var pending = self.drafts
                for (url, updated, _) in rows where selected.contains(url) {
                    if let updated { pending[url.path, default: [:]][params.tag] = updated }
                }
                self.drafts = pending
                self.message = "Staged text changes for \(selected.count) of \(urls.count) files."
            }
        }
    }

    func assignICCProfile(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        let panel = NSOpenPanel()
        let types = ["icc", "icm"].compactMap { UTType(filenameExtension: $0) }
        if !types.isEmpty { panel.allowedContentTypes = types }
        panel.prompt = "Stage ICC Profile"
        guard panel.runModal() == .OK, let profile = panel.url else { return }
        let size = (try? profile.resourceValues(forKeys: [.fileSizeKey]))?.fileSize ?? 0
        guard (1...25_000_000).contains(size),
              profile.path.rangeOfCharacter(from: .newlines) == nil else {
            message = "Choose a readable ICC/ICM profile under 25 MB."
            return
        }
        writeMetadata(["-ICC_Profile<=\(profile.path)"], to: urls)
        message = "Staged ICC profile for \(urls.count) \(urls.count == 1 ? "file" : "files")."
    }

    func removeICCProfile(for urls: [URL]) {
        guard !urls.isEmpty, !busy, exif != nil else { return }
        writeMetadata(["-ICC_Profile="], to: urls)
        message = "Staged ICC profile removal for \(urls.count) \(urls.count == 1 ? "file" : "files")."
    }

    func extractEmbeddedThumbnails(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, let exifPath = currentExifPath() else { return }
        let panel = NSOpenPanel()
        panel.canChooseFiles = false
        panel.canChooseDirectories = true
        panel.canCreateDirectories = true
        panel.prompt = "Extract Here"
        guard panel.runModal() == .OK, let folder = panel.url else { return }
        busy = true
        message = "Extracting embedded thumbnails…"
        DispatchQueue.global(qos: .userInitiated).async {
            var extracted = 0
            var logs = [String]()
            for url in urls {
                let destination = folder.appendingPathComponent(url.deletingPathExtension().lastPathComponent + "_thumb.jpg")
                if FileManager.default.fileExists(atPath: destination.path) {
                    logs.append("Skipped existing: \(destination.lastPathComponent)")
                    continue
                }
                let process = Process()
                process.executableURL = URL(fileURLWithPath: exifPath)
                process.arguments = ["-b", "-ThumbnailImage", url.path]
                let stdout = Pipe()
                let stderr = Pipe()
                process.standardInput = FileHandle.nullDevice
                process.standardOutput = stdout
                process.standardError = stderr
                do {
                    try process.run()
                    let data = stdout.fileHandleForReading.readDataToEndOfFile()
                    process.waitUntilExit()
                    if process.terminationStatus == 0, !data.isEmpty {
                        try data.write(to: destination, options: .withoutOverwriting)
                        extracted += 1
                        logs.append("Extracted: \(destination.lastPathComponent)")
                    } else {
                        logs.append("No embedded thumbnail: \(url.lastPathComponent)")
                    }
                } catch {
                    logs.append("Failed \(url.lastPathComponent): \(error.localizedDescription)")
                }
            }
            DispatchQueue.main.async {
                self.busy = false
                self.message = "Extracted \(extracted) of \(urls.count) thumbnails."
                self.report = logs.joined(separator: "\n")
            }
        }
    }

    func removeEmbeddedThumbnails(for urls: [URL]) {
        guard !urls.isEmpty, !busy, exif != nil else { return }
        writeMetadata(["-ThumbnailImage="], to: urls)
        message = "Staged thumbnail removal for \(urls.count) \(urls.count == 1 ? "file" : "files")."
    }

    func cleanUpOriginalBackups() {
        guard !busy, !mediaLoading else { return }
        var seedPaths = mediaItems.map(\.url.path)
            + files.compactMap { $0.original?.path }
            + files.map { $0.exported.path }
            + unmatchedOriginals.map(\.path)
        if seedPaths.isEmpty {
            let panel = NSOpenPanel()
            panel.canChooseFiles = false
            panel.canChooseDirectories = true
            panel.prompt = "Scan Folder"
            panel.message = "Choose a folder to scan for _original ExifTool backups."
            guard panel.runModal() == .OK, let folder = panel.url else { return }
            seedPaths = list(folder).map(\.path)
        }
        let backups = OriginalBackupSupport.findBackups(near: seedPaths)
        guard !backups.isEmpty else {
            message = "No _original backup files found."
            return
        }
        let alert = NSAlert()
        alert.messageText = "Move \(backups.count) _original backup \(backups.count == 1 ? "file" : "files") to Trash?"
        let preview = backups.prefix(6).map { URL(fileURLWithPath: $0).lastPathComponent }.joined(separator: "\n")
        let more = backups.count > 6 ? "\n…and \(backups.count - 6) more" : ""
        alert.informativeText = preview + more
        alert.addButton(withTitle: "Move to Trash").hasDestructiveAction = true
        alert.addButton(withTitle: "Cancel")
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        var trashed = 0
        var errors = [String]()
        for path in backups {
            do {
                try FileManager.default.trashItem(at: URL(fileURLWithPath: path), resultingItemURL: nil)
                trashed += 1
            } catch {
                errors.append("\(path): \(error.localizedDescription)")
            }
        }
        message = "Moved \(trashed) of \(backups.count) backup files to Trash."
        if !errors.isEmpty { report = errors.joined(separator: "\n") }
    }
}
