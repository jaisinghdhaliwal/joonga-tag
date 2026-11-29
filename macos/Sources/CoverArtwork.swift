import AppKit
import UniformTypeIdentifiers
import ImageIO

extension Library {
    func artworkTargets(_ urls: [URL]) -> [URL] {
        urls.filter { ["mp4", "mov", "m4v"].contains($0.pathExtension.lowercased()) }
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
        message = "Staged cover artwork for \(targets.count) videos."
    }

    func removeCoverArtwork(for urls: [URL]) {
        let targets = artworkTargets(urls)
        guard !targets.isEmpty, !busy, exif != nil else { return }
        writeMetadata(["-ItemList:CoverArt="], to: targets)
        message = "Staged cover artwork removal for \(targets.count) videos."
    }
}
