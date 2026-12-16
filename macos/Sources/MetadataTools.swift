import Foundation

enum TagValueSupport {
    static let keywordNames: Set<String> = [
        "keywords", "subject", "supplementalcategories", "hierarchicalsubject"
    ]

    static let multilineNames: Set<String> = [
        "description", "imagedescription", "caption-abstract", "usercomment", "comment",
        "longdescription", "synopsis", "lyrics", "headline", "instructions", "credit"
    ]

    static let ratingNames: Set<String> = ["rating", "ratingpercent"]
    static let labelNames: Set<String> = ["label"]
    static let standardLabels: [String] = ["", "Red", "Yellow", "Green", "Blue", "Purple"]

    static func tagName(_ tag: String) -> String {
        (tag.split(separator: ":").last.map(String.init) ?? tag).lowercased()
    }

    static func formatExifValue(_ raw: Any) -> String {
        if let text = raw as? String { return text }
        if let array = raw as? [Any] {
            return array.map { formatExifValue($0) }
                .map { $0.trimmingCharacters(in: .whitespacesAndNewlines) }
                .filter { !$0.isEmpty }
                .joined(separator: ", ")
        }
        if let number = raw as? NSNumber {
            if CFGetTypeID(number) == CFBooleanGetTypeID() {
                return number.boolValue ? "true" : "false"
            }
            return number.stringValue
        }
        return String(describing: raw)
    }

    static func isKeywordTag(_ tag: String) -> Bool {
        keywordNames.contains(tagName(tag))
    }

    static func isMultilineTag(_ tag: String) -> Bool {
        multilineNames.contains(tagName(tag))
    }

    static func isRatingTag(_ tag: String) -> Bool {
        ratingNames.contains(tagName(tag))
    }

    static func isLabelTag(_ tag: String) -> Bool {
        labelNames.contains(tagName(tag))
    }

    static func parseKeywords(_ text: String) -> [String] {
        var seen = Set<String>()
        var result = [String]()
        for part in text.components(separatedBy: CharacterSet(charactersIn: ",;\n\r")) {
            let trimmed = part.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !trimmed.isEmpty else { continue }
            let key = trimmed.lowercased()
            if seen.insert(key).inserted {
                result.append(trimmed)
            }
        }
        return result
    }

    static func joinKeywords(_ items: [String]) -> String {
        var seen = Set<String>()
        var result = [String]()
        for item in items {
            let trimmed = item.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !trimmed.isEmpty else { continue }
            let key = trimmed.lowercased()
            if seen.insert(key).inserted {
                result.append(trimmed)
            }
        }
        return result.joined(separator: ", ")
    }

    static func mergeKeywordDelta(existing: [String], add: [String], remove: [String]) -> [String] {
        let removeSet = Set(remove.map { $0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased() }.filter { !$0.isEmpty })
        var kept = existing.filter { !removeSet.contains($0.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()) }
        kept.append(contentsOf: add)
        return parseKeywords(joinKeywords(kept))
    }

    static func enumOptions(for tag: String) -> [String]? {
        switch tagName(tag) {
        case "orientation":
            return [
                "Horizontal (normal)",
                "Mirror horizontal",
                "Rotate 180",
                "Mirror vertical",
                "Mirror horizontal and rotate 270 CW",
                "Rotate 90 CW",
                "Mirror horizontal and rotate 90 CW",
                "Rotate 270 CW"
            ]
        case "whitebalance":
            return ["Auto", "Manual"]
        case "meteringmode":
            return ["Average", "Center-weighted average", "Spot", "Multi-spot", "Multi-segment", "Partial", "Other"]
        case "exposureprogram":
            return ["Manual", "Program AE", "Aperture-priority AE", "Shutter speed priority AE",
                    "Creative (Slow speed)", "Action (High speed)", "Portrait", "Landscape"]
        case "colorspace":
            return ["sRGB", "Uncalibrated"]
        case "flash":
            return ["No Flash", "Fired", "Auto, Did not fire", "Auto, Fired", "Off, Did not fire", "On, Fired"]
        default:
            return nil
        }
    }

