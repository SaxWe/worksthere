namespace WorksThere.Core;

public enum VideoFormat
{
    Mp4,
    Gif,

    /// <summary>A short WebM without sound that Telegram takes as a video sticker.</summary>
    Sticker,

    // The rest is only offered by "Format/Resize".
    Mov,
    Mkv,
    WebM,

    // Only the sound.
    Mp3,
    M4a,
    Wav,
    Flac,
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
        [".mp4", ".mov", ".m4v", ".mkv", ".webm", ".avi", ".wmv", ".mpg", ".mpeg", ".mts", ".m2ts", ".3gp", ".flv", ".gif"];

    public static bool HasVideoExtension(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>The format a video's name says it has, or null when the app can't save that one.</summary>
    internal static VideoFormat? Of(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mp4" => VideoFormat.Mp4,
        ".mov" => VideoFormat.Mov,
        ".mkv" => VideoFormat.Mkv,
        ".webm" => VideoFormat.WebM,
        ".gif" => VideoFormat.Gif,
        _ => null,
    };

    public static bool IsSound(this VideoFormat format) =>
        format is VideoFormat.Mp3 or VideoFormat.M4a or VideoFormat.Wav or VideoFormat.Flac;

    /// <summary>True for sound that keeps every detail, so its quality and size can't be lowered.</summary>
    public static bool IsLossless(this VideoFormat format) => format is VideoFormat.Wav or VideoFormat.Flac;

    public static string ExtensionFor(VideoFormat format) => format switch
    {
        VideoFormat.Gif => ".gif",
        VideoFormat.Sticker or VideoFormat.WebM => ".webm",
        VideoFormat.Mov => ".mov",
        VideoFormat.Mkv => ".mkv",
        VideoFormat.Mp3 => ".mp3",
        VideoFormat.M4a => ".m4a",
        VideoFormat.Wav => ".wav",
        VideoFormat.Flac => ".flac",
        _ => ".mp4",
    };
}
