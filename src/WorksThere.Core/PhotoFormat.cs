using System.Buffers.Binary;
using System.Text;

namespace WorksThere.Core;

/// <summary>Photo formats the app can open.</summary>
public enum PhotoFormat
{
    Jpeg,
    Png,
    WebP,
    Heic,
    Avif,
    Tiff,
    Bmp,
}

public static class PhotoFormats
{
    /// <summary>File extensions picked up when a folder is added.</summary>
    public static readonly IReadOnlySet<string> Extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".heic", ".heif", ".hif", ".avif", ".jpg", ".jpeg", ".jfif", ".png", ".webp", ".tif", ".tiff", ".bmp",
    };

    private static readonly string[] HeicBrands = ["heic", "heix", "heim", "heis", "hevc", "hevx", "mif1", "msf1"];

    public static bool HasPhotoExtension(string path) => Extensions.Contains(Path.GetExtension(path));

    /// <summary>True for formats that keep every detail, so there is no quality to lower.</summary>
    public static bool IsLossless(this PhotoFormat format) => format is PhotoFormat.Png or PhotoFormat.Tiff or PhotoFormat.Bmp;

    public static string ExtensionFor(PhotoFormat format) => format switch
    {
        PhotoFormat.Jpeg => ".jpg",
        PhotoFormat.Png => ".png",
        PhotoFormat.WebP => ".webp",
        PhotoFormat.Avif => ".avif",
        PhotoFormat.Tiff => ".tif",
        PhotoFormat.Bmp => ".bmp",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "The app can't save this format."),
    };

    public static bool ExtensionMatches(string path, PhotoFormat format)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return format switch
        {
            PhotoFormat.Jpeg => extension is ".jpg" or ".jpeg",
            PhotoFormat.Png => extension is ".png",
            PhotoFormat.WebP => extension is ".webp",
            PhotoFormat.Avif => extension is ".avif",
            PhotoFormat.Tiff => extension is ".tif" or ".tiff",
            PhotoFormat.Bmp => extension is ".bmp",
            PhotoFormat.Heic => extension is ".heic" or ".heif" or ".hif",
            _ => false,
        };
    }

    /// <summary>What a photo becomes when it should keep its format but has to change. The app can't save HEIC.</summary>
    internal static PhotoFormat Keeping(PhotoFormat source) => source == PhotoFormat.Heic ? PhotoFormat.Jpeg : source;

    /// <summary>Like <see cref="ExtensionMatches"/>, with the rare name for JPGs, for photos that stay whatever they are.</summary>
    internal static bool IsNamedRight(string path, PhotoFormat format) =>
        ExtensionMatches(path, format) || (format == PhotoFormat.Jpeg && Path.GetExtension(path).Equals(".jfif", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Works out the format from the file's contents, because names are often wrong
    /// (a ".heic" that is really a JPG is common). Returns null for anything else.
    /// </summary>
    public static PhotoFormat? Detect(ReadOnlySpan<byte> data, string path)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
            return PhotoFormat.Jpeg;
        if (data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return PhotoFormat.Png;
        if (data.Length >= 12 && data.StartsWith("RIFF"u8) && data[8..].StartsWith("WEBP"u8))
            return PhotoFormat.WebP;
        if (data.StartsWith("BM"u8))
            return PhotoFormat.Bmp;

        // Camera RAW files share TIFF's signature, and reading one as TIFF gives only
        // its tiny preview. Trust the signature only when the name agrees.
        if (data.StartsWith("II*\0"u8) || data.StartsWith("MM\0*"u8))
            return Path.GetExtension(path).ToLowerInvariant() is ".tif" or ".tiff" ? PhotoFormat.Tiff : null;

        return DetectHeif(data);
    }

    private static PhotoFormat? DetectHeif(ReadOnlySpan<byte> data)
    {
        if (data.Length < 16 || !data[4..].StartsWith("ftyp"u8))
            return null;

        var boxLength = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(data), (uint)Math.Min(data.Length, 256));
        var brands = new List<string> { Encoding.ASCII.GetString(data.Slice(8, 4)) };
        for (var i = 16; i + 4 <= boxLength; i += 4)
            brands.Add(Encoding.ASCII.GetString(data.Slice(i, 4)));

        if (brands.Contains("avif"))
            return PhotoFormat.Avif;
        return brands.Any(HeicBrands.Contains) ? PhotoFormat.Heic : null;
    }
}