    static func expandWriteOperations(_ operations: [String]) -> [String] {
        var expanded = [String]()
        for operation in operations {
            guard operation.hasPrefix("-"),
                  !operation.contains("<"),
                  !operation.contains(">"),
                  let eq = operation.firstIndex(of: "=") else {
                expanded.append(operation)
                continue
            }
            let tagPart = String(operation[operation.index(after: operation.startIndex)..<eq])
            let cleanTag = tagPart.hasSuffix("#") || tagPart.hasSuffix("+") || tagPart.hasSuffix("-")
                ? String(tagPart.dropLast()) : tagPart
            let value = String(operation[operation.index(after: eq)...])
            if isKeywordTag(cleanTag) && !tagPart.hasSuffix("+") && !tagPart.hasSuffix("-") {
                let items = parseKeywords(value)
                expanded.append("-\(cleanTag)=")
                for item in items {
                    expanded.append("-\(cleanTag)=\(item)")
                }
            } else {
                expanded.append(operation)
            }
        }
        return expanded
    }
}

struct TagDefinition: Identifiable, Hashable {
    let tag: String
    let label: String
    let category: String
    let detail: String
    var id: String { tag }
}

struct TagProfile: Identifiable, Codable, Hashable {
    let id: String
    var name: String
    var tags: [String]
    var isBuiltIn: Bool = false

    static let allID = "all"
    static let photographyID = "photography"
    static let videoID = "video"
    static let audioID = "audio"
    static let editorialID = "editorial"
    static let minimalID = "minimal"

    static let builtIn: [TagProfile] = [
        TagProfile(id: allID, name: "All Metadata", tags: [], isBuiltIn: true),
        TagProfile(id: photographyID, name: "Photography Essentials", tags: [
            "Make", "Model", "LensMake", "LensModel", "LensInfo",
            "FNumber", "ExposureTime", "ISO", "FocalLength", "ExposureCompensation", "WhiteBalance", "Flash", "Orientation",
            "DateTimeOriginal", "CreateDate", "ModifyDate", "OffsetTimeOriginal",
            "GPSLatitude", "GPSLongitude", "GPSAltitude", "City", "State", "Country", "Location", "Sub-location",
            "Rating", "Label", "Title", "Description", "Keywords", "Subject", "Artist", "Copyright"
        ], isBuiltIn: true),
        TagProfile(id: videoID, name: "Video & QuickTime", tags: [
            "FileType", "FileSize", "Duration", "ImageSize", "Rotation",
            "Make", "Model", "CreationDate", "CreateDate", "ModifyDate",
            "Title", "Description", "Comment", "Genre", "Artist", "Album", "Rating", "Label",
            "GPSCoordinates", "GPSLatitude", "GPSLongitude",
            "VideoFrameRate", "CompressorName", "AvgBitrate", "AudioChannels", "AudioSampleRate", "ColorPrimaries", "TransferCharacteristics"
        ], isBuiltIn: true),
        TagProfile(id: audioID, name: "Audio & Music", tags: [
            "FileType", "FileSize", "Duration", "AudioSampleRate", "AudioChannels", "AudioBitrate", "AvgBitrate", "SampleRate", "ChannelMode",
            "Title", "Artist", "AlbumArtist", "Album", "Composer", "Genre", "Track", "TrackNumber", "DiskNumber", "DiscNumber",
            "Year", "CreateDate", "DateTimeOriginal", "BPM", "Lyrics", "Comment", "Copyright", "Rating"
        ], isBuiltIn: true),
        TagProfile(id: editorialID, name: "Editorial (IPTC & XMP)", tags: [
            "Title", "Headline", "Description", "Caption-Abstract", "Keywords", "Subject",
            "Rating", "Label", "Artist", "Creator", "By-line", "Copyright", "Rights", "Credit", "Source", "Instructions",
            "City", "State", "Province-State", "Country", "Country-PrimaryLocationName", "CountryCode", "Location", "Sub-location",
            "DateTimeOriginal", "DateCreated", "CreateDate"
        ], isBuiltIn: true),
        TagProfile(id: minimalID, name: "Minimal", tags: [
            "DateTimeOriginal", "CreationDate", "CreateDate",
            "GPSLatitude", "GPSLongitude", "GPSCoordinates", "Rating", "Label", "Title", "Keywords"
        ], isBuiltIn: true)
    ]

    func allows(tag: String, name: String, category: String, pinned: Set<String>) -> Bool {
        if id == Self.allID { return true }
        if pinned.contains(tag) { return true }
        let loweredTag = tag.lowercased()
        let loweredName = name.lowercased()
        if id == Self.minimalID && (category == "Dates & Times" || category == "Location") {
            return true
        }
        return tags.contains { item in
            let target = item.lowercased()
            return target == loweredTag || target == loweredName || loweredTag.hasSuffix(":" + target)
        }
    }
}

