using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace MetadataTransfer.Windows;

public sealed partial class MainWindow
{
    private const string XmpClipboard = "JoongaTag.XmpTags";
    private static readonly Regex XmpTag = new(@"\AXMP-[A-Za-z0-9-]+:[A-Za-z][A-Za-z0-9-]*\z", RegexOptions.CultureInvariant);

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
        Add("Match GPX track…", async () => await MatchGpxAsync(targets()));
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
                    StageXmp(JsonSerializer.Deserialize<Dictionary<string,string>>(json) ?? [], targets());
            }
            catch (Exception error) when (error is JsonException or System.Runtime.InteropServices.ExternalException)
            {
                status.Text = "Could not read the copied XMP tags.";
            }
        });
        menu.Items.Add(new Separator());
        Add("Stage tags from XMP sidecar…", async () => await ImportSidecarAsync(targets()));
        Add("Export XMP sidecars…", async () => await ExportSidecarsAsync(targets()));
        Add("Export metadata as CSV…", async () => await ExportCsvAsync(targets()));
        menu.SubmenuOpened += (_, e) =>
        {
            if (!ReferenceEquals(e.Source, menu)) return;
            presets.Items.Clear();
            PopulateSavedWorkflows(presets.Items, targets);
            copyTags.IsEnabled = targets().Length == 1;
            try { pasteTags.IsEnabled = Clipboard.ContainsData(XmpClipboard); }
            catch (System.Runtime.InteropServices.ExternalException) { pasteTags.IsEnabled = false; }
        };
        return menu;
    }

    private static Dictionary<string,string> ValidXmp(Dictionary<string,string> tags) =>
        tags.Where(pair => XmpTag.IsMatch(pair.Key) && !pair.Key.StartsWith("XMP-x:", StringComparison.Ordinal) &&
            !pair.Key.StartsWith("XMP-xmpNote:", StringComparison.Ordinal) && !string.IsNullOrEmpty(pair.Value) &&
            pair.Value.IndexOfAny(['\r','\n','\0']) == -1)
            .ToDictionary(pair => pair.Key, pair => pair.Value);

    private async Task CopyXmpAsync(string source)
    {
        if (exif is not { } tool) return;
        await RunOperation(async token =>
        {
            var tags = ValidXmp(await tool.ReadScalarXmpAsync(source, token));
            if (tags.Count == 0) { status.Text = "No supported single-line XMP tags found."; return; }
            Clipboard.SetData(XmpClipboard, JsonSerializer.Serialize(tags));
            status.Text = $"Copied {tags.Count} scalar XMP tags.";
        }, "Reading XMP tags…");
    }

    private void StageXmp(Dictionary<string,string> tags, string[] targets)
    {
        var valid = ValidXmp(tags);
        if (valid.Count == 0) { status.Text = "No supported single-line XMP tags found."; return; }
        var operations = valid.OrderBy(pair => pair.Key).Select(pair => $"-{pair.Key}={pair.Value}").ToArray();
        foreach (var path in targets)
        {
            if (!workflowDrafts.TryGetValue(path, out var draft)) workflowDrafts[path] = draft = [];
            draft.AddRange(operations);
        }
        status.Text = $"Staged {operations.Length} XMP tags for {targets.Length} files.";
        UpdatePending();
    }

    private async Task ImportSidecarAsync(string[] targets)
    {
        if (targets.Length == 0 || exif is not { } tool) return;
        var picker = new OpenFileDialog { Title = "Stage tags from XMP sidecar", Filter = "XMP sidecars|*.xmp" };
        if (picker.ShowDialog(this) != true || !Path.GetExtension(picker.FileName).Equals(".xmp", StringComparison.OrdinalIgnoreCase)) return;
        await RunOperation(async token => StageXmp(await tool.ReadScalarXmpAsync(picker.FileName, token), targets), "Reading sidecar…");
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
            var rows = new List<Dictionary<string,string>>();
            foreach (var path in targets)
            {
                var tags = await tool.ReadAsync(path, token);
                tags.Remove("SourceFile");
                rows.Add(tags);
            }
            var keys = rows.SelectMany(row => row.Keys).Distinct().Order(StringComparer.Ordinal).ToArray();
            var lines = new[] { string.Join(",", new[]{"SourceFile"}.Concat(keys).Select(CsvCell)) }
                .Concat(rows.Select((row, index) => string.Join(",", new[]{targets[index]}.Concat(keys.Select(key => row.GetValueOrDefault(key) ?? "")).Select(CsvCell))));
            token.ThrowIfCancellationRequested();
            File.WriteAllText(picker.FileName, string.Join("\r\n", lines), new System.Text.UTF8Encoding(true));
            status.Text = $"Exported metadata for {rows.Count} files.";
        }, "Exporting metadata…");
    }

    private static string CsvCell(string value)
    {
        string trimmed = value.TrimStart();
        if (trimmed.Length > 0 && "=+-@".Contains(trimmed[0])) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
