namespace WorksThere.Core;

public enum VideoFormat
{
    Mp4,
    Gif,
}

public static class VideoFormats
{
    /// <summary>File endings WorksThere treats as videos.</summary>
    public static IReadOnlyList<string> Extensions { get; } =
        [".mp4", ".mov", ".m4v", ".mkv", ".webm", ".avi", ".wmv", ".mpg", ".mpeg", ".mts", ".m2ts", ".3gp", ".flv"];

    public static bool HasVideoExtension(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static string ExtensionFor(VideoFormat format) => format == VideoFormat.Gif ? ".gif" : ".mp4";
}