enum TagCatalog {
    static let entries: [TagDefinition] = [
        // Descriptive & Editorial
        .init(tag: "XMP-dc:Title", label: "Title", category: "Descriptive", detail: "Short title or headline"),
        .init(tag: "XMP-dc:Description", label: "Description", category: "Descriptive", detail: "Multi-line caption or description"),
        .init(tag: "XMP-dc:Subject", label: "Keywords (XMP Subject)", category: "Descriptive", detail: "Comma-separated XMP keywords"),
        .init(tag: "IPTC:Keywords", label: "Keywords (IPTC)", category: "Descriptive", detail: "Legacy IPTC keyword list"),
        .init(tag: "XMP-xmp:Rating", label: "Rating", category: "Descriptive", detail: "Star rating from 1 to 5"),
        .init(tag: "XMP-xmp:Label", label: "Label", category: "Descriptive", detail: "Colour label (Red, Yellow, Green, Blue, Purple)"),
        .init(tag: "EXIF:Artist", label: "Artist", category: "Descriptive", detail: "Creator / photographer name"),
        .init(tag: "XMP-dc:Creator", label: "Creator (XMP)", category: "Descriptive", detail: "XMP creator / author"),
        .init(tag: "EXIF:Copyright", label: "Copyright", category: "Descriptive", detail: "EXIF copyright notice"),
        .init(tag: "XMP-dc:Rights", label: "Rights (XMP)", category: "Descriptive", detail: "XMP rights statement"),
        .init(tag: "EXIF:ImageDescription", label: "Image Description", category: "Descriptive", detail: "EXIF caption text"),
        .init(tag: "EXIF:UserComment", label: "User Comment", category: "Descriptive", detail: "EXIF user note"),
        .init(tag: "IPTC:Caption-Abstract", label: "Caption / Abstract (IPTC)", category: "Descriptive", detail: "IPTC description"),
        .init(tag: "XMP-photoshop:Headline", label: "Headline", category: "Descriptive", detail: "Publishable synopsis"),
        .init(tag: "XMP-photoshop:Credit", label: "Credit", category: "Descriptive", detail: "Provider / credit line"),
        .init(tag: "XMP-photoshop:Source", label: "Source", category: "Descriptive", detail: "Original owner / agency"),
        .init(tag: "XMP-photoshop:Instructions", label: "Instructions", category: "Descriptive", detail: "Usage or editorial instructions"),
        .init(tag: "IPTC:By-line", label: "By-line (IPTC)", category: "Descriptive", detail: "IPTC creator name"),
        .init(tag: "IPTC:CopyrightNotice", label: "Copyright Notice (IPTC)", category: "Descriptive", detail: "IPTC copyright"),
        .init(tag: "XMP-xmpRights:UsageTerms", label: "Usage Terms", category: "Descriptive", detail: "License or usage terms"),

        // Video & Audio / Media
        .init(tag: "Keys:Title", label: "Video Title (Keys)", category: "Video", detail: "QuickTime Keys title"),
        .init(tag: "Keys:Description", label: "Video Description (Keys)", category: "Video", detail: "QuickTime Keys description"),
        .init(tag: "Keys:Comment", label: "Video Comment (Keys)", category: "Video", detail: "QuickTime Keys comment"),
        .init(tag: "Keys:Keywords", label: "Video Keywords (Keys)", category: "Video", detail: "QuickTime Keys keywords"),
        .init(tag: "Keys:Author", label: "Video Author (Keys)", category: "Video", detail: "QuickTime Keys author"),
        .init(tag: "Keys:Copyright", label: "Video Copyright (Keys)", category: "Video", detail: "QuickTime Keys copyright"),
        .init(tag: "ItemList:Title", label: "Title (MP4 ItemList)", category: "Video", detail: "iTunes/MP4 title"),
        .init(tag: "ItemList:Artist", label: "Artist (MP4 ItemList)", category: "Video", detail: "iTunes/MP4 artist"),
        .init(tag: "ItemList:Album", label: "Album (MP4 ItemList)", category: "Video", detail: "iTunes/MP4 album or show"),
        .init(tag: "ItemList:Genre", label: "Genre (MP4 ItemList)", category: "Video", detail: "Media genre"),
        .init(tag: "ItemList:Description", label: "Description (MP4 ItemList)", category: "Video", detail: "Short MP4 description"),
        .init(tag: "ItemList:LongDescription", label: "Long Description (MP4)", category: "Video", detail: "Extended MP4 synopsis"),
        .init(tag: "ItemList:Comment", label: "Comment (MP4 ItemList)", category: "Video", detail: "MP4 comment"),
        .init(tag: "ItemList:TVShow", label: "TV Show", category: "Video", detail: "Series name"),
        .init(tag: "ItemList:TVSeason", label: "TV Season", category: "Video", detail: "Season number"),
        .init(tag: "ItemList:TVEpisode", label: "TV Episode", category: "Video", detail: "Episode number"),
        .init(tag: "ItemList:TrackNumber", label: "Track Number", category: "Audio", detail: "Audio track number"),
        .init(tag: "ItemList:DiskNumber", label: "Disc Number", category: "Audio", detail: "Audio disc number"),
        .init(tag: "ItemList:AlbumArtist", label: "Album Artist", category: "Audio", detail: "Primary album artist"),
        .init(tag: "ItemList:Composer", label: "Composer", category: "Audio", detail: "Composer name"),
        .init(tag: "ItemList:Lyrics", label: "Lyrics", category: "Audio", detail: "Embedded song lyrics"),
        .init(tag: "ItemList:ContentRating", label: "Content Advisory Rating", category: "Audio", detail: "Explicit / Clean advisory"),

        // Camera & Lens
        .init(tag: "EXIF:Make", label: "Camera Make", category: "Camera & Lens", detail: "Camera manufacturer"),
        .init(tag: "EXIF:Model", label: "Camera Model", category: "Camera & Lens", detail: "Camera body model"),
        .init(tag: "ExifIFD:LensMake", label: "Lens Make", category: "Camera & Lens", detail: "Lens manufacturer"),
        .init(tag: "ExifIFD:LensModel", label: "Lens Model", category: "Camera & Lens", detail: "Lens model name"),
        .init(tag: "ExifIFD:LensInfo", label: "Lens Info", category: "Camera & Lens", detail: "Focal & aperture range"),
        .init(tag: "EXIF:Software", label: "Software", category: "Camera & Lens", detail: "Editing software / firmware"),
        .init(tag: "ExifIFD:SerialNumber", label: "Serial Number", category: "Camera & Lens", detail: "Camera body serial number"),
        .init(tag: "EXIF:Orientation", label: "Orientation", category: "Camera & Lens", detail: "Display rotation flag"),

        // Capture Settings
        .init(tag: "ExifIFD:FNumber", label: "Aperture (F-Number)", category: "Capture Settings", detail: "Lens aperture e.g. 2.8"),
        .init(tag: "ExifIFD:ExposureTime", label: "Shutter Speed", category: "Capture Settings", detail: "Exposure duration e.g. 1/250"),
        .init(tag: "ExifIFD:ISO", label: "ISO", category: "Capture Settings", detail: "Sensor sensitivity"),
        .init(tag: "ExifIFD:FocalLength", label: "Focal Length", category: "Capture Settings", detail: "Focal length in mm"),
        .init(tag: "ExifIFD:FocalLengthIn35mmFormat", label: "Focal Length (35mm)", category: "Capture Settings", detail: "35mm equivalent focal length"),
        .init(tag: "ExifIFD:ExposureCompensation", label: "Exposure Compensation", category: "Capture Settings", detail: "EV bias e.g. -0.3"),
        .init(tag: "ExifIFD:WhiteBalance", label: "White Balance", category: "Capture Settings", detail: "Auto or Manual"),
        .init(tag: "ExifIFD:MeteringMode", label: "Metering Mode", category: "Capture Settings", detail: "Exposure metering mode"),
        .init(tag: "ExifIFD:ExposureProgram", label: "Exposure Program", category: "Capture Settings", detail: "Shooting mode"),
        .init(tag: "ExifIFD:Flash", label: "Flash", category: "Capture Settings", detail: "Flash firing status"),

        // Dates & Times
        .init(tag: "ExifIFD:DateTimeOriginal", label: "Date Time Original", category: "Dates & Times", detail: "YYYY:MM:DD HH:MM:SS"),
        .init(tag: "ExifIFD:CreateDate", label: "Create Date (EXIF)", category: "Dates & Times", detail: "YYYY:MM:DD HH:MM:SS"),
        .init(tag: "IFD0:ModifyDate", label: "Modify Date (EXIF)", category: "Dates & Times", detail: "YYYY:MM:DD HH:MM:SS"),
        .init(tag: "ExifIFD:OffsetTimeOriginal", label: "Offset Time Original", category: "Dates & Times", detail: "UTC offset e.g. +01:00"),
        .init(tag: "Keys:CreationDate", label: "Creation Date (QuickTime Keys)", category: "Dates & Times", detail: "YYYY:MM:DD HH:MM:SS+HH:MM"),
        .init(tag: "XMP-photoshop:DateCreated", label: "Date Created (XMP)", category: "Dates & Times", detail: "XMP creation timestamp"),

        // Location
        .init(tag: "EXIF:GPSLatitude", label: "GPS Latitude", category: "Location", detail: "Decimal or DMS latitude"),
        .init(tag: "EXIF:GPSLongitude", label: "GPS Longitude", category: "Location", detail: "Decimal or DMS longitude"),
        .init(tag: "EXIF:GPSAltitude", label: "GPS Altitude", category: "Location", detail: "Elevation in metres"),
        .init(tag: "EXIF:GPSImgDirection", label: "Camera Heading (Direction)", category: "Location", detail: "Compass bearing 0–360°"),
        .init(tag: "Keys:GPSCoordinates", label: "GPS Coordinates (Video)", category: "Location", detail: "QuickTime ISO6709 coordinates"),
        .init(tag: "XMP-iptcCore:Location", label: "Sub-location / Street", category: "Location", detail: "Street, landmark, or area"),
        .init(tag: "XMP-photoshop:City", label: "City", category: "Location", detail: "City name"),
        .init(tag: "XMP-photoshop:State", label: "State / Region", category: "Location", detail: "State, province, or county"),
        .init(tag: "XMP-photoshop:Country", label: "Country", category: "Location", detail: "Country name"),
        .init(tag: "XMP-iptcCore:CountryCode", label: "Country Code", category: "Location", detail: "ISO country code e.g. GB, US"),

        // Colour
        .init(tag: "ExifIFD:ColorSpace", label: "Color Space", category: "Colour", detail: "sRGB or Uncalibrated")
    ]

