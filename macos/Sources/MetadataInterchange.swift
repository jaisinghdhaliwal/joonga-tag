import AppKit
import UniformTypeIdentifiers

extension Library {
    private static let xmpClipboard = NSPasteboard.PasteboardType("com.jaisinghdhaliwal.joongatag.xmp.v2")
    var canPasteXMP: Bool { NSPasteboard.general.availableType(from: [Self.xmpClipboard]) != nil }

    func copyXMP(from url: URL) {
        readXMP(from: url) { operations in
            guard let data = try? JSONEncoder().encode(operations) else { return }
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setData(data, forType: Self.xmpClipboard)
            self.message = "Copied XMP tags."
        }
    }

    func pasteXMP(to urls: [URL]) {
        guard let data = NSPasteboard.general.data(forType: Self.xmpClipboard),
              let operations = try? JSONDecoder().decode([String].self, from: data) else { return }
        let valid = operations.filter {
            $0.range(of: #"\A-XMP-(?!x:|xmpNote:)[A-Za-z0-9-]+:[A-Za-z][A-Za-z0-9-]*="#, options: .regularExpression) != nil &&
                $0.rangeOfCharacter(from: .newlines) == nil && !$0.contains("\0")
        }
        guard valid.count == operations.count else { message = "Could not read the copied XMP tags."; return }
        writeMetadata(valid, to: urls)
    }

    func importSidecar(for urls: [URL]) {
        guard !urls.isEmpty, !busy, exif != nil else { return }
        let picker = NSOpenPanel()
        picker.allowedContentTypes = [UTType(filenameExtension: "xmp") ?? .data]
        picker.prompt = "Stage Tags"
        guard picker.runModal() == .OK, let url = picker.url, url.pathExtension.lowercased() == "xmp" else { return }
        readXMP(from: url) { self.writeMetadata($0, to: urls) }
    }

    private func xmpOperations(from url: URL) -> [String] {
        guard let data = runJSON(["-j", "-struct", "-G1", "-s", "-a", "-XMP:all", url.path]),
              let rows = try? JSONSerialization.jsonObject(with: data) as? [[String: Any]], let tags = rows.first else { return [] }
        return InterchangeFormats.xmpOperations(tags)
    }

    private func readXMP(from url: URL, completion: @escaping ([String]) -> Void) {
        guard !busy, !mediaLoading, exif != nil else { return }
        busy = true
        message = "Reading XMP tags…"
        DispatchQueue.global(qos: .userInitiated).async {
            let operations = self.xmpOperations(from: url)
            DispatchQueue.main.async {
                self.busy = false
                if operations.isEmpty { self.message = "No supported XMP tags found." }
                else { completion(operations) }
            }
        }
    }

    func matchSidecars(for urls: [URL]) {
        guard !busy, !mediaLoading, exif != nil else { return }
        busy = true
        message = "Finding XMP sidecars…"
        let stems = Dictionary(grouping: urls) { $0.deletingPathExtension().path.lowercased() }
        DispatchQueue.global(qos: .userInitiated).async {
            let rows = urls.map { url -> (URL, [String], String) in
                let exact = url.appendingPathExtension("xmp")
                let stem = url.deletingPathExtension()
                let alternate = stem.appendingPathExtension("xmp")
                let sidecar: URL
                if FileManager.default.fileExists(atPath: exact.path) { sidecar = exact }
                else if stems[stem.path.lowercased()]?.count == 1, FileManager.default.fileExists(atPath: alternate.path) {
                    sidecar = alternate
                } else { return (url, [], "No unambiguous sidecar.") }
                let operations = self.xmpOperations(from: sidecar)
                return (url, operations, operations.isEmpty ? "No supported tags in \(sidecar.lastPathComponent)." : sidecar.lastPathComponent)
            }
            DispatchQueue.main.async {
                self.busy = false
                self.message = ""
                let selected = self.reviewBatch("Review Sidecar Matches", rows: rows.map { url, operations, info in
                    BatchReviewRow(url: url, details: [info] + operations, canStage: !operations.isEmpty)
                })
                guard !selected.isEmpty else { return }
                var pending = self.workflowDrafts
                for (url, operations, _) in rows where selected.contains(url) { pending[url.path, default: []] += operations }
                self.workflowDrafts = pending
                self.message = "Staged matching sidecars for \(selected.count) files."
            }
        }
    }

    func importMetadataCSV(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        let picker = NSOpenPanel()
        picker.allowedContentTypes = [.commaSeparatedText]
        guard picker.runModal() == .OK, let source = picker.url else { return }
        let pending = drafts
        busy = true
        message = "Reading metadata CSV…"
        DispatchQueue.global(qos: .userInitiated).async {
            guard let input = try? String(contentsOf: source, encoding: .utf8),
                  let document = try? InterchangeFormats.csvRows(input),
                  let header = document.first, let pathIndex = header.firstIndex(of: "SourceFile") else {
                DispatchQueue.main.async { self.busy = false; self.message = "Choose a UTF-8 CSV with a SourceFile column." }
                return
            }
            let records = document.dropFirst().filter { $0 != [""] }
            if let invalid = records.firstIndex(where: { $0.count != header.count }) {
                let message = "CSV record \(invalid + 2) has \(records[invalid].count) fields. Expected \(header.count)."
                DispatchQueue.main.async { self.busy = false; self.message = message }
                return
            }
            let inputRows = Dictionary(grouping: records) {
                InterchangeFormats.unprotectCSV($0[pathIndex])
            }
            guard Set(header.map { $0.lowercased() }).count == header.count else {
                DispatchQueue.main.async { self.busy = false; self.message = "Each CSV column must have a unique name." }
                return
            }
            let columns = header.indices.filter { InterchangeFormats.csvTag(header[$0]) }
            guard !columns.isEmpty else {
                DispatchQueue.main.async { self.busy = false; self.message = "The CSV has no supported metadata columns." }
                return
            }
            let metadata = self.readReviewBatch(urls.filter { inputRows[$0.path]?.count == 1 })
            let changes = urls.map { url -> (URL, [String: String], [String]) in
                guard let rows = inputRows[url.path], rows.count == 1, let row = rows.first else {
                    return (url, [:], [inputRows[url.path] == nil ? "No matching SourceFile." : "Duplicate SourceFile rows."])
                }
                guard let document = metadata[url.path] else { return (url, [:], ["Could not read metadata."]) }
                let current = document.merging(pending[url.path] ?? [:]) { _, draft in draft }
                var values = [String: String]()
                var details = [String]()
                for index in columns {
                    let value = InterchangeFormats.unprotectCSV(row[index])
                    let tag = header[index]
                    let before = current[tag].map { String(describing: $0) }
                    guard !value.isEmpty, value.rangeOfCharacter(from: .newlines) == nil, !value.contains("\0"),
                          !value.hasPrefix("["), !value.hasPrefix("{"), before != value else { continue }
                    values[tag] = value
                    details.append("\(tag)  \(before ?? "Not set") → \(value)")
                }
                return (url, values, details.isEmpty ? ["No supported changes."] : details)
            }
            DispatchQueue.main.async {
                self.busy = false
                self.message = ""
                let selected = self.reviewBatch("Review CSV Changes", rows: changes.map { url, values, details in
                    BatchReviewRow(url: url, details: details, canStage: !values.isEmpty)
                })
                guard !selected.isEmpty else { return }
                var pending = self.drafts
                for (url, values, _) in changes where selected.contains(url) {
                    pending[url.path, default: [:]].merge(values) { _, new in new }
                }
                self.drafts = pending
                self.message = "Staged CSV changes for \(selected.count) files."
            }
        }
    }

    func exportSidecars(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        let picker = NSOpenPanel()
        picker.canChooseDirectories = true
        picker.canChooseFiles = false
        picker.prompt = "Export Sidecars"
        guard picker.runModal() == .OK, let folder = picker.url else { return }
        busy = true
        message = "Exporting XMP sidecars…"
        DispatchQueue.global(qos: .userInitiated).async {
            let summary = urls.map { url -> String in
                let destination = folder.appendingPathComponent(url.lastPathComponent + ".xmp")
                guard !FileManager.default.fileExists(atPath: destination.path) else {
                    return "Skipped \(destination.lastPathComponent): already exists."
                }
                let (code, output) = self.run(["-o", destination.path, url.path])
                let exported = code == 0 && FileManager.default.fileExists(atPath: destination.path)
                return "\(exported ? "Exported" : "Failed") \(destination.lastPathComponent)\n\(output)"
            }.joined(separator: "\n\n")
            DispatchQueue.main.async {
                self.busy = false
                self.message = "XMP export finished."
                self.report = summary
            }
        }
    }

    func exportMetadataCSV(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        let picker = NSSavePanel()
        picker.allowedContentTypes = [.commaSeparatedText]
        picker.nameFieldStringValue = "Metadata.csv"
        guard picker.runModal() == .OK, let destination = picker.url else { return }
        busy = true
        message = "Exporting metadata…"
        DispatchQueue.global(qos: .userInitiated).async {
            let metadata = self.readReviewBatch(urls)
            let readable = urls.filter { metadata[$0.path] != nil }
            let rows = readable.map { url in
                (metadata[url.path] ?? [:]).compactMapValues { $0 as? String ?? ($0 as? NSNumber)?.stringValue }
                    .filter { $0.key != "SourceFile" }
            }
            let keys = Set(rows.flatMap { $0.keys }).sorted()
            let header = (["SourceFile"] + keys).map(Self.csvCell).joined(separator: ",")
            let body = zip(readable, rows).map { url, row in
                ([url.path] + keys.map { row[$0] ?? "" }).map(Self.csvCell).joined(separator: ",")
            }
            let status: String
            do {
                guard !keys.isEmpty else { throw CocoaError(.fileReadCorruptFile) }
                try ([header] + body).joined(separator: "\r\n").write(to: destination, atomically: true, encoding: .utf8)
                status = "Exported metadata for \(readable.count) of \(urls.count) files."
            } catch { status = "CSV export failed. " + error.localizedDescription }
            DispatchQueue.main.async { self.busy = false; self.message = status }
        }
    }

    private static func csvCell(_ value: String) -> String {
        let initial = value.trimmingCharacters(in: .whitespacesAndNewlines).first
        let safe = value.hasPrefix("'") || initial.map { "=+-@".contains($0) } == true ? "'" + value : value
        return "\"" + safe.replacingOccurrences(of: "\"", with: "\"\"") + "\""
    }
}
