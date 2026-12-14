using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace MetadataTransfer.Core;

public sealed record GeoTrackPoint(DateTime Time, double Latitude, double Longitude, double? Altitude);

public sealed record GeoTrackMatch(double Latitude, double Longitude, double? Altitude);

public sealed class GeoTrack
{
    private readonly GeoTrackPoint[][] segments;

    private GeoTrack(GeoTrackPoint[][] segments)
    {
        this.segments = segments;
    }

    public static GeoTrack Load(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var text = File.ReadAllText(path);
        var trimmed = text.TrimStart();
        var segments = ext is ".nmea" or ".log" or ".txt" || (!trimmed.StartsWith('<') && trimmed.Contains('$'))
            ? ParseNmea(text)
            : ParseXml(text);
        if (segments.Length == 0)
            throw new InvalidDataException("No timed GPS track points found.");
        return new GeoTrack(segments);
    }

    private static DateTime? ParseIsoTime(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var time = raw.Trim();
        if (!(time.EndsWith('Z') || Regex.IsMatch(time, @"[+-]\d{2}:\d{2}\z"))) return null;
        return DateTimeOffset.TryParse(time, CultureInfo.InvariantCulture, DateTimeStyles.None, out var stamp)
            ? stamp.UtcDateTime
            : null;
    }

    private static bool TryCoord(string? latRaw, string? lonRaw, out double lat, out double lon)
    {
        lat = lon = 0;
        return double.TryParse(latRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out lat) &&
               double.TryParse(lonRaw, NumberStyles.Float, CultureInfo.InvariantCulture, out lon) &&
               double.IsFinite(lat) && double.IsFinite(lon) &&
               lat is >= -90 and <= 90 && lon is >= -180 and <= 180;
    }

    private static GeoTrackPoint[][] ParseXml(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var root = XDocument.Load(reader).Root;
        if (root is null) throw new InvalidDataException("Invalid track file.");

        var segments = new List<GeoTrackPoint[]>();
        if (root.Name.LocalName.Equals("gpx", StringComparison.OrdinalIgnoreCase))
        {
            var ns = root.Name.Namespace;
            foreach (var trkseg in root.Elements(ns + "trk").SelectMany(t => t.Elements(ns + "trkseg")))
            {
                var pts = new List<GeoTrackPoint>();
                foreach (var pt in trkseg.Elements(ns + "trkpt"))
                {
                    if (!TryCoord((string?)pt.Attribute("lat"), (string?)pt.Attribute("lon"), out var lat, out var lon))
                        continue;
                    if (ParseIsoTime(pt.Element(ns + "time")?.Value) is not { } time)
                        continue;
                    double? alt = double.TryParse(pt.Element(ns + "ele")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var ele) && double.IsFinite(ele)
                        ? ele : null;
                    pts.Add(new(time, lat, lon, alt));
                }
                if (pts.Count > 0) segments.Add(pts.OrderBy(p => p.Time).ToArray());
            }
            return segments.ToArray();
        }

        foreach (var track in root.Descendants().Where(e => e.Name.LocalName == "Track"))
        {
            var whens = track.Elements().Where(e => e.Name.LocalName == "when").Select(e => ParseIsoTime(e.Value)).ToArray();
            var coords = track.Elements().Where(e => e.Name.LocalName == "coord").ToArray();
            var count = Math.Min(whens.Length, coords.Length);
            var pts = new List<GeoTrackPoint>();
            for (var i = 0; i < count; i++)
            {
                if (whens[i] is not { } time) continue;
                var parts = coords[i].Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || !TryCoord(parts[1], parts[0], out var lat, out var lon)) continue;
                double? alt = parts.Length >= 3 && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && double.IsFinite(a)
                    ? a : null;
                pts.Add(new(time, lat, lon, alt));
            }
            if (pts.Count > 0) segments.Add(pts.OrderBy(p => p.Time).ToArray());
        }

