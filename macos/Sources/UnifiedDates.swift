import SwiftUI

enum UnifiedDateSupport {
    static let videoExtensions: Set<String> = ["mp4", "mov", "m4v", "3gp", "3g2", "qt"]

    static let standardOffsets: [String] = [
        "-12:00", "-11:00", "-10:00", "-09:30", "-09:00", "-08:00", "-07:00", "-06:00",
        "-05:00", "-04:00", "-03:30", "-03:00", "-02:00", "-01:00",
        "+00:00", "+01:00", "+02:00", "+03:00", "+03:30", "+04:00", "+04:30",
        "+05:00", "+05:30", "+05:45", "+06:00", "+06:30", "+07:00", "+08:00", "+08:45",
        "+09:00", "+09:30", "+10:00", "+10:30", "+11:00", "+12:00", "+12:45", "+13:00", "+14:00"
    ]

    private static let clockTags: [String] = [
        "Keys:CreationDate", "QuickTime:CreationDate",
        "ExifIFD:DateTimeOriginal", "EXIF:DateTimeOriginal", "DateTimeOriginal",
        "XMP-exif:DateTimeOriginal", "XMP-photoshop:DateCreated",
        "ExifIFD:CreateDate", "EXIF:CreateDate", "CreateDate",
        "XMP-xmp:CreateDate", "XMP-exif:CreateDate", "QuickTime:CreateDate",
        "IFD0:ModifyDate", "EXIF:ModifyDate", "ModifyDate",
        "XMP-xmp:ModifyDate", "QuickTime:ModifyDate",
        "PNG:CreateDate", "PNG:ModifyDate"
    ]

    private static let offsetTags: [String] = [
        "ExifIFD:OffsetTimeOriginal", "EXIF:OffsetTimeOriginal", "OffsetTimeOriginal",
        "ExifIFD:OffsetTimeDigitized", "EXIF:OffsetTimeDigitized", "OffsetTimeDigitized",
        "ExifIFD:OffsetTime", "EXIF:OffsetTime", "OffsetTime"
    ]

    private static let xmpDateTags: [String] = [
        "XMP-exif:DateTimeOriginal", "XMP-photoshop:DateCreated",
        "XMP-xmp:CreateDate", "XMP-xmp:ModifyDate", "XMP-exif:CreateDate"
    ]

    private static let exifDateFallbacks: [(prefixed: String, fallback: String)] = [
        ("ExifIFD:DateTimeOriginal", "DateTimeOriginal"),
        ("ExifIFD:CreateDate", "CreateDate"),
        ("IFD0:ModifyDate", "ModifyDate")
    ]

    private static let makerNoteDSTSpecs: [(key: String, onValue: String, offValue: String)] = [
        ("Canon:DaylightSavings", "On", "Off"),
        ("Nikon:DaylightSavings", "Yes", "No"),
        ("Pentax:HometownDST", "Yes", "No"),
        ("Pentax:DestinationDST", "Yes", "No")
    ]

    private static let leadingOffsetRegex = try! NSRegularExpression(pattern: #"^(Z|[+-]\d{2}:\d{2})\b"#)
    private static let trackDateKeyRegex = try! NSRegularExpression(
        pattern: #"^Track\d+:(TrackCreateDate|TrackModifyDate|MediaCreateDate|MediaModifyDate)$"#
    )
    private static let trackGroupRegex = try! NSRegularExpression(pattern: #"^Track(\d+)$"#)

    struct FileDateState {
        let clock: String
        let effectiveOffset: String
        let baseOffset: String
        let dst: Bool
        let hasMakerNoteDST: Bool
        let isVideo: Bool
        let hasPendingDateDraft: Bool
        let hasPendingZoneDraft: Bool
    }

    struct UnifiedDateSummary {
        let clock: String
        let clockMixed: Bool
        let baseOffset: String
        let effectiveOffset: String
        let offsetMixed: Bool
        let dst: Bool
        let dstMixed: Bool
        let hasMakerNoteDST: Bool
        let hasVideoWithoutDate: Bool
        let pendingDate: Bool
        let pendingZone: Bool
        let canEnableDST: Bool
        let allOffsets: [String]
    }

    static func isVideo(_ url: URL) -> Bool {
        videoExtensions.contains(url.pathExtension.lowercased())
    }

    static func isZeroTimestamp(_ raw: String) -> Bool {
        raw.trimmingCharacters(in: .whitespacesAndNewlines).hasPrefix("0000:00:00")
    }

    static func normalizeClock(_ raw: String) -> String? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        var normalized = trimmed
        if normalized.count >= 19 {
            let chars = Array(normalized)
            if chars[4] == "-" && chars[7] == "-" {
                var mutable = chars
                mutable[4] = ":"
                mutable[7] = ":"
                if mutable[10] == "T" || mutable[10] == "t" { mutable[10] = " " }
                normalized = String(mutable)
            } else if chars[10] == "T" || chars[10] == "t" {
                var mutable = chars
                mutable[10] = " "
                normalized = String(mutable)
            }
        }
        guard !isZeroTimestamp(normalized),
              let stamp = CaptureTimestamp(normalized),
              stamp.fraction.isEmpty,
              stamp.zone.isEmpty else { return nil }
        return stamp.shifted(by: 0, zone: "")
    }

    static func extractOffset(_ raw: String) -> String? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty else { return nil }
        if trimmed == "Z" { return "+00:00" }
        if CaptureTimestamp.offset(trimmed) != nil { return trimmed }
        let range = NSRange(trimmed.startIndex..., in: trimmed)
        guard let match = leadingOffsetRegex.firstMatch(in: trimmed, range: range),
              let tokenRange = Range(match.range(at: 1), in: trimmed) else { return nil }
        let token = String(trimmed[tokenRange])
        if token == "Z" { return "+00:00" }
        return CaptureTimestamp.offset(token) != nil ? token : nil
    }

