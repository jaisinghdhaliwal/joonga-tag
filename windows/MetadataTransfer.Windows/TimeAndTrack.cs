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
            var rows = new List<BatchReviewRow>();
            var metadata = await tool.ReadMetadataBatchAsync(paths, token, CaptureTimestamp.Fields.Concat(CaptureTimestamp.ExifOffsets.Values));
            foreach (var path in paths)
            {
                if (!metadata.TryGetValue(path, out var tags))
                {
                    rows.Add(new(path, ["Could not read metadata."]));
                    continue;
                }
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
                        summary.Add($"{field}\r\n{raw} → {updated}");
                    }
                    if (options.Zone is { } zone && CaptureTimestamp.ExifOffsets.TryGetValue(field, out var offset)
                        && tags.GetValueOrDefault(offset) != zone)
                    {
                        edits[offset] = zone;
                        summary.Add($"{offset}\r\n{tags.GetValueOrDefault(offset) ?? "Not set"} → {zone}");
                    }
                }
                if (edits.Count > 0) changes.Add(path, edits);
                rows.Add(new(path, summary.Count > 0 ? summary.ToArray() : ["No supported timestamp changes."], edits.Count > 0));
            }
            token.ThrowIfCancellationRequested();
            status.Text = "";
            var selected = ReviewBatch("Review timestamp changes", rows);
            if (selected.Count == 0) return;
            foreach (var (path, edits) in changes)
            {
                if (!selected.Contains(path)) continue;
                if (!drafts.TryGetValue(path, out var draft)) drafts[path] = draft = [];
                foreach (var (tag, value) in edits) draft[tag] = value;
            }
            status.Text = $"Staged timestamp changes for {selected.Count} of {paths.Length} files.";
            UpdatePending();
        }, "Reading timestamps…");
    }

    private async Task MatchGpxAsync(string[] paths)
    {
        if (paths.Length == 0 || exif is not { } tool) return;
        var picker = new OpenFileDialog
        {
            Title = "Choose a GPS track",
            Filter = "GPS tracks (*.gpx;*.kml;*.nmea;*.log;*.txt)|*.gpx;*.kml;*.nmea;*.log;*.txt|All files|*.*"
        };
        if (picker.ShowDialog(this) != true || TimeOptions(true) is not { } options ||
            CaptureTimestamp.Offset(options.Zone ?? "+00:00") is not { } offset) return;
        await RunOperation(async token =>
        {
            var track = await Task.Run(() => GeoTrack.Load(picker.FileName), token);
            var changes = new List<GeoPoint>();
            var rows = new List<BatchReviewRow>();
            var metadata = await tool.ReadMetadataBatchAsync(paths, token, CaptureTimestamp.TrackFields);
            foreach (var path in paths)
            {
                if (!metadata.TryGetValue(path, out var tags))
                {
                    rows.Add(new(path, ["Could not read metadata."]));
                    continue;
                }
                if (drafts.TryGetValue(path, out var pending))
                    foreach (var (tag, value) in pending) tags[tag] = value;
                var time = CaptureTimestamp.Instant(tags, offset, options.Seconds);
                var match = time is { } instant ? track.LocationAt(instant) : null;
                if (match is not null) changes.Add(new GeoPoint(path, match.Latitude, match.Longitude, match.Altitude));
                var detail = match is not null
                    ? FormattableString.Invariant($"{match.Latitude:F7}, {match.Longitude:F7}") +
                      (match.Altitude is { } alt ? FormattableString.Invariant($" · {alt:F1} m") : "")
                    : time is null ? "No usable capture timestamp." : "No track point near capture time.";
                rows.Add(new(path, [detail], match is not null));
            }
            token.ThrowIfCancellationRequested();
            status.Text = "";
            var selected = ReviewBatch("Review GPS track matches", rows);
            if (selected.Count == 0) return;
            foreach (var point in changes)
            {
                if (!selected.Contains(point.Path)) continue;
                removedLocationPaths.Remove(point.Path);
                locationDrafts[point.Path] = point;
                if (point.Altitude is { } alt)
                {
                    var isVideo = UnifiedDateSupport.VideoExtensions.Contains(System.IO.Path.GetExtension(point.Path));
                    var altEdits = GeoLocationTools.AltitudeAndHeadingEdits(alt, false, null, false, isVideo, (point.Latitude, point.Longitude));
                    if (!drafts.TryGetValue(point.Path, out var map)) drafts[point.Path] = map = new(StringComparer.OrdinalIgnoreCase);
                    foreach (var (k, v) in altEdits) map[k] = v;
                }
            }
            status.Text = $"Staged locations for {selected.Count} of {paths.Length} files.";
            UpdatePending();
        }, "Matching capture times to GPS track…");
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

}
