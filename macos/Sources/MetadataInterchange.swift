import AppKit
import UniformTypeIdentifiers

extension Library {
    private static let xmpClipboard = NSPasteboard.PasteboardType("com.jaisinghdhaliwal.joongatag.xmp")
    var canPasteXMP: Bool { NSPasteboard.general.availableType(from: [Self.xmpClipboard]) != nil }

    func copyXMP(from url: URL) {
        readXMP(from: url) { tags in
            guard let data = try? JSONEncoder().encode(tags) else { return }
            NSPasteboard.general.clearContents()
            NSPasteboard.general.setData(data, forType: Self.xmpClipboard)
            self.message = "Copied \(tags.count) scalar XMP tags."
        }
    }

    func pasteXMP(to urls: [URL]) {
        guard let data = NSPasteboard.general.data(forType: Self.xmpClipboard),
              let tags = try? JSONDecoder().decode([String: String].self, from: data) else { return }
        stageXMP(tags, for: urls)
    }

    func importSidecar(for urls: [URL]) {
        guard !urls.isEmpty, !busy, exif != nil else { return }
        let picker = NSOpenPanel()
        picker.allowedContentTypes = [UTType(filenameExtension: "xmp") ?? .data]
        picker.prompt = "Stage Tags"
        guard picker.runModal() == .OK, let url = picker.url, url.pathExtension.lowercased() == "xmp" else { return }
        readXMP(from: url) { self.stageXMP($0, for: urls) }
    }

    private static func validXMP(_ tag: String, _ value: String) -> Bool {
        !tag.hasPrefix("XMP-x:") && !tag.hasPrefix("XMP-xmpNote:")
            && tag.range(of: #"\AXMP-[A-Za-z0-9-]+:[A-Za-z][A-Za-z0-9-]*\z"#, options: .regularExpression) != nil
            && !value.isEmpty && value.rangeOfCharacter(from: .newlines) == nil && !value.contains("\0")
    }

    private func readXMP(from url: URL, completion: @escaping ([String: String]) -> Void) {
        guard !busy, !mediaLoading, exif != nil else { return }
        busy = true
        message = "Reading XMP tags…"
        DispatchQueue.global(qos: .userInitiated).async {
            let tags = self.read(url).compactMapValues { $0 as? String ?? ($0 as? NSNumber)?.stringValue }
                .filter { Self.validXMP($0.key, $0.value) }
            DispatchQueue.main.async {
                self.busy = false
                if tags.isEmpty { self.message = "No supported single-line XMP tags found." }
                else { completion(tags) }
            }
        }
    }

    private func stageXMP(_ tags: [String: String], for urls: [URL]) {
        guard !busy, !mediaLoading, exif != nil else { return }
        let operations = tags.filter { Self.validXMP($0.key, $0.value) }.sorted { $0.key < $1.key }
            .map { "-\($0.key)=\($0.value)" }
        writeMetadata(operations, to: urls)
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
            let rows = urls.map { url in
                self.read(url).compactMapValues { $0 as? String ?? ($0 as? NSNumber)?.stringValue }
                    .filter { $0.key != "SourceFile" }
            }
            let keys = Set(rows.flatMap { $0.keys }).sorted()
            let header = (["SourceFile"] + keys).map(Self.csvCell).joined(separator: ",")
            let body = zip(urls, rows).map { url, row in
                ([url.path] + keys.map { row[$0] ?? "" }).map(Self.csvCell).joined(separator: ",")
            }
            let status: String
            do {
                guard !keys.isEmpty else { throw CocoaError(.fileReadCorruptFile) }
                try ([header] + body).joined(separator: "\r\n").write(to: destination, atomically: true, encoding: .utf8)
                status = "Exported metadata for \(rows.filter { !$0.isEmpty }.count) of \(urls.count) files."
            } catch { status = "CSV export failed. " + error.localizedDescription }
            DispatchQueue.main.async { self.busy = false; self.message = status }
        }
    }

    private static func csvCell(_ value: String) -> String {
        let initial = value.trimmingCharacters(in: .whitespacesAndNewlines).first
        let safe = initial.map { "=+-@".contains($0) } == true ? "'" + value : value
        return "\"" + safe.replacingOccurrences(of: "\"", with: "\"\"") + "\""
    }
}
