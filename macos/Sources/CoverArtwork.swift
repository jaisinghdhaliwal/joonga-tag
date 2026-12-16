import AppKit
import ImageIO
import SwiftUI
import UniformTypeIdentifiers

extension Library {
    func artworkTargets(_ urls: [URL]) -> [URL] {
        urls.filter { MediaSupport.isArtworkWritableExtension($0.pathExtension) }
    }

    static func extractBinaryTag(_ tag: String, from url: URL, exifPath: String) -> Data? {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: exifPath)
        process.arguments = ["-b", "-\(tag)", url.path]
        let stdout = Pipe()
        process.standardInput = FileHandle.nullDevice
        process.standardOutput = stdout
        process.standardError = FileHandle.nullDevice
        do {
            try process.run()
            let data = stdout.fileHandleForReading.readDataToEndOfFile()
            process.waitUntilExit()
            guard process.terminationStatus == 0, !data.isEmpty, data.count <= 35_000_000 else { return nil }
            return data
        } catch {
            return nil
        }
    }

    static func extractEmbeddedArtworkData(from url: URL, exifPath: String) -> (data: Data, format: String)? {
        for tag in MediaSupport.artworkTags(for: url.pathExtension) {
            if let data = extractBinaryTag(tag, from: url, exifPath: exifPath),
               let format = MediaSupport.detectImageFormat(data) {
                return (data, format)
            }
        }
        return nil
    }

    static func decodedDownsampledImage(from data: Data, maxPixelSize: Int) -> NSImage? {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil) else { return NSImage(data: data) }
        let options: [CFString: Any] = [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceThumbnailMaxPixelSize: max(64, maxPixelSize)
        ]
        guard let cgImage = CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary) else {
            return NSImage(data: data)
        }
        return NSImage(cgImage: cgImage, size: NSSize(width: cgImage.width, height: cgImage.height))
    }

    func stageCoverArtwork(for urls: [URL]) {
        let targets = artworkTargets(urls)
        guard !targets.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        let picker = NSOpenPanel()
        picker.allowedContentTypes = [.jpeg, .png]
        picker.prompt = "Stage Artwork"
        guard picker.runModal() == .OK, let file = picker.url else { return }
        let size = (try? file.resourceValues(forKeys: [.fileSizeKey]))?.fileSize ?? 0
        guard (1...25_000_000).contains(size),
              let image = CGImageSourceCreateWithURL(file as CFURL, nil),
              let type = CGImageSourceGetType(image) as String?,
              [UTType.jpeg.identifier, UTType.png.identifier].contains(type),
              file.path.rangeOfCharacter(from: .newlines) == nil else {
            message = "Choose a readable JPEG or PNG under 25 MB."
            return
        }
        writeMetadata(["-ItemList:CoverArt<=\(file.path)"], to: targets)
        message = "Staged cover artwork for \(targets.count) \(targets.count == 1 ? "file" : "files")."
    }

    func removeCoverArtwork(for urls: [URL]) {
        let targets = artworkTargets(urls)
        guard !targets.isEmpty, !busy, exif != nil else { return }
        writeMetadata(["-ItemList:CoverArt="], to: targets)
        message = "Staged cover artwork removal for \(targets.count) \(targets.count == 1 ? "file" : "files")."
    }

    func extractCoverArtwork(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, let exifPath = currentExifPath() else { return }

        if urls.count == 1, let file = urls.first {
            guard let extracted = Self.extractEmbeddedArtworkData(from: file, exifPath: exifPath) else {
                message = "No embedded artwork found in \(file.lastPathComponent)."
                return
            }
            let panel = NSSavePanel()
            panel.nameFieldStringValue = "\(file.deletingPathExtension().lastPathComponent)_artwork.\(extracted.format)"
            panel.prompt = "Extract Artwork"
            guard panel.runModal() == .OK, let destination = panel.url else { return }
            do {
                try extracted.data.write(to: destination, options: .atomic)
                message = "Extracted artwork to \(destination.lastPathComponent)."
            } catch {
                report = "Could not extract artwork: \(error.localizedDescription)"
            }
            return
        }

        let picker = NSOpenPanel()
        picker.canChooseFiles = false
        picker.canChooseDirectories = true
        picker.canCreateDirectories = true
        picker.prompt = "Extract Here"
        picker.message = "Choose a folder to save extracted cover artwork."
        guard picker.runModal() == .OK, let folder = picker.url else { return }

        busy = true
        DispatchQueue.global(qos: .userInitiated).async {
            var saved = 0
            var skipped = 0
            var lines = [String]()
            let files = FileManager.default
            for url in urls {
                guard let extracted = Self.extractEmbeddedArtworkData(from: url, exifPath: exifPath) else {
                    skipped += 1
                    lines.append("\(url.path)\nNo embedded artwork found.")
                    continue
                }
                let stem = url.deletingPathExtension().lastPathComponent
                var dest = folder.appendingPathComponent("\(stem)_artwork.\(extracted.format)")
                var suffix = 2
                while files.fileExists(atPath: dest.path) {
                    dest = folder.appendingPathComponent("\(stem)_artwork_\(suffix).\(extracted.format)")
                    suffix += 1
                }
                do {
                    try extracted.data.write(to: dest, options: .atomic)
                    saved += 1
                    lines.append("\(url.path)\nExtracted to \(dest.lastPathComponent)")
                } catch {
                    skipped += 1
                    lines.append("\(url.path)\n\(error.localizedDescription)")
                }
            }
            let summary = "Extracted artwork from \(saved) of \(urls.count) files" + (skipped > 0 ? " (\(skipped) skipped)" : "")
            let fullReport = lines.joined(separator: "\n\n")
            DispatchQueue.main.async {
                self.busy = false
                self.message = summary
                self.report = fullReport
            }
        }
    }
}

