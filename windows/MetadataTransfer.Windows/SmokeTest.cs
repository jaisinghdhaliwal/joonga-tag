using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MetadataTransfer.Core;
namespace MetadataTransfer.Windows;

internal static class SmokeTest
{
    private static string Output=>Path.Combine(AppContext.BaseDirectory,"SmokeResults");
    public static void Failure(Exception e){Directory.CreateDirectory(Output);File.WriteAllText(Path.Combine(Output,"failure.txt"),e.ToString());}
    public static async Task Run(MainWindow main)
    {
        var temp=Path.Combine(Path.GetTempPath(),"MetadataTransfer-smoke-"+Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Output);var originals=Path.Combine(temp,"Originals");var exports=Path.Combine(temp,"Exports");Directory.CreateDirectory(originals);Directory.CreateDirectory(exports);
            var executable=ExifService.Find(null)??throw new FileNotFoundException("Bundled ExifTool is missing.");var exif=new ExifService(executable);
            foreach(var ext in new[]{"jpg","mp4"})
            {
                var name="Sample."+ext;var source=Path.Combine(originals,name);File.Copy(Path.Combine(AppContext.BaseDirectory,"SmokeFixtures","sample."+ext),source);File.Copy(source,Path.Combine(exports,name));
                var result=await exif.WriteAsync(source,["-Make=Sony","-Model=ILCE-7C","-LensModel=Test Lens","-FNumber=2.8"]);if(!result.Success)throw new IOException(result.Output);
            }
            await main.LoadSmokeAsync(originals,exports);await main.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);Capture(main,"workspace.png");
            main.ThemeMode=ThemeMode.Light;main.UpdateLayout();Capture(main,"workspace-light.png");main.ThemeMode=ThemeMode.Dark;main.UpdateLayout();Capture(main,"workspace-dark.png");
            await main.CheckMediaWorkspaceAsync(originals);
            await main.CheckMcpAsync();
            await main.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);
            Capture(main,"metadata.png");
            var store=new WorkflowStore(Path.Combine(temp,"Workflows.json"));store.Save([new("test","Camera details","My Presets",["-Make=Sony","-Model=ILCE-7C"])]);
            var workflows=new WorkflowWindow(main,store,new(){{"Selected files",Directory.GetFiles(exports)}},true);workflows.Show();await workflows.Dispatcher.InvokeAsync(()=>{},DispatcherPriority.ApplicationIdle);Capture(workflows,"workflows.png");workflows.Close();
            File.WriteAllText(Path.Combine(Output,"passed.txt"),"Native Windows window startup, Fluent light/dark layout, synthetic media comparison, shared media table, collapsible inspector, file removal and presets window rendered. Mica composition, splitter interaction, codecs and WebView2 integration still require manual QA.");
            Application.Current.Shutdown(0);
        }
        catch(Exception e){Failure(e);Application.Current.Shutdown(1);}
        finally {try{Directory.Delete(temp,true);}catch(IOException){}}
    }
    private static void Capture(Window window,string name)
    {
        window.UpdateLayout();var bitmap=new RenderTargetBitmap((int)Math.Ceiling(window.ActualWidth),(int)Math.Ceiling(window.ActualHeight),96,96,PixelFormats.Pbgra32);bitmap.Render(window);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var stream=File.Create(Path.Combine(Output,name));encoder.Save(stream);
    }
}

public sealed partial class MainWindow
{
    internal async Task CheckMcpAsync()
    {
        var path = mediaItems.Single().Path;
        var before = await File.ReadAllBytesAsync(path);
        EnableMcp();
        try
        {
            using var descriptor = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(McpDescriptor));
            var token = descriptor.RootElement.GetProperty("token").GetString()!;
            var port = descriptor.RootElement.GetProperty("port").GetInt32();
            async Task<System.Text.Json.JsonElement> Call(string tool, object arguments)
            {
                var payload = System.Text.Json.JsonSerializer.SerializeToNode(arguments)!.AsObject();
                payload["token"] = token;
                payload["tool"] = tool;
                var data = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(payload);
                var header = new byte[4];
                System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header, data.Length);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var client = new System.Net.Sockets.TcpClient();
                await client.ConnectAsync(System.Net.IPAddress.Loopback, port, timeout.Token);
                var stream = client.GetStream();
                await stream.WriteAsync(header, timeout.Token);
                await stream.WriteAsync(data, timeout.Token);
                using var result = await System.Text.Json.JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
                return result.RootElement.Clone();
            }

            var workspace = await Call("workspace", new { offset = 0, limit = 1 });
            if (workspace.GetProperty("result").GetProperty("files")[0].GetProperty("path").GetString() != path)
                throw new InvalidDataException("MCP workspace did not return the loaded file.");
            var invalid = await Call("stage", new { paths = new[] { path, "missing" }, field = "title", value = "Partial" });
            if (!invalid.TryGetProperty("error", out _) || drafts.ContainsKey(path))
                throw new InvalidDataException("MCP staged a partial batch.");
            await Call("stage", new { paths = new[] { path }, field = "title", value = "Fixture" });
            await Call("location", new { paths = new[] { path }, latitude = 12, longitude = -3 });
            var metadata = (await Call("metadata", new { path })).GetProperty("result");
            var after = await File.ReadAllBytesAsync(path);
            if (metadata.GetProperty("staged").GetProperty("XMP-dc:Title").GetString() != "Fixture" ||
                metadata.GetProperty("stagedLocation").GetProperty("longitude").GetDouble() != -3 ||
                !before.SequenceEqual(after))
                throw new InvalidDataException("MCP staging failed readback or changed the media.");
        }
        finally
        {
            DisableMcp();
            drafts.Remove(path);
            locationDrafts.Remove(path);
            UpdatePending();
        }
        if (File.Exists(McpDescriptor)) throw new IOException("MCP session descriptor remained after disable.");
    }
}