    static func formatOffset(_ minutes: Int) -> String {
        let sign = minutes < 0 ? "-" : "+"
        let absMinutes = abs(minutes)
        return String(format: "%@%02d:%02d", sign, absMinutes / 60, absMinutes % 60)
    }

    static func canEnableDST(baseOffset: String) -> Bool {
        if baseOffset.isEmpty { return true }
        guard let minutes = CaptureTimestamp.offset(baseOffset) else { return false }
        return minutes + 60 <= 14 * 60
    }

    static func effectiveOffset(baseOffset: String, dst: Bool) -> String {
        if baseOffset.isEmpty { return dst ? "+01:00" : "" }
        guard let minutes = CaptureTimestamp.offset(baseOffset) else { return baseOffset }
        let shifted = dst && minutes + 60 <= 14 * 60 ? minutes + 60 : minutes
        return formatOffset(shifted)
    }

    static func readableGroup(_ group: String) -> String {
        let range = NSRange(group.startIndex..., in: group)
        if let match = trackGroupRegex.firstMatch(in: group, range: range),
           let digits = Range(match.range(at: 1), in: group) {
            return "Track " + group[digits]
        }
        return group
    }

    static func isTrackDateKey(_ key: String) -> Bool {
        let range = NSRange(key.startIndex..., in: key)
        return trackDateKeyRegex.firstMatch(in: key, range: range) != nil
    }

    private static func mergedTags(stored: [String: Any], draft: [String: String]) -> [String: String] {
        var merged = [String: String]()
        merged.reserveCapacity(stored.count + draft.count)
        for (key, value) in stored {
            merged[key] = String(describing: value)
        }
        for (key, value) in draft {
            if value.isEmpty { merged.removeValue(forKey: key) }
            else { merged[key] = value }
        }
        return merged
    }

