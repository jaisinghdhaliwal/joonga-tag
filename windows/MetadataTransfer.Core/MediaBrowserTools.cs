using System.Text.RegularExpressions;

namespace MetadataTransfer.Core;

public enum MediaKindFilter { All, Photos, Videos, Audio }

public enum MediaGpsFilter { All, Geotagged, Missing }

public sealed record MediaFilter(
    string Query = "",
    MediaKindFilter Kind = MediaKindFilter.All,
    MediaGpsFilter Gps = MediaGpsFilter.All,
    bool PendingOnly = false)
{
    public bool IsActive =>
        !string.IsNullOrWhiteSpace(Query) ||
        Kind != MediaKindFilter.All ||
        Gps != MediaGpsFilter.All ||
        PendingOnly;

    public bool Matches(
        string name,
        string folder,
        string? mediaKind,
        bool hasGps,
        bool hasPending,
        IEnumerable<string> searchableValues)
    {
        switch (Kind)
        {
            case MediaKindFilter.Photos:
                if (mediaKind != "image") return false;
                break;
            case MediaKindFilter.Videos:
                if (mediaKind != "video") return false;
                break;
            case MediaKindFilter.Audio:
                if (mediaKind != "audio") return false;
                break;
        }

        switch (Gps)
        {
            case MediaGpsFilter.Geotagged:
                if (!hasGps) return false;
                break;
            case MediaGpsFilter.Missing:
                if (hasGps) return false;
                break;
        }

        if (PendingOnly && !hasPending) return false;

        var needle = Query.Trim();
        if (needle.Length == 0) return true;

        if (name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
            folder.Contains(needle, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return searchableValues.Any(value =>
            value.Length > 0 && value.Contains(needle, StringComparison.OrdinalIgnoreCase));
    }
}

public static class MediaSupport
{
    public static readonly HashSet<string> AudioExtensions = new(
        "aac aif aifc aiff alac ape dsf flac m4a m4b m4p mka mp3 ogg opus wav wma wv".Split(' '),
        StringComparer.OrdinalIgnoreCase);

    public static readonly HashSet<string> WritableAudioExtensions = new(
        "m4a m4b m4p aax f4a f4b".Split(' '),
        StringComparer.OrdinalIgnoreCase);

    public static readonly HashSet<string> ArtworkWritableExtensions = new(
        "mp4 mov m4v m4a m4b m4p".Split(' '),
        StringComparer.OrdinalIgnoreCase);

    public static readonly HashSet<string> RawExtensions = new(
        "3fr arq arw cr2 cr3 crw dcr dng erf fff gpr iiq mef mos mrw nef nrw orf pef raf raw rw2 rwl sr2 srf srw x3f".Split(' '),
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> VideoExtensions = new(
        "3g2 3gp 3gp2 3gpp avi crm dv f4v m2ts m4v mkv mov mp4 mpeg mpg mts mxf qt webm wmv".Split(' '),
        StringComparer.OrdinalIgnoreCase);

    private static string NormalizeExtension(string extension) =>
        extension.Trim().TrimStart('.');

    public static bool IsAudioExtension(string extension) =>
        AudioExtensions.Contains(NormalizeExtension(extension));

    public static bool IsReadOnlyAudioExtension(string extension)
    {
        var ext = NormalizeExtension(extension);
        return AudioExtensions.Contains(ext) && !WritableAudioExtensions.Contains(ext);
    }

    public static bool IsArtworkWritableExtension(string extension) =>
        ArtworkWritableExtensions.Contains(NormalizeExtension(extension));

    public static bool IsRawExtension(string extension) =>
        RawExtensions.Contains(NormalizeExtension(extension));

    public static string? DetectImageFormat(byte[]? data)
    {
        if (data is null || data.Length < 4) return null;
        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            return "jpg";
        if (data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47
            && data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
            return "png";
        if (data.Length >= 12 && data[0] == 0x52 && data[1] == 0x49 && data[2] == 0x46 && data[3] == 0x46
            && data[8] == 0x57 && data[9] == 0x45 && data[10] == 0x42 && data[11] == 0x50)
            return "webp";
        if ((data[0] == 0x49 && data[1] == 0x49 && data[2] == 0x2A && data[3] == 0x00) ||
            (data[0] == 0x4D && data[1] == 0x4D && data[2] == 0x00 && data[3] == 0x2A))
            return "tif";
        return null;
    }

    public static string[] ArtworkTags(string extension) =>
        ["CoverArt", "Picture", "Artwork"];

    public static string[] PreviewFallbackTags(string extension)
    {
        var ext = NormalizeExtension(extension);
        if (AudioExtensions.Contains(ext) || VideoExtensions.Contains(ext))
            return ArtworkTags(ext);
        return ["PreviewImage", "JpgFromRaw", "OtherImage", "ThumbnailImage"];
    }

    public static bool HasEmbeddedArtworkTag(IReadOnlyDictionary<string, string> tags)
    {
        foreach (var (key, value) in tags)
        {
            var shortName = key.Contains(':') ? key[(key.IndexOf(':') + 1)..] : key;
            if ((shortName.Equals("CoverArt", StringComparison.OrdinalIgnoreCase) ||
                 shortName.Equals("Picture", StringComparison.OrdinalIgnoreCase) ||
                 shortName.Equals("Artwork", StringComparison.OrdinalIgnoreCase)) &&
                !string.IsNullOrWhiteSpace(value))
            {
                return true;
            }
        }
        return false;
    }

    public static bool IsAudioMetadataTag(string name, string group)
    {
        var n = name.ToLowerInvariant();
        var g = group.ToLowerInvariant();
        if (n.Contains("audio") || n.Contains("sample") || n.Contains("channel")) return true;
        if (g.Contains("audio") || g is "flac" or "vorbis" || g.StartsWith("id3", StringComparison.Ordinal)) return true;
        return n is "album" or "albumartist" or "composer" or "genre" or "track" or "tracknumber"
            or "disknumber" or "discnumber" or "lyrics" or "bpm" or "beatsperminute"
            or "samplerate" or "channelmode" or "mpegaudioversion";
    }
}

public sealed record ComparisonRow(
    string Tag,
    string Name,
    string Group,
    string Category,
    string LeftValue,
    string RightValue,
    bool IsDifferent,
    string? WriteTag);

public static class MetadataComparison
{
    private static readonly string[] ReadOnlyGroups = ["File", "System", "ExifTool", "Composite"];

    private static bool Visible(string key) =>
        key is "System:FileSize" or "System:FileCreateDate" or "System:FileModifyDate" ||
        (key != "SourceFile" && !key.StartsWith("System:", StringComparison.Ordinal) && !key.StartsWith("ExifTool:", StringComparison.Ordinal));

    private static string ShortName(string key) => key.Contains(':') ? key[(key.IndexOf(':') + 1)..] : key;
    private static string GroupName(string key) => key.Contains(':') ? key[..key.IndexOf(':')] : "General";
    private static string Canonical(string key) => ShortName(key) is "Make" or "Model" ? ShortName(key) : key;

    private static Dictionary<string, string> MergeDrafts(
        IReadOnlyDictionary<string, string> baseTags,
        IReadOnlyDictionary<string, string>? drafts)
    {
        var merged = new Dictionary<string, string>(baseTags, StringComparer.Ordinal);
        if (drafts is null) return merged;
        foreach (var (key, value) in drafts)
        {
            if (value.Length == 0)
            {
                merged.Remove(key);
                var shortName = ShortName(key);
                if (shortName is "Make" or "Model")
                {
                    foreach (var existing in merged.Keys.Where(k => ShortName(k) == shortName).ToArray())
                        merged.Remove(existing);
                }
            }
            else
            {
                merged[key] = value;
            }
        }
        return merged;
    }

    private static string Value(IReadOnlyDictionary<string, string> doc, string canonical)
    {
        if (canonical is "Make" or "Model")
            return doc.FirstOrDefault(pair => ShortName(pair.Key) == canonical).Value ?? "";
        return doc.TryGetValue(canonical, out var value) ? value : "";
    }

    public static ComparisonRow[] Compare(
        IReadOnlyDictionary<string, string> leftTags,
        IReadOnlyDictionary<string, string> rightTags,
        IReadOnlyDictionary<string, string>? leftDrafts = null,
        IReadOnlyDictionary<string, string>? rightDrafts = null)
    {
        var left = MergeDrafts(leftTags, leftDrafts);
        var right = MergeDrafts(rightTags, rightDrafts);
        var allRawKeys = left.Keys.Concat(right.Keys).Where(Visible).Distinct(StringComparer.Ordinal).ToArray();
        var canonicalKeys = allRawKeys.Select(Canonical).Distinct(StringComparer.Ordinal).ToArray();

        var rows = new List<ComparisonRow>(canonicalKeys.Length);
        foreach (var key in canonicalKeys)
        {
            var name = ShortName(key);
            var group = GroupName(key);
            var leftValue = Value(left, key);
            var rightValue = Value(right, key);
            var writeTag = ReadOnlyGroups.Contains(group) ? null : key;
            if (group == "Composite")
            {
                var underlying = name switch
                {
                    "LensID" => "LensModel",
                    "Aperture" => "FNumber",
                    "ShutterSpeed" => "ExposureTime",
                    _ => null
                };
                if (underlying is not null)
                {
                    writeTag = allRawKeys.FirstOrDefault(k =>
                        ShortName(k) == underlying && !ReadOnlyGroups.Contains(GroupName(k))) ?? underlying;
                }
            }
            rows.Add(new ComparisonRow(
                key,
                name,
                key is "Make" or "Model" ? "Camera" : group,
                Metadata.Category(key),
                leftValue,
                rightValue,
                !string.Equals(leftValue, rightValue, StringComparison.Ordinal),
                writeTag));
        }

        return rows
            .OrderBy(r =>
            {
                var idx = Array.IndexOf(Metadata.Categories, r.Category);
                return idx < 0 ? Metadata.Categories.Length : idx;
            })
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Tag, StringComparer.Ordinal)
            .ToArray();
    }

    public static ComparisonRow[] Filter(IEnumerable<ComparisonRow> rows, bool differencesOnly, string search)
    {
        var needle = search.Trim();
        return rows.Where(row =>
            (!differencesOnly || row.IsDifferent) &&
            (needle.Length == 0 ||
             row.Tag.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
             row.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
             row.Category.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
             row.LeftValue.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
             row.RightValue.Contains(needle, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
    }
}
