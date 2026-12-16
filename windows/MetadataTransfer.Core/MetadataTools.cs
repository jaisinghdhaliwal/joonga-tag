using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MetadataTransfer.Core;

public static class TagValueSupport
{
    private static readonly HashSet<string> KeywordNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "keywords", "subject", "supplementalcategories", "hierarchicalsubject"
    };

    private static readonly HashSet<string> MultilineNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "description", "imagedescription", "caption-abstract", "usercomment", "comment",
        "longdescription", "synopsis", "lyrics", "headline", "instructions", "credit"
    };

    private static readonly HashSet<string> RatingNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "rating", "ratingpercent"
    };

    private static readonly HashSet<string> LabelNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "label"
    };

    public static readonly string[] StandardLabels = ["", "Red", "Yellow", "Green", "Blue", "Purple"];

    public static string TagName(string tag)
    {
        var index = tag.LastIndexOf(':');
        return index >= 0 ? tag[(index + 1)..] : tag;
    }

    public static string FormatExifValue(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString() ?? "",
            JsonValueKind.Array => string.Join(", ", element.EnumerateArray()
                .Select(FormatExifValue)
                .Select(v => v.Trim())
                .Where(v => v.Length > 0)),
            JsonValueKind.Null or JsonValueKind.Undefined => "",
            _ => element.ToString()
        };
    }

    public static bool IsKeywordTag(string tag) => KeywordNames.Contains(TagName(tag));
    public static bool IsMultilineTag(string tag) => MultilineNames.Contains(TagName(tag));
    public static bool IsRatingTag(string tag) => RatingNames.Contains(TagName(tag));
    public static bool IsLabelTag(string tag) => LabelNames.Contains(TagName(tag));

    public static string[] ParseKeywords(string text)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var part in text.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = part.Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
                result.Add(trimmed);
        }
        return result.ToArray();
    }

    public static string JoinKeywords(IEnumerable<string> items)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var result = new List<string>();
        foreach (var item in items)
        {
            var trimmed = item.Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
                result.Add(trimmed);
        }
        return string.Join(", ", result);
    }

    public static string[] MergeKeywordDelta(IEnumerable<string> existing, IEnumerable<string> add, IEnumerable<string> remove)
    {
        var removeSet = remove.Select(x => x.Trim()).Where(x => x.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kept = existing.Where(x => !removeSet.Contains(x.Trim())).Concat(add);
        return ParseKeywords(JoinKeywords(kept));
    }

    public static string[]? EnumOptions(string tag) => TagName(tag).ToLowerInvariant() switch
    {
        "orientation" => [
            "Horizontal (normal)", "Mirror horizontal", "Rotate 180", "Mirror vertical",
            "Mirror horizontal and rotate 270 CW", "Rotate 90 CW",
            "Mirror horizontal and rotate 90 CW", "Rotate 270 CW"
        ],
        "whitebalance" => ["Auto", "Manual"],
        "meteringmode" => ["Average", "Center-weighted average", "Spot", "Multi-spot", "Multi-segment", "Partial", "Other"],
        "exposureprogram" => [
            "Manual", "Program AE", "Aperture-priority AE", "Shutter speed priority AE",
            "Creative (Slow speed)", "Action (High speed)", "Portrait", "Landscape"
        ],
        "colorspace" => ["sRGB", "Uncalibrated"],
        "flash" => ["No Flash", "Fired", "Auto, Did not fire", "Auto, Fired", "Off, Did not fire", "On, Fired"],
        _ => null
    };

    public static string[] ExpandWriteOperations(IEnumerable<string> operations)
    {
        var expanded = new List<string>();
        foreach (var operation in operations)
        {
            if (!operation.StartsWith('-') || operation.Contains('<') || operation.Contains('>'))
            {
                expanded.Add(operation);
                continue;
            }
            var eq = operation.IndexOf('=');
            if (eq <= 1)
            {
                expanded.Add(operation);
                continue;
            }
            var tagPart = operation[1..eq];
            var cleanTag = tagPart.EndsWith('#') || tagPart.EndsWith('+') || tagPart.EndsWith('-')
                ? tagPart[..^1] : tagPart;
            var value = operation[(eq + 1)..];
            if (IsKeywordTag(cleanTag) && !tagPart.EndsWith('+') && !tagPart.EndsWith('-'))
            {
                var items = ParseKeywords(value);
                expanded.Add($"-{cleanTag}=");
                foreach (var item in items)
                    expanded.Add($"-{cleanTag}={item}");
            }
            else
            {
                expanded.Add(operation);
            }
        }
        return expanded.ToArray();
    }
}

