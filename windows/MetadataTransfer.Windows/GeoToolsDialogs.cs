using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using MetadataTransfer.Core;

namespace MetadataTransfer.Windows;

public sealed partial class MainWindow
{
    private GeoPoint? EffectiveLocationFor(string path)
    {
        if (locationDrafts.TryGetValue(path, out var draft)) return draft;
        if (removedLocationPaths.Contains(path)) return null;
        return mediaItems.FirstOrDefault(item => item.Path.Equals(path, StringComparison.OrdinalIgnoreCase))?.Location
            ?? inspector.LocationFor(path);
    }

    private void RemoveLocation(string[] targets)
    {
        if (targets.Length == 0 || busy || exif is null) return;
        int removed = 0;
        foreach (var path in targets)
        {
            var hadDraft = locationDrafts.Remove(path);
            var hadSaved = mediaItems.Any(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase) && i.Location is not null)
                || inspector.LocationFor(path) is not null;
            if (hadSaved)
            {
                removedLocationPaths.Add(path);
                removed++;
            }
            else if (hadDraft)
            {
                removed++;
            }
        }
        status.Text = removed > 0
            ? $"Staged location removal for {removed} {(removed == 1 ? "file" : "files")}."
            : "Selected files have no GPS coordinates.";
        UpdatePending();
        UpdateMap();
        inspector.RefreshFields();
    }

    private async Task AutoReverseGeocodeAsync(string[] targets, double latitude, double longitude)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var address = await PlaceSearch.ReverseAsync(latitude, longitude, cts.Token);
            if (address is null || address.IsEmpty) return;

            int applied = 0;
            foreach (var path in targets)
            {
                if (!locationDrafts.TryGetValue(path, out var pt) ||
                    Math.Abs(pt.Latitude - latitude) > 1e-6 ||
                    Math.Abs(pt.Longitude - longitude) > 1e-6)
                    continue;

                var stored = mediaItems.FirstOrDefault(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase))?.Tags
                    ?? inspectedDocuments.GetValueOrDefault(path)
                    ?? new Dictionary<string, string>();
                var merged = new Dictionary<string, string>(stored, StringComparer.OrdinalIgnoreCase);
                if (drafts.TryGetValue(path, out var existingDraft))
                    foreach (var (k, v) in existingDraft) merged[k] = v;

                var isVideo = UnifiedDateSupport.VideoExtensions.Contains(Path.GetExtension(path));
                var edits = address.StagedEdits(isVideo, merged, overwriteExisting: true);
                if (edits.Count == 0) continue;
                if (!drafts.TryGetValue(path, out var map)) drafts[path] = map = new(StringComparer.OrdinalIgnoreCase);
                foreach (var (k, v) in edits) map[k] = v;
                applied++;
            }
            if (applied > 0)
            {
                var place = string.Join(", ", new[] { address.City, address.Country }.Where(s => !string.IsNullOrWhiteSpace(s)));
                status.Text = string.IsNullOrEmpty(place)
                    ? $"Location & address staged for {applied} files."
                    : $"Location & {place} staged for {applied} files.";
                UpdatePending();
                inspector.RefreshFields();
            }
        }
        catch (Exception)
        {
            // Keep staged GPS pin intact if reverse geocoding is offline or unavailable.
        }
    }

    private async Task ReverseGeocodeAsync(string[] targets)
    {
        if (targets.Length == 0 || exif is not { } tool) return;
        var coords = targets.Select(path => (Path: path, Point: EffectiveLocationFor(path)))
            .Where(x => x.Point is not null)
            .ToArray();
        if (coords.Length == 0)
        {
            status.Text = "No GPS coordinates in the selected files.";
            return;
        }

        var dialog = UI.Window("Reverse geocode locations", 440, 220, this);
        dialog.SizeToContent = SizeToContent.Height;
        dialog.ResizeMode = ResizeMode.NoResize;
        dialog.ShowInTaskbar = false;
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(UI.Text($"Reverse geocode {coords.Length} {(coords.Length == 1 ? "file" : "files")}", 18, true));
        var desc = UI.Muted("Look up City, State, Country, and Sub-location from GPS coordinates using Photon.");
        desc.Margin = new Thickness(0, 6, 0, 14);
        panel.Children.Add(desc);
        var overwriteCheck = new CheckBox { Content = "Overwrite existing address tags", Margin = new Thickness(0, 0, 0, 14) };
        panel.Children.Add(overwriteCheck);
        var go = UI.Button("Look up addresses", () => dialog.DialogResult = true);
        go.IsDefault = true;
        go.SetResourceReference(StyleProperty, "JoongaAccentButtonStyle");
        var cancel = UI.Button("Cancel", () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        var actions = UI.Horizontal(cancel, go);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        panel.Children.Add(actions);
        dialog.Content = panel;
        if (dialog.ShowDialog() != true) return;
        var overwrite = overwriteCheck.IsChecked == true;

        await RunOperation(async token =>
        {
            var buckets = new Dictionary<string, GeoPoint>(StringComparer.Ordinal);
            foreach (var (_, pt) in coords)
            {
                var bucket = ResolvedAddress.CoordinateBucket(pt!.Latitude, pt.Longitude);
                buckets.TryAdd(bucket, pt);
            }

            var resolvedByBucket = new Dictionary<string, ResolvedAddress>(StringComparer.Ordinal);
            var orderedBuckets = buckets.Keys.Order(StringComparer.Ordinal).ToArray();
            for (var i = 0; i < orderedBuckets.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                status.Text = $"Looking up addresses ({i + 1} of {orderedBuckets.Length})…";
                var pt = buckets[orderedBuckets[i]];
                try
                {
                    if (await PlaceSearch.ReverseAsync(pt.Latitude, pt.Longitude, token) is { } addr && !addr.IsEmpty)
                        resolvedByBucket[orderedBuckets[i]] = addr;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { }
                if (i + 1 < orderedBuckets.Length) await Task.Delay(150, token);
            }

            var metadata = await tool.ReadMetadataBatchAsync(targets, token, [
                "XMP-iptcCore:Location", "XMP-photoshop:City", "XMP-photoshop:State",
                "XMP-photoshop:Country", "XMP-iptcCore:CountryCode",
                "IPTC:Sub-location", "IPTC:City", "IPTC:Province-State",
                "IPTC:Country-PrimaryLocationName", "IPTC:Country-PrimaryLocationCode"
            ]);

            var rows = new List<BatchReviewRow>();
            var staged = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in targets)
            {
                var pt = EffectiveLocationFor(path);
                if (pt is null)
                {
                    rows.Add(new(path, ["No GPS coordinates."]));
                    continue;
                }
                var bucket = ResolvedAddress.CoordinateBucket(pt.Latitude, pt.Longitude);
                if (!resolvedByBucket.TryGetValue(bucket, out var addr))
                {
                    rows.Add(new(path, [FormattableString.Invariant($"Could not resolve address for {pt.Latitude:F5}, {pt.Longitude:F5}.")]));
                    continue;
                }
                var merged = new Dictionary<string, string>(metadata.GetValueOrDefault(path) ?? [], StringComparer.OrdinalIgnoreCase);
                if (drafts.TryGetValue(path, out var draft))
                    foreach (var (k, v) in draft) merged[k] = v;
                var isVideo = UnifiedDateSupport.VideoExtensions.Contains(Path.GetExtension(path));
                var edits = addr.StagedEdits(isVideo, merged, overwrite);
                if (edits.Count == 0)
                {
                    rows.Add(new(path, ["Address tags already populated."]));
                    continue;
                }
                staged[path] = edits;
                var details = edits.OrderBy(kv => kv.Key)
                    .Select(kv => $"{kv.Key}  {merged.GetValueOrDefault(kv.Key) ?? "Not set"} → {kv.Value}")
                    .ToArray();
                rows.Add(new(path, details, true));
            }
            token.ThrowIfCancellationRequested();
            status.Text = "";
            var selected = ReviewBatch("Review reverse geocoded addresses", rows);
            if (selected.Count == 0) return;
            foreach (var path in selected)
            {
                if (!staged.TryGetValue(path, out var edits)) continue;
                if (!drafts.TryGetValue(path, out var map)) drafts[path] = map = new(StringComparer.OrdinalIgnoreCase);
                foreach (var (k, v) in edits) map[k] = v;
            }
            status.Text = $"Staged addresses for {selected.Count} of {targets.Length} files.";
            UpdatePending();
        }, "Looking up addresses…");
    }

    private async Task ResolveMissingGpsAsync(string[] targets)
    {
        if (targets.Length == 0 || exif is not { } tool) return;
        var missingTargets = targets.Where(path => EffectiveLocationFor(path) is null).ToArray();
        if (missingTargets.Length == 0)
        {
            status.Text = "All selected files already have GPS coordinates.";
            return;
        }
        var anchorItems = mediaItems.Select(item => (Path: item.Path, Point: EffectiveLocationFor(item.Path), Tags: item.Tags))
            .Where(x => x.Point is not null)
            .ToArray();
        if (anchorItems.Length == 0)
        {
            status.Text = "Load at least one geotagged photo or video first to resolve missing GPS.";
            return;
        }

        var localOffset = TimeZoneInfo.Local.GetUtcOffset(DateTime.Now);
        var defaultOffsetStr = (localOffset < TimeSpan.Zero ? "-" : "+") +
            $"{Math.Abs(localOffset.Hours):D2}:{Math.Abs(localOffset.Minutes):D2}";

        var dialog = UI.Window("Resolve missing GPS", 450, 290, this);
        dialog.SizeToContent = SizeToContent.Height;
        dialog.ResizeMode = ResizeMode.NoResize;
        dialog.ShowInTaskbar = false;
        var content = new StackPanel { Margin = new Thickness(22) };
        content.Children.Add(UI.Text("Resolve missing GPS", 18, true));
        var intro = UI.Muted($"Fill missing coordinates for {missingTargets.Length} selected files using timestamps from {anchorItems.Length} geotagged workspace files.");
        intro.Margin = new Thickness(0, 4, 0, 12);
        content.Children.Add(intro);

        var gapBox = UI.Input("Maximum time gap in minutes", "30");
        var offsetBox = UI.Input("Default camera UTC offset", defaultOffsetStr);
        var interpBox = new CheckBox { Content = "Interpolate between bracketing geotagged photos", IsChecked = true, Margin = new Thickness(0, 8, 0, 12) };
        content.Children.Add(UI.Muted("Maximum time gap (minutes)"));
        content.Children.Add(gapBox);
        content.Children.Add(UI.Muted("Default camera UTC offset"));
        content.Children.Add(offsetBox);
        content.Children.Add(interpBox);

        double maxGapMinutes = 30;
        int offsetMinutes = 0;
        bool interpolate = true;
        var find = UI.Button("Find matches", () =>
        {
            if (!double.TryParse(gapBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var mins) || mins <= 0 || mins > 10080)
            {
                UI.Dialog(dialog, "Enter a maximum gap between 1 and 10080 minutes.", "Invalid time gap");
                return;
            }
            var rawOff = offsetBox.Text.Trim();
            if (rawOff == "Z" || CaptureTimestamp.Offset(rawOff) is not { } off)
            {
                UI.Dialog(dialog, "Enter a UTC offset such as +00:00 or -05:00.", "Invalid offset");
                return;
            }
            maxGapMinutes = mins;
            offsetMinutes = off;
            interpolate = interpBox.IsChecked == true;
            dialog.DialogResult = true;
        });
        find.IsDefault = true;
        find.SetResourceReference(StyleProperty, "JoongaAccentButtonStyle");
        var cancel = UI.Button("Cancel", () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        var actions = UI.Horizontal(cancel, find);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        content.Children.Add(actions);
        dialog.Content = content;
        if (dialog.ShowDialog() != true) return;

        await RunOperation(async token =>
        {
            var allPaths = missingTargets.Concat(anchorItems.Select(a => a.Path)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var metadata = await tool.ReadMetadataBatchAsync(allPaths, token, CaptureTimestamp.TrackFields);
            DateTime? InstantFor(string path)
            {
                if (!metadata.TryGetValue(path, out var doc)) return null;
                var merged = new Dictionary<string, string>(doc, StringComparer.OrdinalIgnoreCase);
                if (drafts.TryGetValue(path, out var d))
                    foreach (var (k, v) in d) merged[k] = v;
                return CaptureTimestamp.Instant(merged, offsetMinutes, 0);
            }

            var anchors = new List<GeoAnchor>();
            foreach (var (path, pt, tags) in anchorItems)
            {
                if (InstantFor(path) is not { } time) continue;
                var alt = GeoLocationTools.ParseAltitude(drafts.GetValueOrDefault(path) ?? tags) ?? pt!.Altitude;
                anchors.Add(new GeoAnchor(path, Path.GetFileName(path), time, pt!.Latitude, pt.Longitude, alt));
            }
            var targetList = missingTargets.Select(path => (path, InstantFor(path))).ToArray();
            var matches = MissingLocationResolver.Resolve(targetList, anchors, maxGapMinutes * 60.0, interpolate);

            var rows = new List<BatchReviewRow>();
            foreach (var path in missingTargets)
            {
                if (matches.TryGetValue(path, out var match))
                {
                    var altNote = match.Altitude is { } alt ? FormattableString.Invariant($"\r\nAltitude: {alt:F1} m") : "";
                    rows.Add(new(path, [match.Detail + altNote], true));
                }
                else
                {
                    var reason = InstantFor(path) is null
                        ? "No usable capture timestamp."
                        : $"No geotagged file within {maxGapMinutes:0.#} minutes.";
                    rows.Add(new(path, [reason]));
                }
            }
            token.ThrowIfCancellationRequested();
            status.Text = "";
            var selected = ReviewBatch("Review missing GPS matches", rows);
            if (selected.Count == 0) return;
            foreach (var path in selected)
            {
                if (!matches.TryGetValue(path, out var match)) continue;
                removedLocationPaths.Remove(path);
                locationDrafts[path] = new GeoPoint(path, match.Latitude, match.Longitude, match.Altitude);
                if (match.Altitude is { } alt)
                {
                    var isVideo = UnifiedDateSupport.VideoExtensions.Contains(Path.GetExtension(path));
                    var altEdits = GeoLocationTools.AltitudeAndHeadingEdits(alt, false, null, false, isVideo, (match.Latitude, match.Longitude));
                    if (!drafts.TryGetValue(path, out var map)) drafts[path] = map = new(StringComparer.OrdinalIgnoreCase);
                    foreach (var (k, v) in altEdits) map[k] = v;
                }
            }
            status.Text = $"Resolved GPS for {selected.Count} of {missingTargets.Length} files.";
            UpdatePending();
        }, "Reading capture timestamps…");
    }

    private void SetAltitudeAndHeading(string[] targets)
    {
        if (targets.Length == 0 || busy || exif is null) return;
        string initialAlt = "", initialHdg = "";
        if (targets.Length == 1)
        {
            var path = targets[0];
            var tags = new Dictionary<string, string>(
                mediaItems.FirstOrDefault(i => i.Path.Equals(path, StringComparison.OrdinalIgnoreCase))?.Tags
                ?? inspectedDocuments.GetValueOrDefault(path)
                ?? [], StringComparer.OrdinalIgnoreCase);
            if (drafts.TryGetValue(path, out var d))
                foreach (var (k, v) in d) tags[k] = v;
            if (GeoLocationTools.ParseAltitude(tags) is { } alt)
                initialAlt = alt.ToString("F2", CultureInfo.InvariantCulture);
            if (GeoLocationTools.ParseHeading(tags) is { } hdg)
                initialHdg = hdg.ToString("F1", CultureInfo.InvariantCulture);
        }

        var dialog = UI.Window("Altitude & camera heading", 470, 290, this);
        dialog.SizeToContent = SizeToContent.Height;
        dialog.ResizeMode = ResizeMode.NoResize;
        dialog.ShowInTaskbar = false;

        var content = new StackPanel { Margin = new Thickness(22) };
        content.Children.Add(UI.Text("Altitude & camera heading", 18, true));
        var hint = UI.Muted($"Stage elevation (metres) and compass bearing (0–359°) for {targets.Length} selected {(targets.Length == 1 ? "file" : "files")}.");
        hint.Margin = new Thickness(0, 4, 0, 12);
        content.Children.Add(hint);

        var altBox = UI.Input("e.g. 125.5 or -10", initialAlt);
        var clearAlt = new CheckBox { Content = "Clear altitude", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        clearAlt.Checked += (_, _) => altBox.IsEnabled = false;
        clearAlt.Unchecked += (_, _) => altBox.IsEnabled = true;
        var altRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(clearAlt, Dock.Right);
        altRow.Children.Add(clearAlt);
        altRow.Children.Add(altBox);

        var hdgBox = UI.Input("0–359.9° (True North)", initialHdg);
        var clearHdg = new CheckBox { Content = "Clear heading", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        clearHdg.Checked += (_, _) => hdgBox.IsEnabled = false;
        clearHdg.Unchecked += (_, _) => hdgBox.IsEnabled = true;
        var hdgRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(clearHdg, Dock.Right);
        hdgRow.Children.Add(clearHdg);
        hdgRow.Children.Add(hdgBox);

        var compass = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        foreach (var (label, deg) in new[] { ("N", 0), ("NE", 45), ("E", 90), ("SE", 135), ("S", 180), ("SW", 225), ("W", 270), ("NW", 315) })
        {
            var d = deg;
            var btn = UI.Button(label, () =>
            {
                clearHdg.IsChecked = false;
                hdgBox.Text = d.ToString(CultureInfo.InvariantCulture);
            });
            btn.MinHeight = 26;
            btn.Padding = new Thickness(7, 2, 7, 2);
            compass.Children.Add(btn);
        }

        content.Children.Add(UI.Muted("Altitude (metres)"));
        content.Children.Add(altRow);
        content.Children.Add(UI.Muted("Heading (degrees)"));
        content.Children.Add(hdgRow);
        content.Children.Add(compass);

        var stage = UI.Button("Stage changes", () =>
        {
            double? parsedAlt = null;
            if (clearAlt.IsChecked != true && !string.IsNullOrWhiteSpace(altBox.Text))
            {
                if (!double.TryParse(altBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var a) || !double.IsFinite(a))
                {
                    UI.Dialog(dialog, "Enter a numeric altitude in metres.", "Invalid altitude");
                    return;
                }
                parsedAlt = a;
            }
            double? parsedHdg = null;
            if (clearHdg.IsChecked != true && !string.IsNullOrWhiteSpace(hdgBox.Text))
            {
                if (!double.TryParse(hdgBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var h) || !double.IsFinite(h))
                {
                    UI.Dialog(dialog, "Enter a numeric compass heading in degrees.", "Invalid heading");
                    return;
                }
                parsedHdg = h;
            }
            if (clearAlt.IsChecked != true && clearHdg.IsChecked != true && parsedAlt is null && parsedHdg is null)
            {
                UI.Dialog(dialog, "Enter an altitude or heading, or select Clear.", "Nothing to stage");
                return;
            }

            foreach (var path in targets)
            {
                var pt = EffectiveLocationFor(path);
                var isVideo = UnifiedDateSupport.VideoExtensions.Contains(Path.GetExtension(path));
                var edits = GeoLocationTools.AltitudeAndHeadingEdits(
                    parsedAlt, clearAlt.IsChecked == true,
                    parsedHdg, clearHdg.IsChecked == true,
                    isVideo,
                    pt is null ? null : (pt.Latitude, pt.Longitude));
                if (edits.Count == 0) continue;
                if (!drafts.TryGetValue(path, out var map)) drafts[path] = map = new(StringComparer.OrdinalIgnoreCase);
                foreach (var (k, v) in edits) map[k] = v;
            }
            status.Text = $"Staged altitude/heading for {targets.Length} {(targets.Length == 1 ? "file" : "files")}.";
            UpdatePending();
            UpdateMap();
            inspector.RefreshFields();
            dialog.DialogResult = true;
        });
        stage.IsDefault = true;
        stage.SetResourceReference(StyleProperty, "JoongaAccentButtonStyle");
        var cancel = UI.Button("Cancel", () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        var actions = UI.Horizontal(cancel, stage);
        actions.HorizontalAlignment = HorizontalAlignment.Right;
        content.Children.Add(actions);

        dialog.Content = content;
        dialog.ShowDialog();
    }
}