    private static func clockPart(from raw: String) -> String? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, !isZeroTimestamp(trimmed),
              let stamp = CaptureTimestamp(trimmed) else { return nil }
        return stamp.shifted(by: 0, zone: "")
    }

    private static func inlineZone(from raw: String) -> String? {
        let trimmed = raw.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !trimmed.isEmpty, !isZeroTimestamp(trimmed),
              let stamp = CaptureTimestamp(trimmed), !stamp.zone.isEmpty else { return nil }
        return stamp.zone == "Z" ? "+00:00" : stamp.zone
    }

    private static func makerNoteDST(from tags: [String: String]) -> (present: Bool, enabled: Bool?) {
        var present = false
        for spec in makerNoteDSTSpecs {
            guard let raw = tags[spec.key]?.trimmingCharacters(in: .whitespacesAndNewlines), !raw.isEmpty else { continue }
            present = true
            if raw.caseInsensitiveCompare(spec.onValue) == .orderedSame || raw == "1" { return (true, true) }
            if raw.caseInsensitiveCompare(spec.offValue) == .orderedSame || raw == "0" { return (true, false) }
        }
        return (present, nil)
    }

    private static func isDateDraftKey(_ key: String) -> Bool {
        clockTags.contains(key) || isTrackDateKey(key)
    }

    private static func isZoneDraftKey(_ key: String) -> Bool {
        offsetTags.contains(key) ||
        key == "Keys:CreationDate" ||
        key == "QuickTime:CreationDate" ||
        xmpDateTags.contains(key) ||
        makerNoteDSTSpecs.contains(where: { $0.key == key })
    }

    static func readFileState(
        url: URL,
        stored: [String: Any],
        draft: [String: String],
        dstOverride: Bool?,
        zoneOverride: String?
    ) -> FileDateState {
        let tags = mergedTags(stored: stored, draft: draft)
        let video = isVideo(url)
        let makerDST = makerNoteDST(from: tags)

        var clock = ""
        let trackKeys = tags.keys.filter(isTrackDateKey).sorted()
        for key in clockTags + trackKeys {
            if let value = tags[key], let parsed = clockPart(from: value) {
                clock = parsed
                break
            }
        }

        var effective = ""
        for key in ["Keys:CreationDate", "QuickTime:CreationDate"] {
            if let value = tags[key], let zone = inlineZone(from: value) {
                effective = zone
                break
            }
        }
        if effective.isEmpty {
            for key in offsetTags {
                if let value = tags[key], let zone = extractOffset(value) {
                    effective = zone
                    break
                }
            }
        }
        if effective.isEmpty {
            for key in xmpDateTags {
                if let value = tags[key], let zone = inlineZone(from: value) {
                    effective = zone
                    break
                }
            }
        }
        if effective.isEmpty {
            for key in ["Canon:TimeZone", "Nikon:TimeZone"] {
                if let value = tags[key], let base = extractOffset(value) {
                    effective = effectiveOffset(baseOffset: base, dst: makerDST.enabled ?? false)
                    break
                }
            }
        }
        if effective.isEmpty, let zoneOverride, !zoneOverride.isEmpty {
            effective = zoneOverride
        }

        var dst = dstOverride ?? makerDST.enabled ?? false
        let baseOffset: String
        if effective.isEmpty {
            baseOffset = ""
            dst = false
        } else if dst, let mins = CaptureTimestamp.offset(effective), mins - 60 >= -12 * 60 {
            baseOffset = formatOffset(mins - 60)
        } else {
            baseOffset = effective
            if dst, let mins = CaptureTimestamp.offset(effective), mins - 60 < -12 * 60 {
                dst = false
            }
        }

        let hasPendingDateDraft = draft.keys.contains(where: isDateDraftKey)
        let hasPendingZoneDraft = draft.keys.contains(where: isZoneDraftKey) || (zoneOverride?.isEmpty == false)

        return FileDateState(
            clock: clock,
            effectiveOffset: effective,
            baseOffset: baseOffset,
            dst: dst,
            hasMakerNoteDST: makerDST.present,
            isVideo: video,
            hasPendingDateDraft: hasPendingDateDraft,
            hasPendingZoneDraft: hasPendingZoneDraft
        )
    }

    static func summarize(_ states: [FileDateState]) -> UnifiedDateSummary {
        guard !states.isEmpty else {
            return UnifiedDateSummary(
                clock: "", clockMixed: false,
                baseOffset: "", effectiveOffset: "", offsetMixed: false,
                dst: false, dstMixed: false,
                hasMakerNoteDST: false, hasVideoWithoutDate: false,
                pendingDate: false, pendingZone: false,
                canEnableDST: true, allOffsets: standardOffsets
            )
        }
        let clocks = Set(states.map(\.clock))
        let clockMixed = clocks.count > 1
        let clock = clockMixed ? "" : (states.first?.clock ?? "")

        let baseOffsets = Set(states.map(\.baseOffset))
        let effectiveOffsets = Set(states.map(\.effectiveOffset))
        let offsetMixed = baseOffsets.count > 1 || effectiveOffsets.count > 1
        let baseOffset = offsetMixed ? "" : (states.first?.baseOffset ?? "")
        let effectiveOffset = offsetMixed ? "" : (states.first?.effectiveOffset ?? "")

        let dstValues = Set(states.map(\.dst))
        let dstMixed = dstValues.count > 1
        let dst = dstMixed ? false : (states.first?.dst ?? false)

        var custom = standardOffsets
        for value in baseOffsets where !value.isEmpty && !custom.contains(value) {
            custom.append(value)
        }
        custom.sort {
            (CaptureTimestamp.offset($0) ?? 0) < (CaptureTimestamp.offset($1) ?? 0)
        }

        return UnifiedDateSummary(
            clock: clock,
            clockMixed: clockMixed,
            baseOffset: baseOffset,
            effectiveOffset: effectiveOffset,
            offsetMixed: offsetMixed,
            dst: dst,
            dstMixed: dstMixed,
            hasMakerNoteDST: states.contains(where: \.hasMakerNoteDST),
            hasVideoWithoutDate: states.contains(where: { $0.isVideo && $0.clock.isEmpty }),
            pendingDate: states.contains(where: \.hasPendingDateDraft),
            pendingZone: states.contains(where: \.hasPendingZoneDraft),
            canEnableDST: states.allSatisfy { canEnableDST(baseOffset: $0.baseOffset) },
            allOffsets: custom
        )
    }

    private static func existingKeys(_ keys: [String], stored: [String: Any], draft: [String: String]) -> [String] {
        keys.filter { stored[$0] != nil || draft[$0] != nil }
    }

    private static func allTrackDateKeys(stored: [String: Any], draft: [String: String]) -> [String] {
        Set(stored.keys).union(draft.keys).filter(isTrackDateKey).sorted()
    }

    private static func xmpWithZone(_ zone: String, existingValue: String?, fallbackClock: String) -> String {
        if let existingValue, let stamp = CaptureTimestamp(existingValue) {
            return stamp.shifted(by: 0, zone: zone)
        }
        return fallbackClock + zone
    }

    static func stageUnifiedDate(
        _ rawClock: String,
        for url: URL,
        stored: [String: Any],
        currentDraft: [String: String],
        dstOverride: Bool?,
        zoneOverride: String?
    ) -> [String: String]? {
        let trimmed = rawClock.trimmingCharacters(in: .whitespacesAndNewlines)
        let state = readFileState(
            url: url,
            stored: stored,
            draft: currentDraft,
            dstOverride: dstOverride,
            zoneOverride: zoneOverride
        )
        let video = isVideo(url)
        var updates = [String: String]()

        if trimmed.isEmpty {
            if !video {
                for pair in exifDateFallbacks {
                    let key = stored[pair.prefixed] != nil || currentDraft[pair.prefixed] != nil ? pair.prefixed : pair.fallback
                    updates[key] = ""
                }
                for key in existingKeys(xmpDateTags + ["PNG:CreateDate", "PNG:ModifyDate"], stored: stored, draft: currentDraft) {
                    updates[key] = ""
                }
            } else {
                for key in ["Keys:CreationDate", "QuickTime:CreateDate", "QuickTime:ModifyDate"] {
                    updates[key] = ""
                }
                for key in allTrackDateKeys(stored: stored, draft: currentDraft) {
                    updates[key] = ""
                }
                for key in existingKeys(xmpDateTags + ["ExifIFD:DateTimeOriginal", "ExifIFD:CreateDate", "IFD0:ModifyDate"],
                                        stored: stored, draft: currentDraft) {
                    updates[key] = ""
                }
            }
            return updates
        }

        guard let clock = normalizeClock(trimmed) else { return nil }
        let effective = state.effectiveOffset

        if !video {
            for pair in exifDateFallbacks {
                let key = stored[pair.prefixed] != nil || currentDraft[pair.prefixed] != nil ? pair.prefixed : pair.fallback
                updates[key] = clock
            }
            for key in existingKeys(["PNG:CreateDate", "PNG:ModifyDate"], stored: stored, draft: currentDraft) {
                updates[key] = clock
            }
            for key in existingKeys(xmpDateTags, stored: stored, draft: currentDraft) {
                let existing = currentDraft[key] ?? stored[key].map { String(describing: $0) }
                updates[key] = xmpWithZone(effective, existingValue: existing, fallbackClock: clock)
            }
            if !effective.isEmpty && zoneOverride != nil {
                updates["ExifIFD:OffsetTimeOriginal"] = effective
                updates["ExifIFD:OffsetTimeDigitized"] = effective
                updates["ExifIFD:OffsetTime"] = effective
            }
        } else {
            let utcClock: String
            if let minutes = CaptureTimestamp.offset(effective), let stamp = CaptureTimestamp(clock) {
                utcClock = stamp.shifted(by: -minutes * 60, zone: "")
            } else {
                utcClock = clock
            }
            updates["QuickTime:CreateDate"] = utcClock
            updates["QuickTime:ModifyDate"] = utcClock
            for key in allTrackDateKeys(stored: stored, draft: currentDraft) {
                updates[key] = utcClock
            }
            if !effective.isEmpty {
                updates["Keys:CreationDate"] = clock + effective
            } else if stored["Keys:CreationDate"] != nil || currentDraft["Keys:CreationDate"] != nil {
                updates["Keys:CreationDate"] = ""
            }
            for key in existingKeys(xmpDateTags, stored: stored, draft: currentDraft) {
                let existing = currentDraft[key] ?? stored[key].map { String(describing: $0) }
                updates[key] = xmpWithZone(effective, existingValue: existing, fallbackClock: clock)
            }
            for key in existingKeys(["ExifIFD:DateTimeOriginal", "ExifIFD:CreateDate", "IFD0:ModifyDate"],
                                    stored: stored, draft: currentDraft) {
                updates[key] = clock
            }
        }

        return updates
    }

    static func stageUnifiedTimeZone(
        baseOffset: String,
        dst: Bool,
        for url: URL,
        stored: [String: Any],
        currentDraft: [String: String],
        dstOverride: Bool?,
        zoneOverride: String?
    ) -> (edits: [String: String], effectiveOffset: String, zoneOverride: String?) {
        let normalizedBase: String
        if baseOffset.isEmpty {
            normalizedBase = dst ? "+00:00" : ""
        } else {
            normalizedBase = extractOffset(baseOffset) ?? baseOffset
        }
        let effective = effectiveOffset(baseOffset: normalizedBase, dst: dst)
        let state = readFileState(
            url: url,
            stored: stored,
            draft: currentDraft,
            dstOverride: dstOverride,
            zoneOverride: zoneOverride
        )
        let video = isVideo(url)
        var updates = [String: String]()
        var nextZoneOverride: String? = nil

        if !video {
            updates["ExifIFD:OffsetTimeOriginal"] = effective
            updates["ExifIFD:OffsetTimeDigitized"] = effective
            updates["ExifIFD:OffsetTime"] = effective
            for key in existingKeys(xmpDateTags, stored: stored, draft: currentDraft) {
                let existing = currentDraft[key] ?? stored[key].map { String(describing: $0) }
                if let existing, let stamp = CaptureTimestamp(existing) {
                    updates[key] = stamp.shifted(by: 0, zone: effective)
                }
            }
            for spec in makerNoteDSTSpecs where stored[spec.key] != nil {
                updates[spec.key] = (dst && !effective.isEmpty) ? spec.onValue : spec.offValue
            }
        } else {
            if !state.clock.isEmpty {
                let utcClock: String
                if let minutes = CaptureTimestamp.offset(effective), let stamp = CaptureTimestamp(state.clock) {
                    utcClock = stamp.shifted(by: -minutes * 60, zone: "")
                } else {
                    utcClock = state.clock
                }
                updates["QuickTime:CreateDate"] = utcClock
                updates["QuickTime:ModifyDate"] = utcClock
                for key in allTrackDateKeys(stored: stored, draft: currentDraft) {
                    updates[key] = utcClock
                }
                if !effective.isEmpty {
                    updates["Keys:CreationDate"] = state.clock + effective
                } else if stored["Keys:CreationDate"] != nil || currentDraft["Keys:CreationDate"] != nil {
                    updates["Keys:CreationDate"] = ""
                }
                for key in existingKeys(xmpDateTags, stored: stored, draft: currentDraft) {
                    let existing = currentDraft[key] ?? stored[key].map { String(describing: $0) }
                    if let existing, let stamp = CaptureTimestamp(existing) {
                        updates[key] = stamp.shifted(by: 0, zone: effective)
                    }
                }
                for key in existingKeys(["ExifIFD:OffsetTimeOriginal", "ExifIFD:OffsetTimeDigitized", "ExifIFD:OffsetTime"],
                                        stored: stored, draft: currentDraft) {
                    updates[key] = effective
                }
            } else {
                nextZoneOverride = effective.isEmpty ? nil : effective
            }
        }

        return (updates, effective, nextZoneOverride)
    }
}

