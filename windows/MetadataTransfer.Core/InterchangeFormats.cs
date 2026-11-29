using System.Text.Json;
using System.Text.RegularExpressions;

namespace MetadataTransfer.Core;

public static class InterchangeFormats
{
    private const string XmpTag = @"XMP-(?!x:|xmpNote:)[A-Za-z0-9-]+:[A-Za-z][A-Za-z0-9-]*";
    private static readonly Regex Xmp = new($@"\A{XmpTag}\z", RegexOptions.CultureInvariant);
    private static readonly Regex XmpAssignment = new($@"\A-{XmpTag}=", RegexOptions.CultureInvariant);
    private static readonly Regex Field = new(@"\A[A-Za-z][A-Za-z0-9_:#-]*\z", RegexOptions.CultureInvariant);
    private static readonly Regex CsvField = new(
        $@"\A(?:(?:IFD[01]|ExifIFD|GPS|IPTC|QuickTime|Keys|ItemList|UserData):[A-Za-z][A-Za-z0-9-]*|{XmpTag})\z",
        RegexOptions.CultureInvariant);

    public static bool ValidXmpAssignment(string operation) =>
        XmpAssignment.IsMatch(operation) && WorkflowRules.Valid(operation);

    public static bool ValidCsvField(string field) => CsvField.IsMatch(field);

    public static string[] XmpOperations(JsonElement tags)
    {
        var operations = new List<string>();
        foreach (var property in tags.EnumerateObject().Where(tag => Xmp.IsMatch(tag.Name)).OrderBy(tag => tag.Name, StringComparer.Ordinal))
        {
            var items = property.Value.ValueKind == JsonValueKind.Array ? property.Value.EnumerateArray().ToArray() : [property.Value];
            var encoded = items.Select(item => Serialize(item, false)).ToArray();
            if (encoded.All(value => value is not null))
                operations.AddRange(encoded.Select(value => $"-{property.Name}={value}"));
        }
        return operations.ToArray();
    }

    private static string? Serialize(JsonElement value, bool nested)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var fields = new List<string>();
            foreach (var property in value.EnumerateObject().OrderBy(tag => tag.Name, StringComparer.Ordinal))
            {
                if (!Field.IsMatch(property.Name) || Serialize(property.Value, true) is not { } item) return null;
                fields.Add($"{property.Name}={item}");
            }
            return "{" + string.Join(",", fields) + "}";
        }
        if (value.ValueKind == JsonValueKind.Array)
        {
            var items = value.EnumerateArray().Select(item => Serialize(item, true)).ToArray();
            return items.All(item => item is not null) ? "[" + string.Join(",", items) + "]" : null;
        }
        string? text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "True",
            JsonValueKind.False => "False",
            _ => null
        };
        if (text is null || (!nested && text.Length == 0) || text.IndexOfAny(['\r', '\n', '\0']) >= 0) return null;
        if (!nested) return text;
        return string.Concat(text.Select((character, index) =>
            "|,}]".Contains(character) || (index == 0 && "{[ \t".Contains(character)) ? "|" + character : character.ToString()));
    }

    public static string UnprotectCsv(string value) =>
        value.StartsWith('\'') && (value[1..].StartsWith('\'') || StartsFormula(value[1..])) ? value[1..] : value;

    public static string ProtectCsv(string value) => value.StartsWith('\'') || StartsFormula(value) ? "'" + value : value;

    private static bool StartsFormula(string value)
    {
        var trimmed = value.AsSpan().TrimStart();
        return !trimmed.IsEmpty && "=+-@".Contains(trimmed[0]);
    }
}
