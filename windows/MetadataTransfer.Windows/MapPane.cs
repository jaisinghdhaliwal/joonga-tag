using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using MetadataTransfer.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace MetadataTransfer.Windows;

internal sealed class MapPane : DockPanel, IDisposable
{
    private const string MapHost = "joonga-tag.example";
    private const string MapPage = "https://" + MapHost + "/index.html";
    private const string Attribution = "https://www.openstreetmap.org/copyright";
    private readonly WebView2 browser = new();
    private readonly TextBlock coordinates = UI.Text("Click the map to place a pin.");
    private readonly Settings settings;
    private readonly Action saveSettings;
    private readonly Func<GeoPoint?> sourcePoint;
    private readonly Action<double,double,ResolvedAddress?> stage;
    private readonly Action<string[]> selectFiles;
    private GeoPoint? lastPoint;
    private HashSet<string> selection = [], staged = [];
    private bool canWrite, initialized, fitted;
    private string? pinSignature;
    private readonly TextBox query = UI.Input("Search for a place or address");
    private readonly ComboBox places = new() { DisplayMemberPath = nameof(PlaceSearch.Result.Title), MaxDropDownHeight = 220 };
    private readonly TextBlock searchStatus = UI.Muted("");
    private readonly Button search;
    private CancellationTokenSource? pendingSearch;
    private GeoPoint[] locations = [];
    private bool closed;
    private bool ready;
    public Action? ReverseGeocodeRequested, ResolveMissingGpsRequested, AltitudeHeadingRequested, RemoveLocationRequested;

    public MapPane(Settings settings, Action saveSettings, Func<GeoPoint?> sourcePoint,
        Action<double,double,ResolvedAddress?> stage, Action<string[]> selectFiles)
    {
        this.settings=settings;this.saveSettings=saveSettings;this.sourcePoint=sourcePoint;this.stage=stage;this.selectFiles=selectFiles;
        Margin=new Thickness(10,8,10,8);
        var header = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        search = UI.IconButton("\uE721","Search for a place", () => _ = FindPlaces());
        var options = UI.IconButton("\uE909","Map options");
        options.Click+=(_,_)=>OpenMapOptions(options);
        var searchRow = new DockPanel();
        DockPanel.SetDock(options, Dock.Right);
        searchRow.Children.Add(options);
        DockPanel.SetDock(search, Dock.Right);
        searchRow.Children.Add(search);
        var clearQuery=UI.IconButton("\uE711","Clear search",()=>{query.Clear();query.Focus();});
        clearQuery.Visibility=Visibility.Collapsed;
        DockPanel.SetDock(clearQuery,Dock.Right);
        searchRow.Children.Add(clearQuery);
        query.Margin = new Thickness(0, 3, 6, 3);
        searchRow.Children.Add(query);
        header.Children.Add(searchRow);
        System.Windows.Automation.AutomationProperties.SetName(places, "Place search results");
        places.Visibility = Visibility.Collapsed;
        places.Margin = new Thickness(0, 4, 0, 0);
        header.Children.Add(places);
        searchStatus.Visibility = Visibility.Collapsed;
        header.Children.Add(searchStatus);
        search.IsEnabled = false;
        query.IsEnabled = false;
        query.TextChanged += (_, _) =>
        {
            clearQuery.Visibility=query.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
            places.ItemsSource = null;
            places.Visibility = Visibility.Collapsed;
            SetSearchStatus(pendingSearch is null ? null : "Searching…");
            UpdateSearch();
        };
        query.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            _ = FindPlaces();
        };
        places.SelectionChanged += (_, _) =>
        {
            if (!ready || places.SelectedItem is not PlaceSearch.Result place) return;
            if(canWrite&&selection.Count>0)stage(place.Latitude,place.Longitude,null);
            FocusPoint(place.Latitude, place.Longitude);
            places.Visibility=Visibility.Collapsed;
        };

        var footer=new StackPanel{Margin=new Thickness(0,8,0,0)};
        footer.Children.Add(coordinates);
        SetDock(header,Dock.Top);SetDock(footer,Dock.Bottom);
        Children.Add(header);Children.Add(footer);
        var loading = UI.Muted("Loading map…", 13);
        loading.HorizontalAlignment = HorizontalAlignment.Center;
        var mapArea = new Grid { Background = UI.Subtle };
        browser.Visibility = Visibility.Hidden;
        mapArea.Children.Add(loading);
        mapArea.Children.Add(browser);
        Children.Add(mapArea);

        void MapUnavailable(string message)
        {
            coordinates.Text = "Map unavailable.";
            loading.Text = message;
            browser.Visibility = Visibility.Hidden;
        }

