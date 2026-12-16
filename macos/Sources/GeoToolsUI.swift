import AppKit
import CoreLocation
import SwiftUI

private final class GeoModalWindowDelegate: NSObject, NSWindowDelegate {
    func windowWillClose(_ notification: Notification) { NSApp.stopModal() }
}

private func runGeoModalSheet<Content: View>(title: String, width: CGFloat, height: CGFloat, @ViewBuilder content: (@escaping () -> Void) -> Content) {
    let panel = NSPanel(
        contentRect: NSRect(x: 0, y: 0, width: width, height: height),
        styleMask: [.titled, .closable],
        backing: .buffered,
        defer: false
    )
    panel.title = title
    panel.isReleasedWhenClosed = false
    let delegate = GeoModalWindowDelegate()
    panel.delegate = delegate
    panel.contentView = NSHostingView(rootView: content { NSApp.stopModal() }.modifier(MacAccentModifier()))
    panel.center()
    _ = withExtendedLifetime(delegate) { NSApp.runModal(for: panel) }
    panel.delegate = nil
    panel.orderOut(nil)
}

private struct ResolveMissingGpsSheet: View {
    let targetCount: Int
    let anchorCount: Int
    let finish: ((maxGapMinutes: Double, interpolate: Bool, fallbackOffset: String)?) -> Void
    @Environment(\.joongaAccent) private var accent
    @State private var maxGapMinutes = "30"
    @State private var interpolate = true
    @State private var fallbackOffset: String = {
        let secs = TimeZone.current.secondsFromGMT()
        let sign = secs >= 0 ? "+" : "-"
        let absSecs = abs(secs)
        return String(format: "%@%02d:%02d", sign, absSecs / 3600, (absSecs % 3600) / 60)
    }()

    private var validInputs: Bool {
        guard let mins = Double(maxGapMinutes.trimmingCharacters(in: .whitespacesAndNewlines)),
              mins > 0, mins <= 10080 else { return false }
        let off = fallbackOffset.trimmingCharacters(in: .whitespacesAndNewlines)
        return off != "Z" && CaptureTimestamp.offset(off) != nil
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            Text("Resolve Missing GPS").font(.title3.weight(.semibold))
            Text("Fill missing coordinates for \(targetCount) selected \(targetCount == 1 ? "file" : "files") using timestamps from \(anchorCount) geotagged \(anchorCount == 1 ? "file" : "files") in the workspace.")
                .font(.caption)
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)

            Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 8) {
                GridRow {
                    Text("Maximum time gap (minutes)").font(.caption).foregroundStyle(.secondary)
                    TextField("30", text: $maxGapMinutes)
                        .textFieldStyle(.roundedBorder)
                        .frame(width: 90, alignment: .leading)
                }
                GridRow {
                    Text("Default camera UTC offset").font(.caption).foregroundStyle(.secondary)
                    TextField("+00:00", text: $fallbackOffset)
                        .textFieldStyle(.roundedBorder)
                        .frame(width: 90, alignment: .leading)
                }
            }

            Toggle("Interpolate between bracketing geotagged photos", isOn: $interpolate)
                .toggleStyle(.checkbox)
                .tint(accent.tint)

            Spacer(minLength: 4)
            HStack {
                Spacer()
                Button("Cancel") { finish(nil) }.keyboardShortcut(.cancelAction)
                Button("Find Matches") {
                    let mins = Double(maxGapMinutes.trimmingCharacters(in: .whitespacesAndNewlines)) ?? 30
                    finish((mins, interpolate, fallbackOffset.trimmingCharacters(in: .whitespacesAndNewlines)))
                }
                .buttonStyle(.borderedProminent)
                .tint(accent.tint)
                .keyboardShortcut(.defaultAction)
                .disabled(!validInputs || anchorCount == 0)
            }
        }
        .padding(20)
        .frame(width: 450, height: 265)
    }
}

