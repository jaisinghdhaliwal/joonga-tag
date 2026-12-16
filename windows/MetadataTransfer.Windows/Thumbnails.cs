using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MetadataTransfer.Core;

namespace MetadataTransfer.Windows;

internal static class Thumbnails
{
    [StructLayout(LayoutKind.Sequential)] private struct Size { public int Width; public int Height; }
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageFactory { [PreserveSig] int GetImage(Size size, uint flags, out IntPtr bitmap); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IImageFactory factory);
    [DllImport("gdi32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(IntPtr handle);

    private static readonly BlockingCollection<Action> Queue = new();
    private static readonly ConcurrentDictionary<string, Task<ImageSource?>> Cache = new();
    private static volatile ExifService? exifService;

    public static void ConfigureExifService(ExifService? service) => exifService = service;

    static Thumbnails()
    {
        var worker = new Thread(() => { foreach (var action in Queue.GetConsumingEnumerable()) action(); })
        {
            IsBackground = true,
            Name = "Shell thumbnails"
        };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
    }

    public static ImageSource? DecodeBytes(byte[] data, int maxPixelWidth = 320)
    {
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            if (maxPixelWidth > 0) bitmap.DecodePixelWidth = maxPixelWidth;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public static Task<ImageSource?> Load(string path, int size = 320)
    {
        var key = $"{path}:{size}:{File.GetLastWriteTimeUtc(path).Ticks}";
        if (Cache.Count > 800) Cache.Clear();
        return Cache.GetOrAdd(key, cacheKey =>
        {
            var completion = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
            Queue.Add(() =>
            {
                IImageFactory? factory = null;
                IntPtr bitmap = IntPtr.Zero;
                ImageSource? shellImage = null;
                try
                {
                    var guid = typeof(IImageFactory).GUID;
                    // Ask Shell for an actual thumbnail first; flag 0x1 = SIIGBF_THUMBNAILONLY for RAW/audio fallback detection.
                    var ext = Path.GetExtension(path);
                    var preferEmbeddedFallback = MediaSupport.IsRawExtension(ext) || MediaSupport.IsAudioExtension(ext);
                    if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref guid, out factory) >= 0)
                    {
                        var hr = preferEmbeddedFallback
                            ? factory.GetImage(new Size { Width = size, Height = size }, 0x00000001, out bitmap)
                            : factory.GetImage(new Size { Width = size, Height = size }, 0, out bitmap);
                        if (hr >= 0 && bitmap != IntPtr.Zero)
                        {
                            var img = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            img.Freeze();
                            shellImage = img;
                        }
                    }
                }
                catch
                {
                    shellImage = null;
                }
                finally
                {
                    if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
                    if (factory is not null) Marshal.ReleaseComObject(factory);
                }

                if (shellImage is not null)
                {
                    completion.TrySetResult(shellImage);
                    return;
                }

                var exif = exifService;
                if (exif is null)
                {
                    completion.TrySetResult(ShellIconFallback(path, size));
                    return;
                }

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var tags = MediaSupport.PreviewFallbackTags(Path.GetExtension(path));
                        var preview = await exif.ExtractEmbeddedPreviewAsync(path, tags);
                        if (preview is { } found && DecodeBytes(found.Data, size) is { } decoded)
                        {
                            completion.TrySetResult(decoded);
                            return;
                        }
                    }
                    catch
                    {
                        // Ignore and fall back to Shell file icon on STA worker.
                    }
                    completion.TrySetResult(await LoadShellIconAsync(path, size));
                });
            });
            return completion.Task;
        });
    }

    private static Task<ImageSource?> LoadShellIconAsync(string path, int size)
    {
        var tcs = new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Queue.Add(() => tcs.TrySetResult(ShellIconFallback(path, size)));
        return tcs.Task;
    }

    private static ImageSource? ShellIconFallback(string path, int size)
    {
        IImageFactory? factory = null;
        IntPtr bitmap = IntPtr.Zero;
        try
        {
            var guid = typeof(IImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref guid, out factory) >= 0 &&
                factory.GetImage(new Size { Width = size, Height = size }, 0, out bitmap) >= 0 &&
                bitmap != IntPtr.Zero)
            {
                var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                image.Freeze();
                return image;
            }
        }
        catch
        {
            // Ignore shell failures.
        }
        finally
        {
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (factory is not null) Marshal.ReleaseComObject(factory);
        }
        return null;
    }
}
