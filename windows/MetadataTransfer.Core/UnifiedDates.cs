using System.Globalization;
using System.Text.RegularExpressions;

namespace MetadataTransfer.Core;

public sealed record FileDateState(
    string Clock,
    string EffectiveOffset,
    string BaseOffset,
    bool Dst,
    bool HasMakerNoteDst,
    bool IsVideo,
    bool HasPendingDateDraft,
    bool HasPendingZoneDraft
);

public sealed record UnifiedDateSummary(
    string Clock,
    bool ClockMixed,
    string BaseOffset,
    string EffectiveOffset,
    bool OffsetMixed,
    bool Dst,
    bool DstMixed,
    bool HasMakerNoteDst,
    bool HasVideoWithoutDate,
    bool PendingDate,
    bool PendingZone,
    bool CanEnableDst,
    string[] AllOffsets
);

public sealed record UnifiedDateZoneEditResult(
    Dictionary<string, string> Edits,
    string EffectiveOffset,
    string? ZoneOverride
);

public static partial class UnifiedDateSupport
{
    public static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mov", ".m4v", ".3gp", ".3g2", ".qt"
    };

    public static readonly string[] StandardOffsets =
    [
        "-12:00", "-11:00", "-10:00", "-09:30", "-09:00", "-08:00", "-07:00", "-06:00",
        "-05:00", "-04:00", "-03:30", "-03:00", "-02:00", "-01:00",
        "+00:00", "+01:00", "+02:00", "+03:00", "+03:30", "+04:00", "+04:30",
        "+05:00", "+05:30", "+05:45", "+06:00", "+06:30", "+07:00", "+08:00", "+08:45",
        "+09:00", "+09:30", "+10:00", "+10:30", "+11:00", "+12:00", "+12:45", "+13:00", "+14:00"
    ];

    private static readonly string[] ClockTags =
    [
        "Keys:CreationDate", "QuickTime:CreationDate",
        "ExifIFD:DateTimeOriginal", "EXIF:DateTimeOriginal", "DateTimeOriginal",
        "XMP-exif:DateTimeOriginal", "XMP-photoshop:DateCreated",
        "ExifIFD:CreateDate", "EXIF:CreateDate", "CreateDate",
        "XMP-xmp:CreateDate", "XMP-exif:CreateDate", "QuickTime:CreateDate",
        "IFD0:ModifyDate", "EXIF:ModifyDate", "ModifyDate",
        "XMP-xmp:ModifyDate", "QuickTime:ModifyDate",
        "PNG:CreateDate", "PNG:ModifyDate"
    ];

    private static readonly string[] OffsetTags =
    [
        "ExifIFD:OffsetTimeOriginal", "EXIF:OffsetTimeOriginal", "OffsetTimeOriginal",
        "ExifIFD:OffsetTimeDigitized", "EXIF:OffsetTimeDigitized", "OffsetTimeDigitized",
        "ExifIFD:OffsetTime", "EXIF:OffsetTime", "OffsetTime"
    ];

    private static readonly string[] XmpDateTags =
    [
        "XMP-exif:DateTimeOriginal", "XMP-photoshop:DateCreated",
        "XMP-xmp:CreateDate", "XMP-xmp:ModifyDate", "XMP-exif:CreateDate"
    ];

    private static readonly (string Prefixed, string Fallback)[] ExifDateFallbacks =
    [
        ("ExifIFD:DateTimeOriginal", "DateTimeOriginal"),
        ("ExifIFD:CreateDate", "CreateDate"),
        ("IFD0:ModifyDate", "ModifyDate")
    ];

    private static readonly (string Key, string OnValue, string OffValue)[] MakerNoteDstSpecs =
    [
        ("Canon:DaylightSavings", "On", "Off"),
        ("Nikon:DaylightSavings", "Yes", "No"),
        ("Pentax:HometownDST", "Yes", "No"),
        ("Pentax:DestinationDST", "Yes", "No")
    ];

    [GeneratedRegex(@"^(Z|[+-]\d{2}:\d{2})\b", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingOffsetRegex();

    [GeneratedRegex(@"^Track\d+:(TrackCreateDate|TrackModifyDate|MediaCreateDate|MediaModifyDate)$", RegexOptions.CultureInvariant)]
    private static partial Regex TrackDateKeyRegex();

    [GeneratedRegex(@"^Track(\d+)$", RegexOptions.CultureInvariant)]
    private static partial Regex TrackGroupRegex();

    public static bool IsVideo(string path) => VideoExtensions.Contains(Path.GetExtension(path));

    public static bool IsZeroTimestamp(string raw) => raw.Trim().StartsWith("0000:00:00", StringComparison.Ordinal);

    public static string? NormalizeClock(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed.Length >= 19)
        {
            var chars = trimmed.ToCharArray();
            if (chars[4] == '-' && chars[7] == '-')
            {
                chars[4] = ':';
                chars[7] = ':';
                if (chars[10] is 'T' or 't') chars[10] = ' ';
                trimmed = new string(chars);
            }
            else if (chars[10] is 'T' or 't')
            {
                chars[10] = ' ';
                trimmed = new string(chars);
            }
        }
        if (IsZeroTimestamp(trimmed)) return null;
        var stamp = CaptureTimestamp.Parse(trimmed);
        if (stamp is null || stamp.Fraction.Length > 0 || stamp.Zone.Length > 0) return null;
        return stamp.Shifted(0, "");
    }

    public static string? ExtractOffset(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0) return null;
        if (trimmed == "Z") return "+00:00";
        if (CaptureTimestamp.Offset(trimmed) is not null) return trimmed;
        var match = LeadingOffsetRegex().Match(trimmed);
        if (!match.Success) return null;
        var token = match.Groups[1].Value;
        if (token == "Z") return "+00:00";
        return CaptureTimestamp.Offset(token) is not null ? token : null;
    }

    public static string FormatOffset(int minutes)
    {
        var sign = minutes < 0 ? "-" : "+";
        var absMinutes = Math.Abs(minutes);
        return string.Create(CultureInfo.InvariantCulture, $"{sign}{absMinutes / 60:D2}:{absMinutes % 60:D2}");
    }

    public static bool CanEnableDst(string baseOffset)
    {
        if (baseOffset.Length == 0) return true;
        return CaptureTimestamp.Offset(baseOffset) is int minutes && minutes + 60 <= 14 * 60;
    }

    public static string EffectiveOffset(string baseOffset, bool dst)
    {
        if (baseOffset.Length == 0) return dst ? "+01:00" : "";
        if (CaptureTimestamp.Offset(baseOffset) is not int minutes) return baseOffset;
        var shifted = dst && minutes + 60 <= 14 * 60 ? minutes + 60 : minutes;
        return FormatOffset(shifted);
    }

    public static string ReadableGroup(string group)
    {
        var match = TrackGroupRegex().Match(group);
        return match.Success ? "Track " + match.Groups[1].Value : group;
    }

    public static bool IsTrackDateKey(string key) => TrackDateKeyRegex().IsMatch(key);

    private static Dictionary<string, string> MergeTags(
        IReadOnlyDictionary<string, string> stored,
        IReadOnlyDictionary<string, string>? draft)
    {
        var merged = new Dictionary<string, string>(stored, StringComparer.Ordinal);
        if (draft is null) return merged;
        foreach (var (key, value) in draft)
        {
            if (value.Length == 0) merged.Remove(key);
            else merged[key] = value;
        }
        return merged;
    }

    private static string? ClockPart(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0 || IsZeroTimestamp(trimmed)) return null;
        return CaptureTimestamp.Parse(trimmed)?.Shifted(0, "");
    }

    private static string? InlineZone(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0 || IsZeroTimestamp(trimmed)) return null;
        var stamp = CaptureTimestamp.Parse(trimmed);
        if (stamp is null || stamp.Zone.Length == 0) return null;
        return stamp.Zone == "Z" ? "+00:00" : stamp.Zone;
    }

    private static (bool Present, bool? Enabled) ReadMakerNoteDst(IReadOnlyDictionary<string, string> tags)
    {
        var present = false;
        foreach (var spec in MakerNoteDstSpecs)
        {
            if (!tags.TryGetValue(spec.Key, out var raw)) continue;
            var trimmed = raw.Trim();
            if (trimmed.Length == 0) continue;
            present = true;
            if (trimmed.Equals(spec.OnValue, StringComparison.OrdinalIgnoreCase) || trimmed == "1") return (true, true);
            if (trimmed.Equals(spec.OffValue, StringComparison.OrdinalIgnoreCase) || trimmed == "0") return (true, false);
        }
        return (present, null);
    }

    private static bool IsDateDraftKey(string key) => ClockTags.Contains(key) || IsTrackDateKey(key);

    private static bool IsZoneDraftKey(string key) =>
        OffsetTags.Contains(key) ||
        key is "Keys:CreationDate" or "QuickTime:CreationDate" ||
        XmpDateTags.Contains(key) ||
        MakerNoteDstSpecs.Any(spec => spec.Key == key);

    public static FileDateState ReadFileState(
        string path,
        IReadOnlyDictionary<string, string> stored,
        IReadOnlyDictionary<string, string>? draft,
        bool? dstOverride,
        string? zoneOverride)
    {
        var tags = MergeTags(stored, draft);
        var video = IsVideo(path);
        var makerDst = ReadMakerNoteDst(tags);

        var clock = "";
        var trackKeys = tags.Keys.Where(IsTrackDateKey).OrderBy(k => k, StringComparer.Ordinal);
        foreach (var key in ClockTags.Concat(trackKeys))
        {
            if (tags.TryGetValue(key, out var value) && ClockPart(value) is { } parsed)
            {
                clock = parsed;
                break;
            }
        }

        var effective = "";
        foreach (var key in new[] { "Keys:CreationDate", "QuickTime:CreationDate" })
        {
            if (tags.TryGetValue(key, out var value) && InlineZone(value) is { } zone)
            {
                effective = zone;
                break;
            }
        }
        if (effective.Length == 0)
        {
            foreach (var key in OffsetTags)
            {
                if (tags.TryGetValue(key, out var value) && ExtractOffset(value) is { } zone)
                {
                    effective = zone;
                    break;
                }
            }
        }
        if (effective.Length == 0)
        {
            foreach (var key in XmpDateTags)
            {
                if (tags.TryGetValue(key, out var value) && InlineZone(value) is { } zone)
                {
                    effective = zone;
                    break;
                }
            }
        }
        if (effective.Length == 0)
        {
            foreach (var key in new[] { "Canon:TimeZone", "Nikon:TimeZone" })
            {
                if (tags.TryGetValue(key, out var value) && ExtractOffset(value) is { } baseZone)
                {
                    effective = EffectiveOffset(baseZone, makerDst.Enabled ?? false);
                    break;
                }
            }
        }
        if (effective.Length == 0 && !string.IsNullOrEmpty(zoneOverride))
            effective = zoneOverride;

        var dst = dstOverride ?? makerDst.Enabled ?? false;
        string baseOffset;
        if (effective.Length == 0)
        {
            baseOffset = "";
            dst = false;
        }
        else if (dst && CaptureTimestamp.Offset(effective) is int mins && mins - 60 >= -12 * 60)
        {
            baseOffset = FormatOffset(mins - 60);
        }
        else
        {
            baseOffset = effective;
            if (dst && CaptureTimestamp.Offset(effective) is int low && low - 60 < -12 * 60)
                dst = false;
        }

        var hasPendingDateDraft = draft is not null && draft.Keys.Any(IsDateDraftKey);
        var hasPendingZoneDraft = (draft is not null && draft.Keys.Any(IsZoneDraftKey)) || !string.IsNullOrEmpty(zoneOverride);

        return new FileDateState(
            clock, effective, baseOffset, dst, makerDst.Present,
            video, hasPendingDateDraft, hasPendingZoneDraft);
    }

    public static UnifiedDateSummary Summarize(IReadOnlyList<FileDateState> states)
    {
        if (states.Count == 0)
            return new("", false, "", "", false, false, false, false, false, false, false, true, StandardOffsets);

        var clocks = states.Select(s => s.Clock).ToHashSet(StringComparer.Ordinal);
        var clockMixed = clocks.Count > 1;
        var clock = clockMixed ? "" : states[0].Clock;

        var baseOffsets = states.Select(s => s.BaseOffset).ToHashSet(StringComparer.Ordinal);
        var effectiveOffsets = states.Select(s => s.EffectiveOffset).ToHashSet(StringComparer.Ordinal);
        var offsetMixed = baseOffsets.Count > 1 || effectiveOffsets.Count > 1;
        var baseOffset = offsetMixed ? "" : states[0].BaseOffset;
        var effectiveOffset = offsetMixed ? "" : states[0].EffectiveOffset;

        var dstValues = states.Select(s => s.Dst).ToHashSet();
        var dstMixed = dstValues.Count > 1;
        var dst = !dstMixed && states[0].Dst;

        var custom = StandardOffsets.ToList();
        foreach (var value in baseOffsets.Where(v => v.Length > 0 && !custom.Contains(v)))
            custom.Add(value);
        custom.Sort((a, b) => (CaptureTimestamp.Offset(a) ?? 0).CompareTo(CaptureTimestamp.Offset(b) ?? 0));

        return new UnifiedDateSummary(
            clock,
            clockMixed,
            baseOffset,
            effectiveOffset,
            offsetMixed,
            dst,
            dstMixed,
            states.Any(s => s.HasMakerNoteDst),
            states.Any(s => s.IsVideo && s.Clock.Length == 0),
            states.Any(s => s.HasPendingDateDraft),
            states.Any(s => s.HasPendingZoneDraft),
            states.All(s => CanEnableDst(s.BaseOffset)),
            custom.ToArray());
    }

    private static IEnumerable<string> ExistingKeys(
        IEnumerable<string> keys,
        IReadOnlyDictionary<string, string> stored,
        IReadOnlyDictionary<string, string>? draft) =>
        keys.Where(key => stored.ContainsKey(key) || draft?.ContainsKey(key) == true);

    private static IEnumerable<string> AllTrackDateKeys(
        IReadOnlyDictionary<string, string> stored,
        IReadOnlyDictionary<string, string>? draft) =>
        stored.Keys.Concat(draft?.Keys ?? Enumerable.Empty<string>())
            .Where(IsTrackDateKey)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(k => k, StringComparer.Ordinal);

    private static string XmpWithZone(string zone, string? existingValue, string fallbackClock)
    {
        if (existingValue is not null && CaptureTimestamp.Parse(existingValue) is { } stamp)
            return stamp.Shifted(0, zone);
        return fallbackClock + zone;
    }

    public static Dictionary<string, string>? StageUnifiedDate(
        string rawClock,
        string path,
        IReadOnlyDictionary<string, string> stored,
        IReadOnlyDictionary<string, string>? currentDraft,
        bool? dstOverride,
        string? zoneOverride)
    {
        var trimmed = rawClock.Trim();
        var state = ReadFileState(path, stored, currentDraft, dstOverride, zoneOverride);
        var video = IsVideo(path);
        var updates = new Dictionary<string, string>(StringComparer.Ordinal);

        if (trimmed.Length == 0)
        {
            if (!video)
            {
                foreach (var (prefixed, fallback) in ExifDateFallbacks)
                {
                    var key = stored.ContainsKey(prefixed) || currentDraft?.ContainsKey(prefixed) == true ? prefixed : fallback;
                    updates[key] = "";
                }
                foreach (var key in ExistingKeys(XmpDateTags.Concat(["PNG:CreateDate", "PNG:ModifyDate"]), stored, currentDraft))
                    updates[key] = "";
            }
            else
            {
                foreach (var key in new[] { "Keys:CreationDate", "QuickTime:CreateDate", "QuickTime:ModifyDate" })
                    updates[key] = "";
                foreach (var key in AllTrackDateKeys(stored, currentDraft))
                    updates[key] = "";
                foreach (var key in ExistingKeys(XmpDateTags.Concat(["ExifIFD:DateTimeOriginal", "ExifIFD:CreateDate", "IFD0:ModifyDate"]), stored, currentDraft))
                    updates[key] = "";
            }
            return updates;
        }

        if (NormalizeClock(trimmed) is not { } clock) return null;
        var effective = state.EffectiveOffset;

        if (!video)
        {
            foreach (var (prefixed, fallback) in ExifDateFallbacks)
            {
                var key = stored.ContainsKey(prefixed) || currentDraft?.ContainsKey(prefixed) == true ? prefixed : fallback;
                updates[key] = clock;
            }
            foreach (var key in ExistingKeys(["PNG:CreateDate", "PNG:ModifyDate"], stored, currentDraft))
                updates[key] = clock;
            foreach (var key in ExistingKeys(XmpDateTags, stored, currentDraft))
            {
                var existing = currentDraft is not null && currentDraft.TryGetValue(key, out var d) ? d : stored.GetValueOrDefault(key);
                updates[key] = XmpWithZone(effective, existing, clock);
            }
            if (effective.Length > 0 && zoneOverride is not null)
            {
                updates["ExifIFD:OffsetTimeOriginal"] = effective;
                updates["ExifIFD:OffsetTimeDigitized"] = effective;
                updates["ExifIFD:OffsetTime"] = effective;
            }
        }
        else
        {
            var utcClock = CaptureTimestamp.Offset(effective) is int minutes && CaptureTimestamp.Parse(clock) is { } stamp
                ? stamp.Shifted(-minutes * 60, "")
                : clock;
            updates["QuickTime:CreateDate"] = utcClock;
            updates["QuickTime:ModifyDate"] = utcClock;
            foreach (var key in AllTrackDateKeys(stored, currentDraft))
                updates[key] = utcClock;
            if (effective.Length > 0)
                updates["Keys:CreationDate"] = clock + effective;
            else if (stored.ContainsKey("Keys:CreationDate") || currentDraft?.ContainsKey("Keys:CreationDate") == true)
                updates["Keys:CreationDate"] = "";
            foreach (var key in ExistingKeys(XmpDateTags, stored, currentDraft))
            {
                var existing = currentDraft is not null && currentDraft.TryGetValue(key, out var d) ? d : stored.GetValueOrDefault(key);
                updates[key] = XmpWithZone(effective, existing, clock);
            }
            foreach (var key in ExistingKeys(["ExifIFD:DateTimeOriginal", "ExifIFD:CreateDate", "IFD0:ModifyDate"], stored, currentDraft))
                updates[key] = clock;
        }

        return updates;
    }

    public static UnifiedDateZoneEditResult StageUnifiedTimeZone(
        string baseOffset,
        bool dst,
        string path,
        IReadOnlyDictionary<string, string> stored,
        IReadOnlyDictionary<string, string>? currentDraft,
        bool? dstOverride,
        string? zoneOverride)
    {
        var normalizedBase = baseOffset.Length == 0
            ? (dst ? "+00:00" : "")
            : (ExtractOffset(baseOffset) ?? baseOffset);
        var effective = EffectiveOffset(normalizedBase, dst);
        var state = ReadFileState(path, stored, currentDraft, dstOverride, zoneOverride);
        var video = IsVideo(path);
        var updates = new Dictionary<string, string>(StringComparer.Ordinal);
        string? nextZoneOverride = null;

        if (!video)
        {
            updates["ExifIFD:OffsetTimeOriginal"] = effective;
            updates["ExifIFD:OffsetTimeDigitized"] = effective;
            updates["ExifIFD:OffsetTime"] = effective;
            foreach (var key in ExistingKeys(XmpDateTags, stored, currentDraft))
            {
                var existing = currentDraft is not null && currentDraft.TryGetValue(key, out var d) ? d : stored.GetValueOrDefault(key);
                if (existing is not null && CaptureTimestamp.Parse(existing) is { } stamp)
                    updates[key] = stamp.Shifted(0, effective);
            }
            foreach (var spec in MakerNoteDstSpecs)
            {
                if (stored.ContainsKey(spec.Key))
                    updates[spec.Key] = dst && effective.Length > 0 ? spec.OnValue : spec.OffValue;
            }
        }
        else if (state.Clock.Length > 0)
        {
            var utcClock = CaptureTimestamp.Offset(effective) is int minutes && CaptureTimestamp.Parse(state.Clock) is { } stamp
                ? stamp.Shifted(-minutes * 60, "")
                : state.Clock;
            updates["QuickTime:CreateDate"] = utcClock;
            updates["QuickTime:ModifyDate"] = utcClock;
            foreach (var key in AllTrackDateKeys(stored, currentDraft))
                updates[key] = utcClock;
            if (effective.Length > 0)
                updates["Keys:CreationDate"] = state.Clock + effective;
            else if (stored.ContainsKey("Keys:CreationDate") || currentDraft?.ContainsKey("Keys:CreationDate") == true)
                updates["Keys:CreationDate"] = "";
            foreach (var key in ExistingKeys(XmpDateTags, stored, currentDraft))
            {
                var existing = currentDraft is not null && currentDraft.TryGetValue(key, out var d) ? d : stored.GetValueOrDefault(key);
                if (existing is not null && CaptureTimestamp.Parse(existing) is { } xmpStamp)
                    updates[key] = xmpStamp.Shifted(0, effective);
            }
            foreach (var key in ExistingKeys(["ExifIFD:OffsetTimeOriginal", "ExifIFD:OffsetTimeDigitized", "ExifIFD:OffsetTime"], stored, currentDraft))
                updates[key] = effective;
        }
        else
        {
            nextZoneOverride = effective.Length == 0 ? null : effective;
        }

        return new UnifiedDateZoneEditResult(updates, effective, nextZoneOverride);
    }
}