private struct AltitudeHeadingSheet: View {
    let count: Int
    let initialAltitude: String
    let initialHeading: String
    let finish: ((altitude: Double?, clearAltitude: Bool, heading: Double?, clearHeading: Bool)?) -> Void
    @Environment(\.joongaAccent) private var accent
    @State private var altitudeText: String
    @State private var clearAltitude = false
    @State private var headingText: String
    @State private var clearHeading = false

    private let compassPoints: [(label: String, degrees: Double)] = [
        ("N", 0), ("NE", 45), ("E", 90), ("SE", 135),
        ("S", 180), ("SW", 225), ("W", 270), ("NW", 315)
    ]

    init(count: Int, initialAltitude: String, initialHeading: String,
         finish: @escaping ((altitude: Double?, clearAltitude: Bool, heading: Double?, clearHeading: Bool)?) -> Void) {
        self.count = count
        self.initialAltitude = initialAltitude
        self.initialHeading = initialHeading
        self.finish = finish
        _altitudeText = State(initialValue: initialAltitude)
        _headingText = State(initialValue: initialHeading)
    }

    private var parsedAltitude: Double? {
        let trimmed = altitudeText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, let v = Double(trimmed), v.isFinite else { return nil }
        return v
    }

    private var parsedHeading: Double? {
        let trimmed = headingText.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, let v = Double(trimmed), v.isFinite else { return nil }
        return v
    }

    private var hasValidChange: Bool {
        let altValid = clearAltitude || altitudeText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || parsedAltitude != nil
        let hdgValid = clearHeading || headingText.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty || parsedHeading != nil
        let anySet = clearAltitude || clearHeading || parsedAltitude != nil || parsedHeading != nil
        return altValid && hdgValid && anySet
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text("Altitude & Camera Heading").font(.title3.weight(.semibold))
            Text("Stage elevation (metres) and compass bearing (0–359°) for \(count) selected \(count == 1 ? "file" : "files").")
                .font(.caption)
                .foregroundStyle(.secondary)

            VStack(alignment: .leading, spacing: 6) {
                HStack(spacing: 10) {
                    Text("Altitude (m)").font(.caption).foregroundStyle(.secondary).frame(width: 85, alignment: .leading)
                    TextField("e.g. 125.5 or -10", text: $altitudeText)
                        .textFieldStyle(.roundedBorder)
                        .disabled(clearAltitude)
                    Toggle("Clear", isOn: $clearAltitude)
                        .toggleStyle(.checkbox)
                        .tint(accent.tint)
                }

                HStack(spacing: 10) {
                    Text("Heading (°)").font(.caption).foregroundStyle(.secondary).frame(width: 85, alignment: .leading)
                    TextField("0–359.9° (True North)", text: $headingText)
                        .textFieldStyle(.roundedBorder)
                        .disabled(clearHeading)
                    Toggle("Clear", isOn: $clearHeading)
                        .toggleStyle(.checkbox)
                        .tint(accent.tint)
                }

                HStack(spacing: 4) {
                    Spacer().frame(width: 95)
                    ForEach(compassPoints, id: \.label) { pt in
                        Button(pt.label) {
                            clearHeading = false
                            headingText = String(Int(pt.degrees))
                        }
                        .controlSize(.small)
                    }
                }
                .disabled(clearHeading)
            }

            Spacer(minLength: 4)
            HStack {
                Spacer()
                Button("Cancel") { finish(nil) }.keyboardShortcut(.cancelAction)
                Button("Stage Changes") {
                    finish((
                        clearAltitude ? nil : parsedAltitude,
                        clearAltitude,
                        clearHeading ? nil : parsedHeading,
                        clearHeading
                    ))
                }
                .buttonStyle(.borderedProminent)
                .tint(accent.tint)
                .keyboardShortcut(.defaultAction)
                .disabled(!hasValidChange)
            }
        }
        .padding(20)
        .frame(width: 470, height: 255)
    }
}

