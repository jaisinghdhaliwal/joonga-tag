import Foundation

enum TransferMatching {
    static func compare(sources: [URL], exports: [URL], sourceRoot: URL?, exportRoot: URL?,
                        kind: (URL) -> String?) -> [Match] {
        func key(_ url: URL) -> String {
            (kind(url) ?? "") + ":" + url.deletingPathExtension().lastPathComponent.lowercased()
        }

        let sourcePaths = Set(sources.map { $0.standardizedFileURL.resolvingSymlinksInPath().path })
        let index = Dictionary(grouping: sources, by: key)
        var folders = [String: [String: [URL]]]()
        if let sourceRoot, exportRoot != nil {
            for (stem, candidates) in index where candidates.count > 1 {
                for candidate in candidates {
                    if let folder = relativeParent(of: candidate, under: sourceRoot) {
                        folders[stem, default: [:]][folder, default: []].append(candidate)
                    }
                }
            }
        }

        return exports.map { url in
            if sourcePaths.contains(url.standardizedFileURL.resolvingSymlinksInPath().path) {
                return Match(id: url.path, original: nil, exported: url, status: "Same file")
            }
            var stem = key(url)
            if index[stem] == nil && stem.hasSuffix("-hdr") { stem = String(stem.dropLast(4)) }
            var candidates = index[stem] ?? []
            if let scoped = folders[stem], let exportRoot, let parent = relativeParent(of: url, under: exportRoot),
               let local = scoped[parent], local.count == 1 { candidates = local }
            let original = candidates.count == 1 ? candidates.first : nil
            return Match(id: url.path, original: original, exported: url,
                         status: original != nil ? "Matched" : candidates.isEmpty ? "No match" : "Ambiguous")
        }
    }

    private static func relativeParent(of file: URL, under root: URL) -> String? {
        let base = root.standardizedFileURL.pathComponents
        let parent = file.deletingLastPathComponent().standardizedFileURL.pathComponents
        guard parent.starts(with: base) else { return nil }
        return parent.dropFirst(base.count).joined(separator: "/").lowercased()
    }
}
