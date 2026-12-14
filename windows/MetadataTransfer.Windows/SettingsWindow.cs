using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MetadataTransfer.Core;

namespace MetadataTransfer.Windows;

internal sealed class SettingsWindow : Window
{
    internal bool UninstallRequested { get; private set; }
    public SettingsWindow(
        Window owner, Settings settings, Func<string?> exifToolPath,
        Func<Window,Task> chooseExifTool, Func<string,Task> applyExifTool, Action resetExifTool,
        Action save, Action<bool> togglePreview, Action openWorkflowLibrary, Func<bool> canUninstall)
    {
        Owner = owner;
        Title = "Settings";
        ThemeMode = ThemeMode.System;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = 610;
        Height = 520;
        MinWidth = 480;
        MinHeight = 360;
        ShowInTaskbar = false;

        var layout = new DockPanel { Margin = new Thickness(24) };
        var title = UI.Text("Settings", 23, true);
        title.Margin = new Thickness(0, 0, 0, 16);
        DockPanel.SetDock(title, Dock.Top);
        layout.Children.Add(title);
        var done = UI.Button("Done", Close);
        done.IsCancel = true;
        done.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(done, Dock.Bottom);
        layout.Children.Add(done);

        var sections = new StackPanel();
        void AddSection(string title, params UIElement[] controls)
        {
            var section = new StackPanel();
            section.Children.Add(UI.Text(title, 14, true));
            foreach (var control in controls) section.Children.Add(control);
            var card = UI.Card(section);
            card.Margin = new Thickness(0, 0, 0, 10);
            sections.Children.Add(card);
        }

        var folderPath = UI.Muted("");
        var openFolder = UI.Button("Open", () =>
        {
            if (settings.DefaultExports is string folder && Directory.Exists(folder)) UI.Open(folder);
        });
        var clearFolder = UI.Button("Clear", () => { });
        void UpdateFolder()
        {
            folderPath.Text = settings.DefaultExports ?? "No default folder";
            folderPath.ToolTip = settings.DefaultExports;
            openFolder.IsEnabled = Directory.Exists(settings.DefaultExports);
            clearFolder.IsEnabled = settings.DefaultExports is not null;
        }
        clearFolder.Click += (_, _) =>
        {
            settings.DefaultExports = null;
            save();
            UpdateFolder();
        };

        var chooseFolder = UI.Button("Choose…", () =>
        {
            var picker = new OpenFolderDialog { Title = "Set default exports folder" };
            if (Directory.Exists(settings.DefaultExports)) picker.InitialDirectory = settings.DefaultExports!;
            if (picker.ShowDialog(this) != true) return;
            settings.DefaultExports = picker.FolderName;
            save();
            UpdateFolder();
        });
        var showPreview = new CheckBox
        {
            Content = "Show preview pane",
            IsChecked = settings.ShowInspector,
            Margin = new Thickness(0, 8, 0, 0)
        };
        showPreview.Checked += (_, _) => togglePreview(true);
        showPreview.Unchecked += (_, _) => togglePreview(false);
        var autoGeocode = new CheckBox
        {
            Content = "Auto-fill address when pinning on map",
            IsChecked = settings.AutoReverseGeocode,
            Margin = new Thickness(0, 6, 0, 0)
        };
        autoGeocode.Checked += (_, _) => { settings.AutoReverseGeocode = true; save(); };
        autoGeocode.Unchecked += (_, _) => { settings.AutoReverseGeocode = false; save(); };
        UpdateFolder();
        AddSection("Workspace", UI.Muted("Default exports folder"), folderPath,
            UI.Horizontal(chooseFolder, openFolder, clearFolder), showPreview, autoGeocode);

        var main = (MainWindow)owner;
        var access = new CheckBox { Content = "Allow local AI access for this session", IsChecked = main.McpEnabled };
        access.Checked += (_, _) =>
        {
            try { main.EnableMcp(); }
            catch (Exception error) { access.IsChecked = false; UI.Dialog(this, error.Message, "Could not enable AI access"); }
        };
        access.Unchecked += (_, _) => main.DisableMcp();
        var config = UI.Button("Copy MCP configuration", () =>
        {
            var script = Path.Combine(AppContext.BaseDirectory, "joonga_tag.py");
            Clipboard.SetText(System.Text.Json.JsonSerializer.Serialize(new { mcpServers = new Dictionary<string,object> {
                ["joonga-tag"] = new { command = "uv", args = new[] { "run", "--script", script } }
            } }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        });
        AddSection("AI access", access, UI.Muted("Requires uv. Assistants can inspect loaded files, switch workspaces and stage edits for review."), config);

        var preserveDate = new CheckBox
        {
            Content = "Preserve file modification dates",
            IsChecked = settings.PreserveFileModifyDate,
            Margin = new Thickness(0, 8, 0, 4)
        };
        preserveDate.Checked += (_, _) => { settings.PreserveFileModifyDate = true; save(); };
        preserveDate.Unchecked += (_, _) => { settings.PreserveFileModifyDate = false; save(); };
        var keepBackups = new CheckBox
        {
            Content = "Keep _original backup files",
            IsChecked = settings.KeepOriginalBackups,
            Margin = new Thickness(0, 4, 0, 4)
        };
        var backupHint = UI.Muted("");
        void UpdateBackupHint() => backupHint.Text = settings.KeepOriginalBackups
            ? "ExifTool saves a copy ending in _original beside modified files."
            : "Writes update files directly in place without creating _original backups.";
        keepBackups.Checked += (_, _) => { settings.KeepOriginalBackups = true; UpdateBackupHint(); save(); };
        keepBackups.Unchecked += (_, _) => { settings.KeepOriginalBackups = false; UpdateBackupHint(); save(); };
        UpdateBackupHint();
        AddSection("Saving", preserveDate, keepBackups, backupHint);

        var exifPath = UI.Input("Full path to ExifTool executable");
        var toolStatus = UI.Muted("");
        var chooseTool = UI.Button("Choose…", () => {});
        var applyTool = UI.Button("Use this path", () => {});
        var automaticTool = UI.Button("Use bundled ExifTool", () => { resetExifTool(); UpdateExifTool(); });
        void UpdateExifTool()
        {
            exifPath.Text = exifToolPath() ?? "";
            exifPath.ToolTip = exifToolPath();
        }
        async Task ChangeTool(Func<Task> change)
        {
            chooseTool.IsEnabled=applyTool.IsEnabled=automaticTool.IsEnabled=false;
            toolStatus.Text="";
            try { await change(); UpdateExifTool(); }
            catch(Exception e) when(e is IOException or OperationCanceledException or System.ComponentModel.Win32Exception)
            {
                toolStatus.Text=e is OperationCanceledException?"ExifTool did not respond in time.":e.Message;
            }
            finally { chooseTool.IsEnabled=applyTool.IsEnabled=automaticTool.IsEnabled=true; }
        }
        chooseTool.Click+=async (_,_)=>await ChangeTool(()=>chooseExifTool(this));
        applyTool.Click+=async (_,_)=>await ChangeTool(()=>applyExifTool(exifPath.Text));
        UpdateExifTool();
        AddSection("Tools and data", UI.Muted("ExifTool executable"), exifPath,
            UI.Horizontal(chooseTool, applyTool, automaticTool), toolStatus,
            UI.Horizontal(UI.Button("Open Preset Library Folder", openWorkflowLibrary)));

        var uninstall = UI.Button("Uninstall Joonga Tag…", () =>
        {
            if (!canUninstall())
            {
                UI.Dialog(this, "Save or revert pending metadata edits before uninstalling.", "Unsaved changes");
                return;
            }
            UninstallRequested = true;
            Close();
        });
        AddSection("Uninstall", UI.Muted("Remove this app, presets, settings, and caches."), UI.Horizontal(uninstall));
        layout.Children.Add(new ScrollViewer { Content = sections, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = layout;
    }
}
