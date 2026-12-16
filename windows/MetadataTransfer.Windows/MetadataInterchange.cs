using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Microsoft.VisualBasic.FileIO;
using MetadataTransfer.Core;

namespace MetadataTransfer.Windows;

public sealed partial class MainWindow
{
    private const string XmpClipboard = "JoongaTag.XmpTags.v2";

    private MenuItem MetadataMenu(Func<string[]> targets)
    {
        var menu = new MenuItem { Header = "Metadata" };
        var presets = new MenuItem { Header = "Stage saved preset" };
        menu.Items.Add(presets);
        menu.Items.Add(new Separator());
        MenuItem Add(string title, Action action)
        {
            var item = new MenuItem { Header = title };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
            return item;
        }
        Add("Adjust timestamps…", async () => await AdjustTimestampsAsync(targets()));
        Add("Parse dates from filenames…", async () => await ParseFilenameDatesAsync(targets()));
        Add("Sync file dates to capture date…", async () => await SyncFileDatesAsync(targets()));
        Add("Match GPS track…", async () => await MatchGpxAsync(targets()));
        Add("Resolve missing GPS…", async () => await ResolveMissingGpsAsync(targets()));
        Add("Reverse geocode locations…", async () => await ReverseGeocodeAsync(targets()));
        Add("Set altitude & heading…", () => SetAltitudeAndHeading(targets()));
        Add("Remove location", () => RemoveLocation(targets()));
        menu.Items.Add(new Separator());
        Add("Batch find & replace…", async () => await BatchFindReplaceAsync(targets()));
        var compareFiles = Add("Compare selected files…", async () => await CompareSelectedFilesAsync());
        Add("Strip metadata…", () => StripMetadata(targets()));
        var setArtwork = Add("Set cover artwork…", async () => await StageCoverArtworkAsync(targets(), false));
        var removeArtwork = Add("Remove cover artwork", async () => await StageCoverArtworkAsync(targets(), true));
        var extractArtwork = Add("Extract cover artwork…", async () => await ExtractCoverArtworkAsync(targets()));
        var colourThumb = new MenuItem { Header = "Colour & thumbnail" };
        var assignIcc = new MenuItem { Header = "Assign ICC profile…" };
        assignIcc.Click += (_, _) => AssignIccProfile(targets());
        var removeIcc = new MenuItem { Header = "Remove ICC profile" };
        removeIcc.Click += (_, _) => RemoveIccProfile(targets());
        var extractThumbs = new MenuItem { Header = "Extract embedded thumbnails…" };
        extractThumbs.Click += async (_, _) => await ExtractThumbnailsAsync(targets());
        var removeThumbs = new MenuItem { Header = "Remove embedded thumbnail" };
        removeThumbs.Click += (_, _) => RemoveEmbeddedThumbnail(targets());
        colourThumb.Items.Add(assignIcc);
        colourThumb.Items.Add(removeIcc);
        colourThumb.Items.Add(new Separator());
        colourThumb.Items.Add(extractThumbs);
        colourThumb.Items.Add(removeThumbs);
        menu.Items.Add(colourThumb);
        menu.Items.Add(new Separator());
        var copyTags = Add("Copy XMP tags", async () =>
        {
            if (targets() is [var source]) await CopyXmpAsync(source);
        });
        var pasteTags = Add("Stage copied XMP tags", () =>
        {
            try
            {
                if (Clipboard.GetData(XmpClipboard) is string json)
                    StageXmp(JsonSerializer.Deserialize<string[]>(json) ?? [], targets());
            }
            catch (Exception error) when (error is JsonException or System.Runtime.InteropServices.ExternalException)
            {
                status.Text = "Could not read the copied XMP tags.";
            }
        });
        menu.Items.Add(new Separator());
        Add("Stage tags from XMP sidecar…", async () => await ImportSidecarAsync(targets()));
        Add("Match adjacent XMP sidecars…", async () => await MatchSidecarsAsync(targets()));
        Add("Export XMP sidecars…", async () => await ExportSidecarsAsync(targets()));
        Add("Import metadata from CSV…", async () => await ImportCsvAsync(targets()));
        Add("Export metadata as CSV…", async () => await ExportCsvAsync(targets()));
        menu.SubmenuOpened += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, menu)) return;
            presets.Items.Clear();
            PopulateSavedWorkflows(presets.Items, targets);
            copyTags.IsEnabled = targets().Length == 1;
            compareFiles.IsEnabled = CanCompareSelectedFiles();
            extractArtwork.IsEnabled = targets().Length > 0;
            setArtwork.IsEnabled = removeArtwork.IsEnabled = ArtworkTargets(targets()).Length > 0;
            try { pasteTags.IsEnabled = Clipboard.ContainsData(XmpClipboard); }
            catch (System.Runtime.InteropServices.ExternalException) { pasteTags.IsEnabled = false; }
        };
        return menu;
    }

    private async Task CopyXmpAsync(string source)
    {
        if (exif is not { } tool) return;
        await RunOperation(async token =>
        {
            var operations = await tool.ReadXmpOperationsAsync(source, token);
            if (operations.Length == 0) { status.Text = "No supported XMP tags found."; return; }
            Clipboard.SetData(XmpClipboard, JsonSerializer.Serialize(operations));
            status.Text = "Copied XMP tags.";
        }, "Reading XMP tags…");
    }

    private void StageXmp(string[] operations, string[] targets)
    {
        if (operations.Length == 0 || operations.Any(operation => operation is null || !InterchangeFormats.ValidXmpAssignment(operation)))
        { status.Text = "No supported XMP tags found."; return; }
        _ = ApplyWorkflow(operations, targets);
        status.Text = $"Staged XMP tags for {targets.Length} files.";
    }

    private async Task ImportSidecarAsync(string[] targets)
    {
        if (targets.Length == 0 || exif is not { } tool) return;
        var picker = new OpenFileDialog { Title = "Stage tags from XMP sidecar", Filter = "XMP sidecars|*.xmp" };
        if (picker.ShowDialog(this) != true || !Path.GetExtension(picker.FileName).Equals(".xmp", StringComparison.OrdinalIgnoreCase)) return;
        string[]? operations = null;
        await RunOperation(async token => operations = await tool.ReadXmpOperationsAsync(picker.FileName, token), "Reading sidecar…");
        if (operations is not null) StageXmp(operations, targets);
    }

    private async Task MatchSidecarsAsync(string[] targets)
    {
        if (targets.Length == 0 || exif is not { } tool) return;
        await RunOperation(async token =>
        {
            var counts = targets.GroupBy(path => Path.ChangeExtension(path, null), StringComparer.OrdinalIgnoreCase)
                .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
            var changes = new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
            var rows = new List<BatchReviewRow>();
            foreach (var path in targets)
            {
                var candidate = path + ".xmp";
                if (!File.Exists(candidate))
                    candidate = counts[Path.ChangeExtension(path, null)] == 1 ? Path.ChangeExtension(path, ".xmp") : "";
                if (!File.Exists(candidate))
                {
                    rows.Add(new(path, ["No unambiguous sidecar."]));
                    continue;
                }
                string[] operations;
                try { operations = await tool.ReadXmpOperationsAsync(candidate, token); }
                catch (Exception error) when (error is IOException or JsonException)
                {
                    rows.Add(new(path, [$"Could not read {Path.GetFileName(candidate)}."]));
                    continue;
                }
                if (operations.Length > 0) changes.Add(path, operations);
                rows.Add(new(path, operations.Length > 0 ? [Path.GetFileName(candidate), ..operations] :
                    [$"No supported tags in {Path.GetFileName(candidate)}."], operations.Length > 0));
            }
            token.ThrowIfCancellationRequested();
            status.Text = "";
            var selected = ReviewBatch("Review sidecar matches", rows);
            if (selected.Count == 0) return;
            foreach (var (path, operations) in changes)
            {
                if (!selected.Contains(path)) continue;
                if (!workflowDrafts.TryGetValue(path, out var draft)) workflowDrafts[path] = draft = [];
                draft.AddRange(operations);
            }
            status.Text = $"Staged matching sidecars for {selected.Count} files.";
            UpdatePending();
        }, "Finding XMP sidecars…");
    }

    private async Task ImportCsvAsync(string[] targets)
    {
        if (targets.Length == 0 || exif is not { } tool) return;
        var picker = new OpenFileDialog { Title = "Choose a metadata CSV", Filter = "CSV|*.csv" };
        if (picker.ShowDialog(this) != true) return;
        await RunOperation(async token =>
        {
            using var parser = new TextFieldParser(picker.FileName) { TrimWhiteSpace = false };
            parser.SetDelimiters(",");
            var header = parser.ReadFields() ?? [];
            var pathIndex = Array.IndexOf(header, "SourceFile");
            if (pathIndex < 0) throw new InvalidDataException("Choose a CSV with a SourceFile column.");
            if (header.Distinct(StringComparer.OrdinalIgnoreCase).Count() != header.Length)
                throw new InvalidDataException("Each CSV column must have a unique name.");
            var inputRows = new Dictionary<string, List<string[]>>(StringComparer.OrdinalIgnoreCase);
            int record = 1;
            while (!parser.EndOfData)
            {
                token.ThrowIfCancellationRequested();
                if (parser.ReadFields() is not { } row) break;
                record++;
                if (row.Length != header.Length)
                    throw new InvalidDataException($"CSV record {record} has {row.Length} fields. Expected {header.Length}.");
                var path = InterchangeFormats.UnprotectCsv(row[pathIndex]);
                if (!inputRows.TryGetValue(path, out var list)) inputRows[path] = list = [];
                list.Add(row);
            }
            var columns = Enumerable.Range(0, header.Length).Where(index => InterchangeFormats.ValidCsvField(header[index])).ToArray();
            if (columns.Length == 0) throw new InvalidDataException("The CSV has no supported metadata columns.");
            var changes = new Dictionary<string, Dictionary<string,string>>(StringComparer.OrdinalIgnoreCase);
            var rows = new List<BatchReviewRow>();
            var metadata = await tool.ReadMetadataBatchAsync(
                targets.Where(path => inputRows.TryGetValue(path, out var matches) && matches.Count == 1), token);
            foreach (var path in targets)
            {
                if (!inputRows.TryGetValue(path, out var matches) || matches.Count != 1)
                {
                    rows.Add(new(path, [matches is null ? "No matching SourceFile." : "Duplicate SourceFile rows."]));
                    continue;
                }
                if (!metadata.TryGetValue(path, out var current))
                {
                    rows.Add(new(path, ["Could not read metadata."]));
                    continue;
                }
                if (drafts.TryGetValue(path, out var previous))
                    foreach (var (tag, value) in previous) current[tag] = value;
                var row = matches[0];
                var edits = new Dictionary<string,string>();
                var details = new List<string>();
                foreach (var index in columns)
                {
                    var tag = header[index];
                    var value = InterchangeFormats.UnprotectCsv(row[index]);
                    var before = current.GetValueOrDefault(tag);
                    if (value.Length == 0 || value.StartsWith('[') || value.StartsWith('{') ||
                        value.IndexOfAny(['\r', '\n', '\0']) >= 0 || before == value) continue;
                    edits[tag] = value;
                    details.Add($"{tag}  {before ?? "Not set"} → {value}");
                }
                if (edits.Count > 0) changes.Add(path, edits);
                rows.Add(new(path, details.Count == 0 ? ["No supported changes."] : details.ToArray(), edits.Count > 0));
            }
            token.ThrowIfCancellationRequested();
            status.Text = "";
            var selected = ReviewBatch("Review CSV changes", rows);
            if (selected.Count == 0) return;
            foreach (var (path, edits) in changes)
            {
                if (!selected.Contains(path)) continue;
                if (!drafts.TryGetValue(path, out var draft)) drafts[path] = draft = [];
                foreach (var (tag, value) in edits) draft[tag] = value;
            }
            status.Text = $"Staged CSV changes for {selected.Count} files.";
            UpdatePending();
        }, "Reading metadata CSV…");
    }

    private async Task ExportSidecarsAsync(string[] targets)
    {
        if (targets.Length == 0 || exif is not { } tool) return;
        var picker = new OpenFolderDialog { Title = "Export XMP sidecars" };
        if (picker.ShowDialog(this) != true) return;
        await Batch(targets, path => tool.ExportXmpAsync(path, Path.Combine(picker.FolderName, Path.GetFileName(path) + ".xmp"), CancellationToken.None),
            "Exporting XMP sidecars");
    }

    private async Task ExportCsvAsync(string[] targets)
    {
        if (targets.Length == 0 || exif is not { } tool) return;
        var picker = new SaveFileDialog { Title = "Export metadata as CSV", Filter = "CSV|*.csv", FileName = "Metadata.csv" };
        if (picker.ShowDialog(this) != true) return;
        await RunOperation(async token =>
        {
            var metadata = await tool.ReadMetadataBatchAsync(targets, token);
            if (metadata.Count == 0) throw new InvalidDataException("No metadata could be read.");
            var readable = targets.Where(metadata.ContainsKey).ToArray();
            var rows = readable.Select(path => metadata[path]).ToArray();
            foreach (var row in rows) row.Remove("SourceFile");
            var keys = rows.SelectMany(row => row.Keys).Distinct().Order(StringComparer.Ordinal).ToArray();
            var lines = new[] { string.Join(",", new[]{"SourceFile"}.Concat(keys).Select(CsvCell)) }
                .Concat(rows.Select((row, index) => string.Join(",", new[]{readable[index]}.Concat(keys.Select(key => row.GetValueOrDefault(key) ?? "")).Select(CsvCell))));
            token.ThrowIfCancellationRequested();
            File.WriteAllText(picker.FileName, string.Join("\r\n", lines), new System.Text.UTF8Encoding(true));
            status.Text = $"Exported metadata for {rows.Length} of {targets.Length} files.";
        }, "Exporting metadata…");
    }

    private static string CsvCell(string value)
    {
        return "\"" + InterchangeFormats.ProtectCsv(value).Replace("\"", "\"\"") + "\"";
    }
}