extension Library {
    func removeLocation(for urls: [URL]) {
        guard !urls.isEmpty, !busy, exif != nil else { return }
        var removedCount = 0
        for url in urls {
            let hadDraft = locationDrafts[url.path] != nil
            let hadSaved = mediaItems.first(where: { $0.id == url.path })?.pin != nil
                || locationPins.contains(where: { $0.id == url.path })
            locationDrafts[url.path] = nil
            if hadSaved {
                removedLocationPaths.insert(url.path)
                removedCount += 1
            } else if hadDraft {
                removedCount += 1
            }
        }
        message = removedCount > 0
            ? "Staged location removal for \(removedCount) \(removedCount == 1 ? "file" : "files")."
            : "Selected files have no GPS coordinates."
    }

    static func address(from placemark: CLPlacemark) -> ResolvedAddress {
        let streetAddress = [placemark.subThoroughfare, placemark.thoroughfare]
            .compactMap { $0?.trimmingCharacters(in: .whitespacesAndNewlines) }
            .filter { !$0.isEmpty }
            .joined(separator: " ")
        let sub = !streetAddress.isEmpty
            ? streetAddress
            : (placemark.subLocality ?? placemark.name ?? "")
        let city = placemark.locality ?? placemark.subAdministrativeArea ?? ""
        let state = placemark.administrativeArea ?? ""
        let country = placemark.country ?? ""
        let code = placemark.isoCountryCode ?? ""
        return ResolvedAddress(subLocation: sub, city: city, state: state, country: country, countryCode: code)
    }

    func autoReverseGeocodeCoordinate(_ coordinate: MapCoordinate, targets: [URL]) {
        let targetPaths = targets.map(\.path)
        let loc = CLLocation(latitude: coordinate.latitude, longitude: coordinate.longitude)
        Task { @MainActor in
            let geocoder = CLGeocoder()
            guard let placemarks = try? await geocoder.reverseGeocodeLocation(loc),
                  let first = placemarks.first else { return }
            let resolved = Self.address(from: first)
            guard !resolved.isEmpty else { return }
            var applied = 0
            for path in targetPaths where self.locationDrafts[path] == coordinate {
                let url = URL(fileURLWithPath: path)
                let stored = (self.mediaItems.first(where: { $0.id == path })?.tags ?? self.inspectedDocuments[path] ?? [:])
                    .mapValues { TagValueSupport.formatExifValue($0) }
                let existing = stored.merging(self.drafts[path] ?? [:]) { _, d in d }
                let edits = resolved.stagedEdits(isVideo: UnifiedDateSupport.isVideo(url), existing: existing, overwriteExisting: true)
                if !edits.isEmpty {
                    self.drafts[path, default: [:]].merge(edits) { _, u in u }
                    applied += 1
                }
            }
            if applied > 0 {
                let summary = [resolved.city, resolved.country].filter { !$0.isEmpty }.joined(separator: ", ")
                self.message = summary.isEmpty
                    ? "Location & address staged for \(applied) files."
                    : "Location & \(summary) staged for \(applied) files."
            }
        }
    }

