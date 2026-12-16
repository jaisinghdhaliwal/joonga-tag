import Foundation

enum MediaViewStyle: String, CaseIterable {
    case list = "list"
    case grid = "grid"
}

enum MediaKindFilter: String, CaseIterable, Identifiable {
    case all = "All"
    case photos = "Photos"
    case videos = "Videos"
    case audio = "Audio"
    var id: Self { self }
}

enum MediaGPSFilter: String, CaseIterable, Identifiable {
    case all = "All"
    case geotagged = "Geotagged"
    case missing = "No GPS"
    var id: Self { self }
}

struct MediaFilter: Equatable {
    var query = ""
    var kind: MediaKindFilter = .all
    var gps: MediaGPSFilter = .all
    var pendingOnly = false

    var isActive: Bool {
        !query.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty ||
            kind != .all ||
            gps != .all ||
            pendingOnly
    }

    func matches(
        name: String,
        folder: String,
        mediaKind: String?,
        hasGPS: Bool,
        hasPending: Bool,
        searchableValues: [String]
    ) -> Bool {
        switch kind {
        case .all: break
        case .photos: guard mediaKind == "image" else { return false }
        case .videos: guard mediaKind == "video" else { return false }
        case .audio: guard mediaKind == "audio" else { return false }
        }

        switch gps {
        case .all: break
        case .geotagged: guard hasGPS else { return false }
        case .missing: guard !hasGPS else { return false }
        }

        if pendingOnly && !hasPending { return false }

        let needle = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !needle.isEmpty else { return true }

        if name.localizedCaseInsensitiveContains(needle) || folder.localizedCaseInsensitiveContains(needle) {
            return true
        }
        return searchableValues.contains { !$0.isEmpty && $0.localizedCaseInsensitiveContains(needle) }
    }
}

enum MediaSupport {
    static let audioExtensions: Set<String> = Set(
        "aac aif aifc aiff alac ape dsf flac m4a m4b m4p mka mp3 ogg opus wav wma wv"
            .split(separator: " ").map(String.init)
    )

    static let writableAudioExtensions: Set<String> = Set(
        "m4a m4b m4p aax f4a f4b".split(separator: " ").map(String.init)
    )

    static let artworkWritableExtensions: Set<String> = Set(
        "mp4 mov m4v m4a m4b m4p".split(separator: " ").map(String.init)
    )

    static let rawExtensions: Set<String> = Set(
        "3fr arq arw cr2 cr3 crw dcr dng erf fff gpr iiq mef mos mrw nef nrw orf pef raf raw rw2 rwl sr2 srf srw x3f"
            .split(separator: " ").map(String.init)
    )

    private static let videoExtensions: Set<String> = Set(
        "3g2 3gp 3gp2 3gpp avi crm dv f4v m2ts m4v mkv mov mp4 mpeg mpg mts mxf qt webm wmv"
            .split(separator: " ").map(String.init)
    )

    private static func normalizedExtension(_ ext: String) -> String {
        let lower = ext.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        return lower.hasPrefix(".") ? String(lower.dropFirst()) : lower
    }

    static func isAudioExtension(_ ext: String) -> Bool {
        audioExtensions.contains(normalizedExtension(ext))
    }

    static func isReadOnlyAudioExtension(_ ext: String) -> Bool {
        let norm = normalizedExtension(ext)
        return audioExtensions.contains(norm) && !writableAudioExtensions.contains(norm)
    }

    static func isArtworkWritableExtension(_ ext: String) -> Bool {
        artworkWritableExtensions.contains(normalizedExtension(ext))
    }

    static func isRawExtension(_ ext: String) -> Bool {
        rawExtensions.contains(normalizedExtension(ext))
    }

    static func detectImageFormat(_ data: Data) -> String? {
        guard data.count >= 4 else { return nil }
        let bytes = [UInt8](data.prefix(12))
        if bytes.count >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF {
            return "jpg"
        }
        if bytes.count >= 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47
            && bytes[4] == 0x0D && bytes[5] == 0x0A && bytes[6] == 0x1A && bytes[7] == 0x0A {
            return "png"
        }
        if bytes.count >= 12 && bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46
            && bytes[8] == 0x57 && bytes[9] == 0x45 && bytes[10] == 0x42 && bytes[11] == 0x50 {
            return "webp"
        }
        if (bytes[0] == 0x49 && bytes[1] == 0x49 && bytes[2] == 0x2A && bytes[3] == 0x00) ||
            (bytes[0] == 0x4D && bytes[1] == 0x4D && bytes[2] == 0x00 && bytes[3] == 0x2A) {
            return "tif"
        }
        return nil
    }

