import Foundation

struct GeoTrackPoint {
    let time: Date
    let latitude: Double
    let longitude: Double
    let altitude: Double?
}

struct GeoTrackMatch {
    let latitude: Double
    let longitude: Double
    let altitude: Double?
}

final class GeoTrack: NSObject, XMLParserDelegate {
    private var segments = [[GeoTrackPoint]]()
    private var currentSegment: [GeoTrackPoint]?
    private var placemarkPoints = [GeoTrackPoint]()

    // GPX & Placemark parsing state
    private var elementStack = [String]()
    private var currentLat: Double?
    private var currentLon: Double?
    private var currentEle: Double?
    private var currentTime: Date?
    private var textBuffer: String?

    // KML gx:Track state
    private var inGxTrack = false
    private var gxWhens = [Date]()
    private var gxCoords = [(lat: Double, lon: Double, alt: Double?)]()

    // KML Placemark state
    private var inPlacemark = false
    private var placemarkCoord: (lat: Double, lon: Double, alt: Double?)?

    private static let isoSeconds: ISO8601DateFormatter = {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime]
        return f
    }()

    private static let isoFractional: ISO8601DateFormatter = {
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        return f
    }()

    init(url: URL) throws {
        super.init()
        let ext = url.pathExtension.lowercased()
        let data = try Data(contentsOf: url)
        let prefix = String(data: data.prefix(512), encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        if ext == "nmea" || ext == "log" || ext == "txt" || (!prefix.hasPrefix("<") && prefix.contains("$")) {
            try parseNMEA(data: data)
        } else {
            try parseXML(data: data)
        }
        guard !segments.isEmpty else { throw CocoaError(.fileReadCorruptFile) }
    }

    private func parseXML(data: Data) throws {
        let parser = XMLParser(data: data)
        parser.shouldProcessNamespaces = true
        parser.shouldResolveExternalEntities = false
        parser.delegate = self
        guard parser.parse() else { throw CocoaError(.fileReadCorruptFile) }
        if !placemarkPoints.isEmpty {
            segments.append(placemarkPoints.sorted { $0.time < $1.time })
        }
    }

    private static func parseISOTime(_ raw: String) -> Date? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        return isoFractional.date(from: trimmed) ?? isoSeconds.date(from: trimmed)
    }

    func parser(_ parser: XMLParser, didStartElement elementName: String, namespaceURI: String?,
                qualifiedName qName: String?, attributes attributeDict: [String: String]) {
        let local = elementName.split(separator: ":").last.map(String.init) ?? elementName
        elementStack.append(local)
        switch local {
        case "trkseg":
            currentSegment = []
        case "trkpt":
            currentTime = nil
            currentEle = nil
            currentLat = nil
            currentLon = nil
            if let lat = attributeDict["lat"].flatMap(Double.init),
               let lon = attributeDict["lon"].flatMap(Double.init),
               lat.isFinite, lon.isFinite, (-90...90).contains(lat), (-180...180).contains(lon) {
                currentLat = lat
                currentLon = lon
            }
        case "Track":
            inGxTrack = true
            gxWhens = []
            gxCoords = []
        case "Placemark":
            inPlacemark = true
            currentTime = nil
            placemarkCoord = nil
        case "time", "ele", "when", "coord", "coordinates":
            textBuffer = ""
        default:
            break
        }
    }

    func parser(_ parser: XMLParser, foundCharacters string: String) {
        textBuffer?.append(string)
    }

    func parser(_ parser: XMLParser, didEndElement elementName: String, namespaceURI: String?, qualifiedName qName: String?) {
        let local = elementName.split(separator: ":").last.map(String.init) ?? elementName
        defer {
            _ = elementStack.popLast()
            textBuffer = nil
        }
        let text = textBuffer?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
        switch local {
        case "time":
            if currentLat != nil { currentTime = Self.parseISOTime(text) }
        case "ele":
            if currentLat != nil, let val = Double(text), val.isFinite { currentEle = val }
        case "trkpt":
            if let lat = currentLat, let lon = currentLon, let time = currentTime {
                currentSegment?.append(GeoTrackPoint(time: time, latitude: lat, longitude: lon, altitude: currentEle))
            }
            currentLat = nil
            currentLon = nil
            currentEle = nil
            currentTime = nil
        case "trkseg":
            if let seg = currentSegment, !seg.isEmpty {
                segments.append(seg.sorted { $0.time < $1.time })
            }
            currentSegment = nil
        case "when":
            if let time = Self.parseISOTime(text) {
                if inGxTrack { gxWhens.append(time) }
                else if inPlacemark { currentTime = time }
            }
        case "coord":
            if inGxTrack {
                let parts = text.split(whereSeparator: \.isWhitespace).map(String.init)
                if parts.count >= 2,
                   let lon = Double(parts[0]), let lat = Double(parts[1]),
                   lat.isFinite, lon.isFinite, (-90...90).contains(lat), (-180...180).contains(lon) {
                    let alt = parts.count >= 3 ? Double(parts[2]).flatMap { $0.isFinite ? $0 : nil } : nil
                    gxCoords.append((lat, lon, alt))
                }
            }
        case "Track":
            if inGxTrack {
                let count = min(gxWhens.count, gxCoords.count)
                if count > 0 {
                    let seg = (0..<count).map { i in
                        GeoTrackPoint(time: gxWhens[i], latitude: gxCoords[i].lat, longitude: gxCoords[i].lon, altitude: gxCoords[i].alt)
                    }.sorted { $0.time < $1.time }
                    segments.append(seg)
                }
                inGxTrack = false
                gxWhens = []
                gxCoords = []
            }
        case "coordinates":
            if inPlacemark && elementStack.contains("Point") {
                let firstTuple = text.split(whereSeparator: \.isWhitespace).first.map(String.init) ?? text
                let parts = firstTuple.split(separator: ",").map(String.init)
                if parts.count >= 2,
                   let lon = Double(parts[0]), let lat = Double(parts[1]),
                   lat.isFinite, lon.isFinite, (-90...90).contains(lat), (-180...180).contains(lon) {
                    let alt = parts.count >= 3 ? Double(parts[2]).flatMap { $0.isFinite ? $0 : nil } : nil
                    placemarkCoord = (lat, lon, alt)
                }
            }
        case "Placemark":
            if inPlacemark, let time = currentTime, let coord = placemarkCoord {
                placemarkPoints.append(GeoTrackPoint(time: time, latitude: coord.lat, longitude: coord.lon, altitude: coord.alt))
            }
            inPlacemark = false
            currentTime = nil
            placemarkCoord = nil
        default:
            break
        }
    }

    private func parseNMEA(data: Data) throws {
        guard let text = String(data: data, encoding: .utf8) ?? String(data: data, encoding: .ascii) else {
            throw CocoaError(.fileReadCorruptFile)
        }
        var ggaAltitudes = [String: Double]()
        let lines = text.components(separatedBy: .newlines)

        for rawLine in lines {
            let clean = stripNMEAChecksum(rawLine)
            guard clean.hasPrefix("$") else { continue }
            let fields = clean.split(separator: ",", omittingEmptySubsequences: false).map(String.init)
            if fields[0].hasSuffix("GGA"), fields.count >= 11,
               let fix = Int(fields[6]), fix > 0,
               fields[1].count >= 6,
               fields[10].uppercased() == "M",
               let alt = Double(fields[9]), alt.isFinite {
                let hhmmss = String(fields[1].prefix(6))
                ggaAltitudes[hhmmss] = alt
            }
        }

        var rmcPoints = [GeoTrackPoint]()
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = TimeZone(secondsFromGMT: 0)!

        for rawLine in lines {
            let clean = stripNMEAChecksum(rawLine)
            guard clean.hasPrefix("$") else { continue }
            let fields = clean.split(separator: ",", omittingEmptySubsequences: false).map(String.init)
            guard fields[0].hasSuffix("RMC"), fields.count >= 10,
                  fields[2].uppercased() == "A",
                  fields[1].count >= 6, fields[9].count == 6,
                  let lat = parseNMEACoordinate(fields[3], hemisphere: fields[4], lat: true),
                  let lon = parseNMEACoordinate(fields[5], hemisphere: fields[6], lat: false) else { continue }

            let tStr = fields[1]
            let dStr = fields[9]
            guard let hour = Int(tStr.prefix(2)),
                  let minute = Int(tStr.dropFirst(2).prefix(2)),
                  let second = Int(tStr.dropFirst(4).prefix(2)),
                  let day = Int(dStr.prefix(2)),
                  let month = Int(dStr.dropFirst(2).prefix(2)),
                  let yy = Int(dStr.dropFirst(4).prefix(2)) else { continue }
            let year = yy >= 80 ? 1900 + yy : 2000 + yy
            var frac = 0.0
            if let dot = tStr.firstIndex(of: "."), let f = Double(String(tStr[dot...])), f.isFinite {
                frac = f
            }
            var comps = DateComponents()
            comps.year = year
            comps.month = month
            comps.day = day
            comps.hour = hour
            comps.minute = minute
            comps.second = second
            guard let baseDate = calendar.date(from: comps) else { continue }
            let time = baseDate.addingTimeInterval(frac)
            let alt = ggaAltitudes[String(tStr.prefix(6))]
            rmcPoints.append(GeoTrackPoint(time: time, latitude: lat, longitude: lon, altitude: alt))
        }

        if !rmcPoints.isEmpty {
            segments.append(rmcPoints.sorted { $0.time < $1.time })
        }
    }

    private func stripNMEAChecksum(_ line: String) -> String {
        let trimmed = line.trimmingCharacters(in: .whitespacesAndNewlines)
        if let star = trimmed.firstIndex(of: "*") {
            return String(trimmed[..<star])
        }
        return trimmed
    }

    private func parseNMEACoordinate(_ raw: String, hemisphere: String, lat: Bool) -> Double? {
        let degLen = lat ? 2 : 3
        guard raw.count > degLen,
              let deg = Double(raw.prefix(degLen)),
              let min = Double(raw.dropFirst(degLen)),
              deg.isFinite, min.isFinite else { return nil }
        var value = deg + min / 60.0
        let hemi = hemisphere.uppercased()
        if (lat && hemi == "S") || (!lat && hemi == "W") { value = -value }
        let valid = lat ? (-90...90).contains(value) : (-180...180).contains(value)
        return valid ? value : nil
    }

    func location(at instant: Date, maxGapSeconds: Double = 300) -> GeoTrackMatch? {
        for segment in segments {
            guard let first = segment.first, let last = segment.last,
                  first.time <= instant, instant <= last.time else { continue }
            var lower = 0
            var upper = segment.count
            while lower < upper {
                let middle = (lower + upper) / 2
                if segment[middle].time < instant { lower = middle + 1 } else { upper = middle }
            }
            let end = segment[lower]
            if end.time == instant {
                return GeoTrackMatch(latitude: end.latitude, longitude: end.longitude, altitude: end.altitude)
            }
            let start = segment[lower - 1]
            let gap = end.time.timeIntervalSince(start.time)
            guard gap > 0, gap <= maxGapSeconds else { continue }
            let progress = instant.timeIntervalSince(start.time) / gap
            let lat = start.latitude + progress * (end.latitude - start.latitude)
            let diff = (end.longitude - start.longitude + 540).truncatingRemainder(dividingBy: 360) - 180
            let lon = (start.longitude + progress * diff + 540).truncatingRemainder(dividingBy: 360) - 180
            let alt: Double? = if let a0 = start.altitude, let a1 = end.altitude {
                a0 + progress * (a1 - a0)
            } else {
                nil
            }
            return GeoTrackMatch(latitude: lat, longitude: lon, altitude: alt)
        }
        return nil
    }
}

