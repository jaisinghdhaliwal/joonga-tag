import AppKit
import PhotosUI
import SwiftUI
import UniformTypeIdentifiers

private struct ImportedPhotoFile: Transferable {
    let file: URL

    static var transferRepresentation: some TransferRepresentation {
        FileRepresentation(importedContentType: .image) { try copy($0) }
        FileRepresentation(importedContentType: .movie) { try copy($0) }
    }

    private static func copy(_ received: ReceivedTransferredFile) throws -> ImportedPhotoFile {
        let manager = FileManager.default
        let folder = manager.temporaryDirectory.appendingPathComponent("JoongaPhotos-" + UUID().uuidString, isDirectory: true)
        try manager.createDirectory(at: folder, withIntermediateDirectories: false)
        let file = folder.appendingPathComponent(received.file.lastPathComponent)
        do { try manager.copyItem(at: received.file, to: file) }
        catch { try? manager.removeItem(at: folder); throw error }
        return ImportedPhotoFile(file: file)
    }
}

struct PhotosImportView: View {
    @ObservedObject var library: Library
    @Environment(\.dismiss) private var dismiss
    @Environment(\.joongaAccent) private var accent
    @State private var selection: [PhotosPickerItem] = []
    @State private var loaded = 0
    @State private var importing = false
    @State private var problem = ""

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Import from Photos").font(.title2.weight(.semibold))
            Text("Copy selected photos and videos into a folder you choose, then open those copies in Joonga Tag.")
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
            PhotosPicker(selection: $selection, matching: .any(of: [.images, .videos]),
                         preferredItemEncoding: .current) {
                Label(selection.isEmpty ? "Choose Photos and Videos…" : "Change Selection…", systemImage: "photo.on.rectangle")
            }
            .disabled(importing)
            if importing {
                ProgressView(value: Double(loaded), total: Double(max(selection.count, 1))) {
                    Text("Importing \(loaded) of \(selection.count)")
                }
            } else if !selection.isEmpty {
                Text("\(selection.count) selected").font(.caption).foregroundStyle(.secondary)
            }
            if !problem.isEmpty { Text(problem).foregroundStyle(.secondary).textSelection(.enabled) }
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction).disabled(importing)
                Button("Choose Folder and Import…", action: startImport)
                    .buttonStyle(.borderedProminent)
                    .tint(accent.tint)
                    .disabled(selection.isEmpty || importing)
            }
        }
        .padding(24)
        .frame(width: 440)
        .interactiveDismissDisabled(importing)
    }

    private func startImport() {
        let dialog = NSOpenPanel()
        dialog.canChooseDirectories = true
        dialog.canChooseFiles = false
        dialog.canCreateDirectories = true
        dialog.prompt = "Import Here"
        guard dialog.runModal() == .OK, let destination = dialog.url else { return }
        importing = true
        loaded = 0
        problem = ""
        let items = selection
        Task { @MainActor in
            var copies = [URL]()
            for item in items {
                defer { loaded += 1 }
                do {
                    guard let media = try await item.loadTransferable(type: ImportedPhotoFile.self) else { continue }
                    let file = media.file
                    defer { try? FileManager.default.removeItem(at: file.deletingLastPathComponent()) }
                    let ext = file.pathExtension.isEmpty
                        ? item.supportedContentTypes.first(where: { $0.conforms(to: .image) || $0.conforms(to: .movie) })?.preferredFilenameExtension
                        : file.pathExtension
                    let stem = file.deletingPathExtension().lastPathComponent
                    let copied = try await Task.detached {
                        try Self.copyToFolder(file, destination: destination, stem: stem, ext: ext)
                    }.value
                    copies.append(copied)
                } catch { continue }
            }
            importing = false
            if copies.isEmpty {
                problem = "No files could be copied. Check the destination and whether your Photos items are available."
            } else {
                let summary = "Copied \(copies.count) of \(items.count) items from Photos."
                library.mode = .metadata
                let paths = Set(copies.map { $0.standardizedFileURL.resolvingSymlinksInPath().path })
                _ = library.addMedia(copies, selecting: paths)
                library.message = summary
                if copies.count == items.count { dismiss() }
                else {
                    selection = []
                    problem = summary
                }
            }
        }
    }

    nonisolated private static func copyToFolder(_ file: URL, destination: URL, stem: String, ext: String?) throws -> URL {
        let manager = FileManager.default
        var suffix = 1
        while true {
            let name = suffix == 1 ? stem : "\(stem)-\(suffix)"
            var candidate = destination.appendingPathComponent(name)
            if let ext, !ext.isEmpty { candidate.appendPathExtension(ext) }
            do {
                try manager.copyItem(at: file, to: candidate)
                return candidate
            } catch let error as CocoaError where error.code == .fileWriteFileExists {
                suffix += 1
            }
        }
    }
}