public sealed record TagDefinition(string Tag, string Label, string Category, string Detail);

public sealed record TagProfile(string Id, string Name, string[] Tags, bool IsBuiltIn = false)
{
    public const string AllId = "all";
    public const string PhotographyId = "photography";
    public const string VideoId = "video";
    public const string AudioId = "audio";
    public const string EditorialId = "editorial";
    public const string MinimalId = "minimal";

    public static readonly TagProfile[] BuiltIn =
    [
        new(AllId, "All metadata", [], true),
        new(PhotographyId, "Photography essentials", [
            "Make", "Model", "LensMake", "LensModel", "LensInfo",
            "FNumber", "ExposureTime", "ISO", "FocalLength", "ExposureCompensation", "WhiteBalance", "Flash", "Orientation",
            "DateTimeOriginal", "CreateDate", "ModifyDate", "OffsetTimeOriginal",
            "GPSLatitude", "GPSLongitude", "GPSAltitude", "City", "State", "Country", "Location", "Sub-location",
            "Rating", "Label", "Title", "Description", "Keywords", "Subject", "Artist", "Copyright"
        ], true),
        new(VideoId, "Video & QuickTime", [
            "FileType", "FileSize", "Duration", "ImageSize", "Rotation",
            "Make", "Model", "CreationDate", "CreateDate", "ModifyDate",
            "Title", "Description", "Comment", "Genre", "Artist", "Album", "Rating", "Label",
            "GPSCoordinates", "GPSLatitude", "GPSLongitude",
            "VideoFrameRate", "CompressorName", "AvgBitrate", "AudioChannels", "AudioSampleRate", "ColorPrimaries", "TransferCharacteristics"
        ], true),
        new(AudioId, "Audio & music", [
            "FileType", "FileSize", "Duration", "AudioSampleRate", "AudioChannels", "AudioBitrate", "AvgBitrate", "SampleRate", "ChannelMode",
            "Title", "Artist", "AlbumArtist", "Album", "Composer", "Genre", "Track", "TrackNumber", "DiskNumber", "DiscNumber",
            "Year", "CreateDate", "DateTimeOriginal", "BPM", "Lyrics", "Comment", "Copyright", "Rating"
        ], true),
        new(EditorialId, "Editorial (IPTC & XMP)", [
            "Title", "Headline", "Description", "Caption-Abstract", "Keywords", "Subject",
            "Rating", "Label", "Artist", "Creator", "By-line", "Copyright", "Rights", "Credit", "Source", "Instructions",
            "City", "State", "Province-State", "Country", "Country-PrimaryLocationName", "CountryCode", "Location", "Sub-location",
            "DateTimeOriginal", "DateCreated", "CreateDate"
        ], true),
        new(MinimalId, "Minimal", [
            "DateTimeOriginal", "CreationDate", "CreateDate",
            "GPSLatitude", "GPSLongitude", "GPSCoordinates", "Rating", "Label", "Title", "Keywords"
        ], true)
    ];

    public bool Allows(string tag, string name, string category, IReadOnlySet<string> pinned)
    {
        if (Id == AllId) return true;
        if (pinned.Contains(tag)) return true;
        if (Id == MinimalId && category is "Dates & Times" or "Location") return true;
        return Tags.Any(item =>
            item.Equals(tag, StringComparison.OrdinalIgnoreCase) ||
            item.Equals(name, StringComparison.OrdinalIgnoreCase) ||
            tag.EndsWith(":" + item, StringComparison.OrdinalIgnoreCase));
    }
}

