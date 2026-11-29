using System.IO;
using MetadataTransfer.Core;
using Microsoft.Win32;

namespace MetadataTransfer.Windows;

public sealed partial class MainWindow
{
    private static string[] ArtworkTargets(string[] files) =>
        files.Where(file => Path.GetExtension(file).ToLowerInvariant() is ".mp4" or ".mov" or ".m4v").ToArray();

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
        status.Text = remove ? $"Staged cover artwork removal for {targets.Length} videos." :
            $"Staged cover artwork for {targets.Length} videos.";
    }
}