    func reverseGeocode(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        let coords: [(URL, MapCoordinate)] = urls.compactMap { url in
            guard let coord = location(for: url.path) else { return nil }
            return (url, coord)
        }
        guard !coords.isEmpty else {
            message = "No GPS coordinates in the selected files."
            return
        }

        let overwritePrompt = NSAlert()
        overwritePrompt.messageText = "Reverse Geocode \(coords.count) \(coords.count == 1 ? "File" : "Files")"
        overwritePrompt.informativeText = "Look up City, State, Country, and Sub-location from GPS coordinates using Apple Maps."
        overwritePrompt.addButton(withTitle: "Fill Empty Fields Only")
        overwritePrompt.addButton(withTitle: "Overwrite Existing Address Tags")
        overwritePrompt.addButton(withTitle: "Cancel")
        let choice = overwritePrompt.runModal()
        guard choice == .alertFirstButtonReturn || choice == .alertSecondButtonReturn else { return }
        let overwrite = choice == .alertSecondButtonReturn

        let existingDrafts = drafts
        busy = true
        message = "Looking up addresses…"
        Task { @MainActor in
            var bucketMap = [String: MapCoordinate]()
            for (_, coord) in coords {
                let bucket = ResolvedAddress.coordinateBucket(latitude: coord.latitude, longitude: coord.longitude)
                if bucketMap[bucket] == nil { bucketMap[bucket] = coord }
            }

            var resolvedByBucket = [String: ResolvedAddress]()
            let geocoder = CLGeocoder()
            let sortedBuckets = bucketMap.keys.sorted()
            for (index, bucket) in sortedBuckets.enumerated() {
                if let coord = bucketMap[bucket] {
                    self.message = "Looking up addresses (\(index + 1) of \(sortedBuckets.count))…"
                    let loc = CLLocation(latitude: coord.latitude, longitude: coord.longitude)
                    if let placemarks = try? await geocoder.reverseGeocodeLocation(loc), let first = placemarks.first {
                        resolvedByBucket[bucket] = Self.address(from: first)
                    }
                    if index + 1 < sortedBuckets.count {
                        try? await Task.sleep(nanoseconds: 150_000_000)
                    }
                }
            }

            let metadata = await Task.detached(priority: .userInitiated) {
                self.readReviewBatch(urls, fields: [
                    "XMP-iptcCore:Location", "XMP-photoshop:City", "XMP-photoshop:State",
                    "XMP-photoshop:Country", "XMP-iptcCore:CountryCode",
                    "IPTC:Sub-location", "IPTC:City", "IPTC:Province-State",
                    "IPTC:Country-PrimaryLocationName", "IPTC:Country-PrimaryLocationCode"
                ])
            }.value

            var staged = [URL: [String: String]]()
            let reviewRows = urls.map { url -> BatchReviewRow in
                guard let coord = self.location(for: url.path) else {
                    return BatchReviewRow(url: url, details: ["No GPS coordinates."], canStage: false)
                }
                let bucket = ResolvedAddress.coordinateBucket(latitude: coord.latitude, longitude: coord.longitude)
                guard let address = resolvedByBucket[bucket], !address.isEmpty else {
                    return BatchReviewRow(url: url, details: ["Could not resolve address for \(coord.displayText)."], canStage: false)
                }
                let stored = (metadata[url.path] ?? [:]).mapValues { TagValueSupport.formatExifValue($0) }
                let merged = stored.merging(existingDrafts[url.path] ?? [:]) { _, d in d }
                let edits = address.stagedEdits(isVideo: UnifiedDateSupport.isVideo(url), existing: merged, overwriteExisting: overwrite)
                if edits.isEmpty {
                    return BatchReviewRow(url: url, details: ["Address tags already populated."], canStage: false)
                }
                staged[url] = edits
                let details = edits.keys.sorted().compactMap { key -> String? in
                    guard let val = edits[key] else { return nil }
                    let before = merged[key] ?? "Not set"
                    return "\(key)\n\(before) → \(val)"
                }
                return BatchReviewRow(url: url, details: details, canStage: true)
            }

            self.busy = false
            self.message = ""
            let selected = self.reviewBatch("Review Reverse Geocoded Addresses", rows: reviewRows)
            guard !selected.isEmpty else { return }
            var pending = self.drafts
            for url in selected {
                if let edits = staged[url] {
                    pending[url.path, default: [:]].merge(edits) { _, u in u }
                }
            }
            self.drafts = pending
            self.message = "Staged addresses for \(selected.count) of \(urls.count) files."
        }
    }

