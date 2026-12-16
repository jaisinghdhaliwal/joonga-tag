using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using MetadataTransfer.Core;

namespace MetadataTransfer.Windows;

public sealed partial class MainWindow
{
    private sealed class AspectHeightConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
            value is double width ? Math.Max(74d, Math.Round(width * 0.72)) : 100d;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }

    private MediaFilter mediaFilter = new();
    private bool showFileFilter;
    private string mediaViewStyle = "list";
    private ICollectionView? mediaCollectionView;

    private readonly Border mediaFilterBar = new();
    private readonly TextBox mediaFilterBox = UI.Input("Filter filename, camera, location…");
    private readonly ComboBox mediaKindFilterBox = new() { MinWidth = 86, Margin = new Thickness(6, 0, 0, 0) };
    private readonly ComboBox mediaGpsFilterBox = new() { MinWidth = 98, Margin = new Thickness(6, 0, 0, 0) };
    private readonly CheckBox mediaPendingFilterBox = new() { Content = "Pending", Margin = new Thickness(8, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock mediaFilterCount = UI.Muted("", 10.5);
    private readonly StackPanel filterEmpty = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Slider mediaGridZoomSlider = new() { Minimum = 100, Maximum = 220, Width = 72, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0), Visibility = Visibility.Collapsed, ToolTip = "Thumbnail size" };
    private readonly Button filterToggleBtn = UI.IconButton("\uE71C", "Filter files", null, "Ctrl+F");
    private readonly Button viewStyleToggleBtn = UI.IconButton("\uF0E2", "Switch to Grid View", null, "Ctrl+Alt+2");
    private readonly StackPanel mediaBrowserControls = UI.Horizontal();

    private readonly ListBox mediaGrid = new()
    {
        SelectionMode = SelectionMode.Extended,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        Margin = new Thickness(10, 5, 10, 6),
        Visibility = Visibility.Collapsed
    };

    private void InitializeMediaBrowserUI(ContextMenu fileContextMenu)
    {
        mediaViewStyle = settings.MediaViewStyle.Equals("grid", StringComparison.OrdinalIgnoreCase) ? "grid" : "list";
        mediaGridZoomSlider.Value = Math.Clamp(settings.MediaGridZoom, 100, 220);

        mediaCollectionView = CollectionViewSource.GetDefaultView(mediaItems);
        mediaCollectionView.Filter = item => item is WorkspaceMedia row &&
            (!mediaFilter.IsActive || mediaFilter.Matches(
                row.Name,
                row.Folder,
                Matching.Kind(row.Path),
                row.EffectiveLocation is not null,
                row.HasPending,
                [row.Make, row.Model, row.Lens, row.City, row.Country, row.Format, row.Artist, row.Album]));

        mediaList.ItemsSource = mediaCollectionView;
        mediaGrid.ItemsSource = mediaCollectionView;

        // Build Slim Filter Bar
        mediaFilterBar.Visibility = Visibility.Collapsed;
        mediaFilterBar.BorderBrush = UI.Subtle;
        mediaFilterBar.BorderThickness = new Thickness(0, 0, 0, 1);
        mediaFilterBar.Padding = new Thickness(10, 6, 10, 6);

        var filterDock = new DockPanel();
        var closeFilter = UI.IconButton("\uE711", "Clear and hide filter", () => ClearFileFilter(hideBar: true));
        closeFilter.Width = 26;
        closeFilter.Height = 26;
        DockPanel.SetDock(closeFilter, Dock.Right);
        filterDock.Children.Add(closeFilter);

        mediaFilterCount.VerticalAlignment = VerticalAlignment.Center;
        mediaFilterCount.Margin = new Thickness(6, 0, 4, 0);
        DockPanel.SetDock(mediaFilterCount, Dock.Right);
        filterDock.Children.Add(mediaFilterCount);

        DockPanel.SetDock(mediaPendingFilterBox, Dock.Right);
        filterDock.Children.Add(mediaPendingFilterBox);

        mediaGpsFilterBox.ItemsSource = new[] { "All GPS", "Geotagged", "No GPS" };
        mediaGpsFilterBox.SelectedIndex = 0;
        AutomationProperties.SetName(mediaGpsFilterBox, "Filter by GPS");
        DockPanel.SetDock(mediaGpsFilterBox, Dock.Right);
        filterDock.Children.Add(mediaGpsFilterBox);

        mediaKindFilterBox.ItemsSource = new[] { "All types", "Photos", "Videos", "Audio" };
        mediaKindFilterBox.SelectedIndex = 0;
        AutomationProperties.SetName(mediaKindFilterBox, "Filter by media type");
        DockPanel.SetDock(mediaKindFilterBox, Dock.Right);
        filterDock.Children.Add(mediaKindFilterBox);

        mediaFilterBox.MinHeight = 28;
        mediaFilterBox.VerticalContentAlignment = VerticalAlignment.Center;
        filterDock.Children.Add(mediaFilterBox);
        mediaFilterBar.Child = filterDock;

        mediaFilterBox.TextChanged += (_, _) => ApplyMediaFilterFromControls();
        mediaFilterBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                ClearFileFilter(hideBar: true);
                e.Handled = true;
            }
        };
        mediaKindFilterBox.SelectionChanged += (_, _) => ApplyMediaFilterFromControls();
        mediaGpsFilterBox.SelectionChanged += (_, _) => ApplyMediaFilterFromControls();
        mediaPendingFilterBox.Checked += (_, _) => ApplyMediaFilterFromControls();
        mediaPendingFilterBox.Unchecked += (_, _) => ApplyMediaFilterFromControls();

        // Build Grid View
        ScrollViewer.SetHorizontalScrollBarVisibility(mediaGrid, ScrollBarVisibility.Disabled);
        var wrapPanel = new FrameworkElementFactory(typeof(WrapPanel));
        wrapPanel.SetValue(WrapPanel.OrientationProperty, Orientation.Horizontal);
        mediaGrid.ItemsPanel = new ItemsPanelTemplate(wrapPanel);

        var cardContainerStyle = new Style(typeof(ListBoxItem), (Style)FindResource("WorkspaceListItemStyle"));
        cardContainerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(5)));
        cardContainerStyle.Setters.Add(new Setter(Control.MarginProperty, new Thickness(4)));
        cardContainerStyle.Setters.Add(new Setter(ToolTipProperty, new Binding(nameof(WorkspaceMedia.Path))));
        mediaGrid.ItemContainerStyle = cardContainerStyle;

        var cardRoot = new FrameworkElementFactory(typeof(StackPanel));
        cardRoot.SetBinding(FrameworkElement.WidthProperty, new Binding(nameof(Slider.Value)) { Source = mediaGridZoomSlider });

        var thumbFrame = new FrameworkElementFactory(typeof(Grid));
        thumbFrame.SetBinding(FrameworkElement.HeightProperty, new Binding(nameof(Slider.Value))
        {
            Source = mediaGridZoomSlider,
            Converter = new AspectHeightConverter()
        });
        var thumbBg = new FrameworkElementFactory(typeof(Border));
        thumbBg.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        thumbBg.SetValue(Border.ClipToBoundsProperty, true);
        thumbBg.SetValue(Border.BackgroundProperty, UI.Subtle);

        var gridThumb = new FrameworkElementFactory(typeof(Image));
        gridThumb.SetBinding(Image.SourceProperty, new Binding(nameof(WorkspaceMedia.GridThumbnail)));
        gridThumb.SetValue(Image.StretchProperty, Stretch.UniformToFill);
        gridThumb.AddHandler(LoadedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is FrameworkElement { DataContext: WorkspaceMedia row }) row.LoadGridThumbnail();
        }));
        thumbBg.AppendChild(gridThumb);
        thumbFrame.AppendChild(thumbBg);

        var badges = new FrameworkElementFactory(typeof(StackPanel));
        badges.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
        badges.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Right);
        badges.SetValue(VerticalAlignmentProperty, VerticalAlignment.Top);
        badges.SetValue(MarginProperty, new Thickness(5));

        FrameworkElementFactory MakeBadge(string glyph, string visProp)
        {
            var badge = new FrameworkElementFactory(typeof(Border));
            badge.SetValue(Border.CornerRadiusProperty, new CornerRadius(9));
            badge.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(150, 20, 20, 20)));
            badge.SetValue(Border.PaddingProperty, new Thickness(4, 2, 4, 2));
            badge.SetValue(MarginProperty, new Thickness(2, 0, 0, 0));
            badge.SetBinding(VisibilityProperty, new Binding(visProp) { Converter = new BooleanToVisibilityConverter() });
            var icon = new FrameworkElementFactory(typeof(TextBlock));
            icon.SetValue(TextBlock.TextProperty, glyph);
            icon.SetValue(TextBlock.FontFamilyProperty, UI.IconFont);
            icon.SetValue(TextBlock.FontSizeProperty, 9d);
            icon.SetValue(TextBlock.ForegroundProperty, Brushes.White);
            badge.AppendChild(icon);
            return badge;
        }
        badges.AppendChild(MakeBadge("\uE714", nameof(WorkspaceMedia.IsVideo)));
        badges.AppendChild(MakeBadge("\uE8D6", nameof(WorkspaceMedia.IsAudio)));
        badges.AppendChild(MakeBadge("\uE707", nameof(WorkspaceMedia.HasGps)));

        var pendingBadge = new FrameworkElementFactory(typeof(TextBlock));
        pendingBadge.SetValue(TextBlock.TextProperty, "●");
        pendingBadge.SetValue(TextBlock.FontSizeProperty, 11d);
        pendingBadge.SetValue(TextBlock.ForegroundProperty, UI.Orange);
        pendingBadge.SetValue(MarginProperty, new Thickness(3, -1, 0, 0));
        pendingBadge.SetBinding(VisibilityProperty, new Binding(nameof(WorkspaceMedia.HasPending)) { Converter = new BooleanToVisibilityConverter() });
        badges.AppendChild(pendingBadge);

        thumbFrame.AppendChild(badges);
        cardRoot.AppendChild(thumbFrame);

        var nameText = new FrameworkElementFactory(typeof(TextBlock));
        nameText.SetBinding(TextBlock.TextProperty, new Binding(nameof(WorkspaceMedia.Name)));
        nameText.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
        nameText.SetValue(TextBlock.FontSizeProperty, 11.5d);
        nameText.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        nameText.SetValue(MarginProperty, new Thickness(2, 5, 2, 0));
        cardRoot.AppendChild(nameText);

        var subText = new FrameworkElementFactory(typeof(TextBlock));
        subText.SetBinding(TextBlock.TextProperty, new Binding(nameof(WorkspaceMedia.GridSubtitle)));
        subText.SetValue(TextBlock.FontSizeProperty, 10d);
        subText.SetValue(OpacityProperty, 0.65);
        subText.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        subText.SetValue(MarginProperty, new Thickness(2, 1, 2, 1));
        cardRoot.AppendChild(subText);

        mediaGrid.ItemTemplate = new DataTemplate { VisualTree = cardRoot };
        mediaGrid.ContextMenu = fileContextMenu;

        mediaGrid.SelectionChanged += (_, _) =>
        {
            if (syncingMedia || mode == WorkspaceMode.Transfer) return;
            syncingMedia = true;
            try
            {
                mediaSelection.Clear();
                mediaSelection.UnionWith(mediaGrid.SelectedItems.Cast<WorkspaceMedia>().Select(item => item.Path));
                SyncSelectionToDataGrid();
            }
            finally { syncingMedia = false; }
            UpdateControls(); UpdateMap(true); Inspect();
        };
        mediaGrid.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Space) { Preview(); e.Handled = true; }
            else if (e.Key == Key.Delete) { RemoveSelectedMedia(); e.Handled = true; }
        };
        mediaGrid.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(mediaGrid, source) is ListBoxItem)
                Preview();
        };
        mediaGrid.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(mediaGrid, source) is ListBoxItem { IsSelected: false } row)
                mediaGrid.SelectedItem = row.DataContext;
        };

        // Empty filter state
        filterEmpty.Children.Add(UI.Text("No files match the current filter", 15, true));
        var clearFilterBtn = UI.Button("Clear filter", () => ClearFileFilter(hideBar: false));
        clearFilterBtn.HorizontalAlignment = HorizontalAlignment.Center;
        clearFilterBtn.Margin = new Thickness(0, 10, 0, 0);
        filterEmpty.Children.Add(clearFilterBtn);

        // Footer browser controls (compact icon buttons in bottom status bar for Metadata/Map)
        filterToggleBtn.Click += (_, _) => ToggleFileFilter();
        viewStyleToggleBtn.Click += (_, _) => SetMediaViewStyle(mediaViewStyle == "list" ? "grid" : "list");
        mediaGridZoomSlider.ValueChanged += (_, _) =>
        {
            settings.MediaGridZoom = Math.Clamp(mediaGridZoomSlider.Value, 100, 220);
        };
        mediaGridZoomSlider.LostMouseCapture += (_, _) => SaveSettings();
        mediaGridZoomSlider.PreviewKeyUp += (_, _) => SaveSettings();
        mediaBrowserControls.Children.Add(filterToggleBtn);
        mediaBrowserControls.Children.Add(viewStyleToggleBtn);
        mediaBrowserControls.Children.Add(mediaGridZoomSlider);
    }

    private void SyncSelectionToDataGrid()
    {
        mediaList.SelectedItems.Clear();
        foreach (var item in mediaItems.Where(row => mediaSelection.Contains(row.Path)))
            mediaList.SelectedItems.Add(item);
    }

    private void SyncSelectionToGrid()
    {
        mediaGrid.SelectedItems.Clear();
        foreach (var item in mediaItems.Where(row => mediaSelection.Contains(row.Path)))
            mediaGrid.SelectedItems.Add(item);
    }

    private void ToggleFileFilter()
    {
        if (mode == WorkspaceMode.Transfer) return;
        showFileFilter = !showFileFilter || mediaFilter.IsActive;
        if (!showFileFilter)
        {
            ClearFileFilter(hideBar: true);
            return;
        }
        UpdateMediaEmpty();
        Dispatcher.InvokeAsync(() => { mediaFilterBox.Focus(); mediaFilterBox.SelectAll(); });
    }

    private void ClearFileFilter(bool hideBar)
    {
        mediaFilterBox.Text = "";
        mediaKindFilterBox.SelectedIndex = 0;
        mediaGpsFilterBox.SelectedIndex = 0;
        mediaPendingFilterBox.IsChecked = false;
        mediaFilter = new MediaFilter();
        if (hideBar) showFileFilter = false;
        mediaCollectionView?.Refresh();
        UpdateMediaEmpty();
    }

    private void ApplyMediaFilterFromControls()
    {
        var kind = mediaKindFilterBox.SelectedIndex switch
        {
            1 => MediaKindFilter.Photos,
            2 => MediaKindFilter.Videos,
            3 => MediaKindFilter.Audio,
            _ => MediaKindFilter.All
        };
        var gps = mediaGpsFilterBox.SelectedIndex switch
        {
            1 => MediaGpsFilter.Geotagged,
            2 => MediaGpsFilter.Missing,
            _ => MediaGpsFilter.All
        };
        mediaFilter = new MediaFilter(
            mediaFilterBox.Text ?? "",
            kind,
            gps,
            mediaPendingFilterBox.IsChecked == true);
        mediaCollectionView?.Refresh();
        UpdateMediaEmpty();
    }

    private void SetMediaViewStyle(string style)
    {
        mediaViewStyle = style.Equals("grid", StringComparison.OrdinalIgnoreCase) ? "grid" : "list";
        settings.MediaViewStyle = mediaViewStyle;
        SaveSettings();
        syncingMedia = true;
        try
        {
            if (mediaViewStyle == "grid") SyncSelectionToGrid();
            else SyncSelectionToDataGrid();
        }
        finally { syncingMedia = false; }
        UpdateMediaEmpty();
    }

    private int FilteredMediaCount() => mediaCollectionView?.Cast<object>().Count() ?? mediaItems.Count;

    private bool CanCompareSelectedFiles()
    {
        if (busy || exif is null) return false;
        if (mode == WorkspaceMode.Transfer)
        {
            if (SelectedPaths.Length == 2) return true;
            if (SelectedPaths.Length <= 1 && active?.List.SelectedItem is FileRow row && row.Pair.Matched) return true;
            return false;
        }
        return SelectedPaths.Length == 2;
    }

    private async Task CompareSelectedFilesAsync()
    {
        if (!CanCompareSelectedFiles() || exif is not { } tool) return;
        string leftPath, rightPath;
        if (mode == WorkspaceMode.Transfer)
        {
            if (SelectedPaths.Length == 2)
            {
                leftPath = SelectedPaths[0];
                rightPath = SelectedPaths[1];
            }
            else if (active?.List.SelectedItem is FileRow row && row.Pair is { Original: { } orig, Export: { } exp })
            {
                leftPath = orig;
                rightPath = exp;
            }
            else return;
        }
        else
        {
            var visible = mediaCollectionView?.Cast<WorkspaceMedia>().Where(m => mediaSelection.Contains(m.Path)).ToArray() ?? [];
            if (visible.Length == 2)
            {
                leftPath = visible[0].Path;
                rightPath = visible[1].Path;
            }
            else if (SelectedPaths.Length == 2)
            {
                leftPath = SelectedPaths[0];
                rightPath = SelectedPaths[1];
            }
            else return;
        }

        var leftTags = mediaItems.FirstOrDefault(m => m.Path.Equals(leftPath, StringComparison.OrdinalIgnoreCase))?.Tags
            ?? inspectedDocuments.GetValueOrDefault(leftPath);
        var rightTags = mediaItems.FirstOrDefault(m => m.Path.Equals(rightPath, StringComparison.OrdinalIgnoreCase))?.Tags
            ?? inspectedDocuments.GetValueOrDefault(rightPath);

        if (leftTags is null || rightTags is null)
        {
            await RunOperation(async token =>
            {
                var fetched = await tool.ReadMetadataBatchAsync([leftPath, rightPath], token);
                leftTags ??= fetched.GetValueOrDefault(leftPath) ?? [];
                rightTags ??= fetched.GetValueOrDefault(rightPath) ?? [];
            }, "Reading metadata for comparison…");
        }

        if (leftTags is null || rightTags is null) return;

        var win = new MetadataCompareWindow(
            this,
            leftPath,
            rightPath,
            leftTags,
            rightTags,
            path => drafts.GetValueOrDefault(path),
            (destPath, tag, value) =>
            {
                if (!drafts.TryGetValue(destPath, out var map)) drafts[destPath] = map = new(StringComparer.OrdinalIgnoreCase);
                map[tag] = value;
                UpdatePending();
                Inspect();
            });
        win.ShowDialog();
    }
}