public static class TagCatalog
{
    public static readonly TagDefinition[] Entries =
    [
        new("XMP-dc:Title", "Title", "Descriptive", "Short title or headline"),
        new("XMP-dc:Description", "Description", "Descriptive", "Multi-line caption or description"),
        new("XMP-dc:Subject", "Keywords (XMP Subject)", "Descriptive", "Comma-separated XMP keywords"),
        new("IPTC:Keywords", "Keywords (IPTC)", "Descriptive", "Legacy IPTC keyword list"),
        new("XMP-xmp:Rating", "Rating", "Descriptive", "Star rating from 1 to 5"),
        new("XMP-xmp:Label", "Label", "Descriptive", "Colour label (Red, Yellow, Green, Blue, Purple)"),
        new("EXIF:Artist", "Artist", "Descriptive", "Creator / photographer name"),
        new("XMP-dc:Creator", "Creator (XMP)", "Descriptive", "XMP creator / author"),
        new("EXIF:Copyright", "Copyright", "Descriptive", "EXIF copyright notice"),
        new("XMP-dc:Rights", "Rights (XMP)", "Descriptive", "XMP rights statement"),
        new("EXIF:ImageDescription", "Image Description", "Descriptive", "EXIF caption text"),
        new("EXIF:UserComment", "User Comment", "Descriptive", "EXIF user note"),
        new("IPTC:Caption-Abstract", "Caption / Abstract (IPTC)", "Descriptive", "IPTC description"),
        new("XMP-photoshop:Headline", "Headline", "Descriptive", "Publishable synopsis"),
        new("XMP-photoshop:Credit", "Credit", "Descriptive", "Provider / credit line"),
        new("XMP-photoshop:Source", "Source", "Descriptive", "Original owner / agency"),
        new("XMP-photoshop:Instructions", "Instructions", "Descriptive", "Usage or editorial instructions"),
        new("IPTC:By-line", "By-line (IPTC)", "Descriptive", "IPTC creator name"),
        new("IPTC:CopyrightNotice", "Copyright Notice (IPTC)", "Descriptive", "IPTC copyright"),
        new("XMP-xmpRights:UsageTerms", "Usage Terms", "Descriptive", "License or usage terms"),

        new("Keys:Title", "Video Title (Keys)", "Video", "QuickTime Keys title"),
        new("Keys:Description", "Video Description (Keys)", "Video", "QuickTime Keys description"),
        new("Keys:Comment", "Video Comment (Keys)", "Video", "QuickTime Keys comment"),
        new("Keys:Keywords", "Video Keywords (Keys)", "Video", "QuickTime Keys keywords"),
        new("Keys:Author", "Video Author (Keys)", "Video", "QuickTime Keys author"),
        new("Keys:Copyright", "Video Copyright (Keys)", "Video", "QuickTime Keys copyright"),
        new("ItemList:Title", "Title (MP4 ItemList)", "Video", "iTunes/MP4 title"),
        new("ItemList:Artist", "Artist (MP4 ItemList)", "Video", "iTunes/MP4 artist"),
        new("ItemList:Album", "Album (MP4 ItemList)", "Video", "iTunes/MP4 album or show"),
        new("ItemList:Genre", "Genre (MP4 ItemList)", "Video", "Media genre"),
        new("ItemList:Description", "Description (MP4 ItemList)", "Video", "Short MP4 description"),
        new("ItemList:LongDescription", "Long Description (MP4)", "Video", "Extended MP4 synopsis"),
        new("ItemList:Comment", "Comment (MP4 ItemList)", "Video", "MP4 comment"),
        new("ItemList:TVShow", "TV Show", "Video", "Series name"),
        new("ItemList:TVSeason", "TV Season", "Video", "Season number"),
        new("ItemList:TVEpisode", "TV Episode", "Video", "Episode number"),
        new("ItemList:TrackNumber", "Track Number", "Audio", "Audio track number"),
        new("ItemList:DiskNumber", "Disc Number", "Audio", "Audio disc number"),
        new("ItemList:AlbumArtist", "Album Artist", "Audio", "Primary album artist"),
        new("ItemList:Composer", "Composer", "Audio", "Composer name"),
        new("ItemList:Lyrics", "Lyrics", "Audio", "Embedded song lyrics"),
        new("ItemList:ContentRating", "Content Advisory Rating", "Audio", "Explicit / Clean advisory"),

        new("EXIF:Make", "Camera Make", "Camera & Lens", "Camera manufacturer"),
        new("EXIF:Model", "Camera Model", "Camera & Lens", "Camera body model"),
        new("ExifIFD:LensMake", "Lens Make", "Camera & Lens", "Lens manufacturer"),
        new("ExifIFD:LensModel", "Lens Model", "Camera & Lens", "Lens model name"),
        new("ExifIFD:LensInfo", "Lens Info", "Camera & Lens", "Focal & aperture range"),
        new("EXIF:Software", "Software", "Camera & Lens", "Editing software / firmware"),
        new("ExifIFD:SerialNumber", "Serial Number", "Camera & Lens", "Camera body serial number"),
        new("EXIF:Orientation", "Orientation", "Camera & Lens", "Display rotation flag"),

        new("ExifIFD:FNumber", "Aperture (F-Number)", "Capture Settings", "Lens aperture e.g. 2.8"),
        new("ExifIFD:ExposureTime", "Shutter Speed", "Capture Settings", "Exposure duration e.g. 1/250"),
        new("ExifIFD:ISO", "ISO", "Capture Settings", "Sensor sensitivity"),
        new("ExifIFD:FocalLength", "Focal Length", "Capture Settings", "Focal length in mm"),
        new("ExifIFD:FocalLengthIn35mmFormat", "Focal Length (35mm)", "Capture Settings", "35mm equivalent focal length"),
        new("ExifIFD:ExposureCompensation", "Exposure Compensation", "Capture Settings", "EV bias e.g. -0.3"),
        new("ExifIFD:WhiteBalance", "White Balance", "Capture Settings", "Auto or Manual"),
        new("ExifIFD:MeteringMode", "Metering Mode", "Capture Settings", "Exposure metering mode"),
        new("ExifIFD:ExposureProgram", "Exposure Program", "Capture Settings", "Shooting mode"),
        new("ExifIFD:Flash", "Flash", "Capture Settings", "Flash firing status"),

        new("ExifIFD:DateTimeOriginal", "Date Time Original", "Dates & Times", "YYYY:MM:DD HH:MM:SS"),
        new("ExifIFD:CreateDate", "Create Date (EXIF)", "Dates & Times", "YYYY:MM:DD HH:MM:SS"),
        new("IFD0:ModifyDate", "Modify Date (EXIF)", "Dates & Times", "YYYY:MM:DD HH:MM:SS"),
        new("ExifIFD:OffsetTimeOriginal", "Offset Time Original", "Dates & Times", "UTC offset e.g. +01:00"),
        new("Keys:CreationDate", "Creation Date (QuickTime Keys)", "Dates & Times", "YYYY:MM:DD HH:MM:SS+HH:MM"),
        new("XMP-photoshop:DateCreated", "Date Created (XMP)", "Dates & Times", "XMP creation timestamp"),

        new("EXIF:GPSLatitude", "GPS Latitude", "Location", "Decimal or DMS latitude"),
        new("EXIF:GPSLongitude", "GPS Longitude", "Location", "Decimal or DMS longitude"),
        new("EXIF:GPSAltitude", "GPS Altitude", "Location", "Elevation in metres"),
        new("EXIF:GPSImgDirection", "Camera Heading (Direction)", "Location", "Compass bearing 0–360°"),
        new("Keys:GPSCoordinates", "GPS Coordinates (Video)", "Location", "QuickTime ISO6709 coordinates"),
        new("XMP-iptcCore:Location", "Sub-location / Street", "Location", "Street, landmark, or area"),
        new("XMP-photoshop:City", "City", "Location", "City name"),
        new("XMP-photoshop:State", "State / Region", "Location", "State, province, or county"),
        new("XMP-photoshop:Country", "Country", "Location", "Country name"),
        new("XMP-iptcCore:CountryCode", "Country Code", "Location", "ISO country code e.g. GB, US"),

        new("ExifIFD:ColorSpace", "Color Space", "Colour", "sRGB or Uncalibrated")
    ];