extension Library {
    func unifiedDateSummary(for urls: [URL], preferOriginal: Bool? = nil) -> UnifiedDateSupport.UnifiedDateSummary {
        let states = urls.map { url in
            UnifiedDateSupport.readFileState(
                url: url,
                stored: inspectedDocuments[url.path] ?? [:],
                draft: drafts[url.path] ?? [:],
                dstOverride: dateDSTPreferences[url.path],
                zoneOverride: pendingZoneOverrides[url.path]
            )
        }
        return UnifiedDateSupport.summarize(states)
    }

    @discardableResult
    func stageUnifiedDate(_ rawClock: String) -> Bool {
        guard !busy, exif != nil, !editingTargets.isEmpty else { return false }
        var staged = [URL: [String: String]]()
        for url in editingTargets {
            guard let edits = UnifiedDateSupport.stageUnifiedDate(
                rawClock,
                for: url,
                stored: inspectedDocuments[url.path] ?? [:],
                currentDraft: drafts[url.path] ?? [:],
                dstOverride: dateDSTPreferences[url.path],
                zoneOverride: pendingZoneOverrides[url.path]
            ) else { return false }
            staged[url] = edits
        }
        var nextDrafts = drafts
        for (url, edits) in staged {
            nextDrafts[url.path, default: [:]].merge(edits) { _, updated in updated }
            pendingZoneOverrides[url.path] = nil
        }
        drafts = nextDrafts
        return true
    }