struct GeoAnchor {
    let path: String
    let name: String
    let time: Date
    let latitude: Double
    let longitude: Double
    let altitude: Double?
}

struct MissingGpsMatch {
    let path: String
    let latitude: Double
    let longitude: Double
    let altitude: Double?
    let detail: String
    let deltaSeconds: Double
}

enum MissingLocationResolver {
    static func resolve(
        targets: [(path: String, time: Date?)],
        anchors: [GeoAnchor],
        maxGapSeconds: Double,
        interpolate: Bool
    ) -> [String: MissingGpsMatch] {
        let sorted = anchors.sorted { $0.time < $1.time }
        guard !sorted.isEmpty else { return [:] }
        var results = [String: MissingGpsMatch]()

        for target in targets {
            guard let instant = target.time else { continue }
            var lower = 0
            var upper = sorted.count
            while lower < upper {
                let middle = (lower + upper) / 2
                if sorted[middle].time < instant { lower = middle + 1 } else { upper = middle }
            }

            if lower < sorted.count && sorted[lower].time == instant {
                let exact = sorted[lower]
                results[target.path] = MissingGpsMatch(
                    path: target.path,
                    latitude: exact.latitude,
                    longitude: exact.longitude,
                    altitude: exact.altitude,
                    detail: String(format: "%.6f, %.6f · exact match to %@", exact.latitude, exact.longitude, exact.name),
                    deltaSeconds: 0
                )
                continue
            }

            let before = lower > 0 ? sorted[lower - 1] : nil
            let after = lower < sorted.count ? sorted[lower] : nil

            if interpolate, let b = before, let a = after {
                let span = a.time.timeIntervalSince(b.time)
                if span > 0 && span <= maxGapSeconds {
                    let progress = instant.timeIntervalSince(b.time) / span
                    let lat = b.latitude + progress * (a.latitude - b.latitude)
                    let diff = (a.longitude - b.longitude + 540).truncatingRemainder(dividingBy: 360) - 180
                    let lon = (b.longitude + progress * diff + 540).truncatingRemainder(dividingBy: 360) - 180
                    let alt: Double? = if let a0 = b.altitude, let a1 = a.altitude {
                        a0 + progress * (a1 - a0)
                    } else {
                        nil
                    }
                    let delta = min(instant.timeIntervalSince(b.time), a.time.timeIntervalSince(instant))
                    results[target.path] = MissingGpsMatch(
                        path: target.path,
                        latitude: lat,
                        longitude: lon,
                        altitude: alt,
                        detail: String(format: "%.6f, %.6f · interpolated between %@ and %@", lat, lon, b.name, a.name),
                        deltaSeconds: delta
                    )
                    continue
                }
            }

            var nearest: (anchor: GeoAnchor, delta: Double)?
            if let b = before {
                let d = instant.timeIntervalSince(b.time)
                if d <= maxGapSeconds { nearest = (b, d) }
            }
            if let a = after {
                let d = a.time.timeIntervalSince(instant)
                if d <= maxGapSeconds, nearest == nil || d < nearest!.delta {
                    nearest = (a, d)
                }
            }
            if let chosen = nearest {
                let minutes = Int((chosen.delta / 60.0).rounded())
                let gapText = chosen.delta < 60 ? "\(Int(chosen.delta.rounded()))s" : "\(minutes)m"
                results[target.path] = MissingGpsMatch(
                    path: target.path,
                    latitude: chosen.anchor.latitude,
                    longitude: chosen.anchor.longitude,
                    altitude: chosen.anchor.altitude,
                    detail: String(format: "%.6f, %.6f · from %@ (%@ away)", chosen.anchor.latitude, chosen.anchor.longitude, chosen.anchor.name, gapText),
                    deltaSeconds: chosen.delta
                )
            }
        }
        return results
    }
}

