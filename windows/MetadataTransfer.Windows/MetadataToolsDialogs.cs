using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MetadataTransfer.Core;

namespace MetadataTransfer.Windows;

public sealed partial class MainWindow
{
    private void StageKeywordDelta(string tag, string[] add, string[] remove)
    {
        if (busy || exif is null) return;
        var targets = SelectedPaths;
        if (targets.Length == 0) return;
        foreach (var path in targets)
        {
            var existingRaw = drafts.GetValueOrDefault(path)?.GetValueOrDefault(tag)
                ?? inspectedDocuments.GetValueOrDefault(path)?.GetValueOrDefault(tag)
                ?? "";
            var current = TagValueSupport.ParseKeywords(existingRaw);
            var updated = TagValueSupport.MergeKeywordDelta(current, add, remove);
            if (!drafts.TryGetValue(path, out var map)) drafts[path] = map = new(StringComparer.OrdinalIgnoreCase);
            map[tag] = TagValueSupport.JoinKeywords(updated);
        }
        status.Text = $"Staged {TagValueSupport.TagName(tag)} for {targets.Length} files.";
        UpdatePending();
    }

    private void OpenAddTagDialog()
    {
        if (busy || exif is null || SelectedPaths.Length == 0) return;
        var dialog = UI.Window("Add metadata tag", 520, 440, this);
        dialog.ShowInTaskbar = false;
        var root = new DockPanel { Margin = new Thickness(20) };

        var heading = UI.Text("Add metadata tag", 18, true);
        heading.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);

        var searchBox = UI.Input("Search standard tags (e.g. Rating, Lens, Copyright, Headline)");
        searchBox.Margin = new Thickness(0, 0, 0, 10);
        DockPanel.SetDock(searchBox, Dock.Top);
        root.Children.Add(searchBox);

        var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        var tagBox = UI.Input("Tag name, e.g. XMP-dc:Title");
        var valueBox = UI.Input("Value (optional)");
        var fieldsGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        fieldsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fieldsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        fieldsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        fieldsGrid.Children.Add(tagBox);
        Grid.SetColumn(valueBox, 2);
        fieldsGrid.Children.Add(valueBox);
        footer.Children.Add(UI.Muted("Tag & value"));
        footer.Children.Add(fieldsGrid);

        var stage = UI.Button("Stage tag", () =>
        {
            var tag = tagBox.Text.Trim();
            if (!WorkflowRules.ValidWriteOperation("-" + tag + "=" + valueBox.Text))
            {
                UI.Dialog(dialog, "Enter a valid ExifTool tag such as XMP-dc:Title.", "Invalid tag");
                return;
            }
            Stage(tag, valueBox.Text);
            status.Text = $"Staged {tag} for {SelectedPaths.Length} files.";
            inspector.RefreshFields();
            dialog.DialogResult = true;
        });
        stage.IsDefault = true;
        stage.SetResourceReference(StyleProperty, "JoongaAccentButtonStyle");
        var cancel = UI.Button("Cancel", () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        var buttons = UI.Horizontal(cancel, stage);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        footer.Children.Add(buttons);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);