    static func search(_ query: String) -> [TagDefinition] {
        let trimmed = query.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return entries }
        return entries.filter {
            $0.tag.localizedCaseInsensitiveContains(trimmed) ||
            $0.label.localizedCaseInsensitiveContains(trimmed) ||
            $0.category.localizedCaseInsensitiveContains(trimmed) ||
            $0.detail.localizedCaseInsensitiveContains(trimmed)
        }
    }
}

enum FilenameDateParser {
    private static let dateTimeRegex = try! NSRegularExpression(
        pattern: #"(?<!\d)(19\d{2}|20\d{2}|2100)[-_. ]?(0[1-9]|1[0-2])[-_. ]?(0[1-9]|[12]\d|3[01])(?:[T _.-]|(?:\s+at\s+))([01]\d|2[0-3])[-_. :]?([0-5]\d)[-_. :]?([0-5]\d)(?:\.\d{1,6}|\d{3}|\d{6})?(?!\d)"#,
        options: .caseInsensitive
    )
    private static let dateOnlyRegex = try! NSRegularExpression(
        pattern: #"(?<!\d)(19\d{2}|20\d{2}|2100)[-_. ]?(0[1-9]|1[0-2])[-_. ]?(0[1-9]|[12]\d|3[01])(?!\d)"#
    )
    private static let timeValidationRegex = try! NSRegularExpression(pattern: #"^([01]\d|2[0-3]):([0-5]\d):([0-5]\d)$"#)

    static func isValidCalendarDate(year: Int, month: Int, day: Int) -> Bool {
        guard (1900...2100).contains(year), (1...12).contains(month), day >= 1 else { return false }
        var components = DateComponents()
        components.year = year
        components.month = month
        components.day = day
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(secondsFromGMT: 0)!
        guard let date = calendar.date(from: components) else { return false }
        let check = calendar.dateComponents([.year, .month, .day], from: date)
        return check.year == year && check.month == month && check.day == day
    }

    static func normalizedTime(_ raw: String) -> String? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        let range = NSRange(trimmed.startIndex..., in: trimmed)
        guard timeValidationRegex.firstMatch(in: trimmed, range: range) != nil else { return nil }
        return trimmed
    }

