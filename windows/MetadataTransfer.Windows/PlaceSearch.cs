using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using MetadataTransfer.Core;

namespace MetadataTransfer.Windows;

internal static class PlaceSearch
{
    private static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(12) };

    static PlaceSearch()
    {
        Client.DefaultRequestHeaders.UserAgent.ParseAdd("JoongaTag/1.0");
    }

    internal sealed record Result(string Title, double Latitude, double Longitude);

    public static async Task<Result[]> FindAsync(string query, CancellationToken cancellation)
    {
        using var response = await Client.GetAsync(
            "https://photon.komoot.io/api/?limit=6&q=" + Uri.EscapeDataString(query), cancellation);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancellation);
        using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellation);
        return Parse(document.RootElement);
    }

    internal static Result[] Parse(JsonElement response)
    {
        var results = new List<Result>();
        foreach (var feature in response.GetProperty("features").EnumerateArray())
        {
            var properties = feature.GetProperty("properties");
            var coordinates = feature.GetProperty("geometry").GetProperty("coordinates");
            if (coordinates.GetArrayLength() < 2) continue;
            var longitude = coordinates[0].GetDouble();
            var latitude = coordinates[1].GetDouble();
            if (!(latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180)) continue;

            string? Text(string key) => properties.TryGetProperty(key, out var value) &&
                value.ValueKind == JsonValueKind.String ? value.GetString() : null;

            var address = string.Join(" ", new[] { Text("housenumber"), Text("street") }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            var title = string.Join(", ", new[] { Text("name"), address, Text("city"), Text("state"), Text("country") }
                .Where(value => !string.IsNullOrWhiteSpace(value)).Distinct(StringComparer.OrdinalIgnoreCase));
            if (title.Length > 0) results.Add(new(title, latitude, longitude));
        }
        return results.Distinct().ToArray();
    }

    public static async Task<ResolvedAddress?> ReverseAsync(double latitude, double longitude, CancellationToken cancellation)
    {
        var url = string.Create(CultureInfo.InvariantCulture,
            $"https://photon.komoot.io/reverse?lat={latitude:F6}&lon={longitude:F6}");
        using var response = await Client.GetAsync(url, cancellation);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancellation);
        using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellation);
        return ParseReverse(document.RootElement);
    }

    internal static ResolvedAddress? ParseReverse(JsonElement response)
    {
        if (!response.TryGetProperty("features", out var features) || features.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var feature in features.EnumerateArray())
        {
            if (!feature.TryGetProperty("properties", out var props) || props.ValueKind != JsonValueKind.Object)
                continue;
            string Text(string key) => props.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String
                ? (val.GetString() ?? "").Trim() : "";

            var street = string.Join(" ", new[] { Text("housenumber"), Text("street") }.Where(v => v.Length > 0));
            var sub = FirstNonEmpty(Text("district"), Text("locality"), street, Text("name"));
            var city = FirstNonEmpty(Text("city"), Text("town"), Text("village"), Text("county"));
            var state = Text("state");
            var country = Text("country");
            var code = Text("countrycode").ToUpperInvariant();
            var resolved = new ResolvedAddress(sub, city, state, country, code);
            if (!resolved.IsEmpty) return resolved;
        }
        return null;
    }

    private static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
}
