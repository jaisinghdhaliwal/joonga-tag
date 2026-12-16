using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MetadataTransfer.Core;
using System.IO;
namespace MetadataTransfer.Windows;

internal sealed class Inspector : DockPanel
{
    private readonly StackPanel content=new(){Margin=new Thickness(18)};
    private readonly StackPanel metadataControls=new();
    private readonly TextBox search=UI.Input("Search metadata");
    private readonly CheckBox edit=new(){Content="Edit metadata",Margin=new Thickness(4,10,0,10)};
    private readonly CheckBox differences=new(){Content="Differences only",Margin=new Thickness(4,4,0,8)};
    private readonly StackPanel groups=new();
    private readonly ContextMenu tagMenu = new();
    private readonly ComboBox sectionJump=new(){MinWidth=150,MaxHeight=32,VerticalAlignment=VerticalAlignment.Center,Visibility=Visibility.Collapsed};
    private readonly TextBlock heading=UI.Text("Preview",14,true);
    private readonly TextBlock title=UI.Text("No selection",16,true),description=UI.Muted("Select a file to preview its metadata.");
    private readonly Image image=new(){Height=172,Stretch=Stretch.Uniform,Margin=new Thickness(0,0,0,16)};
    private readonly Button save,revert,addTag,profileButton;
    private readonly StackPanel editingControls=new();
    private readonly TextBlock count=UI.Muted("");
    private readonly TextBlock pendingLocation=UI.Muted("");
    private readonly Border readOnlyAudioBanner = new();
    private readonly Border artworkCard = new();
    private readonly Image artworkImage = new() { Width = 48, Height = 48, Stretch = Stretch.UniformToFill };
    private readonly TextBlock artworkStatus = UI.Muted("", 10.5);
    private readonly Button artworkExtractBtn, artworkSetBtn, artworkRemoveBtn;
    private readonly HashSet<string> collapsed=["Other Metadata"];
    private MetadataField[] fields=[];private GeoPoint[] locations=[];private string[] paths=[];
    private bool locked, reading, canCompare, workspaceEditing, isReadOnlyAudio;
    private readonly Button close;
    private int pending, imageVersion, artworkVersion;
    private string? thumbnailPath, readMessage;
    private bool showAdvancedDates;
    public Func<ExifService?>? GetExifService;
    public Func<string, string[]?>? StagedWorkflowDraftsFor;
    public Action<string[]>? ExtractArtworkRequested, SetArtworkRequested, RemoveArtworkRequested;
    public Action<string,string>? Stage;
    public Action<string,string[],string[]>? StageKeywordDelta;
    public Action? AddTagRequested;
    public Func<string,Dictionary<string,string>?>? InspectedTagsFor;
    public Func<string,Dictionary<string,string>?>? DraftMapFor;
    public string ActiveProfileId { get; set; } = TagProfile.AllId;
    public List<TagProfile> CustomProfiles { get; set; } = [];
    public Action<string>? ProfileSelected;
    public Action<string[]>? SaveProfileRequested;
    public Action<string>? DeleteProfileRequested;
    public Func<UnifiedDateSummary>? GetUnifiedDateSummary;
    public Func<string,bool>? StageUnifiedDate;
    public Action<string,bool>? StageUnifiedTimeZone;
    public HashSet<string> PinnedTags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Action? PinnedTagsChanged;
    public Action<string,string[]>? CompareTag;
    public Func<string,(string? Value,bool Mixed)>? DraftValue;
    public Action? SaveRequested,RevertRequested,HideRequested;
    public event Action<GeoPoint[]>? MapRequested;
    public Inspector()
    {
        var header=new DockPanel{Margin=new Thickness(18,10,12,10)};
        close=UI.IconButton("\uE76C","Hide preview",()=>HideRequested?.Invoke(),"Ctrl+I");
        DockPanel.SetDock(close,Dock.Right);header.Children.Add(close);
        profileButton = UI.IconButton("\uE71C", "Tag visibility profile", OpenProfileMenu);
        DockPanel.SetDock(profileButton, Dock.Right); header.Children.Add(profileButton);
        DockPanel.SetDock(sectionJump,Dock.Right);header.Children.Add(sectionJump);
        System.Windows.Automation.AutomationProperties.SetName(sectionJump,"Jump to metadata section");
        sectionJump.SelectionChanged+=(_,_)=> {
            if(sectionJump.SelectedIndex<=0||sectionJump.SelectedItem is not string name)return;
            sectionJump.SelectedIndex=0;
            if(groups.Children.OfType<Expander>().FirstOrDefault(group=>Equals(group.Header,name)) is { } target)
            {
                target.IsExpanded=true;
                target.Dispatcher.InvokeAsync(()=>target.BringIntoView());
            }
        };
        header.Children.Add(heading);
        DockPanel.SetDock(header,Dock.Top);Children.Add(header);
        var scroll=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Children.Add(scroll);
        image.Visibility = Visibility.Collapsed;
        content.Children.Add(image);content.Children.Add(title);description.Margin=new Thickness(0,6,0,14);content.Children.Add(description);

        readOnlyAudioBanner.CornerRadius = new CornerRadius(7);
        readOnlyAudioBanner.Padding = new Thickness(10, 7, 10, 7);
        readOnlyAudioBanner.Margin = new Thickness(0, 0, 0, 12);
        readOnlyAudioBanner.BorderThickness = new Thickness(1);
        readOnlyAudioBanner.BorderBrush = UI.Subtle;
        readOnlyAudioBanner.Background = new SolidColorBrush(Color.FromArgb(20, 128, 128, 128));
        var roText = UI.Muted("Tags for this audio format are read-only; M4A/M4B files are directly editable.", 10.5);
        roText.TextWrapping = TextWrapping.Wrap;
        readOnlyAudioBanner.Child = roText;
        readOnlyAudioBanner.Visibility = Visibility.Collapsed;
        content.Children.Add(readOnlyAudioBanner);

        artworkExtractBtn = UI.Button("Extract…", () => { if (paths.Length == 1) ExtractArtworkRequested?.Invoke(paths); });
        artworkSetBtn = UI.Button("Set…", () => { if (paths.Length == 1) SetArtworkRequested?.Invoke(paths); });
        artworkRemoveBtn = UI.Button("Remove", () => { if (paths.Length == 1) RemoveArtworkRequested?.Invoke(paths); });
        artworkExtractBtn.Padding = artworkSetBtn.Padding = artworkRemoveBtn.Padding = new Thickness(8, 3, 8, 3);
        artworkCard.CornerRadius = new CornerRadius(8);
        artworkCard.Padding = new Thickness(10);
        artworkCard.Margin = new Thickness(0, 0, 0, 14);
        artworkCard.BorderThickness = new Thickness(1);
        artworkCard.BorderBrush = UI.Subtle;
        artworkCard.Background = new SolidColorBrush(Color.FromArgb(18, 128, 128, 128));
        var artBorder = new Border
        {
            Width = 48, Height = 48, CornerRadius = new CornerRadius(6), ClipToBounds = true,
            BorderThickness = new Thickness(1), BorderBrush = UI.Subtle, Margin = new Thickness(0, 0, 10, 0),
            Child = artworkImage
        };
        var artText = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        artText.Children.Add(UI.Text("Cover Artwork", 11.5, true));
        artworkStatus.TextWrapping = TextWrapping.Wrap;
        artText.Children.Add(artworkStatus);
        var artTop = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        DockPanel.SetDock(artBorder, Dock.Left);
        artTop.Children.Add(artBorder);
        artTop.Children.Add(artText);
        var artButtons = UI.Horizontal(artworkExtractBtn, artworkSetBtn, artworkRemoveBtn);
        var artLayout = new StackPanel();
        artLayout.Children.Add(artTop);
        artLayout.Children.Add(artButtons);
        artworkCard.Child = artLayout;
        artworkCard.Visibility = Visibility.Collapsed;
        content.Children.Add(artworkCard);

        content.Children.Add(metadataControls);
        metadataControls.Children.Add(UI.Muted("Search metadata"));search.Margin=new Thickness(0,4,0,6);
        metadataControls.Children.Add(search);
        metadataControls.Children.Add(UI.Horizontal(differences,edit));
        save=UI.Button("Save changes",()=>SaveRequested?.Invoke(),"Write changes to every selected file · Ctrl+S");
        save.SetResourceReference(StyleProperty,"JoongaAccentButtonStyle");
        revert=UI.Button("Revert",()=>RevertRequested?.Invoke());
        addTag=UI.Button("Add tag…",()=>AddTagRequested?.Invoke(),"Browse or add any writable ExifTool tag");
        editingControls.Children.Add(UI.Muted("Blank values remove a tag when saved."));
        editingControls.Children.Add(UI.Horizontal(revert,addTag,save));editingControls.Children.Add(count);editingControls.Children.Add(pendingLocation);
        pendingLocation.Visibility=Visibility.Collapsed;
        content.Children.Add(editingControls);content.Children.Add(groups);
        edit.Checked+=(_,_)=>Render();edit.Unchecked+=(_,_)=>Render();search.TextChanged+=(_,_)=>Render();differences.Checked+=(_,_)=>Render();differences.Unchecked+=(_,_)=>Render();Render();
    }
    internal void EnableEditing()=>edit.IsChecked=true;
    public bool Editing => (workspaceEditing || edit.IsChecked==true) && !isReadOnlyAudio;
    public void SetWorkspaceEditing(bool enabled)
    {
        workspaceEditing=enabled;
        heading.Text=enabled?"Metadata":"Preview";
        close.Visibility=Visibility.Visible;
        edit.Visibility=differences.Visibility=save.Visibility=enabled?Visibility.Collapsed:Visibility.Visible;
        image.Height=enabled?210:172;
        Render();
    }
    public void SetBusy(bool value)
    {
        locked=value;
        groups.IsEnabled=!locked;
        UpdateControls();
    }
    public void SetPending(int changes)
    {
        pending=changes;
        count.Text=changes==0?"No unsaved changes":$"{changes} pending assignments";
        UpdateControls();
    }
    public void SetPendingLocation(GeoPoint[] locations)
    {
        var points=locations.Select(point=>(point.Latitude,point.Longitude)).Distinct().ToArray();
        pendingLocation.Visibility=points.Length==0?Visibility.Collapsed:Visibility.Visible;
        if(points.Length>0)
            UI.SetStatusText(pendingLocation,points.Length==1?FormattableString.Invariant($"Pending location · {points[0].Latitude:F6}, {points[0].Longitude:F6}"):"Multiple pending locations",UI.Orange);
    }
    private void UpdateControls()
    {
        bool available = !locked && !reading && readMessage is null && paths.Length > 0;
        search.IsEnabled = available;
        edit.IsEnabled = available && !isReadOnlyAudio;
        editingControls.IsEnabled = available && !isReadOnlyAudio;
        addTag.IsEnabled = available && !isReadOnlyAudio;
        profileButton.IsEnabled = !locked && !reading;
        differences.IsEnabled = available && canCompare && !Editing;
        save.IsEnabled = revert.IsEnabled = available && !isReadOnlyAudio && pending > 0;
        artworkExtractBtn.IsEnabled = artworkSetBtn.IsEnabled = artworkRemoveBtn.IsEnabled = !locked && !reading && GetExifService?.Invoke() is not null;
    }

