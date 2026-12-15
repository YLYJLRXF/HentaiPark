using Park.Core.Configuration;
using Park.Engine.Images;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Park.App.Services;

// Keep file-backed clipboard items readable after the client exits. Never
// include the site's URL, title or a path in the user's download directory.
internal static class ImageBatchFiles
{
    private static string Root => Path.Combine(AppPaths.CacheDir, "clipboard");
    public static void RemoveExpired()
    {
        try
        {
            if (!Directory.Exists(Root)) return;
            foreach (var dir in new DirectoryInfo(Root).EnumerateDirectories())
            {
                if (!Guid.TryParseExact(dir.Name, "N", out _) || dir.Attributes.HasFlag(System.IO.FileAttributes.ReparsePoint)
                    || dir.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-1)) continue;
                try
                {
                    foreach (var file in dir.EnumerateFiles())
                        if (int.TryParse(Path.GetFileNameWithoutExtension(file.Name), out _)) file.Delete();
                    dir.Delete();
                }
                catch (IOException) { }
            }
        }
        catch (Exception) { /* Clipboard cleanup is best effort. */ }
    }

    internal static async Task<(DataPackage Package, int Count)> PrepareAsync(
        IReadOnlyList<Func<Task<byte[]>>> reads, Action<int> progress, CancellationToken ct)
    {
        var dir = Directory.CreateDirectory(Path.Combine(Root, Guid.NewGuid().ToString("N")));
        var files = new List<IStorageItem>();
        try
        {
            for (var i = 0; i < reads.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                progress(i + 1);
                try
                {
                    var bytes = await reads[i]();
                    ct.ThrowIfCancellationRequested();
                    var path = DownloadImage.Destination(dir.FullName, i + 1, bytes);
                    await File.WriteAllBytesAsync(path, bytes, ct);
                    files.Add(await StorageFile.GetFileFromPathAsync(path));
                }
                catch (Exception) when (!ct.IsCancellationRequested) { /* Report incomplete batches to the user. */ }
            }
            ct.ThrowIfCancellationRequested();
            if (files.Count == 0) throw new InvalidDataException();
            var package = new DataPackage { RequestedOperation = DataPackageOperation.Copy };
            package.SetStorageItems(files, true);
            return (package, files.Count);
        }
        catch
        {
            try { foreach (var f in dir.EnumerateFiles()) f.Delete(); dir.Delete(); } catch { }
            throw;
        }
    }
}