struct ResolvedAddress: Hashable {
    let subLocation: String
    let city: String
    let state: String
    let country: String
    let countryCode: String

    var isEmpty: Bool {
        subLocation.isEmpty && city.isEmpty && state.isEmpty && country.isEmpty && countryCode.isEmpty
    }

    static func coordinateBucket(latitude: Double, longitude: Double) -> String {
        String(format: "%.4f,%.4f", locale: Locale(identifier: "en_US_POSIX"), latitude, longitude)
    }

    func stagedEdits(isVideo: Bool, existing: [String: String], overwriteExisting: Bool) -> [String: String] {
        var pairs: [(String, String)] = [
            ("XMP-iptcCore:Location", subLocation),
            ("XMP-photoshop:City", city),
            ("XMP-photoshop:State", state),
            ("XMP-photoshop:Country", country),
            ("XMP-iptcCore:CountryCode", countryCode)
        ]
        if !isVideo {
            pairs.append(contentsOf: [
                ("IPTC:Sub-location", subLocation),
                ("IPTC:City", city),
                ("IPTC:Province-State", state),
                ("IPTC:Country-PrimaryLocationName", country),
                ("IPTC:Country-PrimaryLocationCode", countryCode)
            ])
        }
        var result = [String: String]()
        for (tag, value) in pairs {
            let trimmed = value.trimmingCharacters(in: .whitespacesAndNewlines)
            guard !trimmed.isEmpty else { continue }
            if !overwriteExisting {
                let current = existing[tag]?.trimmingCharacters(in: .whitespacesAndNewlines) ?? ""
                if !current.isEmpty && current != "—" { continue }
            }
            result[tag] = trimmed
        }
        return result
    }
}