    private void OpenProfileMenu()
    {
        var menu = new ContextMenu();
        foreach (var profile in TagProfile.BuiltIn.Concat(CustomProfiles))
        {
            var item = new MenuItem
            {
                Header = profile.Name,
                IsCheckable = true,
                IsChecked = profile.Id == ActiveProfileId
            };
            item.Click += (_, _) =>
            {
                ActiveProfileId = profile.Id;
                ProfileSelected?.Invoke(profile.Id);
                Render();
            };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var saveProfile = new MenuItem { Header = "Save pinned tags as profile…", IsEnabled = PinnedTags.Count > 0 };
        saveProfile.Click += (_, _) => SaveProfileRequested?.Invoke(PinnedTags.Order(StringComparer.OrdinalIgnoreCase).ToArray());
        menu.Items.Add(saveProfile);
        if (CustomProfiles.Count > 0)
        {
            var deleteMenu = new MenuItem { Header = "Delete custom profile" };
            foreach (var profile in CustomProfiles)
            {
                var del = new MenuItem { Header = profile.Name };
                del.Click += (_, _) => DeleteProfileRequested?.Invoke(profile.Id);
                deleteMenu.Items.Add(del);
            }
            menu.Items.Add(deleteMenu);
        }
        menu.PlacementTarget = profileButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }
    public Task SetSelection(string[] selected, string side)
    {
        paths=selected;fields=[];locations=[];canCompare=false;
        isReadOnlyAudio = paths.Length > 0 && paths.All(p => MediaSupport.IsReadOnlyAudioExtension(Path.GetExtension(p)));
        reading=paths.Length>0;readMessage=null;
        title.Text=paths.Length==0?"No selection":paths.Length==1?Path.GetFileName(paths[0]):$"{paths.Length} files selected";
        description.Text=paths.Length==0?"Select a file to preview its metadata.":paths.Length==1?paths[0]:$"Selected {side.ToLowerInvariant()}";
        description.ToolTip=string.Join(Environment.NewLine,paths);Render();
        _ = UpdateArtworkCardAsync();
        return SetThumbnail(paths.Length==1?paths[0]:null);
    }

    private async Task UpdateArtworkCardAsync()
    {
        var single = paths.Length == 1 ? paths[0] : null;
        if (single is null)
        {
            artworkVersion++;
            artworkImage.Source = null;
            artworkCard.Visibility = Visibility.Collapsed;
            return;
        }
        var ext = Path.GetExtension(single);
        var tags = InspectedTagsFor?.Invoke(single);
        var stagedOp = StagedWorkflowDraftsFor?.Invoke(single)?.LastOrDefault(op =>
            op.StartsWith("-ItemList:CoverArt=", StringComparison.OrdinalIgnoreCase) ||
            op.StartsWith("-ItemList:CoverArt<=", StringComparison.OrdinalIgnoreCase));
        var hasTag = tags is not null && MediaSupport.HasEmbeddedArtworkTag(tags);
        var writable = MediaSupport.IsArtworkWritableExtension(ext);
        if (!hasTag && !writable && stagedOp is null)
        {
            artworkVersion++;
            artworkImage.Source = null;
            artworkCard.Visibility = Visibility.Collapsed;
            return;
        }

        artworkCard.Visibility = Visibility.Visible;
        artworkSetBtn.Visibility = Editing && writable ? Visibility.Visible : Visibility.Collapsed;
        var version = ++artworkVersion;

        if (stagedOp is not null)
        {
            if (stagedOp.Equals("-ItemList:CoverArt=", StringComparison.OrdinalIgnoreCase))
            {
                artworkImage.Source = null;
                UI.SetStatusText(artworkStatus, "Removal staged · Save Changes to apply", UI.Orange);
                artworkExtractBtn.Visibility = Visibility.Collapsed;
                artworkSetBtn.Content = "Set…";
                artworkRemoveBtn.Visibility = Visibility.Collapsed;
                return;
            }
            if (stagedOp.StartsWith("-ItemList:CoverArt<=", StringComparison.OrdinalIgnoreCase))
            {
                var src = stagedOp["-ItemList:CoverArt<=".Length..];
                if (File.Exists(src))
                {
                    var bytes = await File.ReadAllBytesAsync(src);
                    if (version != artworkVersion) return;
                    artworkImage.Source = Thumbnails.DecodeBytes(bytes, 160);
                    UI.SetStatusText(artworkStatus, "Staged: " + Path.GetFileName(src), UI.Orange);
                    artworkExtractBtn.Visibility = Visibility.Collapsed;
                    artworkSetBtn.Content = "Replace…";
                    artworkRemoveBtn.Visibility = Editing && writable ? Visibility.Visible : Visibility.Collapsed;
                    return;
                }
            }
        }

        artworkImage.Source = null;
        UI.SetStatusText(artworkStatus, hasTag ? "Loading artwork…" : "No embedded artwork", null);
        artworkExtractBtn.Visibility = Visibility.Collapsed;
        artworkSetBtn.Content = hasTag ? "Replace…" : "Set…";
        artworkRemoveBtn.Visibility = Editing && writable && hasTag ? Visibility.Visible : Visibility.Collapsed;

        var tool = GetExifService?.Invoke();
        if (!hasTag || tool is null) return;
        var extracted = await tool.ExtractEmbeddedPreviewAsync(single, MediaSupport.ArtworkTags(ext));
        if (version != artworkVersion) return;
        if (extracted is { } found && Thumbnails.DecodeBytes(found.Data, 160) is { } rendered)
        {
            artworkImage.Source = rendered;
            var sizeText = rendered is System.Windows.Media.Imaging.BitmapSource bmp
                ? $"{found.Format.ToUpperInvariant()} · {bmp.PixelWidth} × {bmp.PixelHeight}"
                : found.Format.ToUpperInvariant();
            UI.SetStatusText(artworkStatus, sizeText, null);
            artworkExtractBtn.Visibility = Visibility.Visible;
            artworkSetBtn.Content = "Replace…";
            artworkRemoveBtn.Visibility = Editing && writable ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            UI.SetStatusText(artworkStatus, "No embedded artwork", null);
        }
    }

    public GeoPoint? LocationFor(string path) => locations.FirstOrDefault(point=>point.Path.Equals(path,StringComparison.OrdinalIgnoreCase));

    private async Task SetThumbnail(string? path)
    {
        if (string.Equals(path,thumbnailPath,StringComparison.OrdinalIgnoreCase)) return;
        thumbnailPath=path;
        var version=++imageVersion;
        image.Source=null;
        image.Visibility=path is null?Visibility.Collapsed:Visibility.Visible;
        if(path is not null)
        {
            var thumb=await Thumbnails.Load(path,640);
            if(version==imageVersion)image.Source=thumb;
        }
    }
    public void SetMetadata(MetadataField[] values,GeoPoint[] pins,bool compare,string? error=null)
    {
        fields=values;locations=pins;canCompare=compare;reading=false;readMessage=error;
        Render();
        _ = UpdateArtworkCardAsync();
    }
    public void RefreshFields()
    {
        Render();
        _ = UpdateArtworkCardAsync();
    }
    private void Render()
    {
        readOnlyAudioBanner.Visibility = isReadOnlyAudio && paths.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        metadataControls.Visibility=paths.Length>0?Visibility.Visible:Visibility.Collapsed;
        editingControls.Visibility=Editing&&paths.Length>0&&!reading&&readMessage is null?Visibility.Visible:Visibility.Collapsed;
        UpdateControls();
        groups.Children.Clear();
        sectionJump.Visibility=Visibility.Collapsed;
        if(paths.Length==0)return;
        if(reading||readMessage is not null)
        {
            groups.Children.Add(UI.Muted(readMessage??"Reading metadata…"));
            return;
        }
        var query=search.Text.Trim();
        var activeProfile = TagProfile.BuiltIn.Concat(CustomProfiles).FirstOrDefault(p => p.Id == ActiveProfileId) ?? TagProfile.BuiltIn[0];
        bool differencesOnly=!Editing&&canCompare&&differences.IsChecked==true;
        var filtered=fields.Where(f=>(!differencesOnly||f.Different) &&
            (Editing||f.Mixed||f.Value.Length>0||f.Reference is not null) &&
            (query.Length>0 ? $"{f.Category} {Metadata.Readable(f.Name)} {f.Tag} {f.Value} {f.Reference}".Contains(query,StringComparison.OrdinalIgnoreCase)
                            : activeProfile.Allows(f.Tag, f.Name, f.Category, PinnedTags))).ToArray();
        bool showLocation = query.Length == 0 || "Location GPS Map".Contains(query,StringComparison.OrdinalIgnoreCase);
        bool showUnifiedDatesSearch = query.Length == 0 || "Dates Times Date Time Time Zone Daylight Saving DST".Contains(query,StringComparison.OrdinalIgnoreCase);
        if(filtered.Length==0 && (!showLocation||workspaceEditing) && !showUnifiedDatesSearch){groups.Children.Add(UI.Muted("No matching metadata."));return;}
        foreach(var category in Metadata.Categories.Prepend("Pinned Tags"))
        {
            var values=filtered.Where(f=>(PinnedTags.Contains(f.Tag) ? "Pinned Tags" : f.Category)==category).ToArray();
            bool showMap = !workspaceEditing && category == "Location" && showLocation;
            bool showUnifiedDates = category == "Dates & Times" && paths.Length > 0 && (values.Length > 0 || showUnifiedDatesSearch);
            if (values.Length == 0 && !showMap && !showUnifiedDates) continue;
            var section=new Expander{Header=category,IsExpanded=!collapsed.Contains(category)||query.Length>0,Margin=new Thickness(0,8,0,4),FontWeight=FontWeights.SemiBold};
            section.Expanded+=(_,_)=>collapsed.Remove(category);section.Collapsed+=(_,_)=>collapsed.Add(category);
            var panel=new StackPanel{Margin=new Thickness(0,8,0,4),IsEnabled=!locked};
            if (showMap)
            {
                var label = locations.Length == 0 ? "Set location on map…" : "Change location on map…";
                panel.Children.Add(UI.Button(label, () => MapRequested?.Invoke(locations)));
            }
            if (showUnifiedDates)
            {
                RenderUnifiedDates(panel, query.Length > 0, values.Length);
            }
            if (!showUnifiedDates || showAdvancedDates || query.Length > 0)
            {
                var nameCounts = values.GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);
                foreach(var f in values)
                {
                    var row=new Grid{Margin=new Thickness(0,5,0,5)};row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});row.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1.3,GridUnitType.Star)});
                    var labelPanel=new StackPanel{Margin=new Thickness(0,7,10,0),VerticalAlignment=VerticalAlignment.Top};
                    var label=UI.Muted(Metadata.Readable(f.Name));label.ToolTip=f.Tag;
                    labelPanel.Children.Add(label);
                    if(nameCounts.GetValueOrDefault(f.Name) > 1 && f.Group.Length > 0)
                    {
                        var sub=UI.Muted(UnifiedDateSupport.ReadableGroup(f.Group),9.5);
                        sub.Opacity=0.5;
                        labelPanel.Children.Add(sub);
                    }
                    row.Children.Add(labelPanel);
                    row.Background = Brushes.Transparent;
                    row.ContextMenu = tagMenu;
                    row.ContextMenuOpening += (_, _) => PopulateTagMenu(f);
                    var valuePanel=new StackPanel();Grid.SetColumn(valuePanel,1);row.Children.Add(valuePanel);
                    if(Editing&&f.WriteTag is not null)
                    {
                        RenderEditableTag(valuePanel, f);
                    }
                    else
                    {
                        var value=UI.Text(f.Display);
                        if(f.Mixed)UI.SetStatusText(value,f.Display,UI.Orange);
                        valuePanel.Children.Add(value);
                        if(paths.Length==1&&f.Different&&f.Reference is not null)valuePanel.Children.Add(UI.Muted("Other pane: "+f.Reference,10));
                        if(Editing)valuePanel.Children.Add(UI.Muted(f.Group=="Composite"?"Calculated · read-only":"Read-only",9));
                    }
                    panel.Children.Add(row);panel.Children.Add(new Border{Height=1,Background=UI.Subtle});
                }
            }
            section.Content=panel;groups.Children.Add(section);
        }
        if(workspaceEditing)
        {
            var names=groups.Children.OfType<Expander>().Select(group=>group.Header).OfType<string>().ToArray();
            sectionJump.ItemsSource=names.Prepend("Jump to section…");
            sectionJump.SelectedIndex=0;
            sectionJump.Visibility=names.Length>0?Visibility.Visible:Visibility.Collapsed;
            sectionJump.ToolTip="Jump to section";
        }
    }

    private void RenderUnifiedDates(StackPanel panel, bool searchActive, int advancedCount)
    {
        var summary = GetUnifiedDateSummary?.Invoke() ?? new UnifiedDateSummary("", false, "", "", false, false, false, false, false, false, false, true, UnifiedDateSupport.StandardOffsets);
        bool advancedOpen = showAdvancedDates || searchActive;

        // 1. Unified Date & Time row with disclosure arrow for Advanced options
        var dateRow = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        dateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dateRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });

        var togglePanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (advancedCount > 0)
        {
            togglePanel.Children.Add(new TextBlock
            {
                Text = advancedOpen ? "\uE70D" : "\uE76C",
                FontFamily = UI.IconFont,
                FontSize = 9,
                Margin = new Thickness(0, 1, 6, 0),
                Opacity = 0.7,
                VerticalAlignment = VerticalAlignment.Center
            });
        }
        togglePanel.Children.Add(UI.Muted("Date & Time"));
        var dateToggle = new Button
        {
            Content = togglePanel,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0, 4, 4, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 3, 10, 0),
            Cursor = advancedCount > 0 ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow,
            ToolTip = advancedCount > 0 ? $"Show or hide {advancedCount} individual date tags" : "Unified capture date and time"
        };
        if (advancedCount > 0 && !searchActive)
            dateToggle.Click += (_, _) => { showAdvancedDates = !showAdvancedDates; Render(); };
        dateRow.Children.Add(dateToggle);

        var dateValuePanel = new StackPanel();
        Grid.SetColumn(dateValuePanel, 1);
        dateRow.Children.Add(dateValuePanel);
        if (Editing)
        {
            var box = UI.Input("Edit Date & Time", summary.ClockMixed ? "" : summary.Clock);
            box.FontSize = 12;
            box.FontWeight = FontWeights.Normal;
            box.ToolTip = "Applies to all capture, creation, and modification date tags when you choose Save Changes. Format: YYYY:MM:DD HH:MM:SS.";
            var hint = UI.Muted(
                summary.PendingDate ? "Unsaved" :
                summary.ClockMixed ? "Multiple values" :
                summary.Clock.Length == 0 ? "YYYY:MM:DD HH:MM:SS" : "", 10);
            if (summary.ClockMixed && !summary.PendingDate)
                UI.SetStatusText(hint, hint.Text, UI.Orange);
            hint.Visibility = hint.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var displayedValue = box.Text;
            box.TextChanged += (_, _) =>
            {
                if (box.Text == displayedValue) return;
                displayedValue = box.Text;
                var trimmed = box.Text.Trim();
                if (trimmed.Length == 0)
                {
                    if (summary.Clock.Length > 0 || summary.ClockMixed || summary.PendingDate)
                    {
                        StageUnifiedDate?.Invoke("");
                        UI.SetStatusText(hint, "Unsaved", null);
                    }
                    else
                    {
                        UI.SetStatusText(hint, "YYYY:MM:DD HH:MM:SS", null);
                    }
                    hint.Visibility = Visibility.Visible;
                }
                else if (UnifiedDateSupport.NormalizeClock(trimmed) is { } normalized && StageUnifiedDate?.Invoke(normalized) == true)
                {
                    UI.SetStatusText(hint, "Unsaved", null);
                    hint.Visibility = Visibility.Visible;
                }
                else
                {
                    UI.SetStatusText(hint, "Use YYYY:MM:DD HH:MM:SS", UI.Orange);
                    hint.Visibility = Visibility.Visible;
                }
            };
            dateValuePanel.Children.Add(box);
            dateValuePanel.Children.Add(hint);
        }
        else
        {
            var value = UI.Text(summary.ClockMixed ? "Multiple values" : summary.Clock.Length == 0 ? "Not set" : summary.Clock);
            if (summary.ClockMixed) UI.SetStatusText(value, value.Text, UI.Orange);
            dateValuePanel.Children.Add(value);
        }
        panel.Children.Add(dateRow);
        panel.Children.Add(new Border { Height = 1, Background = UI.Subtle });

        // 2. Time Zone row
        var zoneRow = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        zoneRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        zoneRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
        var zoneLabel = UI.Muted("Time Zone");
        zoneLabel.ToolTip = "Sets the camera UTC offset without changing the displayed clock time.";
        zoneLabel.VerticalAlignment = VerticalAlignment.Center;
        zoneLabel.Margin = new Thickness(0, 0, 10, 0);
        zoneRow.Children.Add(zoneLabel);

        var zoneValuePanel = new StackPanel();
        Grid.SetColumn(zoneValuePanel, 1);
        zoneRow.Children.Add(zoneValuePanel);
        if (Editing)
        {
            var combo = new ComboBox { MinHeight = 30, FontSize = 12, FontWeight = FontWeights.Normal };
            System.Windows.Automation.AutomationProperties.SetName(combo, "Time Zone");
            combo.ToolTip = "Sets the camera UTC offset without changing the displayed clock time.";
            var choices = new List<(string Tag, string Label)>();
            if (summary.OffsetMixed) choices.Add(("__mixed__", "Multiple values"));
            choices.Add(("", "Not set"));
            foreach (var offset in summary.AllOffsets) choices.Add((offset, "UTC" + offset));
            combo.ItemsSource = choices.Select(c => c.Label).ToArray();
            var selectedTag = summary.OffsetMixed ? "__mixed__" : summary.BaseOffset;
            combo.SelectedIndex = Math.Max(0, choices.FindIndex(c => c.Tag == selectedTag));
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedIndex < 0 || combo.SelectedIndex >= choices.Count) return;
                var picked = choices[combo.SelectedIndex].Tag;
                if (picked == "__mixed__") return;
                StageUnifiedTimeZone?.Invoke(picked, picked.Length > 0 && summary.Dst);
                Render();
            };
            zoneValuePanel.Children.Add(combo);
            if (summary.OffsetMixed)
            {
                var hint = UI.Muted("", 10);
                UI.SetStatusText(hint, "Multiple values", UI.Orange);
                zoneValuePanel.Children.Add(hint);
            }
            else if (summary.HasVideoWithoutDate && summary.EffectiveOffset.Length > 0)
            {
                var hint = UI.Muted("", 10);
                UI.SetStatusText(hint, "Enter Date & Time to save to video", UI.Orange);
                zoneValuePanel.Children.Add(hint);
            }
            else if (summary.Dst && summary.EffectiveOffset.Length > 0)
            {
                zoneValuePanel.Children.Add(UI.Muted($"Writes {summary.EffectiveOffset} (with DST)", 10));
            }
            else if (summary.PendingZone)
            {
                zoneValuePanel.Children.Add(UI.Muted("Unsaved", 10));
            }
        }
        else
        {
            var text = summary.OffsetMixed ? "Multiple values" : summary.EffectiveOffset.Length == 0 ? "Not set" : "UTC" + summary.EffectiveOffset;
            var value = UI.Text(text);
            if (summary.OffsetMixed) UI.SetStatusText(value, text, UI.Orange);
            zoneValuePanel.Children.Add(value);
        }
        panel.Children.Add(zoneRow);
        panel.Children.Add(new Border { Height = 1, Background = UI.Subtle });

        // 3. Daylight Saving row
        var dstRow = new Grid { Margin = new Thickness(0, 5, 0, 5) };
        dstRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        dstRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
        var dstLabelPanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        dstLabelPanel.Children.Add(UI.Muted("Daylight Saving"));
        if (!summary.DstMixed && summary.Dst && summary.EffectiveOffset.Length > 0)
        {
            var sub = UI.Muted($"+1h · {summary.EffectiveOffset}", 9.5);
            sub.Opacity = 0.5;
            dstLabelPanel.Children.Add(sub);
        }
        dstRow.Children.Add(dstLabelPanel);

        var dstValuePanel = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(dstValuePanel, 1);
        dstRow.Children.Add(dstValuePanel);
        if (Editing)
        {
            var check = new CheckBox
            {
                Content = "+1h",
                IsChecked = summary.Dst,
                IsEnabled = summary.CanEnableDst,
                FontSize = 12,
                FontWeight = FontWeights.Normal,
                ToolTip = "Adds +1:00 to the UTC offset and updates camera MakerNote DST tags if present."
            };
            check.Checked += (_, _) =>
            {
                StageUnifiedTimeZone?.Invoke(summary.OffsetMixed ? "+00:00" : summary.BaseOffset, true);
                Render();
            };
            check.Unchecked += (_, _) =>
            {
                StageUnifiedTimeZone?.Invoke(summary.OffsetMixed ? "+00:00" : summary.BaseOffset, false);
                Render();
            };
            dstValuePanel.Children.Add(check);
            if (summary.DstMixed)
            {
                var hint = UI.Muted("", 10);
                UI.SetStatusText(hint, "Multiple values", UI.Orange);
                dstValuePanel.Children.Add(hint);
            }
        }
        else
        {
            var text = summary.DstMixed ? "Multiple values" : summary.Dst ? "On (+1h)" : "Off";
            var value = UI.Text(text);
            if (summary.DstMixed) UI.SetStatusText(value, text, UI.Orange);
            dstValuePanel.Children.Add(value);
        }
        panel.Children.Add(dstRow);
        panel.Children.Add(new Border { Height = 1, Background = UI.Subtle });

        if (advancedOpen && advancedCount > 0)
        {
            var header = UI.Muted($"ADVANCED OPTIONS ({advancedCount})", 10);
            header.FontWeight = FontWeights.SemiBold;
            header.Margin = new Thickness(0, 10, 0, 4);
            panel.Children.Add(header);
            panel.Children.Add(new Border { Height = 1, Background = UI.Subtle });
        }
    }

    private void RenderEditableTag(StackPanel valuePanel, MetadataField f)
    {
        var tag = f.WriteTag!;
        var underlying = fields.FirstOrDefault(x => x.Tag == tag) ?? f;
        var (draft, mixedDrafts) = DraftValue?.Invoke(tag) ?? default;
        var effectiveValue = draft ?? (underlying.Mixed || mixedDrafts ? "" : underlying.Value);

        void AddStatusHint(string emptyHint = "")
        {
            var hint = UI.Muted(
                mixedDrafts ? "Pending edits differ" :
                draft is not null ? "Unsaved" :
                underlying.Mixed ? "Multiple values" : emptyHint, 10);
            if (mixedDrafts || (underlying.Mixed && draft is null))
                UI.SetStatusText(hint, hint.Text, UI.Orange);
            hint.Visibility = hint.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            valuePanel.Children.Add(hint);
            if (f.Group == "Composite")
                valuePanel.Children.Add(UI.Muted("Edits " + Metadata.Readable(tag.Split(':').Last()), 9));
        }

        if (TagValueSupport.IsKeywordTag(tag))
        {
            var lists = paths.Select(path =>
            {
                var raw = DraftMapFor?.Invoke(path)?.GetValueOrDefault(tag)
                    ?? InspectedTagsFor?.Invoke(path)?.GetValueOrDefault(tag)
                    ?? "";
                return TagValueSupport.ParseKeywords(raw);
            }).ToArray();

            var ordered = new List<string>();
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var list in lists)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var word in list)
                {
                    if (!seen.Add(word)) continue;
                    if (!counts.ContainsKey(word)) ordered.Add(word);
                    counts[word] = counts.GetValueOrDefault(word) + 1;
                }
            }

            if (ordered.Count > 0)
            {
                var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 5) };
                foreach (var word in ordered)
                {
                    var shared = counts[word] == lists.Length;
                    var removeBtn = new Button
                    {
                        Content = "×",
                        Padding = new Thickness(4, 0, 2, 0),
                        Margin = new Thickness(4, 0, 0, 0),
                        BorderThickness = new Thickness(0),
                        Background = Brushes.Transparent,
                        FontSize = 11,
                        ToolTip = shared ? $"Remove {word}" : $"Present on some files · click to remove {word}"
                    };
                    var captured = word;
                    removeBtn.Click += (_, _) =>
                    {
                        StageKeywordDelta?.Invoke(tag, [], [captured]);
                        Render();
                    };
                    var chipContent = UI.Horizontal(UI.Text(word, 11), removeBtn);
                    var chip = new Border
                    {
                        Child = chipContent,
                        Padding = new Thickness(7, 2, 4, 2),
                        Margin = new Thickness(0, 0, 5, 5),
                        CornerRadius = new CornerRadius(5),
                        Background = shared ? UI.Subtle : new SolidColorBrush(Color.FromArgb(36, 209, 133, 38)),
                        BorderBrush = shared ? UI.Subtle : UI.Orange,
                        BorderThickness = new Thickness(1)
                    };
                    chips.Children.Add(chip);
                }
                valuePanel.Children.Add(chips);
            }

            var addInput = UI.Input("Add keyword…");
            addInput.FontSize = 12;
            addInput.ToolTip = $"Press Enter to add keywords to {tag}";
            addInput.KeyDown += (_, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                var additions = TagValueSupport.ParseKeywords(addInput.Text);
                if (additions.Length == 0) return;
                StageKeywordDelta?.Invoke(tag, additions, []);
                addInput.Clear();
                Render();
                e.Handled = true;
            };
            valuePanel.Children.Add(addInput);
            AddStatusHint();
            return;
        }

        if (TagValueSupport.IsRatingTag(tag))
        {
            var isPercent = TagValueSupport.TagName(tag).Equals("ratingpercent", StringComparison.OrdinalIgnoreCase);
            int? activeStars = mixedDrafts ? null
                : double.TryParse(effectiveValue.Trim(), out var num)
                    ? Math.Clamp((int)Math.Round(isPercent ? num / 20.0 : num), 0, 5)
                    : (effectiveValue.Length == 0 ? 0 : null);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            var mixed = mixedDrafts || (underlying.Mixed && draft is null);
            for (var star = 1; star <= 5; star++)
            {
                var captured = star;
                var filled = (activeStars ?? 0) >= star;
                var btn = new Button
                {
                    Content = new TextBlock
                    {
                        Text = filled ? "\uE735" : "\uE734",
                        FontFamily = UI.IconFont,
                        FontSize = 14,
                        Foreground = filled
                            ? (mixed ? UI.Orange : (Brush)Application.Current.FindResource(SystemColors.AccentColorBrushKey))
                            : Brushes.Gray
                    },
                    Width = 26,
                    Height = 26,
                    Padding = new Thickness(0),
                    Margin = new Thickness(0, 0, 2, 0),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    ToolTip = $"Set rating to {star} stars"
                };
                btn.Click += (_, _) =>
                {
                    var next = activeStars == captured ? "" : (isPercent ? (captured * 20).ToString() : captured.ToString());
                    Stage?.Invoke(tag, next);
                    Render();
                };
                bar.Children.Add(btn);
            }
            if ((activeStars ?? 0) > 0)
            {
                var clearBtn = UI.Button("Clear", () => { Stage?.Invoke(tag, ""); Render(); });
                clearBtn.MinHeight = 24;
                clearBtn.Padding = new Thickness(6, 2, 6, 2);
                bar.Children.Add(clearBtn);
            }
            valuePanel.Children.Add(bar);
            AddStatusHint();
            return;
        }

        if (TagValueSupport.IsLabelTag(tag))
        {
            var mixed = mixedDrafts || (underlying.Mixed && draft is null);
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            Brush Swatch(string name) => name.ToLowerInvariant() switch
            {
                "red" => new SolidColorBrush(Color.FromRgb(220, 68, 68)),
                "yellow" => new SolidColorBrush(Color.FromRgb(230, 180, 34)),
                "green" => new SolidColorBrush(Color.FromRgb(56, 168, 86)),
                "blue" => new SolidColorBrush(Color.FromRgb(54, 125, 224)),
                "purple" => new SolidColorBrush(Color.FromRgb(154, 86, 214)),
                _ => Brushes.Transparent
            };
            foreach (var label in TagValueSupport.StandardLabels)
            {
                var captured = label;
                var selected = !mixed && effectiveValue.Equals(label, StringComparison.OrdinalIgnoreCase);
                var dot = new System.Windows.Shapes.Ellipse
                {
                    Width = 13,
                    Height = 13,
                    Fill = Swatch(label),
                    Stroke = label.Length == 0 ? Brushes.Gray : Brushes.Transparent,
                    StrokeThickness = label.Length == 0 ? 1.2 : 0
                };
                var ring = new Border
                {
                    Child = dot,
                    Padding = new Thickness(2),
                    CornerRadius = new CornerRadius(10),
                    BorderThickness = new Thickness(selected ? 2 : 0),
                    BorderBrush = selected ? (Brush)Application.Current.FindResource(SystemColors.AccentColorBrushKey) : Brushes.Transparent
                };
                var btn = new Button
                {
                    Content = ring,
                    Width = 24,
                    Height = 24,
                    Padding = new Thickness(0),
                    Margin = new Thickness(0, 0, 3, 0),
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    ToolTip = label.Length == 0 ? "No colour label" : label
                };
                btn.Click += (_, _) =>
                {
                    Stage?.Invoke(tag, captured);
                    Render();
                };
                bar.Children.Add(btn);
            }
            valuePanel.Children.Add(bar);
            if (effectiveValue.Length > 0 && !TagValueSupport.StandardLabels.Any(l => l.Equals(effectiveValue, StringComparison.OrdinalIgnoreCase)))
                valuePanel.Children.Add(UI.Muted($"Custom: {effectiveValue}", 10));
            AddStatusHint();
            return;
        }

        if (TagValueSupport.EnumOptions(tag) is { } options)
        {
            var choices = new[] { "Not set" }.Concat(
                (effectiveValue.Length > 0 ? new[] { effectiveValue }.Concat(options) : options).Distinct(StringComparer.Ordinal));
            var combo = new ComboBox
            {
                ItemsSource = choices.ToArray(),
                SelectedItem = effectiveValue.Length == 0 || mixedDrafts || (underlying.Mixed && draft is null) ? "Not set" : effectiveValue,
                FontSize = 12,
                ToolTip = $"Writes {tag} to {paths.Length} selected files."
            };
            combo.SelectionChanged += (_, _) =>
            {
                if (combo.SelectedItem is not string chosen) return;
                var next = chosen == "Not set" ? "" : chosen;
                if (next != effectiveValue)
                {
                    Stage?.Invoke(tag, next);
                    Render();
                }
            };
            valuePanel.Children.Add(combo);
            AddStatusHint();
            return;
        }

        var isMultiline = TagValueSupport.IsMultilineTag(tag);
        var box = UI.Input("Edit " + Metadata.Readable(f.Name), effectiveValue, multiline: isMultiline);
        box.FontSize = 12;
        box.FontWeight = FontWeights.Normal;
        if (isMultiline)
        {
            box.MinHeight = 56;
            box.MaxHeight = 120;
            box.VerticalContentAlignment = VerticalAlignment.Top;
        }
        box.ToolTip = $"Writes {tag} to {paths.Length} selected files. Empty means remove.";
        var hint = UI.Muted(mixedDrafts ? "Pending edits differ" : draft is not null ? "Unsaved" : underlying.Mixed ? "Multiple values" : box.Text.Length == 0 ? "Not set · enter a value" : "", 10);
        if (mixedDrafts || (underlying.Mixed && draft is null))
            UI.SetStatusText(hint, hint.Text, UI.Orange);
        hint.Visibility = hint.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        var displayedValue = box.Text;
        box.TextChanged += (_, _) =>
        {
            if (box.Text == displayedValue) return;
            displayedValue = box.Text;
            Stage?.Invoke(tag, box.Text);
            UI.SetStatusText(hint, "Unsaved", null);
            hint.Visibility = Visibility.Visible;
        };
        valuePanel.Children.Add(box);
        valuePanel.Children.Add(hint);
        if (f.Group == "Composite")
            valuePanel.Children.Add(UI.Muted("Edits " + Metadata.Readable(tag.Split(':').Last()), 9));
    }

    private void PopulateTagMenu(MetadataField field)
    {
        tagMenu.Items.Clear();
        void Add(string title, Action click, bool enabled = true)
        {
            var item = new MenuItem { Header = title, IsEnabled = enabled };
            item.Click += (_, _) => click();
            tagMenu.Items.Add(item);
        }
        void ClipboardAction(Action action)
        {
            try { action(); }
            catch (System.Runtime.InteropServices.ExternalException)
            { UI.Dialog(Application.Current.MainWindow, "The clipboard is unavailable.", "Clipboard"); }
        }
        string? DisplayValue()
        {
            var (draft, mixed) = field.WriteTag is { } writeTag ? DraftValue?.Invoke(writeTag) ?? default : default;
            return mixed ? null : draft ?? (field.Mixed || field.Value.Length == 0 ? null : field.Value);
        }
        void StageValue(string tag, string value)
        {
            if (value.Length > 0 && WorkflowRules.ValidWriteOperation($"-{tag}={value}"))
            {
                Stage?.Invoke(tag, value);
                Render();
            }
        }
        Add("Copy tag name", () => ClipboardAction(() => Clipboard.SetText(field.Tag)));
        Add("Copy value", () => ClipboardAction(() =>
        {
            if (DisplayValue() is { Length: > 0 } value) Clipboard.SetText(value);
        }), DisplayValue() is { Length: > 0 });
        if (field.WriteTag is { } tag)
        {
            Add("Stage clipboard value", () => ClipboardAction(() => StageValue(tag, Clipboard.GetText())));
            if (paths.Length == 1 && field.Reference is { Length: > 0 } reference)
                Add("Stage other pane’s value", () => StageValue(tag, reference));
        }
        Add("Compare values across files…", () => CompareTag?.Invoke(field.Tag, paths), paths.Length > 1);
        tagMenu.Items.Add(new Separator());
        Add(PinnedTags.Contains(field.Tag) ? "Unpin tag" : "Pin tag", () =>
        {
            if (!PinnedTags.Add(field.Tag)) PinnedTags.Remove(field.Tag);
            PinnedTagsChanged?.Invoke();
            Render();
        });
    }
}