private final class EmbeddedArtworkCache {
    static let shared = EmbeddedArtworkCache()
    private let cache = NSCache<NSString, ArtworkEntry>()

    final class ArtworkEntry {
        let image: NSImage
        let description: String
        init(image: NSImage, description: String) {
            self.image = image
            self.description = description
        }
    }

    init() {
        cache.countLimit = 48
    }

    func entry(for path: String) -> ArtworkEntry? {
        cache.object(forKey: path as NSString)
    }

    func store(_ entry: ArtworkEntry, for path: String) {
        cache.setObject(entry, forKey: path as NSString)
    }

    func invalidate(for path: String) {
        cache.removeObject(forKey: path as NSString)
    }
}

struct EmbeddedArtworkCard: View {
    @ObservedObject var library: Library
    let url: URL
    let tags: [String: Any]
    let editing: Bool
    @State private var image: NSImage?
    @State private var detail = ""
    @State private var loading = false

    private var stagedArtworkOp: String? {
        library.workflowDrafts[url.path]?.last {
            $0.hasPrefix("-ItemList:CoverArt=") || $0.hasPrefix("-ItemList:CoverArt<=")
        }
    }

    private var canWriteArtwork: Bool {
        MediaSupport.isArtworkWritableExtension(url.pathExtension)
    }

