namespace WorksThere.Core;

/// <summary>Choices the person made for one run.</summary>
/// <param name="LimitBytes">Replaces the destination's own size limit, or null to keep it.</param>
/// <param name="SaveFolder">Where new files go, or null for each original's folder.</param>
/// <param name="Format">The format photos become, apart from stickers.</param>
/// <param name="Border">The color used when a photo gets borders.</param>
/// <param name="Zip">Whether the new files go into one zip instead of the folder.</param>
/// <param name="Encoding">How videos are stored, or null for the usual way.</param>
/// <param name="VideoRate">Bits per second for the picture of a video, or null to follow the quality.</param>
/// <param name="Resolution">A picture limit that comes on top of the destination's own.</param>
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
    bool Zip = false,
    PictureLimit? Resolution = null,
    VideoEncoding? Encoding = null,
    double? MaxFrameRate = null,
    long? VideoRate = null)
{
    /// <summary>True for "Format/Resize", where the person picks the format.</summary>
    internal bool IsPicked => Destination.Kind == DestinationKind.FormatResize;

    // Stickers keep see-through parts, which JPG can't.
    internal PhotoFormat PhotoFormatInUse => Destination.MakesStickers ? PhotoFormat.WebP : Format;

    /// <summary>What a video becomes. A GIF stays one where those play by themselves.</summary>
    internal VideoFormat VideoFormatFor(string path) =>
        Destination.MakesStickers ? VideoFormat.Sticker
        : VideoFormat == VideoFormat.Mp4 && Destination.KeepsGifs && Path.GetExtension(path).Equals(".gif", StringComparison.OrdinalIgnoreCase)
            ? VideoFormat.Gif
        : VideoFormat;

    /// <summary>What converting a video with these choices means, apart from its name and place.</summary>
    internal VideoRecipe RecipeFor(string path, long? maxBytes, ShapeFix fix, Trim? trim, CropPlace? crop) => new(
        VideoFormatFor(path),
        maxBytes,
        MoviePicture,
        Remove,
        Destination.Video?.MaxLength,
        Quality,
        Trim: trim,
        Shape: Destination.ShapeFor(isVideo: true),
        Fix: fix,
        Border: Border,
        Compresses: Compresses || VideoRate is not null,
        Crop: crop,
        Encoding: Encoding,
        MaxFrameRate: Destination.Video?.MaxFrameRate is { } most ? Math.Min(most, MaxFrameRate ?? most) : MaxFrameRate,
        HasSteadyFrames: Destination.Kind == DestinationKind.Social, // Facebook asks for this, and it suits every site.
        VideoRate: VideoRate);

    internal IReadOnlySet<PhotoFormat> AcceptedAsIs =>
        IsPicked ? new HashSet<PhotoFormat> { Format }
        : Destination.MakesStickers ? new HashSet<PhotoFormat>()
        : Destination.AcceptedAsIs;

    /// <summary>
    /// True when even files that already work should get smaller. The higher qualities can't
    /// improve a file that is finished, so with those it stays as it is.
    /// </summary>
    internal bool Compresses => Quality is PhotoQuality.Low or PhotoQuality.Medium;

    internal long? PhotoLimit => LimitBytes ?? Destination.LimitBytes;
    internal PictureLimit? PhotoPicture => PictureLimit.Both(MaxPicture ?? Destination.MaxPicture, Resolution);
    internal long? MovieLimit => Destination.Video is { } video ? video.Bytes : PhotoLimit;
    internal PictureLimit? MoviePicture =>
        Destination.Video is { } video ? PictureLimit.Both(video.MaxPicture, Resolution) : PhotoPicture;
}

public static class BatchConverter
{
    /// <summary>
    /// Converts photos and videos in order. <paramref name="fixes"/>,
    /// <paramref name="trims"/> and <paramref name="crops"/> have one for each path. One failure doesn't stop the rest.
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
        IReadOnlyList<Trim?>? trims = null,
        IReadOnlyList<CropPlace?>? crops = null)
    {
        var destination = options.Destination;
        var limit = options.PhotoLimit;
        var maxPicture = options.PhotoPicture;
        using var zipper = options.Zip ? new Zipper() : null;
        var saveFolder = zipper?.Folder ?? options.SaveFolder;
        var left = zipper is null ? limit : limit - Zipper.Overhead(paths);

        var picked = options.IsPicked;
        var reshapes = maxPicture is not null || destination.Shape is not null;
        var resizes = reshapes || limit is not null;
        // These two are only named for a new size or shape. A plain format change shows in the name already.
        var (ending, shortEnding) = destination.Kind switch
        {
            DestinationKind.Everywhere => reshapes ? ("_resized", "_rs") : ("", ""),
            DestinationKind.FormatResize when !resizes => ("", ""),
            _ => (destination.Ending, destination.ShortEnding),
        };
        var endings = NameEndings.For(
            destination with { Ending = ending, ShortEnding = shortEnding },
            options.Remove,
            options.NameStyle);
        // A smaller copy needs a name of its own when nothing else sets it apart.
        var compressed = options.Compresses && ending.Length == 0
            ? NameEndings.For(destination with { Ending = "_compressed", ShortEnding = "_cm" }, options.Remove, options.NameStyle)
            : endings;
        NameEndings EndingsFor(string path, string extension) =>
            Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase) ? compressed : endings;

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
                EndingsFor(paths[i], PhotoFormats.ExtensionFor(options.PhotoFormatInUse)),
                saveFolder,
                options.Quality,
                MaxPicture: maxPicture,
                Shape: destination.ShapeFor(isVideo: false),
                Fix: fixes?[i] ?? ShapeFix.LeaveAsIs,
                Border: options.Border,
                IsSticker: destination.MakesStickers,
                LargestPng: destination.LargestPng,
                KeepsTransparency: destination.KeepsTransparency,
                Compresses: options.Compresses,
                Crop: crops?[i]),
            cancel);

        ConversionResult ConvertVideo(int i, long? maxBytes) => VideoConverter.Convert(
            paths[i],
            options.RecipeFor(
                paths[i], destination.Video is null ? maxBytes : options.MovieLimit, fixes?[i] ?? ShapeFix.LeaveAsIs, trims?[i], crops?[i]) with
            {
                Endings = EndingsFor(paths[i], VideoFormats.ExtensionFor(options.VideoFormatFor(paths[i]))),
                SaveFolder = saveFolder,
            },
            share => progress?.Invoke(i, share),
            cancel);
    }
}