        var list = new ListBox { BorderThickness = new Thickness(1), BorderBrush = UI.Subtle };
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "WorkspaceListItemStyle");
        list.DisplayMemberPath = nameof(TagDefinition.Tag);
        void RefreshCatalog()
        {
            var items = TagCatalog.Search(searchBox.Text);
            list.ItemsSource = items;
        }
        searchBox.TextChanged += (_, _) => RefreshCatalog();
        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedItem is TagDefinition def)
                tagBox.Text = def.Tag;
        };
        RefreshCatalog();
        root.Children.Add(list);

        dialog.Content = root;
        dialog.ShowDialog();
    }

    private void StripMetadata(string[] targets)
    {
        if (targets.Length == 0 || busy || exif is null) return;
        var dialog = UI.Window("Strip metadata", 450, 360, this);
        dialog.SizeToContent = SizeToContent.Height;
        dialog.ResizeMode = ResizeMode.NoResize;
        dialog.ShowInTaskbar = false;

        var content = new StackPanel { Margin = new Thickness(22) };
        content.Children.Add(UI.Text("Strip metadata", 18, true));
        var hint = UI.Muted($"Stage metadata removal for {targets.Length} selected {(targets.Length == 1 ? "file" : "files")}. Nothing is written until Save changes.");
        hint.Margin = new Thickness(0, 4, 0, 12);
        content.Children.Add(hint);

        var all = new CheckBox { Content = "Strip all metadata (-all=)", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 8) };
        var gps = new CheckBox { Content = "GPS & location tags", IsChecked = true, Margin = new Thickness(0, 3, 0, 3) };
        var camera = new CheckBox { Content = "Camera, lens, serial numbers & MakerNotes", Margin = new Thickness(0, 3, 0, 3) };
        var dates = new CheckBox { Content = "Dates & timestamps", Margin = new Thickness(0, 3, 0, 3) };
        var desc = new CheckBox { Content = "Descriptive tags (title, caption, keywords, author, rating)", Margin = new Thickness(0, 3, 0, 3) };
        var thumb = new CheckBox { Content = "Embedded EXIF thumbnail", Margin = new Thickness(0, 3, 0, 3) };
        var icc = new CheckBox { Content = "ICC colour profile", Margin = new Thickness(0, 3, 0, 3) };

        void SyncBoxes()
        {
            var disabled = all.IsChecked == true;
            gps.IsEnabled = camera.IsEnabled = dates.IsEnabled = desc.IsEnabled = thumb.IsEnabled = icc.IsEnabled = !disabled;
        }
        all.Checked += (_, _) => SyncBoxes();
        all.Unchecked += (_, _) => SyncBoxes();

        content.Children.Add(all);
        content.Children.Add(new Separator { Margin = new Thickness(0, 2, 0, 8) });
        content.Children.Add(gps);
        content.Children.Add(camera);
        content.Children.Add(dates);
        content.Children.Add(desc);
        content.Children.Add(thumb);
        content.Children.Add(icc);

        var stage = UI.Button("Stage removal", () =>
        {
            var options = new MetadataStripOptions(
                all.IsChecked == true,
                gps.IsChecked == true,
                camera.IsChecked == true,
                dates.IsChecked == true,
                desc.IsChecked == true,
                thumb.IsChecked == true,
                icc.IsChecked == true);
            if (!options.HasSelection)
            {
                UI.Dialog(dialog, "Select at least one metadata group to strip.", "Nothing selected");
                return;
            }
            _ = ApplyWorkflow(options.Operations(), targets);
            status.Text = $"Staged metadata removal for {targets.Length} files.";
            dialog.DialogResult = true;
        });
        stage.IsDefault = true;
        stage.SetResourceReference(StyleProperty, "JoongaAccentButtonStyle");
        var cancel = UI.Button("Cancel", () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        var buttons = UI.Horizontal(cancel, stage);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(0, 14, 0, 0);
        content.Children.Add(buttons);

        dialog.Content = content;
        dialog.ShowDialog();
    }

    private async Task ParseFilenameDatesAsync(string[] targets)
    {
        if (targets.Length == 0 || exif is not { } tool) return;
        var dialog = UI.Window("Parse dates from filenames", 470, 340, this);
        dialog.SizeToContent = SizeToContent.Height;
        dialog.ResizeMode = ResizeMode.NoResize;
        dialog.ShowInTaskbar = false;

        var content = new StackPanel { Margin = new Thickness(22) };
        content.Children.Add(UI.Text("Parse dates from filenames", 18, true));
        var intro = UI.Muted("Automatically detects YYYYMMDD_HHMMSS, YYYY-MM-DD HH.MM.SS, and date-only filenames, or uses a custom format.");
        intro.Margin = new Thickness(0, 4, 0, 12);
        content.Children.Add(intro);

        var formatBox = UI.Input("Auto-detect (or e.g. yyyyMMdd_HHmmss)");
        var timeBox = UI.Input("Default time (HH:MM:SS)", "12:00:00");
        var offsetBox = UI.Input("Optional UTC offset (e.g. +01:00)");
        content.Children.Add(UI.Muted("Custom format (optional)"));
        content.Children.Add(formatBox);
        content.Children.Add(UI.Muted("Default time (when filename has date only)"));
        content.Children.Add(timeBox);
        content.Children.Add(UI.Muted("UTC offset (optional)"));
        content.Children.Add(offsetBox);

        string defaultTime = "12:00:00", customFormat = "", utcOffset = "";
        var review = UI.Button("Review matches", () =>
        {
            var t = timeBox.Text.Trim();
            var o = offsetBox.Text.Trim();
            if (FilenameDateParser.NormalizedTime(t) is null)
            {
                UI.Dialog(dialog, "Enter a default time in HH:MM:SS format.", "Invalid time");
                return;
            }
            if (o.Length > 0 && (o == "Z" || CaptureTimestamp.Offset(o) is null))
            {
                UI.Dialog(dialog, "Enter an offset such as +01:00 or -05:00.", "Invalid offset");
                return;
            }
            defaultTime = t;
            customFormat = formatBox.Text.Trim();
            utcOffset = o;
            dialog.DialogResult = true;
        });
        review.IsDefault = true;
        review.SetResourceReference(StyleProperty, "JoongaAccentButtonStyle");
        var cancel = UI.Button("Cancel", () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        var buttons = UI.Horizontal(cancel, review);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(0, 14, 0, 0);
        content.Children.Add(buttons);
        dialog.Content = content;
        if (dialog.ShowDialog() != true) return;

        await RunOperation(async token =>
        {
            var metadata = await tool.ReadMetadataBatchAsync(targets, token);
            var rows = new List<BatchReviewRow>();
            var staged = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            var zoneOverride = utcOffset.Length == 0 ? null : utcOffset;
            foreach (var path in targets)
            {
                var parsed = FilenameDateParser.Parse(path, defaultTime, customFormat);
                if (parsed is null)
                {
                    rows.Add(new(path, ["No date pattern matched filename."]));
                    continue;
                }
                var stored = metadata.GetValueOrDefault(path) ?? new Dictionary<string, string>();
                var draft = drafts.GetValueOrDefault(path);
                var edits = UnifiedDateSupport.StageUnifiedDate(
                    parsed,
                    path,
                    stored,
                    draft,
                    dateDstPreferences.TryGetValue(path, out var dst) ? dst : null,
                    zoneOverride ?? pendingZoneOverrides.GetValueOrDefault(path));
                if (edits is null || edits.Count == 0)
                {
                    rows.Add(new(path, [$"Parsed date {parsed} was not valid."]));
                    continue;
                }
                staged[path] = edits;
                var details = edits.OrderBy(kv => kv.Key).Select(kv =>
                {
                    var before = draft?.GetValueOrDefault(kv.Key) ?? stored.GetValueOrDefault(kv.Key) ?? "Not set";
                    return $"{kv.Key}  {before} → {kv.Value}";
                }).ToArray();
                rows.Add(new(path, details, true));
            }
            token.ThrowIfCancellationRequested();
            status.Text = "";
            var selected = ReviewBatch("Review parsed dates", rows);
            if (selected.Count == 0) return;
            foreach (var (path, edits) in staged)
            {
                if (!selected.Contains(path)) continue;
                if (!drafts.TryGetValue(path, out var map)) drafts[path] = map = new(StringComparer.OrdinalIgnoreCase);
                foreach (var (k, v) in edits) map[k] = v;
            }
            status.Text = $"Staged filename dates for {selected.Count} of {targets.Length} files.";
            UpdatePending();
        }, "Reading dates…");
    }

    private async Task SyncFileDatesAsync(string[] targets)
    {
        if (targets.Length == 0 || exif is not { } tool) return;
        var defaultOffsetMinutes = (int)TimeZoneInfo.Local.BaseUtcOffset.TotalMinutes;
        await RunOperation(async token =>
        {
            var fields = CaptureTimestamp.TrackFields.Concat(["ExifIFD:OffsetTimeOriginal", "ExifIFD:OffsetTimeDigitized"]);
            var metadata = await tool.ReadMetadataBatchAsync(targets, token, fields);
            var rows = new List<BatchReviewRow>();
            var pendingDates = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in targets)
            {
                if (!metadata.TryGetValue(path, out var tags))
                {
                    rows.Add(new(path, ["Could not read metadata."]));
                    continue;
                }
                if (drafts.TryGetValue(path, out var draft))
                    foreach (var (k, v) in draft) tags[k] = v;
                var instant = CaptureTimestamp.Instant(tags, defaultOffsetMinutes, 0);
                if (instant is null)
                {
                    rows.Add(new(path, ["No capture timestamp found."]));
                    continue;
                }
                var local = instant.Value;
                var currentCreated = File.GetCreationTime(path).ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture);
                var currentModified = File.GetLastWriteTime(path).ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture);
                var targetText = local.ToString("yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture);
                if (currentCreated == targetText && currentModified == targetText)
                {
                    rows.Add(new(path, [$"File dates already match {targetText}."]));
                    continue;
                }
                pendingDates[path] = local;
                rows.Add(new(path, [$"Created: {currentCreated} → {targetText}", $"Modified: {currentModified} → {targetText}"], true));
            }
            token.ThrowIfCancellationRequested();
            status.Text = "";
            var selected = ReviewBatch("Sync file dates to capture date", rows,
                "Updates Windows creation and modification dates directly without modifying media bytes.",
                "Update file dates");
            if (selected.Count == 0) return;
            int updated = 0;
            var errors = new List<string>();
            foreach (var path in selected)
            {
                if (!pendingDates.TryGetValue(path, out var dt)) continue;
                try
                {
                    File.SetCreationTime(path, dt);
                    File.SetLastWriteTime(path, dt);
                    updated++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    errors.Add($"{path}: {ex.Message}");
                }
            }
            status.Text = $"Updated file dates for {updated} of {selected.Count} files.";
            if (errors.Count > 0) UI.Results(this, "File date errors", string.Join(Environment.NewLine, errors));
        }, "Reading capture timestamps…");
    }

    private async Task BatchFindReplaceAsync(string[] targets)
    {
        if (targets.Length == 0 || exif is not { } tool) return;
        var dialog = UI.Window("Batch find & replace", 480, 360, this);
        dialog.SizeToContent = SizeToContent.Height;
        dialog.ResizeMode = ResizeMode.NoResize;
        dialog.ShowInTaskbar = false;

        var content = new StackPanel { Margin = new Thickness(22) };
        content.Children.Add(UI.Text("Batch find & replace", 18, true));
        var intro = UI.Muted("Transform text across a metadata tag in the selected files.");
        intro.Margin = new Thickness(0, 4, 0, 12);
        content.Children.Add(intro);

        var tagCombo = new ComboBox
        {
            IsEditable = true,
            ItemsSource = new[]
            {
                "XMP-dc:Title", "XMP-dc:Description", "XMP-dc:Subject", "IPTC:Keywords",
                "EXIF:Artist", "EXIF:Copyright", "EXIF:ImageDescription", "EXIF:UserComment",
                "XMP-photoshop:City", "XMP-photoshop:State", "XMP-photoshop:Country",
                "Keys:Title", "Keys:Description", "ItemList:Title", "ItemList:Comment"
            },
            Text = "XMP-dc:Description",
            Margin = new Thickness(0, 0, 0, 8)
        };
        var modeCombo = new ComboBox
        {
            ItemsSource = Enum.GetValues<BatchTextTransformMode>(),
            SelectedItem = BatchTextTransformMode.Replace,
            Margin = new Thickness(0, 0, 0, 8)
        };
        var findBox = UI.Input("Text or pattern to match");
        var replaceBox = UI.Input("Replacement / text");
        var caseSensitive = new CheckBox { Content = "Case sensitive", Margin = new Thickness(0, 6, 14, 0) };
        var useRegex = new CheckBox { Content = "Regular expression", Margin = new Thickness(0, 6, 0, 0) };
        modeCombo.SelectionChanged += (_, _) =>
        {
            var isReplace = modeCombo.SelectedItem is BatchTextTransformMode.Replace;
            findBox.IsEnabled = caseSensitive.IsEnabled = useRegex.IsEnabled = isReplace;
        };

        content.Children.Add(UI.Muted("Tag"));
        content.Children.Add(tagCombo);
        content.Children.Add(UI.Muted("Operation"));
        content.Children.Add(modeCombo);
        content.Children.Add(UI.Muted("Find"));
        content.Children.Add(findBox);
        content.Children.Add(UI.Muted("Replace / text"));
        content.Children.Add(replaceBox);
        content.Children.Add(UI.Horizontal(caseSensitive, useRegex));

        string selectedTag = "", findText = "", replaceText = "";
        BatchTextTransformMode selectedMode = BatchTextTransformMode.Replace;
        bool isCase = false, isRegex = false;

        var review = UI.Button("Review changes", () =>
        {
            selectedTag = tagCombo.Text.Trim();
            selectedMode = modeCombo.SelectedItem is BatchTextTransformMode m ? m : BatchTextTransformMode.Replace;
            findText = findBox.Text;
            replaceText = replaceBox.Text;
            isCase = caseSensitive.IsChecked == true;
            isRegex = useRegex.IsChecked == true;
            if (!WorkflowRules.ValidWriteOperation($"-{selectedTag}=x"))
            {
                UI.Dialog(dialog, "Enter a valid ExifTool tag name.", "Invalid tag");
                return;
            }
            if (selectedMode == BatchTextTransformMode.Replace && string.IsNullOrEmpty(findText))
            {
                UI.Dialog(dialog, "Enter text or a pattern to find.", "Missing search text");
                return;
            }
            if (selectedMode != BatchTextTransformMode.Replace && string.IsNullOrEmpty(replaceText))
            {
                UI.Dialog(dialog, "Enter text to append or prepend.", "Missing text");
                return;
            }
            dialog.DialogResult = true;
        });
        review.IsDefault = true;
        review.SetResourceReference(StyleProperty, "JoongaAccentButtonStyle");
        var cancel = UI.Button("Cancel", () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        var buttons = UI.Horizontal(cancel, review);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(0, 14, 0, 0);
        content.Children.Add(buttons);
        dialog.Content = content;
        if (dialog.ShowDialog() != true) return;

        await RunOperation(async token =>
        {
            var metadata = await tool.ReadMetadataBatchAsync(targets, token, [selectedTag]);
            var rows = new List<BatchReviewRow>();
            var staged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in targets)
            {
                if (!metadata.TryGetValue(path, out var tags))
                {
                    rows.Add(new(path, ["Could not read metadata."]));
                    continue;
                }
                var current = drafts.GetValueOrDefault(path)?.GetValueOrDefault(selectedTag)
                    ?? tags.GetValueOrDefault(selectedTag)
                    ?? "";
                var updated = BatchTextTransform.Apply(current, selectedMode, findText, replaceText, isCase, isRegex);
                if (updated is null)
                {
                    rows.Add(new(path, [$"Unchanged ({(current.Length == 0 ? "Not set" : current)})."]));
                    continue;
                }
                staged[path] = updated;
                rows.Add(new(path, [$"{selectedTag}  {(current.Length == 0 ? "Not set" : current)} → {updated}"], true));
            }
            token.ThrowIfCancellationRequested();
            status.Text = "";
            var selected = ReviewBatch("Review find & replace", rows);
            if (selected.Count == 0) return;
            foreach (var path in selected)
            {
                if (!staged.TryGetValue(path, out var value)) continue;
                if (!drafts.TryGetValue(path, out var map)) drafts[path] = map = new(StringComparer.OrdinalIgnoreCase);
                map[selectedTag] = value;
            }
            status.Text = $"Staged text changes for {selected.Count} of {targets.Length} files.";
            UpdatePending();
        }, $"Reading {selectedTag}…");
    }

    private void AssignIccProfile(string[] targets)
    {
        if (targets.Length == 0 || busy || exif is null) return;
        var picker = new OpenFileDialog { Title = "Choose ICC colour profile", Filter = "ICC / ICM profiles|*.icc;*.icm" };
        if (picker.ShowDialog(this) != true) return;
        var file = picker.FileName;
        var info = new FileInfo(file);
        if (!info.Exists || info.Length is <= 0 or > 25_000_000 || file.IndexOfAny(['\r', '\n']) >= 0)
        {
            status.Text = "Choose a readable ICC/ICM profile under 25 MB.";
            return;
        }
        _ = ApplyWorkflow([$" -ICC_Profile<={file}".TrimStart()], targets);
        status.Text = $"Staged ICC profile for {targets.Length} files.";
    }

    private void RemoveIccProfile(string[] targets)
    {
        if (targets.Length == 0 || busy || exif is null) return;
        _ = ApplyWorkflow(["-ICC_Profile="], targets);
        status.Text = $"Staged ICC profile removal for {targets.Length} files.";
    }

    private async Task ExtractThumbnailsAsync(string[] targets)
    {
        if (targets.Length == 0 || exif is not { } tool) return;
        var picker = new OpenFolderDialog { Title = "Choose folder for extracted thumbnails" };
        if (picker.ShowDialog(this) != true) return;
        await RunOperation(async token =>
        {
            int extracted = 0;
            var logs = new List<string>();
            foreach (var path in targets)
            {
                token.ThrowIfCancellationRequested();
                var dest = Path.Combine(picker.FolderName, Path.GetFileNameWithoutExtension(path) + "_thumb.jpg");
                if (File.Exists(dest))
                {
                    logs.Add("Skipped existing: " + Path.GetFileName(dest));
                    continue;
                }
                var bytes = await Task.Run(() =>
                {
                    using var process = new Process
                    {
                        StartInfo = new ProcessStartInfo(tool.Executable)
                        {
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            RedirectStandardOutput = true,
                            RedirectStandardError = true
                        }
                    };
                    process.StartInfo.ArgumentList.Add("-b");
                    process.StartInfo.ArgumentList.Add("-ThumbnailImage");
                    process.StartInfo.ArgumentList.Add(Path.GetFullPath(path));
                    process.Start();
                    using var ms = new MemoryStream();
                    process.StandardOutput.BaseStream.CopyTo(ms);
                    process.WaitForExit();
                    return process.ExitCode == 0 ? ms.ToArray() : [];
                }, token);
                if (bytes.Length > 0)
                {
                    await File.WriteAllBytesAsync(dest, bytes, token);
                    extracted++;
                    logs.Add("Extracted: " + Path.GetFileName(dest));
                }
                else
                {
                    logs.Add("No embedded thumbnail: " + Path.GetFileName(path));
                }
            }
            status.Text = $"Extracted {extracted} of {targets.Length} thumbnails.";
            UI.Results(this, "Extract embedded thumbnails", string.Join(Environment.NewLine, logs));
        }, "Extracting thumbnails…");
    }

    private void RemoveEmbeddedThumbnail(string[] targets)
    {
        if (targets.Length == 0 || busy || exif is null) return;
        _ = ApplyWorkflow(["-ThumbnailImage="], targets);
        status.Text = $"Staged thumbnail removal for {targets.Length} files.";
    }

    private void CleanUpOriginalBackups()
    {
        if (busy) return;
        var seeds = mediaItems.Select(item => item.Path)
            .Concat(originalFiles)
            .Concat(exportFiles)
            .ToArray();
        if (seeds.Length == 0)
        {
            var picker = new OpenFolderDialog { Title = "Scan folder for _original backups" };
            if (picker.ShowDialog(this) != true) return;
            seeds = Matching.Expand([picker.FolderName]).ToArray();
        }
        var backups = OriginalBackupSupport.FindBackups(seeds);
        if (backups.Length == 0)
        {
            status.Text = "No _original backup files found.";
            return;
        }
        var preview = string.Join(Environment.NewLine, backups.Take(6).Select(Path.GetFileName));
        if (backups.Length > 6) preview += $"{Environment.NewLine}…and {backups.Length - 6} more";
        if (UI.Dialog(this, $"Move {backups.Length} _original backup {(backups.Length == 1 ? "file" : "files")} to the Recycle Bin?\n\n{preview}",
                "Clean up backups", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

        int trashed = 0;
        var errors = new List<string>();
        foreach (var path in backups)
        {
            try
            {
                SendToRecycleBin(path);
                trashed++;
            }
            catch (Exception ex)
            {
                errors.Add($"{path}: {ex.Message}");
            }
        }
        status.Text = $"Moved {trashed} of {backups.Length} backup files to the Recycle Bin.";
        if (errors.Count > 0) UI.Results(this, "Backup cleanup errors", string.Join(Environment.NewLine, errors));
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public nint hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public nint hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref ShFileOpStruct fileOp);

    private static void SendToRecycleBin(string path)
    {
        const uint foDelete = 0x0003;
        const ushort fofSilent = 0x0004;
        const ushort fofNoConfirmation = 0x0010;
        const ushort fofAllowUndo = 0x0040;
        const ushort fofNoErrorUi = 0x0400;
        var op = new ShFileOpStruct
        {
            wFunc = foDelete,
            pFrom = Path.GetFullPath(path) + "\0\0",
            fFlags = fofSilent | fofNoConfirmation | fofAllowUndo | fofNoErrorUi
        };
        var result = SHFileOperation(ref op);
        if (result != 0 || op.fAnyOperationsAborted)
            throw new IOException($"Could not move {Path.GetFileName(path)} to the Recycle Bin (error {result}).");
    }
}