    func stageUnifiedTimeZone(baseOffset: String, dst: Bool) {
        guard !busy, exif != nil, !editingTargets.isEmpty else { return }
        var nextDrafts = drafts
        let effectiveDST = baseOffset.isEmpty && !dst ? false : dst
        for url in editingTargets {
            let result = UnifiedDateSupport.stageUnifiedTimeZone(
                baseOffset: baseOffset,
                dst: effectiveDST,
                for: url,
                stored: inspectedDocuments[url.path] ?? [:],
                currentDraft: nextDrafts[url.path] ?? [:],
                dstOverride: dateDSTPreferences[url.path],
                zoneOverride: pendingZoneOverrides[url.path]
            )
            dateDSTPreferences[url.path] = result.effectiveOffset.isEmpty ? false : effectiveDST
            pendingZoneOverrides[url.path] = result.zoneOverride
            if !result.edits.isEmpty {
                nextDrafts[url.path, default: [:]].merge(result.edits) { _, updated in updated }
            }
        }
        drafts = nextDrafts
    }
}

struct UnifiedDatesSection: View {
    @ObservedObject var library: Library
    @Binding var showAdvanced: Bool
    let searchActive: Bool
    let advancedCount: Int
    @Environment(\.joongaAccent) private var accent
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private var summary: UnifiedDateSupport.UnifiedDateSummary {
        library.unifiedDateSummary(for: library.editing ? library.editingTargets : library.selectedTargets)
    }

