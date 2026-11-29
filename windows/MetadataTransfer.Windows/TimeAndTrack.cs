using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MetadataTransfer.Core;
using Microsoft.Win32;

namespace MetadataTransfer.Windows;

public sealed partial class MainWindow
{
    private async Task AdjustTimestampsAsync(string[] paths)
    {
        if (paths.Length == 0 || exif is not { } tool || TimeOptions(false) is not { } options) return;
        await RunOperation(async token =>
        {
            var changes = new Dictionary<string, Dictionary<string,string>>(StringComparer.OrdinalIgnoreCase);
            var rows = new List<(string Path, IEnumerable<string> Details)>();
            foreach (var path in paths)
            {
                var tags = await tool.ReadAsync(path, token);
                if (drafts.TryGetValue(path, out var pending))
                    foreach (var (tag, value) in pending) tags[tag] = value;
                var edits = new Dictionary<string,string>();
                var summary = new List<string>();
                foreach (var field in CaptureTimestamp.Fields)
                {
                    if (!tags.TryGetValue(field, out var raw) || CaptureTimestamp.Parse(raw) is not { } stamp) continue;
                    var inlineZone = field.StartsWith("XMP-") || field.StartsWith("Keys:") ? options.Zone : null;
                    string updated;
                    try { updated = stamp.Shifted(options.Seconds, inlineZone); }
                    catch (ArgumentOutOfRangeException) { continue; }
                    if (updated != raw)
                    {
                        edits[field] = updated;
                        summary.Add($"{field}  {raw} → {updated}");
                    }
                    if (options.Zone is { } zone && CaptureTimestamp.ExifOffsets.TryGetValue(field, out var offset)
                        && tags.GetValueOrDefault(offset) != zone)
                    {
                        edits[offset] = zone;
                        summary.Add($"{offset}  {tags.GetValueOrDefault(offset) ?? "Not set"} → {zone}");
                    }
                }
                if (edits.Count > 0) changes.Add(path, edits);
                rows.Add((path, summary.Count > 0 ? summary : ["No supported timestamp changes."]));
            }
            token.ThrowIfCancellationRequested();
            if (!ReviewBatch("Review timestamp changes", rows, changes.Count > 0)) return;
            foreach (var (path, edits) in changes)
            {
                if (!drafts.TryGetValue(path, out var draft)) drafts[path] = draft = [];
                foreach (var (tag, value) in edits) draft[tag] = value;
            }
            status.Text = $"Staged timestamp changes for {changes.Count} of {paths.Length} files.";
            UpdatePending();
        }, "Reading timestamps…");
    }

    private async Task MatchGpxAsync(string[] paths)
    {
        if (paths.Length == 0 || exif is not { } tool) return;
        var picker = new OpenFileDialog { Title = "Choose a GPX track", Filter = "GPS tracks|*.gpx" };
        if (picker.ShowDialog(this) != true || TimeOptions(true) is not { } options ||
            CaptureTimestamp.Offset(options.Zone ?? "+00:00") is not { } offset) return;
        await RunOperation(async token =>
        {
            var track = await Task.Run(() => new GpxTrack(picker.FileName), token);
            var changes = new List<GeoPoint>();
            var rows = new List<(string Path, IEnumerable<string> Details)>();
            foreach (var path in paths)
            {
                var tags = await tool.ReadAsync(path, token);
                if (drafts.TryGetValue(path, out var pending))
                    foreach (var (tag, value) in pending) tags[tag] = value;
                var time = CaptureTimestamp.Instant(tags, offset, options.Seconds);
                var point = time is { } instant ? track.LocationAt(path, instant) : null;
                if (point is not null) changes.Add(point);
                var detail = point is not null ? FormattableString.Invariant($"{point.Latitude:F7}, {point.Longitude:F7}") :
                    time is null ? "No usable capture timestamp." : "No track point near capture time.";
                rows.Add((path, [detail]));
            }
            token.ThrowIfCancellationRequested();
            if (!ReviewBatch("Review GPX matches", rows, changes.Count > 0)) return;
            foreach (var point in changes) locationDrafts[point.Path] = point;
            status.Text = $"Staged locations for {changes.Count} of {paths.Length} files.";
            UpdatePending();
        }, "Matching capture times to GPX…");
    }

