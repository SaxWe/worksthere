namespace WorksThere.Core;

/// <summary>What sort of file something is, going by its name.</summary>
public enum FileKind
{
    Photo,
    Video,
    Sound,
    Pdf,
}

public static class FileKinds
{
    /// <summary>Every file ending the app opens.</summary>
    public static IReadOnlyList<string> Extensions { get; } =
        [.. PhotoFormats.Extensions, .. VideoFormats.Extensions, .. SoundFormats.Extensions, PdfFormat.Extension];

    /// <summary>The kind of file, or null for one the app doesn't open.</summary>
    public static FileKind? Of(string path) =>
        PhotoFormats.HasPhotoExtension(path) ? FileKind.Photo
        : VideoFormats.HasVideoExtension(path) ? FileKind.Video
        : SoundFormats.HasSoundExtension(path) ? FileKind.Sound
        : PdfFormat.HasPdfExtension(path) ? FileKind.Pdf
        : null;
}