    static func artworkTags(for ext: String) -> [String] {
        _ = ext
        return ["CoverArt", "Picture", "Artwork"]
    }

    static func previewFallbackTags(for ext: String) -> [String] {
        let norm = normalizedExtension(ext)
        if audioExtensions.contains(norm) || videoExtensions.contains(norm) {
            return artworkTags(for: norm)
        }
        return ["PreviewImage", "JpgFromRaw", "OtherImage", "ThumbnailImage"]
    }

    static func hasEmbeddedArtworkTag(_ tags: [String: Any]) -> Bool {
        for (key, value) in tags {
            let short = (key.split(separator: ":").last.map(String.init) ?? key).lowercased()
            if short == "coverart" || short == "picture" || short == "artwork" {
                let text = TagValueSupport.formatExifValue(value).trimmingCharacters(in: .whitespacesAndNewlines)
                if !text.isEmpty { return true }
            }
        }
        return false
    }

    static func isAudioMetadataTag(name: String, group: String) -> Bool {
        let n = name.lowercased()
        let g = group.lowercased()
        if n.contains("audio") || n.contains("sample") || n.contains("channel") { return true }
        if g.contains("audio") || g == "flac" || g == "vorbis" || g.hasPrefix("id3") { return true }
        return [
            "album", "albumartist", "composer", "genre", "track", "tracknumber",
            "disknumber", "discnumber", "lyrics", "bpm", "beatsperminute",
            "samplerate", "channelmode", "mpegaudioversion"
        ].contains(n)
    }
}

struct ComparisonRow: Identifiable, Equatable {
    let id: String
    let name: String
    let group: String
    let category: String
    let leftValue: String
    let rightValue: String
    let isDifferent: Bool
    let writeTag: String?
}

enum MetadataComparison {
    private static let categoryOrder = [
        "Information", "Camera & Lens", "Capture Settings", "Dates & Times",
        "Location", "Video", "Audio", "Colour", "Other Metadata"
    ]

    private static func visible(_ key: String) -> Bool {
        if key == "System:FileSize" || key == "System:FileCreateDate" || key == "System:FileModifyDate" {
            return true
        }
        return key != "SourceFile" && !key.hasPrefix("System:") && !key.hasPrefix("ExifTool:")
    }

    private static func shortName(_ key: String) -> String {
        key.split(separator: ":").last.map(String.init) ?? key
    }

    private static func groupName(_ key: String) -> String {
        guard let colon = key.firstIndex(of: ":") else { return "General" }
        return String(key[..<colon])
    }

    private static func canonicalKey(_ key: String) -> String {
        let name = shortName(key)
        return (name == "Make" || name == "Model") ? name : key
    }

    private static func mergedStringMap(_ base: [String: Any], drafts: [String: String]) -> [String: String] {
        var merged = [String: String]()
        merged.reserveCapacity(base.count + drafts.count)
        for (key, value) in base {
            let formatted = TagValueSupport.formatExifValue(value)
            if !formatted.isEmpty { merged[key] = formatted }
        }
        for (key, value) in drafts {
            if value.isEmpty {
                merged.removeValue(forKey: key)
                let short = shortName(key)
                if short == "Make" || short == "Model" {
                    for existing in Array(merged.keys) where shortName(existing) == short {
                        merged.removeValue(forKey: existing)
                    }
                }
            } else {
                merged[key] = value
            }
        }
        return merged
    }

    private static func value(in doc: [String: String], canonical: String) -> String {
        if canonical == "Make" || canonical == "Model" {
            return doc.first { shortName($0.key) == canonical }?.value ?? ""
        }
        return doc[canonical] ?? ""
    }