    public static TagDefinition[] Search(string query)
    {
        var trimmed = query.Trim();
        if (trimmed.Length == 0) return Entries;
        return Entries.Where(entry =>
            entry.Tag.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
            entry.Label.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
            entry.Category.Contains(trimmed, StringComparison.OrdinalIgnoreCase) ||
            entry.Detail.Contains(trimmed, StringComparison.OrdinalIgnoreCase)).ToArray();
    }
}

public static partial class FilenameDateParser
{
    [GeneratedRegex(@"(?<!\d)(19\d{2}|20\d{2}|2100)[-_. ]?(0[1-9]|1[0-2])[-_. ]?(0[1-9]|[12]\d|3[01])(?:[T _.-]|(?:\s+at\s+))([01]\d|2[0-3])[-_. :]?([0-5]\d)[-_. :]?([0-5]\d)(?:\.\d{1,6}|\d{3}|\d{6})?(?!\d)", RegexOptions.IgnoreCase)]
    private static partial Regex DateTimeRegex();

    [GeneratedRegex(@"(?<!\d)(19\d{2}|20\d{2}|2100)[-_. ]?(0[1-9]|1[0-2])[-_. ]?(0[1-9]|[12]\d|3[01])(?!\d)")]
    private static partial Regex DateOnlyRegex();