    private var cacheKey: String {
        let mtime = (try? url.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate?.timeIntervalSince1970 ?? 0
        return "\(url.path)::\(mtime)::\(stagedArtworkOp ?? "")"
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack(spacing: 10) {
                ZStack {
                    if let image {
                        Image(nsImage: image)
                            .resizable()
                            .aspectRatio(contentMode: .fill)
                    } else {
                        Image(systemName: "music.note")
                            .font(.system(size: 16, weight: .light))
                            .foregroundStyle(.tertiary)
                    }
                }
                .frame(width: 48, height: 48)
                .background(Color.primary.opacity(0.05))
                .clipShape(RoundedRectangle(cornerRadius: 7, style: .continuous))
                .overlay(RoundedRectangle(cornerRadius: 7, style: .continuous).strokeBorder(Color.primary.opacity(0.08)))

                VStack(alignment: .leading, spacing: 2) {
                    Text("Cover Artwork")
                        .font(.system(size: 11.5, weight: .semibold))
                    Text(statusLine)
                        .font(.system(size: 10.5))
                        .foregroundStyle(stagedArtworkOp != nil ? .orange : .secondary)
                        .lineLimit(2)
                }
                Spacer(minLength: 0)
            }

            HStack(spacing: 6) {
                if image != nil && stagedArtworkOp != "-ItemList:CoverArt=" {
                    Button("Extract…") {
                        library.extractCoverArtwork(for: [url])
                    }
                }
                if editing && canWriteArtwork {
                    Button(image != nil ? "Replace…" : "Set…") {
                        library.stageCoverArtwork(for: [url])
                    }
                    if image != nil || stagedArtworkOp?.hasPrefix("-ItemList:CoverArt<=") == true {
                        Button("Remove") {
                            library.removeCoverArtwork(for: [url])
                        }
                    }
                }
                Spacer(minLength: 0)
            }
            .controlSize(.small)
            .disabled(library.busy || library.exif == nil)
        }
        .padding(10)
        .background(.thinMaterial, in: RoundedRectangle(cornerRadius: 9, style: .continuous))
        .overlay(RoundedRectangle(cornerRadius: 9, style: .continuous).strokeBorder(Color.primary.opacity(0.08)))
        .task(id: cacheKey) {
            await loadArtwork()
        }
    }

    private var statusLine: String {
        if let op = stagedArtworkOp {
            if op == "-ItemList:CoverArt=" { return "Removal staged · Save Changes to apply" }
            let name = URL(fileURLWithPath: String(op.dropFirst("-ItemList:CoverArt<=".count))).lastPathComponent
            return "Staged: \(name)"
        }
        if loading { return "Loading artwork…" }
        return detail.isEmpty ? "No embedded artwork" : detail
    }

    private func loadArtwork() async {
        if let op = stagedArtworkOp {
            if op == "-ItemList:CoverArt=" {
                image = nil
                detail = ""
                return
            }
            if op.hasPrefix("-ItemList:CoverArt<=") {
                let path = String(op.dropFirst("-ItemList:CoverArt<=".count))
                if let loaded = NSImage(contentsOfFile: path) {
                    image = loaded
                    detail = URL(fileURLWithPath: path).lastPathComponent
                    return
                }
            }
        }
        if let cached = EmbeddedArtworkCache.shared.entry(for: cacheKey) {
            image = cached.image
            detail = cached.description
            return
        }
        guard MediaSupport.hasEmbeddedArtworkTag(tags), let exifPath = library.currentExifPath() else {
            image = nil
            detail = ""
            return
        }
        loading = true
        let targetURL = url
        let loaded = await Task.detached(priority: .utility) { () -> EmbeddedArtworkCache.ArtworkEntry? in
            guard let (data, format) = Library.extractEmbeddedArtworkData(from: targetURL, exifPath: exifPath),
                  let rendered = Library.decodedDownsampledImage(from: data, maxPixelSize: 256) else { return nil }
            let sizeText: String
            if let rep = NSBitmapImageRep(data: data) {
                sizeText = "\(format.uppercased()) · \(rep.pixelsWide) × \(rep.pixelsHigh)"
            } else {
                sizeText = format.uppercased()
            }
            return EmbeddedArtworkCache.ArtworkEntry(image: rendered, description: sizeText)
        }.value
        loading = false
        if let loaded {
            EmbeddedArtworkCache.shared.store(loaded, for: cacheKey)
            image = loaded.image
            detail = loaded.description
        } else {
            image = nil
            detail = ""
        }
    }
}