    func showResolveMissingGPS(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        let missingTargets = urls.filter { location(for: $0.path) == nil }
        guard !missingTargets.isEmpty else {
            message = "All selected files already have GPS coordinates."
            return
        }
        let anchorCandidates = mediaItems.compactMap { item -> (URL, MapCoordinate, Double?)? in
            guard let coord = location(for: item.id) else { return nil }
            let alt = (drafts[item.id]?["EXIF:GPSAltitude#"] ?? drafts[item.id]?["EXIF:GPSAltitude"])
                .flatMap { GeoLocationTools.extractLeadingNumber($0) }
                ?? GeoLocationTools.parseAltitude(from: item.tags)
            return (item.url, coord, alt)
        }
        guard !anchorCandidates.isEmpty else {
            message = "Load at least one geotagged photo or video first to resolve missing GPS."
            return
        }

        var params: (maxGapMinutes: Double, interpolate: Bool, fallbackOffset: String)?
        runGeoModalSheet(title: "Resolve Missing GPS", width: 450, height: 265) { close in
            ResolveMissingGpsSheet(targetCount: missingTargets.count, anchorCount: anchorCandidates.count) { chosen in
                params = chosen
                close()
            }
        }
        guard let params, let offsetMinutes = CaptureTimestamp.offset(params.fallbackOffset) else { return }

        let existingDrafts = drafts
        let allToRead = Array(Set(missingTargets + anchorCandidates.map(\.0)))
        busy = true
        message = "Reading capture timestamps…"
        DispatchQueue.global(qos: .userInitiated).async {
            let metadata = self.readReviewBatch(allToRead, fields: CaptureTimestamp.trackFields + [
                "ExifIFD:OffsetTimeOriginal", "ExifIFD:OffsetTimeDigitized"
            ])

            func instantFor(_ url: URL) -> Date? {
                guard let doc = metadata[url.path] else { return nil }
                let merged = doc.merging(existingDrafts[url.path] ?? [:]) { _, d in d }
                return CaptureTimestamp.instant(merged, defaultZone: offsetMinutes, correction: 0)
            }

            let anchors: [GeoAnchor] = anchorCandidates.compactMap { url, coord, alt in
                guard let time = instantFor(url) else { return nil }
                return GeoAnchor(path: url.path, name: url.lastPathComponent, time: time,
                                 latitude: coord.latitude, longitude: coord.longitude, altitude: alt)
            }
            let targets: [(path: String, time: Date?)] = missingTargets.map { ($0.path, instantFor($0)) }
            let matches = MissingLocationResolver.resolve(
                targets: targets,
                anchors: anchors,
                maxGapSeconds: params.maxGapMinutes * 60.0,
                interpolate: params.interpolate
            )

            let rows = missingTargets.map { url -> BatchReviewRow in
                if let match = matches[url.path] {
                    let altNote = match.altitude.map { String(format: "\nAltitude: %.1f m", $0) } ?? ""
                    return BatchReviewRow(url: url, details: [match.detail + altNote], canStage: true)
                }
                let reason = instantFor(url) == nil
                    ? "No usable capture timestamp."
                    : "No geotagged file within \(Int(params.maxGapMinutes)) minutes."
                return BatchReviewRow(url: url, details: [reason], canStage: false)
            }

            DispatchQueue.main.async {
                self.busy = false
                self.message = ""
                let selected = self.reviewBatch("Review Missing GPS Matches", rows: rows)
                guard !selected.isEmpty else { return }
                var pendingLoc = self.locationDrafts
                var pendingDrafts = self.drafts
                var removed = self.removedLocationPaths
                for url in selected {
                    guard let match = matches[url.path] else { continue }
                    removed.remove(url.path)
                    pendingLoc[url.path] = MapCoordinate(.init(latitude: match.latitude, longitude: match.longitude))
                    if let alt = match.altitude {
                        let altEdits = GeoLocationTools.altitudeAndHeadingEdits(
                            altitude: alt,
                            clearAltitude: false,
                            heading: nil,
                            clearHeading: false,
                            isVideo: UnifiedDateSupport.isVideo(url),
                            coordinate: (match.latitude, match.longitude)
                        )
                        pendingDrafts[url.path, default: [:]].merge(altEdits) { _, u in u }
                    }
                }
                self.removedLocationPaths = removed
                self.locationDrafts = pendingLoc
                self.drafts = pendingDrafts
                self.message = "Resolved GPS for \(selected.count) of \(missingTargets.count) files."
            }
        }
    }