    [GeneratedRegex(@"^([01]\d|2[0-3]):([0-5]\d):([0-5]\d)$")]
    private static partial Regex TimeRegex();

    public static bool IsValidCalendarDate(int year, int month, int day)
    {
        if (year is < 1900 or > 2100 || month is < 1 or > 12 || day < 1) return false;
        return day <= DateTime.DaysInMonth(year, month);
    }

    public static string? NormalizedTime(string? raw)
    {
        var trimmed = raw?.Trim() ?? "";
        return TimeRegex().IsMatch(trimmed) ? trimmed : null;
    }

    public static string? Parse(string filename, string defaultTime = "12:00:00", string? customFormat = null)
    {
        var stem = Path.GetFileNameWithoutExtension(filename);
        if (string.IsNullOrEmpty(stem)) return null;
        var fallback = NormalizedTime(defaultTime) ?? "12:00:00";

        if (!string.IsNullOrWhiteSpace(customFormat))
            return ParseCustom(stem, customFormat.Trim(), fallback);

        var dt = DateTimeRegex().Match(stem);
        if (dt.Success &&
            int.TryParse(dt.Groups[1].Value, CultureInfo.InvariantCulture, out var y) &&
            int.TryParse(dt.Groups[2].Value, CultureInfo.InvariantCulture, out var m) &&
            int.TryParse(dt.Groups[3].Value, CultureInfo.InvariantCulture, out var d) &&
            IsValidCalendarDate(y, m, d))
        {
            return $"{dt.Groups[1].Value}:{dt.Groups[2].Value}:{dt.Groups[3].Value} {dt.Groups[4].Value}:{dt.Groups[5].Value}:{dt.Groups[6].Value}";
        }

        var dOnly = DateOnlyRegex().Match(stem);
        if (dOnly.Success &&
            int.TryParse(dOnly.Groups[1].Value, CultureInfo.InvariantCulture, out var y2) &&
            int.TryParse(dOnly.Groups[2].Value, CultureInfo.InvariantCulture, out var m2) &&
            int.TryParse(dOnly.Groups[3].Value, CultureInfo.InvariantCulture, out var d2) &&
            IsValidCalendarDate(y2, m2, d2))
        {
            return $"{dOnly.Groups[1].Value}:{dOnly.Groups[2].Value}:{dOnly.Groups[3].Value} {fallback}";
        }

        return null;
    }