enum GeoLocationTools {
    static let removeLocationOperations: [String] = [
        "-gps:all=",
        "-Keys:GPSCoordinates=",
        "-QuickTime:GPSCoordinates=",
        "-XMP-exif:GPSLatitude=",
        "-XMP-exif:GPSLongitude=",
        "-XMP-exif:GPSAltitude=",
        "-XMP-exif:GPSAltitudeRef=",
        "-XMP-exif:GPSImgDirection=",
        "-XMP-exif:GPSImgDirectionRef="
    ]

    static func parseAltitude(from tags: [String: Any]) -> Double? {
        let raw = (tags["GPS:GPSAltitude"] ?? tags["EXIF:GPSAltitude"] ?? tags["Composite:GPSAltitude"])
            .map { TagValueSupport.formatExifValue($0) }
        guard let raw, !raw.isEmpty else { return nil }
        let number = extractLeadingNumber(raw)
        guard var value = number, value.isFinite else { return nil }
        let ref = (tags["GPS:GPSAltitudeRef"] ?? tags["EXIF:GPSAltitudeRef"] ?? tags["Composite:GPSAltitudeRef"])
            .map { TagValueSupport.formatExifValue($0).lowercased() } ?? ""
        if value > 0 && (raw.lowercased().contains("below") || ref == "1" || ref.contains("below")) {
            value = -value
        }
        return value
    }

