using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace MetadataTransfer.Windows;

internal sealed class BatchReviewRow(string path, string[] details, bool canStage = false) : INotifyPropertyChanged
{
    public string Path { get; } = path;
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(Path)) ?? "";
    public string[] Details { get; } = details;
    public bool CanStage { get; } = canStage;
    public string CheckLabel => "Include " + Name;
    public event PropertyChangedEventHandler? PropertyChanged;

    private bool included = canStage;
    public bool Included
    {
        get => included;
        set
        {
            if (!CanStage || included == value) return;
            included = value;
            PropertyChanged?.Invoke(this, new(nameof(Included)));
        }
    }
}

public sealed partial class MainWindow
{
    private HashSet<string> ReviewBatch(string title, List<BatchReviewRow> rows,
        string detail = "Review proposed changes. Save changes writes the staged edits.",
        string confirmLabel = "Stage changes")
    {
        var ready = rows.Count(row => row.CanStage);
        var dialog = UI.Window(title, 780, 510, this);
        dialog.ShowInTaskbar = false;
        var content = new DockPanel { Margin = new Thickness(22) };
        var header = new StackPanel();
        header.Children.Add(UI.Text(title, 20, true));
        var information = UI.Text(detail);
        information.Margin = new Thickness(0, 4, 0, 12);
        header.Children.Add(information);
        var controls = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        var filter = new ComboBox { ItemsSource = new[] { "All files", "Ready", "Skipped" }, SelectedIndex = 0,
            MinWidth = 105, Margin = new Thickness(10, 0, 0, 0), Visibility = ready > 0 ? Visibility.Visible : Visibility.Collapsed };
        System.Windows.Automation.AutomationProperties.SetName(filter, "Filter by status");
        DockPanel.SetDock(filter, Dock.Right);
        controls.Children.Add(filter);
        var search = UI.Input("Filter files or values");
        header.Children.Add(UI.Muted("Filter files or values"));
        controls.Children.Add(search);
        header.Children.Add(controls);
        BatchReviewRow[] shown = [];
        bool bulkEditing = false;
        var bulk = new Button { Padding = new Thickness(12, 6, 12, 6), MinHeight = 32 };
        var scope = new DockPanel { Margin = new Thickness(0, 0, 0, 10),
            Visibility = ready > 0 ? Visibility.Visible : Visibility.Collapsed };
        DockPanel.SetDock(bulk, Dock.Right);
        scope.Children.Add(bulk);
        var shownCount = UI.Muted("");
        scope.Children.Add(shownCount);
        header.Children.Add(scope);
        DockPanel.SetDock(header, Dock.Top);
        content.Children.Add(header);

        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var accept = UI.Button(ready > 0 ? confirmLabel : "Done", () => dialog.DialogResult = true);
        accept.IsDefault = true;
        accept.SetResourceReference(StyleProperty, "JoongaAccentButtonStyle");
        var actions = UI.Horizontal();
        if (ready > 0)
        {
            var cancel = UI.Button("Cancel", () => dialog.DialogResult = false);
            cancel.IsCancel = true;
            actions.Children.Add(cancel);
        }
        actions.Children.Add(accept);
        DockPanel.SetDock(actions, Dock.Right);
        footer.Children.Add(actions);
        var count = UI.Muted("");
        footer.Children.Add(count);
        DockPanel.SetDock(footer, Dock.Bottom);
        content.Children.Add(footer);

        var split = new Grid();
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.95, GridUnitType.Star), MinWidth = 190 });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(9) });
        split.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star), MinWidth = 250 });
        var list = new ListBox { ItemTemplate = BatchFileTemplate(ready > 0), BorderThickness = new Thickness(0) };
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "WorkspaceListItemStyle");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        VirtualizingPanel.SetVirtualizationMode(list, VirtualizationMode.Recycling);
        System.Windows.Automation.AutomationProperties.SetName(list, "Files in review");
        split.Children.Add(list);
        var splitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Center, Background = UI.Subtle };
        Grid.SetColumn(splitter, 1);
        split.Children.Add(splitter);
        var report = UI.Input("File details", multiline: true);
        report.IsReadOnly = true;
        report.VerticalContentAlignment = VerticalAlignment.Top;
        report.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Grid.SetColumn(report, 2);
        split.Children.Add(report);
        content.Children.Add(split);
        dialog.Content = content;

        void UpdateDetails()
        {
            report.Text = list.SelectedItem is BatchReviewRow row
                ? row.Path + "\r\n\r\n" + string.Join("\r\n", row.Details)
                : "No matches for this filter.";
            report.ScrollToHome();
        }
        void UpdateFilter()
        {
            var previous = list.SelectedItem as BatchReviewRow;
            var term = search.Text.Trim();
            var matching = rows.Where(row =>
                (filter.SelectedIndex == 0 || row.CanStage == (filter.SelectedIndex == 1)) &&
                (term.Length == 0 || row.Path.Contains(term, StringComparison.CurrentCultureIgnoreCase) ||
                    row.Details.Any(value => value.Contains(term, StringComparison.CurrentCultureIgnoreCase)))).ToArray();
            shown = matching;
            list.ItemsSource = matching;
            list.SelectedItem = matching.Contains(previous) ? previous : matching.FirstOrDefault();
            UpdateDetails();
            UpdateCount();
        }
        void UpdateCount()
        {
            var anyReady = shown.Any(row => row.CanStage);
            bulk.IsEnabled = anyReady;
            bulk.Content = anyReady && shown.All(row => !row.CanStage || row.Included) ? "Exclude shown" : "Include shown";
            bulk.ToolTip = bulk.Content;
            System.Windows.Automation.AutomationProperties.SetName(bulk, (string)bulk.Content);
            shownCount.Text = $"{shown.Length} of {rows.Count} files shown";
            var included = rows.Count(row => row.Included);
            count.Text = ready > 0 ? $"{included} to stage · {rows.Count - ready} skipped" : $"{rows.Count} files";
            accept.IsEnabled = ready == 0 || included > 0;
        }
        list.SelectionChanged += (_, _) => UpdateDetails();
        search.TextChanged += (_, _) => UpdateFilter();
        filter.SelectionChanged += (_, _) => UpdateFilter();
        void OnInclusionChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (!bulkEditing) UpdateCount();
        }
        void ToggleShown()
        {
            var include = shown.Any(row => row.CanStage && !row.Included);
            bulkEditing = true;
            foreach (var row in shown) row.Included = include;
            bulkEditing = false;
            UpdateCount();
        }
        bulk.Click += (_, _) => ToggleShown();
        foreach (var row in rows) row.PropertyChanged += OnInclusionChanged;
        UpdateFilter();
        var confirmed = dialog.ShowDialog() == true;
        foreach (var row in rows) row.PropertyChanged -= OnInclusionChanged;
        return confirmed ? rows.Where(row => row.Included).Select(row => row.Path).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : new(StringComparer.OrdinalIgnoreCase);
    }

    private static DataTemplate BatchFileTemplate(bool canStage)
    {
        var layout = new FrameworkElementFactory(typeof(DockPanel));
        layout.SetValue(FrameworkElement.MarginProperty, new Thickness(8, 5, 8, 5));
        if (canStage)
        {
            var include = new FrameworkElementFactory(typeof(CheckBox));
            include.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 7, 0));
            include.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            include.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(BatchReviewRow.Included)) { Mode = BindingMode.TwoWay });
            include.SetBinding(IsEnabledProperty, new Binding(nameof(BatchReviewRow.CanStage)));
            include.SetBinding(System.Windows.Automation.AutomationProperties.NameProperty, new Binding(nameof(BatchReviewRow.CheckLabel)));
            layout.AppendChild(include);
        }
        var labels = new FrameworkElementFactory(typeof(StackPanel));
        var filename = new FrameworkElementFactory(typeof(TextBlock));
        filename.SetBinding(TextBlock.TextProperty, new Binding(nameof(BatchReviewRow.Name)));
        filename.SetBinding(ToolTipProperty, new Binding(nameof(BatchReviewRow.Path)));
        filename.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        labels.AppendChild(filename);
        var folder = new FrameworkElementFactory(typeof(TextBlock));
        folder.SetBinding(TextBlock.TextProperty, new Binding(nameof(BatchReviewRow.Folder)));
        folder.SetValue(OpacityProperty, 0.65);
        folder.SetValue(TextBlock.FontSizeProperty, 11.0);
        folder.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        labels.AppendChild(folder);
        layout.AppendChild(labels);
        return new DataTemplate { VisualTree = layout };
    }
}