    private static string? ParseCustom(string stem, string format, string fallbackTime)
    {
        (string Token, string Key, string Pattern)[] tokens =
        [
            ("yyyy", "yyyy", @"(19\d{2}|20\d{2}|2100)"),
            ("yy", "yy", @"(\d{2})"),
            ("MM", "MM", @"(0[1-9]|1[0-2])"),
            ("dd", "dd", @"(0[1-9]|[12]\d|3[01])"),
            ("HH", "HH", @"([01]\d|2[0-3])"),
            ("mm", "mm", @"([0-5]\d)"),
            ("ss", "ss", @"([0-5]\d)")
        ];
        var pattern = new System.Text.StringBuilder();
        var order = new List<string>();
        int i = 0;
        while (i < format.Length)
        {
            var matched = false;
            foreach (var (token, key, regexPart) in tokens)
            {
                if (format.AsSpan(i).StartsWith(token, StringComparison.Ordinal))
                {
                    pattern.Append(regexPart);
                    order.Add(key);
                    i += token.Length;
                    matched = true;
                    break;
                }
            }
            if (!matched)
            {
                pattern.Append(Regex.Escape(format[i].ToString()));
                i++;
            }
        }
        if (!order.Contains("MM") || !order.Contains("dd") || (!order.Contains("yyyy") && !order.Contains("yy")))
            return null;

        System.Text.RegularExpressions.Match match;
        try { match = Regex.Match(stem, pattern.ToString()); }
        catch (ArgumentException) { return null; }
        if (!match.Success) return null;

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int idx = 0; idx < order.Count; idx++)
            values[order[idx]] = match.Groups[idx + 1].Value;

        var yStr = values.TryGetValue("yyyy", out var fullY) ? fullY
            : values.TryGetValue("yy", out var shortY) && int.TryParse(shortY, out var sy) ? (sy >= 70 ? "19" + shortY : "20" + shortY) : null;
        if (yStr is null || !values.TryGetValue("MM", out var mStr) || !values.TryGetValue("dd", out var dStr))
            return null;
        if (!int.TryParse(yStr, CultureInfo.InvariantCulture, out var year) ||
            !int.TryParse(mStr, CultureInfo.InvariantCulture, out var month) ||
            !int.TryParse(dStr, CultureInfo.InvariantCulture, out var day) ||
            !IsValidCalendarDate(year, month, day))
            return null;

        var fallbackParts = fallbackTime.Split(':');
        var hh = values.GetValueOrDefault("HH") ?? fallbackParts[0];
        var mm = values.GetValueOrDefault("mm") ?? fallbackParts[1];
        var ss = values.GetValueOrDefault("ss") ?? fallbackParts[2];
        return $"{yStr}:{mStr}:{dStr} {hh}:{mm}:{ss}";
    }
}

