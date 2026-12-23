namespace WorksThere.Core;

public static class SoundFormats
{
    /// <summary>File endings WorksThere treats as sound. Voice memos from iPhones are .m4a or .qta.</summary>
    public static IReadOnlyList<string> Extensions { get; } =
        [".mp3", ".m4a", ".wav", ".flac", ".aac", ".ogg", ".oga", ".opus", ".wma", ".aif", ".aiff", ".m4b", ".mka", ".weba", ".caf", ".amr", ".qta"];

    public static bool HasSoundExtension(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the file already is what it would become.</summary>
    internal static bool IsKind(string path, VideoInfo sound, VideoFormat format) =>
        Path.GetExtension(path).Equals(VideoFormats.ExtensionFor(format), StringComparison.OrdinalIgnoreCase)
        && format switch
        {
            VideoFormat.Mp3 => sound.Containers == "mp3",
            VideoFormat.M4a => sound.Containers.Contains("m4a") && sound.AudioCodec == "aac",
            VideoFormat.Wav => sound.Containers == "wav" && sound.AudioCodec == "pcm_s16le",
            VideoFormat.Flac => sound.Containers == "flac",
            _ => false,
        };
}