internal sealed class MetadataCompareWindow : Window
{
    private readonly string leftPath;
    private readonly string rightPath;
    private readonly IReadOnlyDictionary<string, string> leftBaseTags;
    private readonly IReadOnlyDictionary<string, string> rightBaseTags;
    private readonly Func<string, Dictionary<string, string>?> draftsFor;
    private readonly Action<string, string, string> stageValue;
    private readonly TextBox searchBox = UI.Input("Search compared tags or values");
    private readonly CheckBox diffsOnly = new() { Content = "Differences only", IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    private readonly TextBlock summaryText = UI.Muted("");
    private readonly ItemsControl rowsHost = new();
    private readonly Button copyAllToLeftBtn, copyAllToRightBtn;
    private ComparisonRow[] currentRows = [];

    public MetadataCompareWindow(
        Window owner,
        string leftPath,
        string rightPath,
        IReadOnlyDictionary<string, string> leftBaseTags,
        IReadOnlyDictionary<string, string> rightBaseTags,
        Func<string, Dictionary<string, string>?> draftsFor,
        Action<string, string, string> stageValue)
    {
        this.leftPath = leftPath;
        this.rightPath = rightPath;
        this.leftBaseTags = leftBaseTags;
        this.rightBaseTags = rightBaseTags;
        this.draftsFor = draftsFor;
        this.stageValue = stageValue;

        Title = "Compare metadata";
        Width = 900;
        Height = 620;
        Owner = owner;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ThemeMode = ThemeMode.System;
        FontFamily = new FontFamily("Segoe UI Variable Text");

        var leftReadOnly = MediaSupport.IsReadOnlyAudioExtension(Path.GetExtension(leftPath));
        var rightReadOnly = MediaSupport.IsReadOnlyAudioExtension(Path.GetExtension(rightPath));

        var root = new DockPanel { Margin = new Thickness(18) };

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var titleStack = new StackPanel();
        titleStack.Children.Add(UI.Text("Compare metadata", 16, true));
        titleStack.Children.Add(summaryText);
        header.Children.Add(titleStack);

        copyAllToRightBtn = UI.Button("Stage all →", () => StageAll(leftToRight: true), $"Copy all differing writable tags to {Path.GetFileName(rightPath)}");
        copyAllToLeftBtn = UI.Button("← Stage all", () => StageAll(leftToRight: false), $"Copy all differing writable tags to {Path.GetFileName(leftPath)}");
        var doneBtn = UI.Button("Done", Close);
        doneBtn.SetResourceReference(StyleProperty, "JoongaAccentButtonStyle");
        var topButtons = UI.Horizontal();
        if (!leftReadOnly) topButtons.Children.Add(copyAllToLeftBtn);
        if (!rightReadOnly) topButtons.Children.Add(copyAllToRightBtn);
        topButtons.Children.Add(doneBtn);
        DockPanel.SetDock(topButtons, Dock.Right);
        header.Children.Add(topButtons);
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);

        var controls = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(diffsOnly, Dock.Right);
        controls.Children.Add(diffsOnly);
        controls.Children.Add(searchBox);
        DockPanel.SetDock(controls, Dock.Top);
        root.Children.Add(controls);

        var colHeader = new Grid { Margin = new Thickness(8, 4, 8, 6) };
        colHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
        colHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        colHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
        colHeader.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        void AddHeader(string label, string? tip, int col)
        {
            var tb = UI.Text(label, 12, true);
            tb.TextTrimming = TextTrimming.CharacterEllipsis;
            if (tip is not null) tb.ToolTip = tip;
            Grid.SetColumn(tb, col);
            colHeader.Children.Add(tb);
        }
        AddHeader("Tag", null, 0);
        AddHeader(Path.GetFileName(leftPath) + (leftReadOnly ? " (read-only audio)" : ""), leftPath, 1);
        AddHeader(Path.GetFileName(rightPath) + (rightReadOnly ? " (read-only audio)" : ""), rightPath, 3);
        DockPanel.SetDock(colHeader, Dock.Top);
        root.Children.Add(colHeader);

        var footerNote = UI.Muted("Staged copy actions stay in memory until you choose Save changes.", 10.5);
        footerNote.Margin = new Thickness(0, 8, 0, 0);
        DockPanel.SetDock(footerNote, Dock.Bottom);
        root.Children.Add(footerNote);

        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = rowsHost };
        root.Children.Add(scroll);
        Content = root;

