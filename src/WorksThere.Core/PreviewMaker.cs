using ImageMagick;

namespace WorksThere.Core;

/// <summary>Two pictures to compare, in a format every screen can show.</summary>
/// <param name="Bytes">Size of the new file. For a video it's an estimate, because only a short piece is made.</param>
public sealed record Comparison(byte[] Before, byte[] After, long? Bytes);

/// <summary>Makes a real conversion in a temporary folder, to show it before anything is saved.</summary>
public static class PreviewMaker
{
    private const double PieceSeconds = 0.5;
    private const string NoPicture = "There is no picture to compare at this point of the video.";

    /// <summary>Returns the pictures, or the reason there are none.</summary>
    /// <param name="files">How many files share the destination's limit.</param>
    public static (Comparison? Result, string? Problem) Make(
        string path, BatchOptions options, int files, ShapeFix fix, Trim? trim, CancellationToken cancel = default)
    {
        var folder = Directory.CreateTempSubdirectory("worksthere-preview-").FullName;
        try
        {
            var alone = options with { SaveFolder = folder, Zip = false };
            if (options.Destination.LimitCoversAllFiles)
                alone = alone with { LimitBytes = options.PhotoLimit / files };
            return VideoFormats.HasVideoExtension(path)
                ? OfVideo(path, alone, fix, trim, cancel)
                : OfPhoto(path, alone, fix, cancel);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or MagickException)
        {
            return (null, "This file couldn't be read.");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static (Comparison?, string?) OfPhoto(string path, BatchOptions options, ShapeFix fix, CancellationToken cancel)
    {
        var result = Convert(path, options, fix, null, cancel);
        if (result.OutputPath is not { } output)
            return (null, result.Message);
        cancel.ThrowIfCancellationRequested();
        return (new(ToPng(path), ToPng(output), result.OutputBytes), null);
    }

    private static (Comparison?, string?) OfVideo(string path, BatchOptions options, ShapeFix fix, Trim? trim, CancellationToken cancel)
    {
        if (options.VideoFormat == VideoFormat.Mp3)
            return (null, "An MP3 has no picture to compare.");
        if (VideoTool.Read(path, cancel) is not { } video || (trim ?? new()).In(video.Duration) is not { } part)
            return (null, "This video couldn't be read.");

        var middle = part.Start + part.Length / 2;
        var size = new FileInfo(path).Length;
        if (FileSample.Take(path, cancel)?.EstimateFor(options, 1, fix, trim) is { } estimate && estimate.Bytes == size)
        {
            // The picture is kept exactly as it is.
            var same = FrameReader.Read(path, middle, null, exactColors: true, cancel: cancel);
            return same is null ? (null, NoPicture) : (new(same, same, size), null);
        }

        // A short piece from the middle, with its fair share of the limit so it looks like the whole would.
        var isSticker = options.Destination.MakesStickers;
        var length = isSticker ? Math.Min(3, part.Length.TotalSeconds) : part.Length.TotalSeconds;
        var piece = isSticker ? length : Math.Min(PieceSeconds, length);
        var start = part.Start.TotalSeconds + (length - piece) / 2;
        var share = options with
        {
            Destination = options.Destination with { Video = null },
            LimitBytes = options.MovieLimit is { } limit ? (long)(limit * piece / length) : null,
            MaxPicture = options.MoviePicture,
        };
        if (share.LimitBytes is null)
            share = share with { Destination = share.Destination with { LimitBytes = null } };
        if (share.MaxPicture is null)
            share = share with { Destination = share.Destination with { MaxPicture = null } };
        var result = Convert(
            path, share, fix,
            new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(start + piece)), cancel);
        if (result.OutputPath is not { } output)
            return (null, result.Message);

        var before = FrameReader.Read(path, TimeSpan.FromSeconds(start + piece / 2), null, exactColors: true, cancel: cancel);
        var after = FrameReader.Read(output, TimeSpan.FromSeconds(output == path ? start + piece / 2 : piece / 2), null, exactColors: true, cancel: cancel);
        if (before is null || after is null)
            return (null, NoPicture);
        return (new(before, after, (long)(result.OutputBytes * length / piece)), null);
    }

    private static ConversionResult Convert(string path, BatchOptions options, ShapeFix fix, Trim? trim, CancellationToken cancel)
    {
        ConversionResult? result = null;
        BatchConverter.Run([path], options, _ => { }, (_, r) => result = r, cancel, fixes: [fix], trims: [trim]);
        return result!;
    }

    private static byte[] ToPng(string path)
    {
        using var image = PhotoConverter.Open(path)!.Value.Image;
        image.AutoOrient();
        if (image.GetColorProfile() is not null || image.ColorSpace == ColorSpace.CMYK)
            image.TransformColorSpace(ColorProfiles.SRGB);
        image.Strip();
        image.Quality = 10; // Quick instead of small. It's only shown once.
        return image.ToByteArray(MagickFormat.Png);
    }
}