    static func parse(filename: String, defaultTime: String = "12:00:00", customFormat: String? = nil) -> String? {
        let stem = URL(fileURLWithPath: filename).deletingPathExtension().lastPathComponent
        guard !stem.isEmpty else { return nil }
        let fallbackTime = normalizedTime(defaultTime) ?? "12:00:00"

        if let format = customFormat?.trimmingCharacters(in: .whitespacesAndNewlines), !format.isEmpty {
            return parseCustom(stem: stem, format: format, fallbackTime: fallbackTime)
        }

        let range = NSRange(stem.startIndex..., in: stem)
        if let match = dateTimeRegex.firstMatch(in: stem, range: range),
           let parts = extractParts(match, in: stem, count: 6),
           let year = Int(parts[0]), let month = Int(parts[1]), let day = Int(parts[2]),
           isValidCalendarDate(year: year, month: month, day: day) {
            return "\(parts[0]):\(parts[1]):\(parts[2]) \(parts[3]):\(parts[4]):\(parts[5])"
        }

        if let match = dateOnlyRegex.firstMatch(in: stem, range: range),
           let parts = extractParts(match, in: stem, count: 3),
           let year = Int(parts[0]), let month = Int(parts[1]), let day = Int(parts[2]),
           isValidCalendarDate(year: year, month: month, day: day) {
            return "\(parts[0]):\(parts[1]):\(parts[2]) \(fallbackTime)"
        }
        return nil
    }