        searchBox.TextChanged += (_, _) => Rebuild();
        diffsOnly.Checked += (_, _) => Rebuild();
        diffsOnly.Unchecked += (_, _) => Rebuild();
        Rebuild();
    }

    private void Rebuild()
    {
        var leftReadOnly = MediaSupport.IsReadOnlyAudioExtension(Path.GetExtension(leftPath));
        var rightReadOnly = MediaSupport.IsReadOnlyAudioExtension(Path.GetExtension(rightPath));

        currentRows = MetadataComparison.Compare(leftBaseTags, rightBaseTags, draftsFor(leftPath), draftsFor(rightPath));
        var diffCount = currentRows.Count(r => r.IsDifferent);
        summaryText.Text = $"{diffCount} {(diffCount == 1 ? "difference" : "differences")} · {currentRows.Length - diffCount} identical";
        copyAllToLeftBtn.IsEnabled = copyAllToRightBtn.IsEnabled = diffCount > 0;

        var filtered = MetadataComparison.Filter(currentRows, diffsOnly.IsChecked == true, searchBox.Text);
        var panel = new StackPanel();
        if (filtered.Length == 0)
        {
            var empty = UI.Muted(string.IsNullOrWhiteSpace(searchBox.Text) ? "All compared metadata tags match." : "No matching tags found.");
            empty.Margin = new Thickness(12, 24, 12, 24);
            panel.Children.Add(empty);
        }
        else
        {
            foreach (var r in filtered)
            {
                var row = new Grid { Margin = new Thickness(0, 1, 0, 1), Background = r.IsDifferent ? new SolidColorBrush(Color.FromArgb(20, 209, 133, 38)) : Brushes.Transparent };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                var tagPanel = new StackPanel { Margin = new Thickness(8, 6, 8, 6), ToolTip = r.Tag };
                tagPanel.Children.Add(UI.Text(Metadata.Readable(r.Name), 11.5, true));
                tagPanel.Children.Add(UI.Muted($"{r.Category} · {r.Group}", 9.5));
                row.Children.Add(tagPanel);

                var leftVal = UI.Text(r.LeftValue.Length == 0 ? "—" : r.LeftValue, 11.5);
                leftVal.Margin = new Thickness(8, 6, 8, 6);
                if (r.LeftValue.Length == 0) leftVal.Opacity = 0.5;
                Grid.SetColumn(leftVal, 1);
                row.Children.Add(leftVal);

                var actions = UI.Horizontal();
                actions.HorizontalAlignment = HorizontalAlignment.Center;
                if (r.IsDifferent && r.WriteTag is { } writeTag)
                {
                    if (!leftReadOnly)
                    {
                        var toLeft = UI.Button("←", () => { stageValue(leftPath, writeTag, r.RightValue); Rebuild(); }, $"Stage to {Path.GetFileName(leftPath)}");
                        toLeft.Padding = new Thickness(6, 2, 6, 2);
                        toLeft.MinHeight = 24;
                        actions.Children.Add(toLeft);
                    }
                    if (!rightReadOnly)
                    {
                        var toRight = UI.Button("→", () => { stageValue(rightPath, writeTag, r.LeftValue); Rebuild(); }, $"Stage to {Path.GetFileName(rightPath)}");
                        toRight.Padding = new Thickness(6, 2, 6, 2);
                        toRight.MinHeight = 24;
                        actions.Children.Add(toRight);
                    }
                }
                Grid.SetColumn(actions, 2);
                row.Children.Add(actions);

                var rightVal = UI.Text(r.RightValue.Length == 0 ? "—" : r.RightValue, 11.5);
                rightVal.Margin = new Thickness(8, 6, 8, 6);
                if (r.RightValue.Length == 0) rightVal.Opacity = 0.5;
                Grid.SetColumn(rightVal, 3);
                row.Children.Add(rightVal);

                panel.Children.Add(row);
                panel.Children.Add(new Border { Height = 1, Background = UI.Subtle });
            }
        }
        rowsHost.ItemsSource = null;
        rowsHost.Items.Clear();
        rowsHost.Items.Add(panel);
    }

    private void StageAll(bool leftToRight)
    {
        var dest = leftToRight ? rightPath : leftPath;
        foreach (var row in currentRows.Where(r => r.IsDifferent && r.WriteTag is not null))
        {
            stageValue(dest, row.WriteTag!, leftToRight ? row.LeftValue : row.RightValue);
        }
        Rebuild();
    }
}
