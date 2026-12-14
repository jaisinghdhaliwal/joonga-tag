import AppKit
import UniformTypeIdentifiers

struct CaptureTimestamp {
    static let fields = [
        "ExifIFD:DateTimeOriginal", "Keys:CreationDate", "QuickTime:CreateDate",
        "XMP-exif:DateTimeOriginal", "XMP-photoshop:DateCreated", "ExifIFD:CreateDate", "XMP-xmp:CreateDate",
        "IFD0:ModifyDate", "QuickTime:ModifyDate", "XMP-xmp:ModifyDate"
    ]
    static let captureFields = Array(fields.prefix(7))
    private static let subseconds = [
        "ExifIFD:DateTimeOriginal": "ExifIFD:SubSecTimeOriginal",
        "ExifIFD:CreateDate": "ExifIFD:SubSecTimeDigitized"
    ]
    static var trackFields: [String] { captureFields + Array(subseconds.values) }
    private static let syntax = try! NSRegularExpression(pattern: #"\A(\d{4}:\d{2}:\d{2} \d{2}:\d{2}:\d{2})(\.\d+)?(Z|[+-]\d{2}:\d{2})?\z"#)
    let wallClock: Date
    let fraction: String
    let zone: String

    init?(_ value: String) {
        guard let match = Self.syntax.firstMatch(in: value, range: NSRange(value.startIndex..., in: value)) else { return nil }
        func part(_ index: Int) -> String {
            Range(match.range(at: index), in: value).map { String(value[$0]) } ?? ""
        }
        let formatter = Self.formatter()
        guard let date = formatter.date(from: part(1)), formatter.string(from: date) == part(1) else { return nil }
        wallClock = date
        fraction = part(2)
        zone = part(3)
    }

    func shifted(by seconds: Int, zone replacement: String? = nil) -> String {
        Self.formatter().string(from: wallClock.addingTimeInterval(Double(seconds))) + fraction + (replacement ?? zone)
    }

    func instant(defaultZone: Int, correction: Int, exifFraction: Double = 0) -> Date? {
        let offset = zone.isEmpty ? defaultZone : Self.offset(zone)
        guard let offset else { return nil }
        return wallClock.addingTimeInterval(Double(correction - offset * 60) + (Double(fraction) ?? exifFraction))
    }

    static func offset(_ value: String) -> Int? {
        if value == "Z" { return 0 }
        let parts = value.dropFirst().split(separator: ":")
        guard value.count == 6, value.first == "+" || value.first == "-", parts.count == 2,
              let hours = Int(parts[0]), let minutes = Int(parts[1]),
              (0...14).contains(hours), (0...59).contains(minutes), hours < 14 || minutes == 0 else { return nil }
        return (value.first == "-" ? -1 : 1) * (hours * 60 + minutes)
    }

    private static func formatter() -> DateFormatter {
        let formatter = DateFormatter()
        formatter.locale = Locale(identifier: "en_US_POSIX")
        formatter.calendar = Calendar(identifier: .gregorian)
        formatter.timeZone = TimeZone(secondsFromGMT: 0)
        formatter.dateFormat = "yyyy:MM:dd HH:mm:ss"
        return formatter
    }

    static func instant(_ tags: [String: Any], defaultZone: Int, correction: Int) -> Date? {
        for field in captureFields {
            guard let raw = tags[field] as? String, let stamp = CaptureTimestamp(raw) else { continue }
            var zone = field.hasPrefix("QuickTime:") ? 0 : defaultZone
            if field.hasPrefix("ExifIFD:") {
                let key = field.hasSuffix("DateTimeOriginal") ? "OffsetTimeOriginal" : "OffsetTimeDigitized"
                if let rawZone = tags["ExifIFD:" + key] as? String, let offset = offset(rawZone) { zone = offset }
            }
            let subsecond = subseconds[field].flatMap { tags[$0] }.map { String(describing: $0) } ?? ""
            let fraction = subsecond.utf8.allSatisfy { (48...57).contains($0) } ? Double("." + subsecond) ?? 0 : 0
            if let instant = stamp.instant(defaultZone: zone, correction: correction, exifFraction: fraction) { return instant }
        }
        return nil
    }
}

struct GPXPoint {
    let time: Date
    let location: MapCoordinate
}

final class GPXTrack: NSObject, XMLParserDelegate {
    private var segments = [[GPXPoint]]()
    private var segment: [GPXPoint]?
    private var point: MapCoordinate?
    private var time: Date?
    private var timeText: String?
    private let seconds = ISO8601DateFormatter()
    private let fractional: ISO8601DateFormatter = {
        let formatter = ISO8601DateFormatter()
        formatter.formatOptions.insert(.withFractionalSeconds)
        return formatter
    }()