    private var referenceSummary: UnifiedDateSupport.UnifiedDateSummary? {
        guard library.mode == .transfer, library.selectedTargets.count < 2,
              let pair = library.selected, let original = pair.original else { return nil }
        let preferOrig = library.editing ? library.editOriginal : library.activeOriginals
        let target = preferOrig ? pair.exported : original
        return library.unifiedDateSummary(for: [target])
    }

    private var syncToken: String {
        let targets = (library.editing ? library.editingTargets : library.selectedTargets).map(\.path).joined(separator: "|")
        return "\(targets)#\(library.pendingVersion)#\(library.mediaItemsVersion)#\(library.editing)#\(library.editOriginal)"
    }

    private var resetToken: String {
        let targets = (library.editing ? library.editingTargets : library.selectedTargets).map(\.path).joined(separator: "|")
        return "\(targets)#\(library.dateResetVersion)#\(library.mediaItemsVersion)#\(library.editing)#\(library.editOriginal)"
    }

    private var isAdvancedOpen: Bool { showAdvanced || searchActive }

    var body: some View {
        let current = summary
        VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .top, spacing: 12) {
                Button {
                    guard !searchActive, advancedCount > 0 else { return }
                    withAnimation(reduceMotion ? nil : .easeInOut(duration: 0.16)) {
                        showAdvanced.toggle()
                    }
                } label: {
                    HStack(spacing: 5) {
                        if advancedCount > 0 {
                            Image(systemName: "chevron.right")
                                .font(.system(size: 8.5, weight: .semibold))
                                .foregroundStyle(.secondary)
                                .rotationEffect(.degrees(isAdvancedOpen ? 90 : 0))
                                .frame(width: 9)
                        }
                        Text("Date & Time")
                            .font(.system(size: 11))
                            .foregroundStyle(.secondary)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .help(advancedCount > 0 ? "Show or hide \(advancedCount) individual date tags" : "Unified capture date and time")

                VStack(alignment: .trailing, spacing: 4) {
                    if library.editing {
                        UnifiedDateClockField(
                            summary: current,
                            syncToken: syncToken,
                            resetToken: resetToken,
                            accent: accent,
                            disabled: library.busy || library.exif == nil || library.editingTargets.isEmpty,
                            onCommitValid: { value in library.stageUnifiedDate(value) }
                        )
                    } else if current.clockMixed {
                        MetadataStatusLabel(title: "Multiple values", symbol: "circle.lefthalf.filled")
                    } else {
                        Text(current.clock.isEmpty ? "Not set" : current.clock)
                            .fontWeight(.medium)
                            .foregroundStyle(current.clock.isEmpty ? Color.secondary : Color.primary)
                        if let reference = referenceSummary,
                           reference.clock != current.clock || reference.effectiveOffset != current.effectiveOffset {
                            let labelPrefix = library.activeOriginals ? "Export: " : "Original: "
                            let refText = reference.clock.isEmpty ? "Not set" : (reference.clock + reference.effectiveOffset)
                            Text(labelPrefix + refText)
                                .font(.system(size: 10))
                                .foregroundStyle(.secondary)
                        }
                    }
                }
                .font(.system(size: 11))
                .multilineTextAlignment(.trailing)
                .frame(maxWidth: .infinity, alignment: .trailing)
            }
            .padding(.vertical, 7)

            Divider().opacity(0.5)

            HStack(alignment: .top, spacing: 12) {
                Text("Time Zone")
                    .font(.system(size: 11))
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.top, 3)

                VStack(alignment: .trailing, spacing: 4) {
                    if library.editing {
                        Picker("Time Zone", selection: Binding(
                            get: { current.offsetMixed ? "__mixed__" : current.baseOffset },
                            set: { picked in
                                guard picked != "__mixed__" else { return }
                                library.stageUnifiedTimeZone(baseOffset: picked, dst: picked.isEmpty ? false : current.dst)
                            }
                        )) {
                            if current.offsetMixed {
                                Text("Multiple values").tag("__mixed__")
                            }
                            Text("Not set").tag("")
                            ForEach(current.allOffsets, id: \.self) { offset in
                                Text("UTC" + offset).tag(offset)
                            }
                        }
                        .labelsHidden()
                        .pickerStyle(.menu)
                        .controlSize(.small)
                        .tint(accent.tint)
                        .disabled(library.busy || library.exif == nil || library.editingTargets.isEmpty)
                        .help("Sets the camera UTC offset without changing the displayed clock time.")

                        if current.offsetMixed {
                            MetadataStatusLabel(title: "Multiple values", symbol: "circle.lefthalf.filled")
                                .font(.system(size: 9))
                        } else if current.hasVideoWithoutDate && !current.effectiveOffset.isEmpty {
                            Text("Enter Date & Time to save to video")
                                .font(.system(size: 9))
                                .foregroundStyle(.orange)
                        } else if current.dst && !current.effectiveOffset.isEmpty {
                            Text("Writes \(current.effectiveOffset) (with DST)")
                                .font(.system(size: 9))
                                .foregroundStyle(.secondary)
                        } else if current.pendingZone {
                            Text("Unsaved")
                                .font(.system(size: 9))
                                .foregroundStyle(.secondary)
                        }
                    } else if current.offsetMixed {
                        MetadataStatusLabel(title: "Multiple values", symbol: "circle.lefthalf.filled")
                    } else {
                        Text(current.effectiveOffset.isEmpty ? "Not set" : "UTC" + current.effectiveOffset)
                            .fontWeight(.medium)
                            .foregroundStyle(current.effectiveOffset.isEmpty ? Color.secondary : Color.primary)
                    }
                }
                .font(.system(size: 11))
                .multilineTextAlignment(.trailing)
                .frame(maxWidth: .infinity, alignment: .trailing)
            }
            .padding(.vertical, 7)

            Divider().opacity(0.5)

            HStack(alignment: .center, spacing: 12) {
                VStack(alignment: .leading, spacing: 1) {
                    Text("Daylight Saving")
                        .font(.system(size: 11))
                        .foregroundStyle(.secondary)
                    if !current.dstMixed && current.dst && !current.effectiveOffset.isEmpty {
                        Text("+1h · \(current.effectiveOffset)")
                            .font(.system(size: 9.5))
                            .foregroundStyle(.tertiary)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)

                VStack(alignment: .trailing, spacing: 3) {
                    if library.editing {
                        HStack(spacing: 6) {
                            Text("+1h")
                                .font(.system(size: 10.5))
                                .foregroundStyle(.secondary)
                            Toggle("Daylight Saving", isOn: Binding(
                                get: { current.dst },
                                set: { enabled in
                                    let base = current.offsetMixed ? "+00:00" : current.baseOffset
                                    library.stageUnifiedTimeZone(baseOffset: base, dst: enabled)
                                }
                            ))
                            .labelsHidden()
                            .toggleStyle(.switch)
                            .controlSize(.small)
                            .tint(accent.tint)
                            .disabled(library.busy || library.exif == nil || library.editingTargets.isEmpty || !current.canEnableDST)
                            .help("Adds +1:00 to the UTC offset and updates camera MakerNote DST tags if present.")
                        }
                        if current.dstMixed {
                            MetadataStatusLabel(title: "Multiple values", symbol: "circle.lefthalf.filled")
                                .font(.system(size: 9))
                        }
                    } else if current.dstMixed {
                        MetadataStatusLabel(title: "Multiple values", symbol: "circle.lefthalf.filled")
                    } else {
                        Text(current.dst ? "On (+1h)" : "Off")
                            .fontWeight(.medium)
                            .foregroundStyle(current.dst ? Color.primary : Color.secondary)
                    }
                }
                .font(.system(size: 11))
                .frame(maxWidth: .infinity, alignment: .trailing)
            }
            .padding(.vertical, 7)

            Divider().opacity(0.5)

            if isAdvancedOpen && advancedCount > 0 {
                HStack {
                    Text("Advanced Options")
                        .font(.system(size: 10, weight: .semibold))
                        .foregroundStyle(.tertiary)
                        .textCase(.uppercase)
                    Spacer()
                    Text("\(advancedCount)")
                        .font(.system(size: 10))
                        .foregroundStyle(.tertiary)
                }
                .padding(.top, 10)
                .padding(.bottom, 4)
                Divider().opacity(0.5)
            }
        }
    }
}

