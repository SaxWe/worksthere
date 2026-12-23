namespace WorksThere.Core;

/// <summary>Choices the person made for one run.</summary>
/// <param name="LimitBytes">Replaces the destination's own size limit, or null to keep it.</param>
/// <param name="SaveFolder">Where new files go, or null for each original's folder.</param>
/// <param name="Format">The format picked for "Format/Resize".</param>
/// <param name="MaxPicture">Replaces the destination's own picture limit, or null to keep it.</param>
public sealed record BatchOptions(
    Destination Destination,
    long? LimitBytes = null,
    PhotoFormat Format = PhotoFormat.Jpeg,
    MetadataKinds Remove = MetadataKinds.None,
    NameStyle NameStyle = NameStyle.Full,
    string? SaveFolder = null,
    PhotoQuality Quality = PhotoQuality.High,
    PictureLimit? MaxPicture = null);

public static class BatchConverter
{
    /// <summary>
    /// Converts files in order. One failure doesn't stop the rest.
    /// </summary>
    public static void Run(
        IReadOnlyList<string> paths,
        BatchOptions options,
        Action<int> started,
        Action<int, ConversionResult> finished,
        CancellationToken cancel = default)
    {
        var destination = options.Destination;
        var limit = options.LimitBytes ?? destination.LimitBytes;
        var maxPicture = options.MaxPicture ?? destination.MaxPicture;
        var left = limit;

        // A plain format change shows in the name already.
        var picked = destination.Kind == DestinationKind.FormatResize;
        var resizes = limit is not null || maxPicture is not null;
        var endings = NameEndings.For(
            picked && !resizes ? destination with { Ending = "", ShortEnding = "" } : destination,
            options.Remove,
            options.NameStyle);

        for (var i = 0; i < paths.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            started(i);

            // With a shared limit, small photos leave more room for the ones after them.
            var maxBytes = destination.LimitCoversAllFiles ? left / (paths.Count - i) : limit;
            var recipe = new PhotoRecipe(
                picked ? options.Format : PhotoFormat.Jpeg,
                picked ? new HashSet<PhotoFormat> { options.Format } : destination.AcceptedAsIs,
                maxBytes,
                options.Remove,
                picked && resizes, // Upload forms often ignore the tag that turns a photo upright.
                endings,
                options.SaveFolder,
                options.Quality,
                MaxPicture: maxPicture);

            var result = PhotoConverter.Convert(paths[i], recipe, cancel);
            if (destination.LimitCoversAllFiles)
                left -= result.OutputBytes;
            finished(i, result);
        }
    }
}