    init(url: URL) throws {
        super.init()
        guard let parser = XMLParser(contentsOf: url) else { throw CocoaError(.fileReadUnknown) }
        parser.shouldProcessNamespaces = true
        parser.shouldResolveExternalEntities = false
        parser.delegate = self
        guard parser.parse(), !segments.isEmpty else { throw CocoaError(.fileReadCorruptFile) }
    }

    func parser(_ parser: XMLParser, didStartElement element: String, namespaceURI: String?,
                qualifiedName: String?, attributes: [String: String]) {
        switch element {
        case "trkseg": segment = []
        case "trkpt":
            time = nil
            point = nil
            if let lat = attributes["lat"].flatMap(Double.init), let lon = attributes["lon"].flatMap(Double.init),
               (-90...90).contains(lat), (-180...180).contains(lon) {
                point = MapCoordinate(.init(latitude: lat, longitude: lon))
            }
        case "time" where point != nil: timeText = ""
        default: break
        }
    }

    func parser(_ parser: XMLParser, foundCharacters string: String) { timeText?.append(string) }

    func parser(_ parser: XMLParser, didEndElement element: String, namespaceURI: String?, qualifiedName: String?) {
        switch element {
        case "time":
            if let value = timeText?.trimmingCharacters(in: .whitespacesAndNewlines) {
                time = fractional.date(from: value) ?? seconds.date(from: value)
            }
            timeText = nil
        case "trkpt":
            if let time, let point { segment?.append(GPXPoint(time: time, location: point)) }
            point = nil
            time = nil
        case "trkseg":
            if let segment, !segment.isEmpty { segments.append(segment.sorted { $0.time < $1.time }) }
            segment = nil
        default: break
        }
    }

    func location(at instant: Date) -> MapCoordinate? {
        for segment in segments {
            guard let first = segment.first, let last = segment.last, first.time <= instant, instant <= last.time else { continue }
            var lower = 0
            var upper = segment.count
            while lower < upper {
                let middle = (lower + upper) / 2
                if segment[middle].time < instant { lower = middle + 1 } else { upper = middle }
            }
            let end = segment[lower]
            if end.time == instant { return end.location }
            let start = segment[lower - 1]
            let gap = end.time.timeIntervalSince(start.time)
            guard gap <= 300 else { continue }
            let progress = instant.timeIntervalSince(start.time) / gap
            let lat = start.location.latitude + progress * (end.location.latitude - start.location.latitude)
            let diff = (end.location.longitude - start.location.longitude + 540).truncatingRemainder(dividingBy: 360) - 180
            let lon = (start.location.longitude + progress * diff + 540).truncatingRemainder(dividingBy: 360) - 180
            return MapCoordinate(.init(latitude: lat, longitude: lon))
        }
        return nil
    }
}

extension Library {
    func adjustTimestamps(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil,
              let (correction, zone) = timeOptions(track: false) else { return }
        let existing = drafts
        busy = true
        message = "Reading timestamps…"
        DispatchQueue.global(qos: .userInitiated).async {
            let metadata = self.readReviewBatch(urls, fields: CaptureTimestamp.fields + Array(Self.exifOffsetTags.values))
            let rows = urls.map { url -> (URL, [String: String], [String]) in
                guard let document = metadata[url.path] else { return (url, [:], ["Could not read metadata."]) }
                let tags = document.merging(existing[url.path] ?? [:]) { _, draft in draft }
                var edits = [String: String]()
                var summary = [String]()
                for field in CaptureTimestamp.fields {
                    guard let raw = tags[field] as? String, let stamp = CaptureTimestamp(raw) else { continue }
                    let inlineZone = field.hasPrefix("XMP-") || field.hasPrefix("Keys:") ? zone : nil
                    let updated = stamp.shifted(by: correction, zone: inlineZone)
                    if updated != raw {
                        summary.append("\(field)\n\(raw) → \(updated)")
                        edits[field] = updated
                    }
                    if let zone, let offset = Self.exifOffsetTags[field], tags[offset] as? String != zone {
                        summary.append("\(offset)\n\(tags[offset] as? String ?? "Not set") → \(zone)")
                        edits[offset] = zone
                    }
                }
                return (url, edits, summary)
            }
            DispatchQueue.main.async {
                self.busy = false
                self.message = ""
                let selected = self.reviewBatch("Review Timestamp Changes", rows: rows.map { url, edits, details in
                    BatchReviewRow(url: url, details: details.isEmpty ? ["No supported timestamp changes."] : details,
                                   canStage: !edits.isEmpty)
                })
                guard !selected.isEmpty else { return }
                var pending = self.drafts
                for (url, edits, _) in rows where selected.contains(url) {
                    pending[url.path, default: [:]].merge(edits) { _, updated in updated }
                }
                self.drafts = pending
                self.message = "Staged timestamp changes for \(selected.count) of \(urls.count) files."
            }
        }
    }