    static func parseHeading(from tags: [String: Any]) -> Double? {
        let raw = (tags["GPS:GPSImgDirection"]
                   ?? tags["EXIF:GPSImgDirection"]
                   ?? tags["XMP-exif:GPSImgDirection"]
                   ?? tags["Composite:GPSImgDirection"])
            .map { TagValueSupport.formatExifValue($0) }
        guard let raw, !raw.isEmpty, let value = extractLeadingNumber(raw), value.isFinite else { return nil }
        return normalizeHeading(value)
    }

    static func normalizeHeading(_ degrees: Double) -> Double {
        var mod = degrees.truncatingRemainder(dividingBy: 360)
        if mod < 0 { mod += 360 }
        return mod == 360 ? 0 : mod
    }

    static func extractLeadingNumber(_ text: String) -> Double? {
        let trimmed = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard let range = trimmed.range(of: #"^[+-]?\d+(?:\.\d+)?"#, options: .regularExpression) else { return nil }
        return Double(trimmed[range])
    }

    static func altitudeAndHeadingEdits(
        altitude: Double?,
        clearAltitude: Bool,
        heading: Double?,
        clearHeading: Bool,
        isVideo: Bool,
        coordinate: (latitude: Double, longitude: Double)?
    ) -> [String: String] {
        var edits = [String: String]()
        let posix = Locale(identifier: "en_US_POSIX")
        if clearAltitude {
            edits["EXIF:GPSAltitude"] = ""
            edits["EXIF:GPSAltitudeRef"] = ""
            if isVideo, let coord = coordinate {
                edits["Keys:GPSCoordinates#"] = String(format: "%.7f %.7f", locale: posix, coord.latitude, coord.longitude)
            }
        } else if let altitude, altitude.isFinite {
            edits["EXIF:GPSAltitude#"] = String(format: "%.2f", locale: posix, abs(altitude))
            edits["EXIF:GPSAltitudeRef"] = altitude < 0 ? "Below Sea Level" : "Above Sea Level"
            if isVideo, let coord = coordinate {
                edits["Keys:GPSCoordinates#"] = String(format: "%.7f %.7f %.2f", locale: posix, coord.latitude, coord.longitude, altitude)
            }
        }

        if clearHeading {
            edits["EXIF:GPSImgDirection"] = ""
            edits["EXIF:GPSImgDirectionRef"] = ""
            edits["XMP-exif:GPSImgDirection"] = ""
            edits["XMP-exif:GPSImgDirectionRef"] = ""
        } else if let heading, heading.isFinite {
            let norm = normalizeHeading(heading)
            let dirTag = isVideo ? "XMP-exif:GPSImgDirection#" : "EXIF:GPSImgDirection#"
            let refTag = isVideo ? "XMP-exif:GPSImgDirectionRef" : "EXIF:GPSImgDirectionRef"
            edits[dirTag] = String(format: "%.2f", locale: posix, norm)
            edits[refTag] = "T"
        }
        return edits
    }
}