private struct UnifiedDateClockField: View {
    let summary: UnifiedDateSupport.UnifiedDateSummary
    let syncToken: String
    let resetToken: String
    let accent: MacAccent
    let disabled: Bool
    let onCommitValid: (String) -> Void

    @State private var text = ""
    @State private var invalidFormat = false
    @FocusState private var focused: Bool

    private func syncFromSummary() {
        text = summary.clockMixed ? "" : summary.clock
        invalidFormat = false
    }

    private func handleChange(_ next: String) {
        let trimmed = next.trimmingCharacters(in: .whitespacesAndNewlines)
        if trimmed.isEmpty {
            invalidFormat = false
            if !summary.clock.isEmpty || summary.clockMixed || summary.pendingDate {
                onCommitValid("")
            }
            return
        }
        if let normalized = UnifiedDateSupport.normalizeClock(trimmed) {
            invalidFormat = false
            if normalized != summary.clock || summary.clockMixed {
                onCommitValid(normalized)
            }
        } else {
            invalidFormat = true
        }
    }

    var body: some View {
        VStack(alignment: .trailing, spacing: 4) {
            TextField(summary.clockMixed ? "Multiple values" : "YYYY:MM:DD HH:MM:SS", text: $text)
                .textFieldStyle(.roundedBorder)
                .multilineTextAlignment(.leading)
                .font(.system(size: 11))
                .foregroundStyle(.primary)
                .focused($focused)
                .overlay(RoundedRectangle(cornerRadius: 5).strokeBorder(
                    invalidFormat ? Color.orange.opacity(0.75) :
                    summary.pendingDate ? accent.tint.opacity(0.65) :
                    summary.clockMixed ? Color.orange.opacity(0.45) : .clear
                ))
                .disabled(disabled)
                .accessibilityLabel("Edit Date & Time")
                .help("Applies to all capture, creation, and modification date tags when you choose Save Changes.")
                .onAppear { syncFromSummary() }
                .onChange(of: resetToken) { _ in
                    syncFromSummary()
                }
                .onChange(of: syncToken) { _ in
                    if !focused { syncFromSummary() }
                }
                .onChange(of: text) { next in
                    handleChange(next)
                }
                .onSubmit {
                    if let normalized = UnifiedDateSupport.normalizeClock(text) {
                        text = normalized
                        invalidFormat = false
                    }
                }
                .onChange(of: focused) { isFocused in
                    if !isFocused {
                        if let normalized = UnifiedDateSupport.normalizeClock(text) {
                            text = normalized
                            invalidFormat = false
                        } else if text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty {
                            syncFromSummary()
                        }
                    }
                }

            if invalidFormat {
                Text("Use YYYY:MM:DD HH:MM:SS")
                    .font(.system(size: 9))
                    .foregroundStyle(.orange)
            } else if summary.pendingDate {
                Text("Unsaved")
                    .font(.system(size: 9))
                    .foregroundStyle(.secondary)
            }
        }
    }
}