    func showAltitudeAndHeading(for urls: [URL]) {
        guard !urls.isEmpty, !busy, !mediaLoading, exif != nil else { return }
        var initialAlt = ""
        var initialHdg = ""
        if urls.count == 1, let path = urls.first?.path {
            let tags = (mediaItems.first(where: { $0.id == path })?.tags ?? inspectedDocuments[path] ?? [:])
                .merging(drafts[path] ?? [:]) { _, d in d }
            if let alt = GeoLocationTools.parseAltitude(from: tags) {
                initialAlt = String(format: "%.2f", locale: Locale(identifier: "en_US_POSIX"), alt)
            }
            if let hdg = GeoLocationTools.parseHeading(from: tags) {
                initialHdg = String(format: "%.1f", locale: Locale(identifier: "en_US_POSIX"), hdg)
            }
        }

        var result: (altitude: Double?, clearAltitude: Bool, heading: Double?, clearHeading: Bool)?
        runGeoModalSheet(title: "Altitude & Heading", width: 470, height: 255) { close in
            AltitudeHeadingSheet(count: urls.count, initialAltitude: initialAlt, initialHeading: initialHdg) { chosen in
                result = chosen
                close()
            }
        }
        guard let result else { return }
        var pending = drafts
        for url in urls {
            let coord = location(for: url.path).map { ($0.latitude, $0.longitude) }
            let edits = GeoLocationTools.altitudeAndHeadingEdits(
                altitude: result.altitude,
                clearAltitude: result.clearAltitude,
                heading: result.heading,
                clearHeading: result.clearHeading,
                isVideo: UnifiedDateSupport.isVideo(url),
                coordinate: coord
            )
            pending[url.path, default: [:]].merge(edits) { _, u in u }
        }
        drafts = pending
        message = "Staged altitude/heading for \(urls.count) \(urls.count == 1 ? "file" : "files")."
    }
}

struct FavouriteLocationSheet: View {
    @ObservedObject var library: Library
    let point: MapCoordinate
    let existing: FavouriteLocation?
    @Environment(\.dismiss) private var dismiss
    @Environment(\.joongaAccent) private var accent

    @State private var name: String
    @State private var subLocation: String
    @State private var city: String
    @State private var stateName: String
    @State private var country: String
    @State private var countryCode: String
    @State private var lookingUp = false

    init(library: Library, point: MapCoordinate, existing: FavouriteLocation? = nil) {
        self.library = library
        self.point = existing?.point ?? point
        self.existing = existing
        _name = State(initialValue: existing?.name ?? "")
        _subLocation = State(initialValue: existing?.subLocation ?? "")
        _city = State(initialValue: existing?.city ?? "")
        _stateName = State(initialValue: existing?.state ?? "")
        _country = State(initialValue: existing?.country ?? "")
        _countryCode = State(initialValue: existing?.countryCode ?? "")
    }

    private var hasAnyAddress: Bool {
        ![subLocation, city, stateName, country, countryCode]
            .allSatisfy { $0.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty }
    }

    private var canSave: Bool {
        !name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty
    }

    var body: some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack {
                VStack(alignment: .leading, spacing: 2) {
                    Text(existing == nil ? "Save Favourite Location" : "Edit Favourite Location")
                        .font(.title3.weight(.semibold))
                    Text(point.text)
                        .font(.caption)
                        .foregroundStyle(.secondary)
                        .monospacedDigit()
                }
                Spacer()
                if lookingUp {
                    HStack(spacing: 6) {
                        ProgressView().controlSize(.small)
                        Text("Looking up address…")
                            .font(.caption)
                            .foregroundStyle(.secondary)
                    }
                }
            }