    private static func extractParts(_ match: NSTextCheckingResult, in text: String, count: Int) -> [String]? {
        var output = [String]()
        for index in 1...count {
            guard let range = Range(match.range(at: index), in: text) else { return nil }
            output.append(String(text[range]))
        }
        return output
    }

    private static func parseCustom(stem: String, format: String, fallbackTime: String) -> String? {
        let tokens: [(token: String, key: String, regex: String)] = [
            ("yyyy", "yyyy", #"(19\d{2}|20\d{2}|2100)"#),
            ("yy", "yy", #"(\d{2})"#),
            ("MM", "MM", #"(0[1-9]|1[0-2])"#),
            ("dd", "dd", #"(0[1-9]|[12]\d|3[01])"#),
            ("HH", "HH", #"([01]\d|2[0-3])"#),
            ("mm", "mm", #"([0-5]\d)"#),
            ("ss", "ss", #"([0-5]\d)"#)
        ]
        var pattern = ""
        var order = [String]()
        var index = format.startIndex
        while index < format.endIndex {
            var matched = false
            for entry in tokens where format[index...].hasPrefix(entry.token) {
                pattern += entry.regex
                order.append(entry.key)
                index = format.index(index, offsetBy: entry.token.count)
                matched = true
                break
            }
            if !matched {
                pattern += NSRegularExpression.escapedPattern(for: String(format[index]))
                index = format.index(after: index)
            }
        }
        guard order.contains("MM"), order.contains("dd"), order.contains("yyyy") || order.contains("yy"),
              let regex = try? NSRegularExpression(pattern: pattern),
              let match = regex.firstMatch(in: stem, range: NSRange(stem.startIndex..., in: stem)) else { return nil }
        var values = [String: String]()
        for (idx, key) in order.enumerated() {
            if let range = Range(match.range(at: idx + 1), in: stem) {
                values[key] = String(stem[range])
            }
        }
        let yearString = values["yyyy"] ?? values["yy"].map { (Int($0) ?? 0) >= 70 ? "19\($0)" : "20\($0)" }
        guard let yStr = yearString, let mStr = values["MM"], let dStr = values["dd"],
              let year = Int(yStr), let month = Int(mStr), let day = Int(dStr),
              isValidCalendarDate(year: year, month: month, day: day) else { return nil }
        let fallbackParts = fallbackTime.split(separator: ":").map(String.init)
        let hh = values["HH"] ?? fallbackParts[0]
        let mm = values["mm"] ?? fallbackParts[1]
        let ss = values["ss"] ?? fallbackParts[2]
        return "\(yStr):\(mStr):\(dStr) \(hh):\(mm):\(ss)"
    }
}

struct MetadataStripOptions {
    var stripAll = false
    var gpsAndLocation = false
    var cameraAndMakerNotes = false
    var datesAndTimes = false
    var descriptive = false
    var embeddedThumbnail = false
    var iccProfile = false

    var hasSelection: Bool {
        stripAll || gpsAndLocation || cameraAndMakerNotes || datesAndTimes || descriptive || embeddedThumbnail || iccProfile
    }

    func operations() -> [String] {
        if stripAll { return ["-all="] }
        var ops = [String]()
        if gpsAndLocation {
            ops.append(contentsOf: [
                "-gps:all=", "-Keys:GPSCoordinates=", "-QuickTime:GPSCoordinates=",
                "-XMP-photoshop:City=", "-XMP-photoshop:State=", "-XMP-photoshop:Country=",
                "-XMP-iptcCore:CountryCode=", "-XMP-iptcCore:Location=",
                "-IPTC:City=", "-IPTC:Province-State=", "-IPTC:Country-PrimaryLocationName=", "-IPTC:Sub-location="
            ])
        }
        if cameraAndMakerNotes {
            ops.append(contentsOf: [
                "-MakerNotes:all=", "-Make=", "-Model=", "-LensMake=", "-LensModel=", "-LensInfo=",
                "-SerialNumber=", "-InternalSerialNumber=", "-LensSerialNumber=", "-CameraSerialNumber=",
                "-Software=", "-Keys:Make=", "-Keys:Model=", "-Keys:Software="
            ])
        }
        if datesAndTimes {
            ops.append(contentsOf: [
                "-EXIF:DateTimeOriginal=", "-EXIF:CreateDate=", "-EXIF:ModifyDate=",
                "-EXIF:OffsetTime=", "-EXIF:OffsetTimeOriginal=", "-EXIF:OffsetTimeDigitized=",
                "-XMP:DateCreated=", "-XMP:CreateDate=", "-XMP:ModifyDate=",
                "-Keys:CreationDate=", "-QuickTime:CreateDate=", "-QuickTime:ModifyDate="
            ])
        }
        if descriptive {
            ops.append(contentsOf: [
                "-IPTC:all=", "-XMP-dc:all=", "-XMP-photoshop:all=",
                "-XMP-xmp:Rating=", "-XMP-xmp:Label=",
                "-EXIF:Artist=", "-EXIF:Copyright=", "-EXIF:ImageDescription=", "-EXIF:UserComment="
            ])
        }
        if embeddedThumbnail { ops.append("-ThumbnailImage=") }
        if iccProfile { ops.append("-ICC_Profile=") }
        return ops
    }
}

enum BatchTextTransform {
    enum Mode: String, CaseIterable, Identifiable {
        case replace = "Replace"
        case append = "Append"
        case prepend = "Prepend"
        var id: Self { self }
    }

    static func apply(
        current: String,
        mode: Mode,
        find: String,
        replacement: String,
        caseSensitive: Bool,
        regex: Bool
    ) -> String? {
        let updated: String
        switch mode {
        case .replace:
            guard !find.isEmpty else { return nil }
            if regex {
                let options: NSRegularExpression.Options = caseSensitive ? [] : [.caseInsensitive]
                guard let compiled = try? NSRegularExpression(pattern: find, options: options) else { return nil }
                let range = NSRange(current.startIndex..., in: current)
                updated = compiled.stringByReplacingMatches(in: current, range: range, withTemplate: replacement)
            } else {
                let options: String.CompareOptions = caseSensitive ? [] : [.caseInsensitive]
                updated = current.replacingOccurrences(of: find, with: replacement, options: options)
            }
        case .append:
            guard !replacement.isEmpty else { return nil }
            updated = current + replacement
        case .prepend:
            guard !replacement.isEmpty else { return nil }
            updated = replacement + current
        }
        return updated == current ? nil : updated
    }
}

enum OriginalBackupSupport {
    static func findBackups(near filePaths: [String]) -> [String] {
        let manager = FileManager.default
        var found = Set<String>()
        var folders = Set<URL>()
        for path in filePaths {
            let direct = path + "_original"
            if manager.fileExists(atPath: direct) {
                found.insert(URL(fileURLWithPath: direct).standardizedFileURL.path)
            }
            folders.insert(URL(fileURLWithPath: path).deletingLastPathComponent())
        }
        for folder in folders {
            guard let items = try? manager.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.isRegularFileKey], options: [.skipsHiddenFiles]) else { continue }
            for item in items where item.lastPathComponent.hasSuffix("_original") {
                let originalPath = String(item.path.dropLast("_original".count))
                if manager.fileExists(atPath: originalPath) {
                    found.insert(item.standardizedFileURL.path)
                }
            }
        }
        return found.sorted { $0.localizedStandardCompare($1) == .orderedAscending }
    }
}
