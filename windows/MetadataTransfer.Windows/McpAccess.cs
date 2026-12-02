using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace MetadataTransfer.Windows;

public sealed partial class MainWindow
{
    private readonly string smokeDescriptor = Path.Combine(Path.GetTempPath(), $"JoongaTag-MCP-{Guid.NewGuid():N}.json");
    private string McpDescriptor => isolated ? smokeDescriptor : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Joonga Tag", "mcp-session.json");
    private CancellationTokenSource? mcpSession;
    private string? mcpToken;

    internal bool McpEnabled => mcpSession is not null;
    internal void EnableMcp()
    {
        if (McpEnabled) return;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var temporary = McpDescriptor + "." + Guid.NewGuid().ToString("N");
        try
        {
            listener.Start(8);
            Directory.CreateDirectory(Path.GetDirectoryName(McpDescriptor)!);
            File.WriteAllText(temporary, JsonSerializer.Serialize(new { token, port = ((IPEndPoint)listener.LocalEndpoint).Port }));
            File.Move(temporary, McpDescriptor, true);
            mcpToken = token;
            mcpSession = new();
            _ = ServeMcp(listener, token, mcpSession);
        }
        catch { listener.Stop(); throw; }
        finally { File.Delete(temporary); }
    }

    internal void DisableMcp()
    {
        if (mcpSession is null) return;
        mcpSession.Cancel();
        mcpSession = null;
        try
        {
            using var descriptor = JsonDocument.Parse(File.ReadAllText(McpDescriptor));
            if (descriptor.RootElement.GetProperty("token").GetString() == mcpToken) File.Delete(McpDescriptor);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException) { }
        mcpToken = null;
    }

    private async Task ServeMcp(TcpListener listener, string token, CancellationTokenSource session)
    {
        try
        {
            while (!session.IsCancellationRequested)
            {
                using var client = await listener.AcceptTcpClientAsync(session.Token);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(session.Token);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    var stream = client.GetStream();
                    var header = new byte[4];
                    await stream.ReadExactlyAsync(header, deadline.Token);
                    var length = BinaryPrimitives.ReadInt32BigEndian(header);
                    if (length is <= 0 or > 65536) continue;
                    var bytes = new byte[length];
                    await stream.ReadExactlyAsync(bytes, deadline.Token);
                    using var doc = JsonDocument.Parse(bytes);
                    var args = doc.RootElement;
                    if (session.IsCancellationRequested || args.GetProperty("token").GetString() != token) continue;
                    object response;
                    try { response = new { result = McpResult(args) }; }
                    catch (Exception e) when (e is InvalidDataException or KeyNotFoundException or InvalidOperationException or FormatException)
                    { response = new { error = e.Message }; }
                    await stream.WriteAsync(JsonSerializer.SerializeToUtf8Bytes(response), deadline.Token);
                }
                catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or JsonException or KeyNotFoundException or InvalidOperationException) { }
            }
        }
        catch (OperationCanceledException) when (session.IsCancellationRequested) { }
        catch (SocketException e) { if (mcpSession == session) { DisableMcp(); status.Text = e.Message; } }
        finally { listener.Stop(); session.Dispose(); }
    }

    private object McpResult(JsonElement args)
    {
        if (busy) throw new InvalidDataException("Joonga Tag is busy. Retry after the operation finishes.");
        switch (args.GetProperty("tool").GetString())
        {
            case "workspace":
                var offset = args.GetProperty("offset").GetInt32();
                var limit = args.GetProperty("limit").GetInt32();
                if (offset < 0 || limit is < 1 or > 200) throw new InvalidDataException("Invalid page.");
                var paths = mode == WorkspaceMode.Transfer
                    ? originalFiles.Concat(exportFiles).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray()
                    : mediaItems.Select(item => item.Path).ToArray();
                var selected = SelectedPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var pending = PendingPaths.ToHashSet(StringComparer.OrdinalIgnoreCase);
                return new { mode = mode.ToString(), total = paths.Length, files = paths.Skip(offset).Take(limit)
                    .Select(path => new { path, selected = selected.Contains(path), pending = pending.Contains(path) }).ToArray() };
            case "mode":
                var name = args.GetProperty("mode").GetString();
                if (!Enum.TryParse<WorkspaceMode>(name, out var next) || next.ToString() != name || !Enum.IsDefined(next))
                    throw new InvalidDataException("Unknown workspace.");
                SetMode(next);
                return new { mode = mode.ToString() };
            case "metadata":
                var path = args.GetProperty("path").GetString();
                var item = mediaItems.FirstOrDefault(row => row.Path == path);
                if (mode == WorkspaceMode.Transfer || item is null) throw new InvalidDataException("Choose a loaded Metadata or Map file.");
                var details = new Dictionary<string, object> { ["path"] = item.Path, ["tags"] = item.Tags, ["staged"] = drafts.GetValueOrDefault(item.Path) ?? [] };
                if (locationDrafts.TryGetValue(item.Path, out var point))
                    details["stagedLocation"] = new { latitude = point.Latitude, longitude = point.Longitude };
                return details;
            case "location":
            case "stage":
                var targets = args.GetProperty("paths").EnumerateArray().Select(p => p.GetString()).ToArray();
                var loaded = mediaItems.Select(row => row.Path).ToHashSet(StringComparer.Ordinal);
                if (exif is null || mode == WorkspaceMode.Transfer || targets.Length is < 1 or > 100 ||
                    targets.Any(p => p is null || !loaded.Contains(p)))
                    throw new InvalidDataException("Check ExifTool and choose 1–100 loaded Metadata or Map files.");
                if (args.GetProperty("tool").GetString() == "location")
                {
                    var lat = args.GetProperty("latitude").GetDouble();
                    var lon = args.GetProperty("longitude").GetDouble();
                    if (!(lat is >= -90 and <= 90 && lon is >= -180 and <= 180)) throw new InvalidDataException("Invalid GPS coordinates.");
                    var unique = targets.OfType<string>().Distinct().ToArray();
                    StageLocation(unique, lat, lon);
                    return new { stagedFiles = unique.Length };
                }
                var value = args.GetProperty("value").GetString();
                if (value is null ||
                    Encoding.UTF8.GetByteCount(value) > 4096 || value.Any(char.IsControl))
                    throw new InvalidDataException("Choose loaded media files and a single-line value up to 4096 bytes.");
                var tag = args.GetProperty("field").GetString() switch {
                    "title" => "XMP-dc:Title", "description" => "XMP-dc:Description",
                    "artist" => "XMP-dc:Creator", "copyright" => "XMP-dc:Rights",
                    _ => throw new InvalidDataException("Unsupported descriptive field.")
                };
                foreach (var target in targets.Distinct())
                {
                    if (!drafts.TryGetValue(target!, out var edits)) drafts[target!] = edits = new();
                    edits[tag] = value;
                }
                UpdatePending();
                inspector.RefreshFields();
                return new { tag, stagedFiles = targets.Distinct().Count() };
            default: throw new InvalidDataException("Unknown tool.");
        }
    }
}
