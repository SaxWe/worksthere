namespace WorksThere.Core;

/// <summary>Choices the person made for one run.</summary>
/// <param name="LimitBytes">Replaces the destination's own size limit, or null to keep it.</param>
/// <param name="SaveFolder">Where new files go, or null for each original's folder.</param>
/// <param name="Format">The format picked for "Just Pick a Format".</param>
public sealed record BatchOptions(
    Destination Destination,
    long? LimitBytes = null,
    PhotoFormat Format = PhotoFormat.Jpeg,
    MetadataKinds Remove = MetadataKinds.None,
    NameStyle NameStyle = NameStyle.Full,
    string? SaveFolder = null,
    PhotoQuality Quality = PhotoQuality.High);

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
        var left = limit;

        for (var i = 0; i < paths.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            started(i);

            // With a shared limit, small photos leave more room for the ones after them.
            var maxBytes = destination.LimitCoversAllFiles ? left / (paths.Count - i) : limit;
            var picked = destination.Kind == DestinationKind.SpecificFormat;
            var recipe = new PhotoRecipe(
                picked ? options.Format : PhotoFormat.Jpeg,
                picked ? new HashSet<PhotoFormat> { options.Format } : destination.AcceptedAsIs,
                maxBytes,
                options.Remove,
                destination.NeedsUpright,
                NameEndings.For(destination.Kind, options.Remove, options.NameStyle),
                options.SaveFolder,
                options.Quality);

            var result = PhotoConverter.Convert(paths[i], recipe, cancel);
            if (destination.LimitCoversAllFiles)
                left -= result.OutputBytes;
            finished(i, result);
        }
    }
}
