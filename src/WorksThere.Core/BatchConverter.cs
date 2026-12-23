namespace WorksThere.Core;

/// <summary>Choices the person made for one run.</summary>
/// <param name="LimitBytes">Replaces the destination's own size limit, or null to keep it.</param>
/// <param name="SaveFolder">Where new files go, or null for each original's folder.</param>
/// <param name="Format">The format picked for "Format/Resize".</param>
/// <param name="Border">The color used when a photo gets borders.</param>
/// <param name="Zip">Whether the new files go into one zip instead of the folder.</param>
/// <param name="MaxPicture">Replaces the destination's own picture limit, or null to keep it.</param>
public sealed record BatchOptions(
    Destination Destination,
    long? LimitBytes = null,
    PhotoFormat Format = PhotoFormat.Jpeg,
    MetadataKinds Remove = MetadataKinds.None,
    NameStyle NameStyle = NameStyle.Full,
    string? SaveFolder = null,
    PhotoQuality Quality = PhotoQuality.High,
    PictureLimit? MaxPicture = null,
    VideoFormat VideoFormat = VideoFormat.Mp4,
    BorderColor Border = BorderColor.White,
    bool Zip = false)
{
    /// <summary>True for "Format/Resize", where the person picks the format.</summary>
    internal bool IsPicked => Destination.Kind == DestinationKind.FormatResize;

    // Stickers keep see-through parts, which JPG can't.
    internal PhotoFormat PhotoFormatInUse =>
        IsPicked ? Format : Destination.MakesStickers ? PhotoFormat.WebP : PhotoFormat.Jpeg;

    internal IReadOnlySet<PhotoFormat> AcceptedAsIs =>
        IsPicked ? new HashSet<PhotoFormat> { Format }
        : Destination.MakesStickers ? new HashSet<PhotoFormat>()
        : Destination.AcceptedAsIs;

    internal long? PhotoLimit => LimitBytes ?? Destination.LimitBytes;
    internal PictureLimit? PhotoPicture => MaxPicture ?? Destination.MaxPicture;
    internal long? MovieLimit => Destination.Video is { } video ? video.Bytes : PhotoLimit;
    internal PictureLimit? MoviePicture => Destination.Video is { } video ? video.MaxPicture : PhotoPicture;
}

public static class BatchConverter
{
    /// <summary>
    /// Converts photos and videos in order. <paramref name="fixes"/> and
    /// <paramref name="trims"/> have one for each path. One failure doesn't stop the rest.
    /// </summary>
    /// <returns>The zip if one was asked for and there was something to put in it.</returns>
    public static ConversionResult? Run(
        IReadOnlyList<string> paths,
        BatchOptions options,
        Action<int> started,
        Action<int, ConversionResult> finished,
        CancellationToken cancel = default,
        Action<int, double>? progress = null,
        IReadOnlyList<ShapeFix>? fixes = null,
        IReadOnlyList<Trim?>? trims = null)
    {
        var destination = options.Destination;
        var limit = options.PhotoLimit;
        var maxPicture = options.PhotoPicture;
        using var zipper = options.Zip ? new Zipper() : null;
        var saveFolder = zipper?.Folder ?? options.SaveFolder;
        var left = zipper is null ? limit : limit - Zipper.Overhead(paths);

        // A plain format change shows in the name already.
        var picked = options.IsPicked;
        var resizes = limit is not null || maxPicture is not null;
        var endings = NameEndings.For(
            picked && !resizes ? destination with { Ending = "", ShortEnding = "" } : destination,
            options.Remove,
            options.NameStyle);

        // Videos need far more room than photos, so a shared limit is divided by size when there are any.
        var hasVideos = paths.Any(VideoFormats.HasVideoExtension);
        var shares = paths.Select(p => hasVideos && File.Exists(p) ? Math.Max(1.0, new FileInfo(p).Length) : 1.0).ToArray();

        for (var i = 0; i < paths.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            started(i);

            // With a shared limit, small files leave more room for the ones after them.
            var maxBytes = destination.LimitCoversAllFiles ? (long?)(left * (shares[i] / shares[i..].Sum())) : limit;
            var result = VideoFormats.HasVideoExtension(paths[i])
                ? ConvertVideo(i, maxBytes)
                : ConvertPhoto(i, maxBytes);
            if (destination.LimitCoversAllFiles)
                left -= result.OutputBytes;
            if (zipper is not null && result.OutputPath is { } output)
            {
                zipper.Add(output);
                result = result with { OutputPath = null }; // It has no place of its own.
            }
            finished(i, result);
        }
        return paths.Count == 0 ? null : zipper?.Save(paths[0], endings, options.SaveFolder, cancel);

        ConversionResult ConvertPhoto(int i, long? maxBytes) => PhotoConverter.Convert(
            paths[i],
            new(
                options.PhotoFormatInUse,
                options.AcceptedAsIs,
                maxBytes,
                options.Remove,
                picked && resizes, // Upload forms often ignore the tag that turns a photo upright.
                endings,
                saveFolder,
                options.Quality,
                MaxPicture: maxPicture,
                Shape: destination.Shape,
                Fix: fixes?[i] ?? ShapeFix.LeaveAsIs,
                Border: options.Border,
                IsSticker: destination.MakesStickers),
            cancel);

        ConversionResult ConvertVideo(int i, long? maxBytes) => VideoConverter.Convert(
            paths[i],
            new(
                destination.MakesStickers ? VideoFormat.Sticker : options.VideoFormat,
                destination.Video is null ? maxBytes : options.MovieLimit,
                options.MoviePicture,
                options.Remove,
                destination.Video?.MaxLength,
                options.Quality,
                endings,
                saveFolder,
                Trim: trims?[i]),
            share => progress?.Invoke(i, share),
            cancel);
    }
}
