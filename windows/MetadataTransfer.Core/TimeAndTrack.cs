using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MetadataTransfer.Core;

public sealed record CaptureTimestamp(DateTime WallClock, string Fraction, string Zone)
{
    public static readonly IReadOnlyList<string> Fields = Array.AsReadOnly(new[]
    {
        "ExifIFD:DateTimeOriginal", "Keys:CreationDate", "QuickTime:CreateDate",
        "XMP-exif:DateTimeOriginal", "XMP-photoshop:DateCreated", "ExifIFD:CreateDate", "XMP-xmp:CreateDate",
        "IFD0:ModifyDate", "QuickTime:ModifyDate", "XMP-xmp:ModifyDate"
    });

    public static readonly IReadOnlyDictionary<string,string> ExifOffsets = new Dictionary<string,string>
    {
        ["ExifIFD:DateTimeOriginal"] = "ExifIFD:OffsetTimeOriginal",
        ["ExifIFD:CreateDate"] = "ExifIFD:OffsetTimeDigitized",
        ["IFD0:ModifyDate"] = "ExifIFD:OffsetTime"
    };
    private static readonly Dictionary<string,string> ExifSubseconds = new()
    {
        ["ExifIFD:DateTimeOriginal"] = "ExifIFD:SubSecTimeOriginal",
        ["ExifIFD:CreateDate"] = "ExifIFD:SubSecTimeDigitized"
    };
    public static IEnumerable<string> TrackFields => Fields.Take(7).Concat(ExifOffsets.Values).Concat(ExifSubseconds.Values);

    private const string Format = "yyyy:MM:dd HH:mm:ss";
    private static readonly Regex Syntax = new(@"\A(\d{4}:\d{2}:\d{2} \d{2}:\d{2}:\d{2})(\.\d+)?(Z|[+-]\d{2}:\d{2})?\z", RegexOptions.CultureInvariant);

    public static CaptureTimestamp? Parse(string value)
    {
        var match = Syntax.Match(value);
        return match.Success && DateTime.TryParseExact(match.Groups[1].Value, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var clock)
            ? new(clock, match.Groups[2].Value, match.Groups[3].Value) : null;
    }

    public string Shifted(int seconds, string? replacementZone = null) =>
        WallClock.AddSeconds(seconds).ToString(Format, CultureInfo.InvariantCulture) + Fraction + (replacementZone ?? Zone);

    public static int? Offset(string value)
    {
        if (value == "Z") return 0;
        if (value.Length != 6 || value[0] is not ('+' or '-') ||
            !TimeSpan.TryParseExact(value[1..], @"hh\:mm", CultureInfo.InvariantCulture, out var offset) ||
            offset.TotalHours > 14) return null;
        return (int)offset.TotalMinutes * (value[0] == '-' ? -1 : 1);
    }

    public static DateTime? Instant(IReadOnlyDictionary<string,string> tags, int fallbackOffset, int correction)
    {
        foreach (var field in Fields.Take(7))
        {
            if (!tags.TryGetValue(field, out var value) || Parse(value) is not { } stamp) continue;
            var offset = field.StartsWith("QuickTime:") ? 0 : fallbackOffset;
            if (ExifOffsets.TryGetValue(field, out var key) && tags.TryGetValue(key, out var rawOffset))
                offset = Offset(rawOffset) ?? offset;
            if (stamp.Zone.Length > 0)
            {
                if (Offset(stamp.Zone) is not { } explicitOffset) continue;
                offset = explicitOffset;
            }
            var digits = stamp.Fraction;
            if (digits.Length == 0 && ExifSubseconds.TryGetValue(field, out var fractionTag) &&
                tags.TryGetValue(fractionTag, out var subsecond) && subsecond.All(char.IsAsciiDigit))
                digits = "." + subsecond;
            double.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var fraction);
            try { return stamp.WallClock.AddSeconds(correction - offset * 60 + fraction); }
            catch (ArgumentOutOfRangeException) { continue; }
        }
        return null;
    }
}

public sealed class GpxTrack
{
    private sealed record Point(DateTime Time, double Latitude, double Longitude);
    private readonly Point[][] segments;

    public GpxTrack(string path)
    {
        using var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var root = XDocument.Load(reader).Root;
        if (root is null || root.Name.LocalName != "gpx") throw new InvalidDataException("Choose a GPX file.");
        XNamespace ns = root.Name.Namespace;
        segments = root.Elements(ns + "trk").SelectMany(track => track.Elements(ns + "trkseg"))
            .Select(segment => segment.Elements(ns + "trkpt").Select(point => Parse(point, ns))
                .OfType<Point>().OrderBy(point => point.Time).ToArray())
            .Where(segment => segment.Length > 0).ToArray();
        if (segments.Length == 0) throw new InvalidDataException("No timed GPX track points found.");
    }

    private static Point? Parse(XElement point, XNamespace ns)
    {
        var time = point.Element(ns + "time")?.Value.Trim();
        if (time is null || !(time.EndsWith('Z') || Regex.IsMatch(time, @"[+-]\d{2}:\d{2}\z")) ||
            !DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp) ||
            !double.TryParse((string?)point.Attribute("lat"), NumberStyles.Float, CultureInfo.InvariantCulture, out var lat) ||
            !double.TryParse((string?)point.Attribute("lon"), NumberStyles.Float, CultureInfo.InvariantCulture, out var lon) ||
            lat is < -90 or > 90 || lon is < -180 or > 180 || !double.IsFinite(lat) || !double.IsFinite(lon)) return null;
        return new(stamp.UtcDateTime, lat, lon);
    }

    public GeoPoint? LocationAt(string path, DateTime instant)
    {
        foreach (var segment in segments)
        {
            if (instant < segment[0].Time || instant > segment[^1].Time) continue;
            int lower = 0, upper = segment.Length;
            while (lower < upper)
            {
                var middle = (lower + upper) / 2;
                if (segment[middle].Time < instant) lower = middle + 1;
                else upper = middle;
            }
            var end = segment[lower];
            if (end.Time == instant) return new(path, end.Latitude, end.Longitude);
            var start = segment[lower - 1];
            var gap = (end.Time - start.Time).TotalSeconds;
            if (gap > 300) continue;
            var progress = (instant - start.Time).TotalSeconds / gap;
            var lat = start.Latitude + progress * (end.Latitude - start.Latitude);
            var delta = (end.Longitude - start.Longitude + 540) % 360 - 180;
            var lon = (start.Longitude + progress * delta + 540) % 360 - 180;
            return new(path, lat, lon);
        }
        return null;
    }
}
