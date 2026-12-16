using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace MetadataTransfer.Core;

public sealed class ExifService
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    public string Executable { get; }
    private readonly SemaphoreSlim slots = new(4);
    public ExifService(string executable) { Executable = executable; }
    public static string? Find(string? configured)
    {
        var choices = new List<string?> { configured, Path.Combine(AppContext.BaseDirectory,"tools","exiftool.exe"), Path.Combine(AppContext.BaseDirectory,"exiftool.exe") };
        choices.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator).Select(p=>Path.Combine(p,OperatingSystem.IsWindows()?"exiftool.exe":"exiftool")));
        return choices.FirstOrDefault(p=> !string.IsNullOrWhiteSpace(p) && File.Exists(p));
    }
    public async Task<(int ExitCode,string Output)> RunAsync(IEnumerable<string> args, CancellationToken cancel = default)
    {
        var (code, output, error) = await RunProcessAsync(args, cancel);
        return (code, output + (error.Length > 0 ? "\n" + error : ""));
    }
    private async Task<(int ExitCode,string Output,string Error)> RunProcessAsync(IEnumerable<string> args, CancellationToken cancel)
    {
        await slots.WaitAsync(cancel);
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(Executable)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                }
            };
            foreach (var arg in args) process.StartInfo.ArgumentList.Add(arg);
            process.Start();
            var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
            using var registration = cancel.Register(()=> { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) {} });
            await process.WaitForExitAsync();
            var output = await stdout; var error = await stderr;
            cancel.ThrowIfCancellationRequested();
            return (process.ExitCode, output, error);
        }
        finally { slots.Release(); }
    }
    private async Task<(int ExitCode,string Output,string Error)> RunWithUtf8ArgsAsync(IEnumerable<string> args, CancellationToken cancel = default)
    {
        var argumentFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllLinesAsync(argumentFile, args, Utf8NoBom, cancel);
            return await RunProcessAsync(["-charset", "filename=UTF8", "-@", argumentFile], cancel);
        }
        finally
        {
            try { File.Delete(argumentFile); } catch (IOException) { }
        }
    }
    public async Task<Dictionary<string,string>> ReadAsync(string path, CancellationToken cancel = default)
    {
        var (code, output, error) = await RunWithUtf8ArgsAsync(["-j","-G1","-s",Path.GetFullPath(path)],cancel);
        if (code != 0) throw new IOException(Path.GetFileName(path) + ": " + output + error);
        using var doc = JsonDocument.Parse(output);
        return doc.RootElement[0].EnumerateObject().ToDictionary(p => p.Name, p => TagValueSupport.FormatExifValue(p.Value));
    }

    public async Task<Dictionary<string,string>> ReadScalarXmpAsync(string path, CancellationToken cancel)
    {
        var (code, output, error) = await RunWithUtf8ArgsAsync(["-j", "-G1", "-s", "-XMP:all", Path.GetFullPath(path)], cancel);
        if (code != 0) throw new IOException(error);
        using var document = JsonDocument.Parse(output);
        return document.RootElement[0].EnumerateObject()
            .Where(property => property.Name.StartsWith("XMP-", StringComparison.Ordinal) &&
                property.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            .ToDictionary(property => property.Name, property => property.Value.ToString());
    }

    public async Task<string[]> ReadXmpOperationsAsync(string path, CancellationToken cancel)
    {
        var (code, output, error) = await RunWithUtf8ArgsAsync(
            ["-j", "-struct", "-G1", "-s", "-a", "-XMP:all", Path.GetFullPath(path)], cancel);
        if (code != 0) throw new IOException(error);
        using var document = JsonDocument.Parse(output);
        return InterchangeFormats.XmpOperations(document.RootElement[0]);
    }

    public async Task<OperationResult> ExportXmpAsync(string path, string destination, CancellationToken cancel)
    {
        if (File.Exists(destination)) return new(path, false, "Skipped existing sidecar: " + destination);
        var (code, output, error) = await RunWithUtf8ArgsAsync(
            ["-o", Path.GetFullPath(destination), Path.GetFullPath(path)], cancel);
        return new(path, code == 0 && File.Exists(destination), output + error);
    }

    public async Task<Dictionary<string, (Dictionary<string,string> Tags, GeoPoint? Location)>> ReadWorkspaceBatchAsync(
        IReadOnlyList<string> paths, CancellationToken cancel)
    {
        var metadata = await ReadMetadataBatchAsync(paths, cancel, coordinateFormat: "%+.8f");
        return metadata.ToDictionary(entry => entry.Key,
            entry => (entry.Value, WorkspaceLocation(entry.Key, entry.Value)), StringComparer.OrdinalIgnoreCase);
    }

    public async Task<Dictionary<string, Dictionary<string,string>>> ReadMetadataBatchAsync(
        IEnumerable<string> paths, CancellationToken cancel, IEnumerable<string>? fields = null, string? coordinateFormat = null)
    {
        var result = new Dictionary<string, Dictionary<string,string>>(StringComparer.OrdinalIgnoreCase);
        var options = new List<string> { "-j", "-G1", "-s" };
        if (coordinateFormat is not null) options.AddRange(["-c", coordinateFormat]);
        if (fields is not null) options.AddRange(fields.Select(field => "-" + field));
        foreach (var batch in paths.Chunk(60))
        {
            cancel.ThrowIfCancellationRequested();
            var (_, output, error) = await RunWithUtf8ArgsAsync(options.Concat(batch.Select(Path.GetFullPath)), cancel);
            if (string.IsNullOrWhiteSpace(output) && batch.All(path => !File.Exists(path))) continue;
            if (string.IsNullOrWhiteSpace(output)) throw new IOException(error);
            using var document = JsonDocument.Parse(output);
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("SourceFile", out var source) || source.GetString() is not string file ||
                    item.TryGetProperty("ExifTool:Error", out _) || item.TryGetProperty("Error", out _)) continue;
                result[Path.GetFullPath(file)] = item.EnumerateObject().ToDictionary(p => p.Name, p => TagValueSupport.FormatExifValue(p.Value));
            }
        }
        return result;
    }

    private static GeoPoint? WorkspaceLocation(string path, Dictionary<string,string> tags)
    {
        static bool Number(string? value, out double number) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        static double Signed(double number, string? reference, char negative) =>
            reference?.StartsWith(negative.ToString(), StringComparison.OrdinalIgnoreCase) == true ? -Math.Abs(number) : number;

        if (!Number(tags.GetValueOrDefault("Composite:GPSLatitude"), out var latitude) ||
            !Number(tags.GetValueOrDefault("Composite:GPSLongitude"), out var longitude))
        {
            if (!Number(tags.GetValueOrDefault("GPS:GPSLatitude"), out latitude) ||
                !Number(tags.GetValueOrDefault("GPS:GPSLongitude"), out longitude))
                return null;
            latitude = Signed(latitude, tags.GetValueOrDefault("GPS:GPSLatitudeRef"), 'S');
            longitude = Signed(longitude, tags.GetValueOrDefault("GPS:GPSLongitudeRef"), 'W');
        }
        return latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180
            ? new(path, latitude, longitude, GeoLocationTools.ParseAltitude(tags), GeoLocationTools.ParseHeading(tags))
            : null;
    }
    public async Task<GeoPoint?> LocationAsync(string path, CancellationToken cancel = default)
    {
        var (code, output, _) = await RunWithUtf8ArgsAsync(["-j","-n","-GPSLatitude","-GPSLongitude",Path.GetFullPath(path)],cancel);
        if(code != 0) return null;
        using var doc = JsonDocument.Parse(output);
        var item = doc.RootElement[0];
        if(item.TryGetProperty("GPSLatitude",out var lat) && item.TryGetProperty("GPSLongitude",out var lon) &&
           double.TryParse(lat.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var latitude) &&
           double.TryParse(lon.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var longitude) &&
           latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180)
            return new(path,latitude,longitude);
        return null;
    }
    public async Task<OperationResult> WriteLocationAsync(string path, double latitude, double longitude, IEnumerable<string>? alongside = null, bool preserveFileModifyDate = true, bool keepOriginalBackups = true)
    {
        if (!(latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180))
            throw new ArgumentOutOfRangeException(nameof(latitude), "Coordinates are outside the valid geographic range.");

        var extension = Path.GetExtension(path).ToLowerInvariant();
        string[] operations = extension is ".mp4" or ".mov" or ".m4v" or ".3gp" or ".3g2" or ".qt"
            ? [FormattableString.Invariant($"-Keys:GPSCoordinates#={latitude:F7} {longitude:F7}")]
            : [
                FormattableString.Invariant($"-EXIF:GPSLatitude#={Math.Abs(latitude):F7}"),
                $"-EXIF:GPSLatitudeRef={(latitude < 0 ? "S" : "N")}",
                FormattableString.Invariant($"-EXIF:GPSLongitude#={Math.Abs(longitude):F7}"),
                $"-EXIF:GPSLongitudeRef={(longitude < 0 ? "W" : "E")}"
            ];

        var result = await WriteAsync(path, alongside is null ? operations : alongside.Concat(operations), preserveFileModifyDate, keepOriginalBackups);
        if (!result.Success) return result;
        var point = await LocationAsync(path);
        var verified = point is not null &&
            Math.Abs(point.Latitude - latitude) < 0.000001 && Math.Abs(point.Longitude - longitude) < 0.000001;
        return result with
        {
            Success = verified,
            Output = result.Output + (verified ? "\nGPS coordinates verified." : "\nCould not verify the GPS coordinates after writing.")
        };
    }
    public async Task<OperationResult> WriteAsync(string path, IEnumerable<string> operations, bool preserveFileModifyDate = true, bool keepOriginalBackups = true)
    {
        var rawArgs = operations.ToList();
        if (rawArgs.Count == 0 || rawArgs.Any(x => !WorkflowRules.ValidWriteOperation(x)))
            throw new InvalidDataException("Only metadata assignments and tag-copy operations are allowed.");

        var args = rawArgs;
        var tempFiles = new List<string>();
        try
        {
            for (var i = 0; i < args.Count; i++)
            {
                var op = args[i];
                if (!op.StartsWith('-') || op.Contains('<') || op.Contains('>')) continue;
                var eq = op.IndexOf('=');
                if (eq <= 1) continue;
                var value = op[(eq + 1)..];
                if (value.Contains('\n') || value.Contains('\r'))
                {
                    var tag = op[1..eq];
                    var temp = Path.GetTempFileName();
                    await File.WriteAllTextAsync(temp, value, Utf8NoBom);
                    tempFiles.Add(temp);
                    args[i] = $"-{tag}<={temp}";
                }
            }

            var expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var op in args)
            {
                var index = op.IndexOf('='); if (index < 0) continue;
                var prefix = op[..index];
                if (prefix.EndsWith('<') || prefix.EndsWith('>')) continue;
                var tag = prefix[1..];
                if (tag.Split(':').Last().ToLowerInvariant() is "make" or "model") expected[tag] = op[(index + 1)..];
            }
            if (expected.Count > 0)
            {
                var existing = await ReadAsync(path);
                foreach (var (tag, value) in expected.Where(x => !x.Key.Contains(':')))
                {
                    if (new[] { ".mp4", ".mov", ".m4v", ".3gp", ".3g2", ".qt" }.Contains(Path.GetExtension(path).ToLowerInvariant()))
                        args.Add($"-Keys:{tag}={value}");
                    foreach (var key in existing.Keys.Where(k => k.Contains(':') && k.Split(':').Last().Equals(tag, StringComparison.OrdinalIgnoreCase) && new[] { "IFD0", "XMP-tiff", "Keys", "UserData", "ItemList" }.Contains(k.Split(':')[0])))
                        args.Add($"-{key}={value}");
                }
            }

            var flags = new List<string>();
            if (preserveFileModifyDate) flags.Add("-P");
            if (!keepOriginalBackups) flags.Add("-overwrite_original");

            var (code, stdout, stderr) = await RunWithUtf8ArgsAsync(flags.Concat(args).Append(Path.GetFullPath(path)));
            var output = stdout + (stderr.Length > 0 ? "\n" + stderr : "");
            var success = code == 0 && !output.Contains("Warning:") && !output.Contains("Error:");
            if (success && expected.Count > 0)
            {
                var readback = await ReadAsync(path);
                foreach (var (tag, value) in expected)
                {
                    var actual = readback.Where(x => tag.Contains(':') ? x.Key.Equals(tag, StringComparison.OrdinalIgnoreCase) : x.Key.Split(':').Last().Equals(tag, StringComparison.OrdinalIgnoreCase)).Select(x => x.Value).ToArray();
                    var correct = value.Length == 0 ? actual.Length == 0 : actual.Length > 0 && actual.All(v => v == value);
                    success &= correct; output += $"\n{tag}: {(correct ? "verified" : "VERIFICATION FAILED")}";
                }
            }
            return new(path, success, output);
        }
        finally
        {
            foreach (var temp in tempFiles)
            {
                try { File.Delete(temp); } catch (IOException) { }
            }
        }
    }
    public async Task<OperationResult> CopyAsync(Match pair, bool preserveFileModifyDate = true, bool keepOriginalBackups = true)
    {
        if (!pair.Matched || string.Equals(Matching.CanonicalPath(pair.Original!), Matching.CanonicalPath(pair.Export!), StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("This pair cannot be copied safely.");
        var flags = new List<string>();
        if (preserveFileModifyDate) flags.Add("-P");
        if (!keepOriginalBackups) flags.Add("-overwrite_original");
        flags.AddRange(["-TagsFromFile", Path.GetFullPath(pair.Original!), "-all:all", Path.GetFullPath(pair.Export!)]);
        var (code, stdout, stderr) = await RunWithUtf8ArgsAsync(flags);
        var output = stdout + (stderr.Length > 0 ? "\n" + stderr : "");
        return new(pair.Export!, code == 0 && !output.Contains("Warning:") && !output.Contains("Error:"), output);
    }

    public async Task<byte[]?> ExtractBinaryTagAsync(string path, string tag, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(tag) || !File.Exists(path)) return null;
        await slots.WaitAsync(cancel);
        var argumentFile = Path.GetTempFileName();
        try
        {
            await File.WriteAllLinesAsync(argumentFile, ["-b", "-" + tag, Path.GetFullPath(path)], Utf8NoBom, cancel);
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(Executable)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                }
            };
            process.StartInfo.ArgumentList.Add("-charset");
            process.StartInfo.ArgumentList.Add("filename=UTF8");
            process.StartInfo.ArgumentList.Add("-@");
            process.StartInfo.ArgumentList.Add(argumentFile);
            process.Start();
            using var registration = cancel.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch (InvalidOperationException) { } });
            var memory = new MemoryStream();
            var copyTask = process.StandardOutput.BaseStream.CopyToAsync(memory, cancel);
            var stderrTask = process.StandardError.ReadToEndAsync(cancel);
            await Task.WhenAll(copyTask, stderrTask);
            await process.WaitForExitAsync(cancel);
            if (process.ExitCode != 0 || memory.Length == 0 || memory.Length > 35_000_000) return null;
            return memory.ToArray();
        }
        finally
        {
            try { File.Delete(argumentFile); } catch (IOException) { }
            slots.Release();
        }
    }

    public async Task<(byte[] Data, string Format)?> ExtractEmbeddedPreviewAsync(string path, IEnumerable<string> tags, CancellationToken cancel = default)
    {
        foreach (var tag in tags)
        {
            cancel.ThrowIfCancellationRequested();
            var bytes = await ExtractBinaryTagAsync(path, tag, cancel);
            if (MediaSupport.DetectImageFormat(bytes) is { } format)
                return (bytes!, format);
        }
        return null;
    }
}