        Loaded += async (_, _) =>
        {
            if(initialized)return;
            initialized=true;
            try
            {
                // Reuse the existing tile cache and browser profile.
                var profile = Path.Combine(Settings.LocalFolder, "WebView2");
                var environment = await CoreWebView2Environment.CreateAsync(null, profile);
                if (closed) return;
                await browser.EnsureCoreWebView2Async(environment);
                if (closed) return;
                var core = browser.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.UserAgent += " JoongaTag/1.0";
                core.SetVirtualHostNameToFolderMapping(MapHost, Path.Combine(AppContext.BaseDirectory, "Assets", "Map"),
                    CoreWebView2HostResourceAccessKind.Deny);
                core.NavigationStarting += (_, e) => e.Cancel = e.Uri != MapPage;
                core.NewWindowRequested += (_, e) =>
                {
                    e.Handled = true;
                    if (e.Uri == Attribution || e.Uri == "https://www.esri.com/en-us/legal/terms/full-master-agreement") UI.Open(e.Uri);
                };
                core.WebMessageReceived += OnMapMessage;
                core.NavigationCompleted += (_, e) =>
                {
                    if (e.IsSuccess)
                    {
                        browser.Visibility = Visibility.Visible;
                        loading.Visibility = Visibility.Collapsed;
                    }
                    else MapUnavailable("Could not load the location picker.");
                };
                core.Navigate(MapPage);
            }
            catch (Exception) when (closed) { }
            catch (Exception e)
            {
                MapUnavailable("The map requires Microsoft Edge WebView2 Runtime.\n" + e.Message);
            }
        };

    }

    private void SetSearchStatus(string? message)
    {
        searchStatus.Text = message ?? "";
        searchStatus.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateSearch()
    {
        query.IsEnabled = ready;
        search.IsEnabled = ready && pendingSearch is null && !string.IsNullOrWhiteSpace(query.Text);
    }

    private async Task FindPlaces()
    {
        if (!search.IsEnabled) return;
        var text = query.Text.Trim();
        using var cancellation = new CancellationTokenSource();
        pendingSearch = cancellation;
        UpdateSearch();
        places.ItemsSource = null;
        places.Visibility = Visibility.Collapsed;
        SetSearchStatus("Searching…");
        try
        {
            var results = await PlaceSearch.FindAsync(text, cancellation.Token);
            if (closed || text != query.Text.Trim()) return;
            SetSearchStatus(results.Length == 0 ? "No places found. Try a more specific name or address." : null);
            if (results.Length == 0) return;
            places.ItemsSource = results;
            places.Visibility = Visibility.Visible;
            places.Focus();
            places.IsDropDownOpen = true;
        }
        catch (Exception)
        {
            if (!closed) SetSearchStatus("Place search is unavailable. You can still click the map to place a pin.");
        }
        finally
        {
            pendingSearch = null;
            if (!closed)
            {
                if (text != query.Text.Trim()) SetSearchStatus(null);
                UpdateSearch();
            }
        }
    }

    private void Post(object message) => browser.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(message));

    private void OnMapMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (e.Source != MapPage) return;
        using var document = JsonDocument.Parse(e.WebMessageAsJson);
        var message = document.RootElement;
        if (message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("kind", out var kind) ||
            kind.ValueKind != JsonValueKind.String) return;
        if (kind.GetString() == "ready")
        {
            ready = true;
            UpdatePins();
            SendStyle();
            UpdateActions();
            UpdateSearch();
        }
        else if (kind.GetString()=="file" && message.TryGetProperty("id",out var id) && id.ValueKind==JsonValueKind.String)
        {
            if(id.GetString() is string path && locations.Any(point=>point.Path==path))selectFiles([path]);
        }
        else if(kind.GetString()=="cluster"&&message.TryGetProperty("ids",out var ids)&&ids.ValueKind==JsonValueKind.Array)
        {
            var visible=locations.Where(point=>!settings.MapShowsSelectedOnly||selection.Contains(point.Path))
                .Select(point=>point.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var members=ids.EnumerateArray().Where(id=>id.ValueKind==JsonValueKind.String)
                .Select(id=>id.GetString()).OfType<string>().Where(visible.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if(members.Length>0)selectFiles(members);
        }
        else if (kind.GetString()=="request-thumbnail" && message.TryGetProperty("id",out var thumbnailId) &&
            thumbnailId.ValueKind==JsonValueKind.String && thumbnailId.GetString() is string thumbnailPath)
        {
            _ = SendThumbnailAsync(thumbnailPath);
        }
        else if (kind.GetString() is "pick" or "favourite-menu" &&
            message.TryGetProperty("latitude", out var lat) && lat.ValueKind == JsonValueKind.Number && lat.TryGetDouble(out var latitude) &&
            message.TryGetProperty("longitude", out var lon) && lon.ValueKind == JsonValueKind.Number && lon.TryGetDouble(out var longitude) &&
            latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180)
        {
            if (kind.GetString() == "favourite-menu")
            {
                var point = new GeoPoint("", latitude, longitude);
                var menu = new ContextMenu { PlacementTarget = this, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
                var item = new MenuItem { Header = "Save to Favourites…" };
                item.Click += (_, _) => SaveFavouriteAt(point);
                menu.Items.Add(item);
                menu.IsOpen = true;
                return;
            }
            lastPoint=new GeoPoint("",latitude,longitude);
            if(canWrite&&selection.Count>0)stage(latitude,longitude,null);
            UpdateActions();
        }
    }

    private async Task SendThumbnailAsync(string path)
    {
        string? image = null;
        if (locations.Any(point => point.Path == path))
        {
            try
            {
                if (await Thumbnails.Load(path, 96) is BitmapSource thumbnail)
                {
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(thumbnail));
                    using var buffer = new MemoryStream();
                    encoder.Save(buffer);
                    image = Convert.ToBase64String(buffer.ToArray());
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidOperationException)
            {
                // Files can become unavailable after the pins have loaded.
            }
        }
        if (!closed) Post(new { kind = "thumbnail", id = path, image });
    }

    public void SetFiles(GeoPoint[] points,HashSet<string> selected,HashSet<string> pending,bool editable,bool focus)
    {
        locations=points;selection=selected;staged=pending;canWrite=editable;
        UpdatePins();
        if(ready&&focus&&sourcePoint() is { } point)FocusPoint(point.Latitude,point.Longitude);
        UpdateActions();
    }

    private void UpdatePins()
    {
        if(!ready)return;
        var pins=locations.Where(point=>!settings.MapShowsSelectedOnly||selection.Contains(point.Path))
            .Select(point=>new { id=point.Path, name=Path.GetFileName(point.Path), latitude=point.Latitude,longitude=point.Longitude,
                heading=point.Heading, pending=staged.Contains(point.Path),selected=selection.Contains(point.Path) }).ToArray();
        var signature=JsonSerializer.Serialize(pins);
        if(signature==pinSignature)return;
        pinSignature=signature;
        Post(new { kind="files",locations=pins,fit=!fitted });
        fitted|=pins.Length>0;
    }

    private void SendStyle()
    {
        if(ready)Post(new { kind="style",value=settings.MapStyle.ToLowerInvariant() });
    }

    private void OpenMapOptions(Button anchor)
    {
        var menu=new ContextMenu{PlacementTarget=anchor,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        foreach(var value in new[]{"Normal","Hybrid","Satellite"})
        {
            var item=new MenuItem{Header=value,IsCheckable=true,IsChecked=settings.MapStyle==value};
            item.Click+=(_,_)=>{settings.MapStyle=value;saveSettings();SendStyle();};
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var selected=new MenuItem{Header="Show selected files only",IsCheckable=true,IsChecked=settings.MapShowsSelectedOnly};
        selected.Click+=(_,_)=>{settings.MapShowsSelectedOnly=selected.IsChecked;saveSettings();UpdatePins();};
        menu.Items.Add(selected);
        var fit=new MenuItem{Header="Fit visible pins",IsEnabled=ready&&locations.Any(point=>!settings.MapShowsSelectedOnly||selection.Contains(point.Path))};
        fit.Click+=(_,_)=>Post(new { kind="fit" });
        menu.Items.Add(fit);
        var centre=new MenuItem{Header="Use map centre",IsEnabled=ready&&canWrite&&selection.Count>0};
        centre.Click+=(_,_)=>Post(new { kind="pick-center" });
        menu.Items.Add(centre);
        menu.Items.Add(new Separator());
        var autoAddress = new MenuItem { Header = "Auto-fill address on pin", IsCheckable = true, IsChecked = settings.AutoReverseGeocode };
        autoAddress.Click += (_, _) => { settings.AutoReverseGeocode = autoAddress.IsChecked; saveSettings(); };
        menu.Items.Add(autoAddress);
        var reverseItem = new MenuItem { Header = "Reverse geocode selected…", IsEnabled = canWrite && selection.Count > 0 };
        reverseItem.Click += (_, _) => ReverseGeocodeRequested?.Invoke();
        menu.Items.Add(reverseItem);
        var resolveItem = new MenuItem { Header = "Resolve missing GPS…", IsEnabled = canWrite && selection.Count > 0 };
        resolveItem.Click += (_, _) => ResolveMissingGpsRequested?.Invoke();
        menu.Items.Add(resolveItem);
        var altHeadingItem = new MenuItem { Header = "Set altitude & heading…", IsEnabled = canWrite && selection.Count > 0 };
        altHeadingItem.Click += (_, _) => AltitudeHeadingRequested?.Invoke();
        menu.Items.Add(altHeadingItem);
        var removeLocItem = new MenuItem { Header = "Remove location", IsEnabled = canWrite && selection.Count > 0 };
        removeLocItem.Click += (_, _) => RemoveLocationRequested?.Invoke();
        menu.Items.Add(removeLocItem);
        menu.IsOpen=true;
    }

    private void UpdateActions()
    {
        coordinates.Text=sourcePoint() is { } point
            ? string.Create(CultureInfo.InvariantCulture,$"{point.Latitude:F6}, {point.Longitude:F6}")+(staged.Contains(point.Path)?" · Pending":"")
            : selection.Count==0?"Select a file to set its location":$"Click the map to set location for {selection.Count} selected";
    }

    private void FocusPoint(double latitude,double longitude)
    {
        lastPoint=new GeoPoint("",latitude,longitude);
        if(ready)Post(new { kind="focus",latitude,longitude });
    }

    public void OpenFavourites(Button anchor)
    {
        var menu=new ContextMenu{PlacementTarget=anchor,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        MenuItem Item(string title,Action action,bool enabled=true)
        {
            var item=new MenuItem{Header=title.Replace("_","__"),IsEnabled=enabled};
            item.Click+=(_,_)=>action();
            return item;
        }
        menu.Items.Add(Item("Save current location…",SaveFavourite,sourcePoint() is not null||lastPoint is not null));
        foreach(var favourite in settings.MapFavourites)
        {
            var addressSummary = favourite.AddressSummary();
            var label = addressSummary.Length == 0 ? favourite.Name : $"{favourite.Name}  ({addressSummary})";
            var entry=new MenuItem{Header=label.Replace("_","__")};
            entry.Items.Add(Item("Show on map",()=>FocusPoint(favourite.Latitude,favourite.Longitude)));
            entry.Items.Add(Item("Apply to selection",()=>{stage(favourite.Latitude,favourite.Longitude,favourite.ToResolvedAddress());FocusPoint(favourite.Latitude,favourite.Longitude);},canWrite&&selection.Count>0));
            entry.Items.Add(Item("Edit…",()=>SaveFavouriteAt(new GeoPoint("",favourite.Latitude,favourite.Longitude),favourite)));
            entry.Items.Add(Item("Remove",()=>{settings.MapFavourites.Remove(favourite);saveSettings();}));
            menu.Items.Add(entry);
        }
        menu.IsOpen=true;
    }

    public void SaveFavourite()
    {
        if((lastPoint??sourcePoint()) is not { } point){SetSearchStatus("Pick a point on the map or select a geotagged file first.");return;}
        SaveFavouriteAt(point);
    }

    private void SaveFavouriteAt(GeoPoint point, FavouriteLocation? existing = null)
    {
        var coordsText = string.Create(CultureInfo.InvariantCulture, $"{point.Latitude:F6}, {point.Longitude:F6}");
        var dialog = UI.Window(existing is null ? "Save favourite location" : "Edit favourite location", 450, 420, Window.GetWindow(this));
        dialog.SizeToContent = SizeToContent.Height;
        dialog.ResizeMode = ResizeMode.NoResize;
        dialog.ShowInTaskbar = false;

        var panel = new StackPanel { Margin = new Thickness(18) };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var lookupStatus = UI.Muted("", 10.5);
        DockPanel.SetDock(lookupStatus, Dock.Right);
        header.Children.Add(lookupStatus);
        var titleBlock = new StackPanel();
        titleBlock.Children.Add(UI.Text(existing is null ? "Save favourite location" : "Edit favourite location", 16, true));
        titleBlock.Children.Add(UI.Muted(coordsText, 11));
        header.Children.Add(titleBlock);
        panel.Children.Add(header);

        TextBox AddRow(string label, string initial, string placeholder)
        {
            panel.Children.Add(UI.Muted(label, 11));
            var box = UI.Input(placeholder, initial);
            box.Margin = new Thickness(0, 3, 0, 8);
            panel.Children.Add(box);
            return box;
        }

        var nameBox = AddRow("Name", existing?.Name ?? "", "Name, e.g. Home or Studio");
        var subBox = AddRow("Street / Sub-location (fix door number here)", existing?.SubLocation ?? "", "Door number & street");
        var cityBox = AddRow("City", existing?.City ?? "", "City");
        var stateBox = AddRow("State / Region", existing?.State ?? "", "State, province, or county");

        panel.Children.Add(UI.Muted("Country & Code", 11));
        var countryGrid = new Grid { Margin = new Thickness(0, 3, 0, 8) };
        countryGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        countryGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        countryGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        var countryBox = UI.Input("Country", existing?.Country ?? "");
        var codeBox = UI.Input("ISO code, e.g. GB", existing?.CountryCode ?? "");
        countryGrid.Children.Add(countryBox);
        Grid.SetColumn(codeBox, 2);
        countryGrid.Children.Add(codeBox);
        panel.Children.Add(countryGrid);

        panel.Children.Add(UI.Muted("When saved, applying this favourite writes its address fields as well as its coordinates.", 10.5));

        CancellationTokenSource? lookupCts = null;
        async Task RunLookupAsync(bool force)
        {
            lookupCts?.Cancel();
            lookupCts?.Dispose();
            lookupCts = new CancellationTokenSource();
            lookupStatus.Text = "Looking up address…";
            try
            {
                var resolved = await PlaceSearch.ReverseAsync(point.Latitude, point.Longitude, lookupCts.Token);
                if (resolved is not null)
                {
                    if (force || string.IsNullOrWhiteSpace(subBox.Text)) subBox.Text = resolved.SubLocation;
                    if (force || string.IsNullOrWhiteSpace(cityBox.Text)) cityBox.Text = resolved.City;
                    if (force || string.IsNullOrWhiteSpace(stateBox.Text)) stateBox.Text = resolved.State;
                    if (force || string.IsNullOrWhiteSpace(countryBox.Text)) countryBox.Text = resolved.Country;
                    if (force || string.IsNullOrWhiteSpace(codeBox.Text)) codeBox.Text = resolved.CountryCode;
                    lookupStatus.Text = "";
                }
                else
                {
                    lookupStatus.Text = "No address found";
                }
            }
            catch
            {
                lookupStatus.Text = "";
            }
        }

        var autoFill = UI.Button("Auto-fill address", () => _ = RunLookupAsync(force: true));
        var clearAddr = UI.Button("Clear address", () =>
        {
            subBox.Text = cityBox.Text = stateBox.Text = countryBox.Text = codeBox.Text = "";
        });
        var cancel = UI.Button("Cancel", () => dialog.DialogResult = false);
        cancel.IsCancel = true;
        var save = UI.Button("Save", () => { if (!string.IsNullOrWhiteSpace(nameBox.Text)) dialog.DialogResult = true; });
        save.IsDefault = true;
        save.SetResourceReference(StyleProperty, "JoongaAccentButtonStyle");

        var actions = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var leftActions = UI.Horizontal(autoFill, clearAddr);
        var rightActions = UI.Horizontal(cancel, save);
        DockPanel.SetDock(leftActions, Dock.Left);
        DockPanel.SetDock(rightActions, Dock.Right);
        actions.Children.Add(leftActions);
        actions.Children.Add(rightActions);
        actions.Children.Add(new Border());
        panel.Children.Add(actions);

        dialog.Content = panel;
        dialog.Loaded += (_, _) =>
        {
            nameBox.Focus();
            if (existing is null && string.IsNullOrWhiteSpace(subBox.Text) && string.IsNullOrWhiteSpace(cityBox.Text))
            {
                _ = RunLookupAsync(force: false);
            }
        };
        dialog.Closed += (_, _) => { lookupCts?.Cancel(); lookupCts?.Dispose(); };

        if (dialog.ShowDialog() != true) return;
        static string? Clean(string value, bool upper = false)
        {
            var t = value.Trim();
            if (t.Length == 0) return null;
            return upper ? t.ToUpperInvariant() : t;
        }
        var title = nameBox.Text.Trim();
        var updated = new FavouriteLocation(
            title,
            point.Latitude,
            point.Longitude,
            Clean(subBox.Text),
            Clean(cityBox.Text),
            Clean(stateBox.Text),
            Clean(countryBox.Text),
            Clean(codeBox.Text, upper: true));
        if (existing is not null) settings.MapFavourites.Remove(existing);
        settings.MapFavourites.RemoveAll(item => item.Name.Equals(title, StringComparison.OrdinalIgnoreCase));
        settings.MapFavourites.Add(updated);
        saveSettings();
    }

    public void Dispose()
    { closed=true;pendingSearch?.Cancel();browser.Dispose(); }
}