            Grid(alignment: .leading, horizontalSpacing: 10, verticalSpacing: 8) {
                GridRow {
                    Text("Name").font(.caption).foregroundStyle(.secondary).frame(width: 110, alignment: .trailing)
                    TextField("e.g. Home or Studio", text: $name).textFieldStyle(.roundedBorder)
                }
                GridRow {
                    Text("Street / Sub-location").font(.caption).foregroundStyle(.secondary).frame(width: 110, alignment: .trailing)
                    TextField("Door number & street", text: $subLocation).textFieldStyle(.roundedBorder)
                }
                GridRow {
                    Text("City").font(.caption).foregroundStyle(.secondary).frame(width: 110, alignment: .trailing)
                    TextField("City", text: $city).textFieldStyle(.roundedBorder)
                }
                GridRow {
                    Text("State / Region").font(.caption).foregroundStyle(.secondary).frame(width: 110, alignment: .trailing)
                    TextField("State, province, or county", text: $stateName).textFieldStyle(.roundedBorder)
                }
                GridRow {
                    Text("Country").font(.caption).foregroundStyle(.secondary).frame(width: 110, alignment: .trailing)
                    HStack(spacing: 8) {
                        TextField("Country", text: $country).textFieldStyle(.roundedBorder)
                        TextField("Code", text: $countryCode).textFieldStyle(.roundedBorder)
                            .frame(width: 64)
                            .help("ISO country code (e.g. GB, US)")
                    }
                }
            }

            Text("When saved, applying this favourite writes its address fields as well as its coordinates.")
                .font(.caption2)
                .foregroundStyle(.secondary)

            HStack {
                Button("Auto-fill Address") { lookupAddress(force: true) }
                    .disabled(lookingUp)
                Button("Clear Address") {
                    subLocation = ""
                    city = ""
                    stateName = ""
                    country = ""
                    countryCode = ""
                }
                .disabled(!hasAnyAddress)
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                Button("Save") { save() }
                    .buttonStyle(.borderedProminent)
                    .tint(accent.tint)
                    .keyboardShortcut(.defaultAction)
                    .disabled(!canSave)
            }
        }
        .padding(20)
        .frame(width: 460)
        .onAppear {
            if existing == nil && !hasAnyAddress {
                lookupAddress(force: false)
            }
        }
    }

    private func lookupAddress(force: Bool) {
        lookingUp = true
        let loc = CLLocation(latitude: point.latitude, longitude: point.longitude)
        Task { @MainActor in
            defer { lookingUp = false }
            let geocoder = CLGeocoder()
            guard let placemarks = try? await geocoder.reverseGeocodeLocation(loc),
                  let first = placemarks.first else { return }
            let resolved = Library.address(from: first)
            if force || subLocation.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { subLocation = resolved.subLocation }
            if force || city.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { city = resolved.city }
            if force || stateName.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { stateName = resolved.state }
            if force || country.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { country = resolved.country }
            if force || countryCode.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { countryCode = resolved.countryCode }
        }
    }

    private func save() {
        func trimmedOrNil(_ s: String) -> String? {
            let t = s.trimmingCharacters(in: .whitespacesAndNewlines)
            return t.isEmpty ? nil : t
        }
        let favourite = FavouriteLocation(
            id: existing?.id ?? UUID(),
            name: name.trimmingCharacters(in: .whitespacesAndNewlines),
            point: point,
            subLocation: trimmedOrNil(subLocation),
            city: trimmedOrNil(city),
            state: trimmedOrNil(stateName),
            country: trimmedOrNil(country),
            countryCode: trimmedOrNil(countryCode)?.uppercased()
        )
        library.saveFavouriteLocation(favourite, replacingID: existing?.id)
        dismiss()
    }
}