    private static func inferCategory(name: String, group: String) -> String {
        let n = name.lowercased(), g = group.lowercased()
        if g.contains("gps") || n.contains("gps") || n.contains("latitude") || n.contains("longitude")
            || n.contains("location") || ["city", "country", "countrycode", "state", "province-state", "sublocation"].contains(n) {
            return "Location"
        }
        if ["currenttime", "postertime", "previewtime", "selectiontime"].contains(n)
            || n.contains("video") || n.contains("frame") || n.contains("compressor") || n.contains("bitrate") {
            return "Video"
        }
        if ["daylightsavings", "hometowndst", "destinationdst"].contains(n)
            || n.contains("date") || (n.contains("time") && !n.contains("duration") && !n.contains("scale") && n != "exposuretime") {
            return "Dates & Times"
        }
        if n.contains("lens") || ["make", "model", "serialnumber", "cameramodelname", "software"].contains(n) {
            return "Camera & Lens"
        }
        if g == "capture" || n == "fnumber" || n.contains("exposure") || n.contains("aperture")
            || n.contains("shutter") || n.contains("focal") || n.contains("iso") || n.contains("flash") || n.contains("whitebalance") {
            return "Capture Settings"
        }
        if MediaSupport.isAudioMetadataTag(name: n, group: g) {
            return "Audio"
        }
        if n.contains("color") || n.contains("colour") || n.contains("profile") || n.contains("gamma") || n.contains("primaries") {
            return "Colour"
        }
        if ["filetype", "filesize", "mimetype", "imagesize", "imagewidth", "imageheight", "duration", "rotation", "megapixels"].contains(n) {
            return "Information"
        }
        return "Other Metadata"
    }

    static func compare(
        leftTags: [String: Any],
        rightTags: [String: Any],
        leftDrafts: [String: String] = [:],
        rightDrafts: [String: String] = [:]
    ) -> [ComparisonRow] {
        let leftMap = mergedStringMap(leftTags, drafts: leftDrafts)
        let rightMap = mergedStringMap(rightTags, drafts: rightDrafts)
        let allRawKeys = Set(leftMap.keys).union(rightMap.keys).filter(visible)
        let canonicalKeys = Set(allRawKeys.map(canonicalKey))

        let rows = canonicalKeys.map { key -> ComparisonRow in
            let name = shortName(key)
            let group = (key == "Make" || key == "Model") ? "Camera" : groupName(key)
            let leftVal = value(in: leftMap, canonical: key)
            let rightVal = value(in: rightMap, canonical: key)
            let readOnlyGroups: Set<String> = ["File", "System", "ExifTool", "Composite"]
            var writeTag: String? = readOnlyGroups.contains(group) ? nil : key
            if group == "Composite" {
                let aliases = ["LensID": "LensModel", "Aperture": "FNumber", "ShutterSpeed": "ExposureTime"]
                if let underlying = aliases[name] {
                    writeTag = allRawKeys.first {
                        shortName($0) == underlying && !readOnlyGroups.contains(groupName($0))
                    } ?? underlying
                }
            }
            return ComparisonRow(
                id: key,
                name: name,
                group: group,
                category: inferCategory(name: name, group: group),
                leftValue: leftVal,
                rightValue: rightVal,
                isDifferent: leftVal != rightVal,
                writeTag: writeTag
            )
        }

        return rows.sorted { lhs, rhs in
            let li = categoryOrder.firstIndex(of: lhs.category) ?? categoryOrder.count
            let ri = categoryOrder.firstIndex(of: rhs.category) ?? categoryOrder.count
            if li != ri { return li < ri }
            let nameOrder = lhs.name.localizedCaseInsensitiveCompare(rhs.name)
            if nameOrder != .orderedSame { return nameOrder == .orderedAscending }
            return lhs.id < rhs.id
        }
    }

    static func filter(_ rows: [ComparisonRow], differencesOnly: Bool, search: String) -> [ComparisonRow] {
        let needle = search.trimmingCharacters(in: .whitespacesAndNewlines)
        return rows.filter { row in
            if differencesOnly && !row.isDifferent { return false }
            guard !needle.isEmpty else { return true }
            return row.id.localizedCaseInsensitiveContains(needle)
                || row.name.localizedCaseInsensitiveContains(needle)
                || row.category.localizedCaseInsensitiveContains(needle)
                || row.leftValue.localizedCaseInsensitiveContains(needle)
                || row.rightValue.localizedCaseInsensitiveContains(needle)
        }
    }
}
