import AppKit
import Network
import SwiftUI

final class MCPAccess: ObservableObject {
    @Published private(set) var enabled = false
    @Published private(set) var status = ""
    private var listener: NWListener?
    private var token = ""
    private var connections = [ObjectIdentifier: NWConnection]()
    private let descriptor: URL

    init(descriptor: URL = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("Joonga Tag/mcp-session.json")) {
        self.descriptor = descriptor
    }

    func start(_ library: Library) {
        guard listener == nil else { return }
        do {
            let parameters = NWParameters.tcp
            parameters.requiredLocalEndpoint = .hostPort(host: "127.0.0.1", port: .any)
            let server = try NWListener(using: parameters)
            listener = server
            token = UUID().uuidString
            enabled = true
            status = "Connecting…"
            server.stateUpdateHandler = { [weak self, weak server] state in
                guard let self, let server, self.listener === server else { return }
                switch state {
                case .ready:
                    do {
                        guard let port = server.port else { throw CocoaError(.fileWriteUnknown) }
                        try FileManager.default.createDirectory(at: self.descriptor.deletingLastPathComponent(), withIntermediateDirectories: true)
                        let data = try JSONSerialization.data(withJSONObject: ["token": self.token, "port": Int(port.rawValue)])
                        // Atomic replacement inherits permissions from the private temporary file.
                        let temporary = self.descriptor.deletingLastPathComponent().appendingPathComponent(UUID().uuidString)
                        defer { try? FileManager.default.removeItem(at: temporary) }
                        guard FileManager.default.createFile(atPath: temporary.path, contents: data, attributes: [.posixPermissions: 0o600]),
                              rename(temporary.path, self.descriptor.path) == 0 else { throw CocoaError(.fileWriteUnknown) }
                        self.status = "Available to local MCP clients."
                    } catch { self.stop(); self.status = error.localizedDescription }
                case .failed(let error): self.stop(); self.status = error.localizedDescription
                default: break
                }
            }
            server.newConnectionHandler = { [weak self, weak library, weak server] connection in
                guard let self, let library, self.listener === server, self.enabled, self.connections.count < 8 else { connection.cancel(); return }
                self.accept(connection, library: library)
            }
            server.start(queue: .main)
        } catch { status = error.localizedDescription }
    }

    func stop() {
        listener?.cancel()
        listener = nil
        for connection in connections.values { connection.cancel() }
        connections.removeAll()
        if let data = try? Data(contentsOf: descriptor),
           let json = try? JSONSerialization.jsonObject(with: data) as? [String: Any], json["token"] as? String == token {
            try? FileManager.default.removeItem(at: descriptor)
        }
        token = ""
        enabled = false
        status = ""
    }

    private func accept(_ connection: NWConnection, library: Library) {
        let id = ObjectIdentifier(connection)
        connections[id] = connection
        func finish() { connection.cancel(); connections.removeValue(forKey: id) }
        connection.start(queue: .main)
        DispatchQueue.main.asyncAfter(deadline: .now() + 5) { [weak connection] in connection?.cancel() }
        connection.receive(minimumIncompleteLength: 4, maximumLength: 4) { header, _, _, _ in
            guard let header, header.count == 4 else { finish(); return }
            let size = header.reduce(0) { $0 * 256 + Int($1) }
            guard (1...65536).contains(size) else { finish(); return }
            connection.receive(minimumIncompleteLength: size, maximumLength: size) { data, _, _, _ in
                guard self.enabled, self.connections[id] != nil, let data, data.count == size,
                      let args = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
                      args["token"] as? String == self.token else { finish(); return }
                let reply = library.mcpResponse(args)
                let bytes = try? JSONSerialization.data(withJSONObject: reply)
                connection.send(content: bytes, completion: .contentProcessed { _ in finish() })
            }
        }
    }
}

