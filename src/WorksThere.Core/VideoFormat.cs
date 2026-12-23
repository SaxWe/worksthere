namespace WorksThere.Core;

public enum VideoFormat
{
    Mp4,
    Gif,

    /// <summary>A short WebM without sound that Telegram takes as a video sticker.</summary>
    Sticker,

    /// <summary>Only the sound.</summary>
    Mp3,
}

/// <summary>The part of a video to keep. Null means from the start, or to the end.</summary>
public sealed record Trim(TimeSpan? Start = null, TimeSpan? End = null)
{
    /// <summary>The part that is really there, or null when nothing would be left.</summary>
    public (TimeSpan Start, TimeSpan Length)? In(TimeSpan duration)
    {
        var start = Start ?? TimeSpan.Zero;
        var end = End is { } wanted && wanted < duration ? wanted : duration;
        return end - start >= TimeSpan.FromSeconds(0.1) ? (start, end - start) : null;
    }
}

public static class VideoFormats
{
    /// <summary>File endings WorksThere treats as videos.</summary>
    public static IReadOnlyList<string> Extensions { get; } =
        [".mp4", ".mov", ".m4v", ".mkv", ".webm", ".avi", ".wmv", ".mpg", ".mpeg", ".mts", ".m2ts", ".3gp", ".flv"];

    public static bool HasVideoExtension(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public static string ExtensionFor(VideoFormat format) => format switch
    {
        VideoFormat.Gif => ".gif",
        VideoFormat.Sticker => ".webm",
        VideoFormat.Mp3 => ".mp3",
        _ => ".mp4",
    };
}
