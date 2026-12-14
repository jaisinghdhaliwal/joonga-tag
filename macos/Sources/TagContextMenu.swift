import AppKit
import SwiftUI

struct TagContextMenu: View {
    @ObservedObject var library: Library
    let row: MetadataRow
    @Binding var pinned: Set<String>

    private var writableTag: String? { editableMetadataTag(row, rows: library.metadata) }
    private var value: String? {
        if let tag = writableTag {
            let pending = Set(library.editingTargets.map { library.drafts[$0.path]?[tag] })
            if pending.count == 1, let draft = pending.first ?? nil { return draft }
            if pending.count > 1 { return nil }
        }
        let primary = library.mode == .transfer && (library.editing ? library.editOriginal : library.activeOriginals)
            ? row.original : row.exported
        return row.mixed || primary == "—" ? nil : primary
    }

    var body: some View {
        Button("Copy Tag Name") { copy(row.id) }
        Button("Copy Value") { if let value { copy(value) } }.disabled(value == nil)
        if let tag = writableTag {
            Button("Stage Clipboard Value") {
                if let text = NSPasteboard.general.string(forType: .string),
                   !text.isEmpty, !text.contains("\0"),
                   (TagValueSupport.isMultilineTag(tag) || text.rangeOfCharacter(from: .newlines) == nil) {
                    library.stageTagValue(tag, value: text)
                } else { library.message = "Copy a valid value first." }
            }.disabled(library.busy || library.exif == nil)
            if library.mode == .transfer, let match = library.selected, match.original != nil, !row.mixed {
                let reference = library.editOriginal ? row.exported : row.original
                Button("Stage Other Pane’s Value") { library.stageTagValue(tag, value: reference) }
                    .disabled(!library.editing || library.busy || library.exif == nil || reference == "—")
            }
        }
        Button("Compare Values Across Files…") { library.compareTag(row.id) }
            .disabled(library.selectedTargets.count < 2 || library.busy || library.exif == nil)
        Divider()
        Button(pinned.contains(row.id) ? "Unpin Tag" : "Pin Tag") {
            if !pinned.insert(row.id).inserted { pinned.remove(row.id) }
            JoongaTagStorage.set(pinned.sorted(), forKey: "PinnedMetadataTags")
        }
    }

    private func copy(_ text: String) {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(text, forType: .string)
    }
}

extension Library {
    func stageTagValue(_ tag: String, value: String) {
        guard !busy, exif != nil,
              tag.range(of: #"\A[A-Za-z][A-Za-z0-9:#_-]*\z"#, options: .regularExpression) != nil,
              !value.isEmpty, !value.contains("\0"),
              (TagValueSupport.isMultilineTag(tag) || value.rangeOfCharacter(from: .newlines) == nil) else { return }
        let targets = editing ? editingTargets : selectedTargets
        for url in targets { drafts[url.path, default: [:]][tag] = value }
        message = "Staged \(tag) for \(targets.count) files."
    }

    func compareTag(_ tag: String) {
        let targets = selectedTargets
        let pending = drafts
        guard !busy, !mediaLoading, targets.count > 1 else { return }
        busy = true
        message = "Reading \(tag)…"
        DispatchQueue.global(qos: .userInitiated).async {
            let metadata = self.readReviewBatch(targets.filter { pending[$0.path]?[tag] == nil })
            let rows = targets.map { url -> (URL, [String]) in
                if let draft = pending[url.path]?[tag] {
                    return (url, [draft.isEmpty ? "Pending removal" : draft + " (pending)"])
                }
                guard let tags = metadata[url.path] else { return (url, ["Could not read metadata."]) }
                let value = tags[tag] ?? (cameraTagName(tag).flatMap { name in
                    tags.keys.sorted().first(where: { cameraTagName($0) == name }).flatMap { tags[$0] }
                })
                return (url, [value.map { String(describing: $0) } ?? "Not set"])
            }
            DispatchQueue.main.async {
                self.busy = false
                self.message = ""
                _ = self.reviewBatch("Compare \(tag)", rows: rows.map { BatchReviewRow(url: $0.0, details: $0.1) },
                                     detail: "Values for the selected files.")
            }
        }
    }
}
