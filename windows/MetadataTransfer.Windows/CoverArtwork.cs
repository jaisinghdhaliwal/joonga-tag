using System.IO;
using MetadataTransfer.Core;
using Microsoft.Win32;

namespace MetadataTransfer.Windows;

public sealed partial class MainWindow
{
    private static string[] ArtworkTargets(string[] files) =>
        files.Where(file => MediaSupport.IsArtworkWritableExtension(Path.GetExtension(file))).ToArray();

    private async Task StageCoverArtworkAsync(string[] files, bool remove)
    {
        var targets = ArtworkTargets(files);
        if (targets.Length == 0 || busy || exif is null) return;
        var operation = "-ItemList:CoverArt=";
        if (!remove)
        {
            var picker = new OpenFileDialog { Title = "Choose cover artwork", Filter = "JPEG and PNG images|*.jpg;*.jpeg;*.png" };
            if (picker.ShowDialog(this) != true) return;
            try
            {
                using var stream = File.OpenRead(picker.FileName);
                var header = new byte[8];
                stream.ReadExactly(header);
                var jpeg = header.AsSpan(0, 3).SequenceEqual(new byte[] { 0xff, 0xd8, 0xff });
                var png = header.AsSpan().SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
                if ((!jpeg && !png) || stream.Length > 25_000_000) throw new InvalidDataException();
                operation = "-ItemList:CoverArt<=" + picker.FileName;
                if (!WorkflowRules.Valid(operation)) throw new InvalidDataException();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                status.Text = "Choose a readable JPEG or PNG under 25 MB.";
                return;
            }
        }
        await ApplyWorkflow([operation], targets);
        var noun = targets.Length == 1 ? "file" : "files";
        status.Text = remove ? $"Staged cover artwork removal for {targets.Length} {noun}." :
            $"Staged cover artwork for {targets.Length} {noun}.";
        Inspect();
    }

    private async Task ExtractCoverArtworkAsync(string[] files)
    {
        if (busy || exif is not { } tool || files.Length == 0) return;

        if (files.Length == 1)
        {
            var file = files[0];
            (byte[] Data, string Format)? extracted = null;
            await RunOperation(async token =>
            {
                extracted = await tool.ExtractEmbeddedPreviewAsync(
                    file, MediaSupport.ArtworkTags(Path.GetExtension(file)), token);
            }, "Reading cover artwork…");
            if (extracted is not { } artwork)
            {
                status.Text = $"No embedded artwork found in {Path.GetFileName(file)}.";
                return;
            }
            var picker = new SaveFileDialog
            {
                Title = "Extract cover artwork",
                FileName = $"{Path.GetFileNameWithoutExtension(file)}_artwork.{artwork.Format}",
                Filter = $"{artwork.Format.ToUpperInvariant()} image|*.{artwork.Format}"
            };
            if (picker.ShowDialog(this) != true) return;
            try
            {
                await File.WriteAllBytesAsync(picker.FileName, artwork.Data);
                status.Text = $"Extracted artwork to {Path.GetFileName(picker.FileName)}.";
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                UI.Results(this, "Could not extract artwork", error.Message);
            }
            return;
        }

        var folderPicker = new OpenFolderDialog { Title = "Choose folder for extracted cover artwork" };
        if (folderPicker.ShowDialog(this) != true) return;
        var destination = folderPicker.FolderName;
        var saved = 0;
        var skipped = 0;
        var lines = new List<string>();
        await RunOperation(async token =>
        {
            for (var i = 0; i < files.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                var file = files[i];
                status.Text = $"Extracting artwork · {i + 1} of {files.Length}";
                progress.Value = (double)i / files.Length;
                var extracted = await tool.ExtractEmbeddedPreviewAsync(
                    file, MediaSupport.ArtworkTags(Path.GetExtension(file)), token);
                if (extracted is not { } artwork)
                {
                    skipped++;
                    lines.Add($"SKIPPED · {file}\nNo embedded artwork found.");
                    continue;
                }
                var stem = Path.GetFileNameWithoutExtension(file);
                var target = Path.Combine(destination, $"{stem}_artwork.{artwork.Format}");
                var suffix = 2;
                while (File.Exists(target))
                {
                    target = Path.Combine(destination, $"{stem}_artwork_{suffix}.{artwork.Format}");
                    suffix++;
                }
                await File.WriteAllBytesAsync(target, artwork.Data, token);
                saved++;
                lines.Add($"EXTRACTED · {file}\nSaved to {target}");
            }
        }, "Extracting cover artwork…", determinate: true);
        status.Text = $"Extracted artwork from {saved} of {files.Length} files" + (skipped > 0 ? $" ({skipped} skipped)" : "");
        lastReport = string.Join("\n\n", lines);
        UI.Results(this, "Cover artwork extraction", lastReport);
    }
}