    private (int Seconds, string? Zone)? TimeOptions(bool track)
    {
        var title = track ? "Match GPX track" : "Adjust timestamps";
        var dialog = UI.Window(title, 470, 350, this);
        dialog.SizeToContent = SizeToContent.Height;
        dialog.ResizeMode = ResizeMode.NoResize;
        var content = new StackPanel { Margin = new Thickness(24) };
        content.Children.Add(UI.Text(title, 20, true));
        content.Children.Add(UI.Text(track
            ? "The UTC offset is used when a camera timestamp has no time zone."
            : "A replacement offset assigns the time zone without converting the clock time. QuickTime UTC timestamps are only shifted."));
        content.Children.Add(UI.Text("Clock correction (seconds)"));
        var correction = UI.Input("Clock correction (seconds)", "0");
        content.Children.Add(correction);
        var zoneLabel = track ? "Camera UTC offset" : "Replacement UTC offset (optional)";
        content.Children.Add(UI.Text(zoneLabel));
        var zone = UI.Input(zoneLabel, track ? "+00:00" : "");
        content.Children.Add(zone);
        var error = UI.Text("");
        content.Children.Add(error);
        (int Seconds, string? Zone)? result = null;
        var review = UI.Button("Review", () =>
        {
            var raw = zone.Text.Trim();
            if (int.TryParse(correction.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) &&
                seconds is >= -31_536_000 and <= 31_536_000 &&
                ((!track && raw.Length == 0) || (raw != "Z" && CaptureTimestamp.Offset(raw) is not null)))
            {
                result = (seconds, raw.Length == 0 ? null : raw);
                dialog.DialogResult = true;
            }
            else error.Text = "Enter signed seconds within one year and an offset like +01:00 or -07:30.";
        });
        review.IsDefault = true;
        review.SetResourceReference(StyleProperty, "JoongaAccentButtonStyle");
        var cancel = UI.Button("Cancel", () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        content.Children.Add(UI.Horizontal(review, cancel));
        dialog.Content = content;
        dialog.ShowDialog();
        return result;
    }

    private bool ReviewBatch(string title, IEnumerable<(string Path, IEnumerable<string> Details)> rows, bool canStage)
    {
        var dialog = UI.Window(title, 740, 440, this);
        var content = new DockPanel { Margin = new Thickness(24) };
        var heading = UI.Text(title, 20, true);
        DockPanel.SetDock(heading, Dock.Top);
        content.Children.Add(heading);
        var info = UI.Text("Staged edits are written when you choose Save Changes.");
        info.Margin = new Thickness(0, 4, 0, 12);
        DockPanel.SetDock(info, Dock.Top);
        content.Children.Add(info);
        var accept = UI.Button(canStage ? "Stage changes" : "Done", () => dialog.DialogResult = true);
        accept.SetResourceReference(StyleProperty, "JoongaAccentButtonStyle");
        var actions = UI.Horizontal(accept);
        if (canStage)
        {
            var cancel = UI.Button("Cancel", () => dialog.DialogResult = false);
            cancel.IsCancel = true;
            actions.Children.Add(cancel);
        }
        DockPanel.SetDock(actions, Dock.Bottom);
        content.Children.Add(actions);
        var report = UI.Input("Review changes", string.Join("\r\n\r\n", rows.Select(row =>
            string.Join("\r\n", new[] { row.Path }.Concat(row.Details.Select(detail => "  " + detail))))), true);
        report.IsReadOnly = true;
        content.Children.Add(report);
        dialog.Content = content;
        return dialog.ShowDialog() == true && canStage;
    }
}
