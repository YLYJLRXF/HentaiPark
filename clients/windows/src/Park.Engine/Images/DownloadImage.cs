using System.Buffers.Binary;
using System.Globalization;

namespace Park.Engine.Images;

public static class DownloadImage
{
    public static string? Extension(ReadOnlySpan<byte> b)
    {
        if (b.Length < 12) return null;
        if (b.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return ".png";
        if (b.StartsWith(new byte[] { 255, 216, 255 })) return ".jpg";
        if (b.StartsWith("GIF87a"u8) || b.StartsWith("GIF89a"u8)) return ".gif";
        if (b.StartsWith("RIFF"u8) && b[8..].StartsWith("WEBP"u8)) return ".webp";
        if (b.StartsWith("BM"u8)) return ".bmp";
        if (!b[4..].StartsWith("ftyp"u8)) return null;
        var brand = b[8..12];
        if (brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8)) return ".avif";
        if (brand.SequenceEqual("heic"u8) || brand.SequenceEqual("heix"u8) ||
            brand.SequenceEqual("hevc"u8) || brand.SequenceEqual("hevx"u8)) return ".heic";
        if (!brand.SequenceEqual("mif1"u8) && !brand.SequenceEqual("msf1"u8)) return null;
        var size = BinaryPrimitives.ReadUInt32BigEndian(b);
        for (int i = 16; i + 4 <= size && i + 4 <= b.Length && i < 64; i += 4)
            if (b[i..].StartsWith("avif"u8) || b[i..].StartsWith("avis"u8)) return ".avif";
        return ".heif";
    }

    public static string Destination(string dir, int index, byte[] bytes) =>
        Path.Combine(dir, index.ToString("D4", CultureInfo.InvariantCulture) +
            (Extension(bytes) ?? throw new InvalidDataException("Invalid image")));

    // Only numbered pages in a managed chapter. Never replace a conflicting file.
    public static SortedDictionary<int, string> Pages(string dir, bool upgrade = false)
    {
        var pages = new SortedDictionary<int, string>();
        if (!Directory.Exists(dir)) return pages;
        foreach (var file in new DirectoryInfo(dir).EnumerateFiles())
        {
            var stem = Path.GetFileNameWithoutExtension(file.Name);
            if (!int.TryParse(stem, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                || stem != index.ToString("D4", CultureInfo.InvariantCulture)
                || file.Extension is not (".img" or ".jpg" or ".png" or ".gif" or ".bmp" or ".webp" or ".heic" or ".heif" or ".avif")
                || file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length < 12) continue;
            var header = new byte[64];
            int count;
            using (var stream = file.OpenRead()) count = stream.ReadAtLeast(header, 12, false);
            var ext = Extension(header.AsSpan(0, count));
            if (ext == null) continue;
            var target = Path.ChangeExtension(file.FullName, ext);
            if (file.Extension == ".img" && upgrade && !File.Exists(target))
                file.MoveTo(target);
            if (file.Extension == ext || !pages.ContainsKey(index)) pages[index] = file.FullName;
        }
        return pages;
    }
}