    private static let exifOffsetTags = [
        "ExifIFD:DateTimeOriginal": "ExifIFD:OffsetTimeOriginal",
        "ExifIFD:CreateDate": "ExifIFD:OffsetTimeDigitized", "IFD0:ModifyDate": "ExifIFD:OffsetTime"
    ]

    func matchGPX(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        let picker = NSOpenPanel()
        picker.allowedContentTypes = ["gpx", "kml", "nmea", "log", "txt"].compactMap { UTType(filenameExtension: $0) } + [.xml, .plainText]
        picker.message = "Choose a GPX, KML, or NMEA GPS track file."
        guard picker.runModal() == .OK, let file = picker.url, let (correction, zone) = timeOptions(track: true),
              let offset = CaptureTimestamp.offset(zone ?? "+00:00") else { return }
        let existing = drafts
        busy = true
        message = "Matching capture times to GPS track…"
        DispatchQueue.global(qos: .userInitiated).async {
            guard let track = try? GeoTrack(url: file) else {
                DispatchQueue.main.async { self.busy = false; self.message = "Could not read timed GPS track points." }
                return
            }
            let metadata = self.readReviewBatch(urls, fields: CaptureTimestamp.trackFields + Array(Self.exifOffsetTags.values))
            let rows = urls.map { url -> (URL, GeoTrackMatch?, [String]) in
                guard let document = metadata[url.path] else { return (url, nil, ["Could not read metadata."]) }
                let tags = document.merging(existing[url.path] ?? [:]) { _, draft in draft }
                guard let time = CaptureTimestamp.instant(tags, defaultZone: offset, correction: correction) else {
                    return (url, nil, ["No usable capture timestamp."])
                }
                guard let match = track.location(at: time) else { return (url, nil, ["No track point near capture time."]) }
                let coordText = MapCoordinate(.init(latitude: match.latitude, longitude: match.longitude)).text
                let altText = match.altitude.map { String(format: " · %.1f m", $0) } ?? ""
                return (url, match, [coordText + altText])
            }
            DispatchQueue.main.async {
                self.busy = false
                self.message = ""
                let selected = self.reviewBatch("Review GPS Track Matches", rows: rows.map { url, match, details in
                    BatchReviewRow(url: url, details: details, canStage: match != nil)
                })
                guard !selected.isEmpty else { return }
                var pending = self.locationDrafts
                var pendingDrafts = self.drafts
                var removed = self.removedLocationPaths
                for (url, match, _) in rows where selected.contains(url) {
                    guard let match else { continue }
                    removed.remove(url.path)
                    pending[url.path] = MapCoordinate(.init(latitude: match.latitude, longitude: match.longitude))
                    if let alt = match.altitude {
                        let altEdits = GeoLocationTools.altitudeAndHeadingEdits(
                            altitude: alt,
                            clearAltitude: false,
                            heading: nil,
                            clearHeading: false,
                            isVideo: UnifiedDateSupport.isVideo(url),
                            coordinate: (match.latitude, match.longitude)
                        )
                        pendingDrafts[url.path, default: [:]].merge(altEdits) { _, updated in updated }
                    }
                }
                self.removedLocationPaths = removed
                self.locationDrafts = pending
                self.drafts = pendingDrafts
                self.message = "Staged locations for \(selected.count) of \(urls.count) files."
            }
        }
    }

    private func timeOptions(track: Bool) -> (Int, String?)? {
        let alert = NSAlert()
        alert.messageText = track ? "Match GPX Track" : "Adjust Timestamps"
        alert.informativeText = track
            ? "Match capture times to the track. The UTC offset is used when a camera timestamp has no time zone."
            : "Shift existing capture, creation and modification timestamps. A replacement offset assigns the time zone without converting the clock time. QuickTime UTC timestamps are only shifted."
        let correction = NSTextField(string: "0")
        let zone = NSTextField(string: track ? "+00:00" : "")
        let fields = NSGridView(views: [
            [NSTextField(labelWithString: "Clock correction (seconds)"), correction],
            [NSTextField(labelWithString: track ? "Camera UTC offset" : "Replacement UTC offset (optional)"), zone]
        ])
        correction.widthAnchor.constraint(equalToConstant: 100).isActive = true
        fields.frame.size = fields.fittingSize
        alert.accessoryView = fields
        alert.addButton(withTitle: "Review")
        alert.addButton(withTitle: "Cancel")
        while alert.runModal() == .alertFirstButtonReturn {
            let raw = zone.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
            if let seconds = Int(correction.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)),
               (-31_536_000...31_536_000).contains(seconds),
               (raw.isEmpty && !track) || (raw != "Z" && CaptureTimestamp.offset(raw) != nil) {
                return (seconds, raw.isEmpty ? nil : raw)
            }
            alert.informativeText = "Enter signed seconds within one year and an offset like +01:00 or -07:30."
        }
        return nil
    }

}