extension Library {
    func mcpResponse(_ args: [String: Any]) -> [String: Any] {
        guard !busy, !mediaLoading else { return ["error": "Joonga Tag is busy. Retry after the operation finishes."] }
        switch args["tool"] as? String {
        case "workspace":
            guard let start = args["offset"] as? Int, start >= 0,
                  let limit = args["limit"] as? Int, (1...200).contains(limit) else { return ["error": "Invalid page."] }
            let paths = mode == .transfer ? Set(files.map { $0.exported.path } + files.compactMap { $0.original?.path } + unmatchedOriginals.map(\.path)).sorted() : mediaItems.map(\.id)
            let selected = Set(selectedTargets.map(\.path))
            let page = paths.dropFirst(min(start, paths.count)).prefix(limit).map { ["path": $0, "selected": selected.contains($0), "pending": hasPending($0)] as [String: Any] }
            return ["result": ["mode": mode.rawValue, "total": paths.count, "files": page] as [String: Any]]
        case "mode":
            guard let name = args["mode"] as? String, let next = WorkspaceMode(rawValue: name) else { return ["error": "Unknown workspace."] }
            mode = next
            return ["result": ["mode": next.rawValue]]
        case "metadata":
            guard mode != .transfer, let path = args["path"] as? String,
                  let item = mediaItems.first(where: { $0.id == path }) else { return ["error": "Choose a loaded Metadata or Map file."] }
            var details: [String: Any] = ["path": path, "tags": item.tags, "staged": drafts[path] ?? [:]]
            if let point = locationDrafts[path] { details["stagedLocation"] = ["latitude": point.latitude, "longitude": point.longitude] }
            return ["result": details]
        case "stage", "location":
            guard mode != .transfer, let paths = args["paths"] as? [String], (1...100).contains(paths.count),
                  Set(paths).isSubset(of: Set(mediaItems.map(\.id))) else { return ["error": "Choose 1–100 loaded Metadata or Map files."] }
            if args["tool"] as? String == "location" {
                guard exif != nil, let lat = args["latitude"] as? Double, let lon = args["longitude"] as? Double,
                      (-90...90).contains(lat), (-180...180).contains(lon) else { return ["error": "Check ExifTool and supply valid GPS coordinates."] }
                stageLocation(MapCoordinate(.init(latitude: lat, longitude: lon)), targets: Set(paths).map { URL(fileURLWithPath: $0) })
                return ["result": ["stagedFiles": Set(paths).count]]
            }
            let fields = ["title": "XMP-dc:Title", "description": "XMP-dc:Description", "artist": "XMP-dc:Creator", "copyright": "XMP-dc:Rights"]
            guard exif != nil, let field = args["field"] as? String, let tag = fields[field],
                  let value = args["value"] as? String, value.utf8.count <= 4096,
                  value.rangeOfCharacter(from: .controlCharacters) == nil else { return ["error": "Choose loaded media files, a supported field and a single-line value up to 4096 bytes."] }
            var updated = drafts
            for path in Set(paths) { updated[path, default: [:]][tag] = value }
            drafts = updated
            return ["result": ["tag": tag, "stagedFiles": Set(paths).count] as [String: Any]]
        default: return ["error": "Unknown tool."]
        }
    }
}

struct MCPSettings: View {
    let library: Library
    @ObservedObject var access: MCPAccess
    @Environment(\.joongaAccent) private var accent

    var body: some View {
        Section("AI access") {
            Toggle("Allow local AI access for this session", isOn: Binding(get: { access.enabled }, set: {
                if $0 { access.start(library) } else { access.stop() }
            })).tint(accent.tint)
            Text("Requires uv. Assistants can inspect loaded files, switch workspaces and stage edits for review.")
                .font(.caption).foregroundStyle(.secondary)
            if !access.status.isEmpty { Text(access.status).font(.caption) }
            Button("Copy MCP Configuration") {
                let candidates = ["/opt/homebrew/bin/uv", "/usr/local/bin/uv",
                                  FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".local/bin/uv").path]
                let command = candidates.first { FileManager.default.isExecutableFile(atPath: $0) } ?? "uv"
                guard let script = Bundle.main.url(forResource: "joonga_tag", withExtension: "py"),
                      let data = try? JSONSerialization.data(withJSONObject: ["mcpServers": ["joonga-tag": ["command": command, "args": ["run", "--script", script.path]]]], options: [.prettyPrinted, .withoutEscapingSlashes]),
                      let text = String(data: data, encoding: .utf8) else { return }
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(text, forType: .string)
            }
        }
    }
}