        var placemarks = new List<GeoTrackPoint>();
        foreach (var pm in root.Descendants().Where(e => e.Name.LocalName == "Placemark"))
        {
            var time = ParseIsoTime(pm.Descendants().FirstOrDefault(e => e.Name.LocalName == "when")?.Value);
            var coordText = pm.Descendants().Where(e => e.Name.LocalName == "Point")
                .SelectMany(p => p.Elements().Where(e => e.Name.LocalName == "coordinates"))
                .FirstOrDefault()?.Value;
            if (time is null || string.IsNullOrWhiteSpace(coordText)) continue;
            var tuple = coordText.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            var parts = tuple.Split(',');
            if (parts.Length < 2 || !TryCoord(parts[1], parts[0], out var lat, out var lon)) continue;
            double? alt = parts.Length >= 3 && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && double.IsFinite(a)
                ? a : null;
            placemarks.Add(new(time.Value, lat, lon, alt));
        }
        if (placemarks.Count > 0) segments.Add(placemarks.OrderBy(p => p.Time).ToArray());

        return segments.ToArray();
    }

    private static GeoTrackPoint[][] ParseNmea(string text)
    {
        var ggaAltitudes = new Dictionary<string, double>(StringComparer.Ordinal);
        var lines = text.Replace("\r", "").Split('\n');
        foreach (var rawLine in lines)
        {
            var clean = StripChecksum(rawLine);
            if (!clean.StartsWith('$')) continue;
            var fields = clean.Split(',');
            if (fields[0].EndsWith("GGA", StringComparison.OrdinalIgnoreCase) && fields.Length >= 11 &&
                int.TryParse(fields[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out var fix) && fix > 0 &&
                fields[1].Length >= 6 && fields[10].Equals("M", StringComparison.OrdinalIgnoreCase) &&
                double.TryParse(fields[9], NumberStyles.Float, CultureInfo.InvariantCulture, out var alt) && double.IsFinite(alt))
            {
                ggaAltitudes[fields[1][..6]] = alt;
            }
        }

        var rmcPoints = new List<GeoTrackPoint>();
        foreach (var rawLine in lines)
        {
            var clean = StripChecksum(rawLine);
            if (!clean.StartsWith('$')) continue;
            var fields = clean.Split(',');
            if (!fields[0].EndsWith("RMC", StringComparison.OrdinalIgnoreCase) || fields.Length < 10 ||
                !fields[2].Equals("A", StringComparison.OrdinalIgnoreCase) ||
                fields[1].Length < 6 || fields[9].Length != 6 ||
                ParseNmeaCoord(fields[3], fields[4], true) is not { } lat ||
                ParseNmeaCoord(fields[5], fields[6], false) is not { } lon)
                continue;

            var t = fields[1];
            var d = fields[9];
            if (!int.TryParse(t[..2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var hh) ||
                !int.TryParse(t[2..4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mm) ||
                !int.TryParse(t[4..6], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ss) ||
                !int.TryParse(d[..2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var dd) ||
                !int.TryParse(d[2..4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var mo) ||
                !int.TryParse(d[4..6], NumberStyles.Integer, CultureInfo.InvariantCulture, out var yy))
                continue;
            var year = yy >= 80 ? 1900 + yy : 2000 + yy;
            double frac = 0;
            var dot = t.IndexOf('.');
            if (dot >= 0 && double.TryParse(t[dot..], NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && double.IsFinite(f))
                frac = f;
            DateTime stamp;
            try { stamp = new DateTime(year, mo, dd, hh, mm, ss, DateTimeKind.Utc).AddSeconds(frac); }
            catch (ArgumentOutOfRangeException) { continue; }
            double? alt = ggaAltitudes.TryGetValue(t[..6], out var ggaAlt) ? ggaAlt : null;
            rmcPoints.Add(new(stamp, lat, lon, alt));
        }

        return rmcPoints.Count > 0 ? [rmcPoints.OrderBy(p => p.Time).ToArray()] : [];
    }

    private static string StripChecksum(string line)
    {
        var trimmed = line.Trim();
        var star = trimmed.IndexOf('*');
        return star >= 0 ? trimmed[..star] : trimmed;
    }

    private static double? ParseNmeaCoord(string raw, string hemisphere, bool lat)
    {
        var degLen = lat ? 2 : 3;
        if (raw.Length <= degLen ||
            !double.TryParse(raw[..degLen], NumberStyles.Float, CultureInfo.InvariantCulture, out var deg) ||
            !double.TryParse(raw[degLen..], NumberStyles.Float, CultureInfo.InvariantCulture, out var min) ||
            !double.IsFinite(deg) || !double.IsFinite(min))
            return null;
        var val = deg + min / 60.0;
        if ((lat && hemisphere.Equals("S", StringComparison.OrdinalIgnoreCase)) ||
            (!lat && hemisphere.Equals("W", StringComparison.OrdinalIgnoreCase)))
            val = -val;
        return (lat ? val is >= -90 and <= 90 : val is >= -180 and <= 180) ? val : null;
    }

    public GeoTrackMatch? LocationAt(DateTime instant, double maxGapSeconds = 300)
    {
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || instant < segment[0].Time || instant > segment[^1].Time) continue;
            int lower = 0, upper = segment.Length;
            while (lower < upper)
            {
                var middle = (lower + upper) / 2;
                if (segment[middle].Time < instant) lower = middle + 1; else upper = middle;
            }
            var end = segment[lower];
            if (end.Time == instant) return new(end.Latitude, end.Longitude, end.Altitude);
            var start = segment[lower - 1];
            var gap = (end.Time - start.Time).TotalSeconds;
            if (gap <= 0 || gap > maxGapSeconds) continue;
            var progress = (instant - start.Time).TotalSeconds / gap;
            var lat = start.Latitude + progress * (end.Latitude - start.Latitude);
            var diff = (end.Longitude - start.Longitude + 540) % 360 - 180;
            var lon = (start.Longitude + progress * diff + 540) % 360 - 180;
            double? alt = start.Altitude is { } a0 && end.Altitude is { } a1 ? a0 + progress * (a1 - a0) : null;
            return new(lat, lon, alt);
        }
        return null;
    }
}

public sealed record GeoAnchor(string Path, string Name, DateTime Time, double Latitude, double Longitude, double? Altitude);

public sealed record MissingGpsMatch(string Path, double Latitude, double Longitude, double? Altitude, string Detail, double DeltaSeconds);

public static class MissingLocationResolver
{
    public static Dictionary<string, MissingGpsMatch> Resolve(
        IEnumerable<(string Path, DateTime? Time)> targets,
        IEnumerable<GeoAnchor> anchors,
        double maxGapSeconds,
        bool interpolate)
    {
        var sorted = anchors.OrderBy(a => a.Time).ToArray();
        var results = new Dictionary<string, MissingGpsMatch>(StringComparer.OrdinalIgnoreCase);
        if (sorted.Length == 0) return results;

        foreach (var (path, time) in targets)
        {
            if (time is not { } instant) continue;
            int lower = 0, upper = sorted.Length;
            while (lower < upper)
            {
                var middle = (lower + upper) / 2;
                if (sorted[middle].Time < instant) lower = middle + 1; else upper = middle;
            }

            if (lower < sorted.Length && sorted[lower].Time == instant)
            {
                var exact = sorted[lower];
                results[path] = new(path, exact.Latitude, exact.Longitude, exact.Altitude,
                    string.Create(CultureInfo.InvariantCulture, $"{exact.Latitude:F6}, {exact.Longitude:F6} · exact match to {exact.Name}"), 0);
                continue;
            }

            var before = lower > 0 ? sorted[lower - 1] : null;
            var after = lower < sorted.Length ? sorted[lower] : null;

            if (interpolate && before is not null && after is not null)
            {
                var span = (after.Time - before.Time).TotalSeconds;
                if (span > 0 && span <= maxGapSeconds)
                {
                    var progress = (instant - before.Time).TotalSeconds / span;
                    var lat = before.Latitude + progress * (after.Latitude - before.Latitude);
                    var diff = (after.Longitude - before.Longitude + 540) % 360 - 180;
                    var lon = (before.Longitude + progress * diff + 540) % 360 - 180;
                    double? alt = before.Altitude is { } a0 && after.Altitude is { } a1 ? a0 + progress * (a1 - a0) : null;
                    var delta = Math.Min((instant - before.Time).TotalSeconds, (after.Time - instant).TotalSeconds);
                    results[path] = new(path, lat, lon, alt,
                        string.Create(CultureInfo.InvariantCulture, $"{lat:F6}, {lon:F6} · interpolated between {before.Name} and {after.Name}"), delta);
                    continue;
                }
            }

            (GeoAnchor Anchor, double Delta)? nearest = null;
            if (before is not null)
            {
                var d = (instant - before.Time).TotalSeconds;
                if (d <= maxGapSeconds) nearest = (before, d);
            }
            if (after is not null)
            {
                var d = (after.Time - instant).TotalSeconds;
                if (d <= maxGapSeconds && (nearest is null || d < nearest.Value.Delta))
                    nearest = (after, d);
            }
            if (nearest is { } chosen)
            {
                var gapText = chosen.Delta < 60 ? $"{Math.Round(chosen.Delta)}s" : $"{Math.Round(chosen.Delta / 60.0)}m";
                results[path] = new(path, chosen.Anchor.Latitude, chosen.Anchor.Longitude, chosen.Anchor.Altitude,
                    string.Create(CultureInfo.InvariantCulture, $"{chosen.Anchor.Latitude:F6}, {chosen.Anchor.Longitude:F6} · from {chosen.Anchor.Name} ({gapText} away)"),
                    chosen.Delta);
            }
        }
        return results;
    }
}

public sealed record ResolvedAddress(string SubLocation, string City, string State, string Country, string CountryCode)
{
    public bool IsEmpty =>
        string.IsNullOrWhiteSpace(SubLocation) && string.IsNullOrWhiteSpace(City) &&
        string.IsNullOrWhiteSpace(State) && string.IsNullOrWhiteSpace(Country) &&
        string.IsNullOrWhiteSpace(CountryCode);

    public static string CoordinateBucket(double latitude, double longitude) =>
        string.Create(CultureInfo.InvariantCulture, $"{latitude:F4},{longitude:F4}");

    public Dictionary<string, string> StagedEdits(bool isVideo, IReadOnlyDictionary<string, string> existing, bool overwriteExisting)
    {
        var pairs = new List<(string Tag, string Value)>
        {
            ("XMP-iptcCore:Location", SubLocation),
            ("XMP-photoshop:City", City),
            ("XMP-photoshop:State", State),
            ("XMP-photoshop:Country", Country),
            ("XMP-iptcCore:CountryCode", CountryCode)
        };
        if (!isVideo)
        {
            pairs.AddRange([
                ("IPTC:Sub-location", SubLocation),
                ("IPTC:City", City),
                ("IPTC:Province-State", State),
                ("IPTC:Country-PrimaryLocationName", Country),
                ("IPTC:Country-PrimaryLocationCode", CountryCode)
            ]);
        }
        var edits = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (tag, raw) in pairs)
        {
            var value = raw.Trim();
            if (value.Length == 0) continue;
            if (!overwriteExisting && existing.TryGetValue(tag, out var current) && !string.IsNullOrWhiteSpace(current) && current != "—")
                continue;
            edits[tag] = value;
        }
        return edits;
    }
}

public static partial class GeoLocationTools
{
    public static readonly string[] RemoveLocationOperations =
    [
        "-gps:all=",
        "-Keys:GPSCoordinates=",
        "-QuickTime:GPSCoordinates=",
        "-XMP-exif:GPSLatitude=",
        "-XMP-exif:GPSLongitude=",
        "-XMP-exif:GPSAltitude=",
        "-XMP-exif:GPSAltitudeRef=",
        "-XMP-exif:GPSImgDirection=",
        "-XMP-exif:GPSImgDirectionRef="
    ];

    [GeneratedRegex(@"^[+-]?\d+(?:\.\d+)?")]
    private static partial Regex LeadingNumberRegex();

    public static double? ParseAltitude(IReadOnlyDictionary<string, string> tags)
    {
        var raw = tags.GetValueOrDefault("GPS:GPSAltitude")
            ?? tags.GetValueOrDefault("EXIF:GPSAltitude")
            ?? tags.GetValueOrDefault("Composite:GPSAltitude");
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var m = LeadingNumberRegex().Match(raw.Trim());
        if (!m.Success || !double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) || !double.IsFinite(val))
            return null;
        var refVal = (tags.GetValueOrDefault("GPS:GPSAltitudeRef")
            ?? tags.GetValueOrDefault("EXIF:GPSAltitudeRef")
            ?? tags.GetValueOrDefault("Composite:GPSAltitudeRef")
            ?? "").ToLowerInvariant();
        if (val > 0 && (raw.Contains("below", StringComparison.OrdinalIgnoreCase) || refVal == "1" || refVal.Contains("below")))
            val = -val;
        return val;
    }

    public static double? ParseHeading(IReadOnlyDictionary<string, string> tags)
    {
        var raw = tags.GetValueOrDefault("GPS:GPSImgDirection")
            ?? tags.GetValueOrDefault("EXIF:GPSImgDirection")
            ?? tags.GetValueOrDefault("XMP-exif:GPSImgDirection")
            ?? tags.GetValueOrDefault("Composite:GPSImgDirection");
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var m = LeadingNumberRegex().Match(raw.Trim());
        if (!m.Success || !double.TryParse(m.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var val) || !double.IsFinite(val))
            return null;
        return NormalizeHeading(val);
    }

    public static double NormalizeHeading(double degrees)
    {
        var mod = degrees % 360.0;
        if (mod < 0) mod += 360.0;
        return mod >= 360.0 ? 0.0 : mod;
    }

    public static Dictionary<string, string> AltitudeAndHeadingEdits(
        double? altitude,
        bool clearAltitude,
        double? heading,
        bool clearHeading,
        bool isVideo,
        (double Latitude, double Longitude)? coordinate)
    {
        var edits = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (clearAltitude)
        {
            edits["EXIF:GPSAltitude"] = "";
            edits["EXIF:GPSAltitudeRef"] = "";
            if (isVideo && coordinate is { } c)
                edits["Keys:GPSCoordinates#"] = string.Create(CultureInfo.InvariantCulture, $"{c.Latitude:F7} {c.Longitude:F7}");
        }
        else if (altitude is { } alt && double.IsFinite(alt))
        {
            edits["EXIF:GPSAltitude#"] = string.Create(CultureInfo.InvariantCulture, $"{Math.Abs(alt):F2}");
            edits["EXIF:GPSAltitudeRef"] = alt < 0 ? "Below Sea Level" : "Above Sea Level";
            if (isVideo && coordinate is { } c)
                edits["Keys:GPSCoordinates#"] = string.Create(CultureInfo.InvariantCulture, $"{c.Latitude:F7} {c.Longitude:F7} {alt:F2}");
        }

        if (clearHeading)
        {
            edits["EXIF:GPSImgDirection"] = "";
            edits["EXIF:GPSImgDirectionRef"] = "";
            edits["XMP-exif:GPSImgDirection"] = "";
            edits["XMP-exif:GPSImgDirectionRef"] = "";
        }
        else if (heading is { } hdg && double.IsFinite(hdg))
        {
            var norm = NormalizeHeading(hdg);
            var dirTag = isVideo ? "XMP-exif:GPSImgDirection#" : "EXIF:GPSImgDirection#";
            var refTag = isVideo ? "XMP-exif:GPSImgDirectionRef" : "EXIF:GPSImgDirectionRef";
            edits[dirTag] = string.Create(CultureInfo.InvariantCulture, $"{norm:F2}");
            edits[refTag] = "T";
        }
        return edits;
    }
}