public sealed record MetadataStripOptions(
    bool StripAll = false,
    bool GpsAndLocation = false,
    bool CameraAndMakerNotes = false,
    bool DatesAndTimes = false,
    bool Descriptive = false,
    bool EmbeddedThumbnail = false,
    bool IccProfile = false)
{
    public bool HasSelection =>
        StripAll || GpsAndLocation || CameraAndMakerNotes || DatesAndTimes || Descriptive || EmbeddedThumbnail || IccProfile;

    public string[] Operations()
    {
        if (StripAll) return ["-all="];
        var ops = new List<string>();
        if (GpsAndLocation)
        {
            ops.AddRange([
                "-gps:all=", "-Keys:GPSCoordinates=", "-QuickTime:GPSCoordinates=",
                "-XMP-photoshop:City=", "-XMP-photoshop:State=", "-XMP-photoshop:Country=",
                "-XMP-iptcCore:CountryCode=", "-XMP-iptcCore:Location=",
                "-IPTC:City=", "-IPTC:Province-State=", "-IPTC:Country-PrimaryLocationName=", "-IPTC:Sub-location="
            ]);
        }
        if (CameraAndMakerNotes)
        {
            ops.AddRange([
                "-MakerNotes:all=", "-Make=", "-Model=", "-LensMake=", "-LensModel=", "-LensInfo=",
                "-SerialNumber=", "-InternalSerialNumber=", "-LensSerialNumber=", "-CameraSerialNumber=",
                "-Software=", "-Keys:Make=", "-Keys:Model=", "-Keys:Software="
            ]);
        }
        if (DatesAndTimes)
        {
            ops.AddRange([
                "-EXIF:DateTimeOriginal=", "-EXIF:CreateDate=", "-EXIF:ModifyDate=",
                "-EXIF:OffsetTime=", "-EXIF:OffsetTimeOriginal=", "-EXIF:OffsetTimeDigitized=",
                "-XMP:DateCreated=", "-XMP:CreateDate=", "-XMP:ModifyDate=",
                "-Keys:CreationDate=", "-QuickTime:CreateDate=", "-QuickTime:ModifyDate="
            ]);
        }
        if (Descriptive)
        {
            ops.AddRange([
                "-IPTC:all=", "-XMP-dc:all=", "-XMP-photoshop:all=",
                "-XMP-xmp:Rating=", "-XMP-xmp:Label=",
                "-EXIF:Artist=", "-EXIF:Copyright=", "-EXIF:ImageDescription=", "-EXIF:UserComment="
            ]);
        }
        if (EmbeddedThumbnail) ops.Add("-ThumbnailImage=");
        if (IccProfile) ops.Add("-ICC_Profile=");
        return ops.ToArray();
    }
}

public enum BatchTextTransformMode { Replace, Append, Prepend }

public static class BatchTextTransform
{
    public static string? Apply(string current, BatchTextTransformMode mode, string find, string replacement, bool caseSensitive, bool regex)
    {
        string updated;
        switch (mode)
        {
            case BatchTextTransformMode.Replace:
                if (string.IsNullOrEmpty(find)) return null;
                if (regex)
                {
                    try
                    {
                        var options = caseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase;
                        updated = Regex.Replace(current, find, replacement, options);
                    }
                    catch (ArgumentException) { return null; }
                }
                else
                {
                    var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                    updated = current.Replace(find, replacement, comparison);
                }
                break;
            case BatchTextTransformMode.Append:
                if (string.IsNullOrEmpty(replacement)) return null;
                updated = current + replacement;
                break;
            case BatchTextTransformMode.Prepend:
                if (string.IsNullOrEmpty(replacement)) return null;
                updated = replacement + current;
                break;
            default:
                return null;
        }
        return updated == current ? null : updated;
    }
}

public static class OriginalBackupSupport
{
    public static string[] FindBackups(IEnumerable<string> filePaths)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in filePaths)
        {
            var direct = path + "_original";
            if (File.Exists(direct)) found.Add(Path.GetFullPath(direct));
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) folders.Add(dir);
        }
        foreach (var folder in folders)
        {
            if (!Directory.Exists(folder)) continue;
            foreach (var item in Directory.EnumerateFiles(folder, "*_original", SearchOption.TopDirectoryOnly))
            {
                var companion = item[..^"_original".Length];
                if (File.Exists(companion)) found.Add(Path.GetFullPath(item));
            }
        }
        return found.Order(StringComparer.OrdinalIgnoreCase).ToArray();
    }
}
