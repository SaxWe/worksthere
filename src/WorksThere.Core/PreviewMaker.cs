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
        string path, BatchOptions options, int files, ShapeFix fix, Trim? trim, CropPlace? crop = null, Turn turn = Turn.None, CancellationToken cancel = default)
    {
        var folder = Directory.CreateTempSubdirectory("worksthere-preview-").FullName;
        try
        {
            var alone = options with { SaveFolder = folder, Zip = false, Pdf = options.Pdf is { } pdf ? pdf with { Combine = false } : null };
            if (options.Destination.LimitCoversAllFiles)
                alone = alone with { LimitBytes = options.PhotoLimit / files };
            alone = alone with { Replace = false }; // Looking must never change a file.
            return FileKinds.Of(path) switch
            {
                FileKind.Video => OfVideo(path, alone, fix, trim, crop, turn, cancel),
                FileKind.Pdf => OfPdf(path, folder, alone, fix, crop, cancel),
                _ => OfPhoto(path, alone, fix, crop, turn, cancel),
            };
        }
        catch (PdfException e)
        {
            return (null, e.Message);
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

    private static (Comparison?, string?) OfPhoto(string path, BatchOptions options, ShapeFix fix, CropPlace? crop, Turn turn, CancellationToken cancel)
    {
        var result = Convert(path, options, fix, null, crop, turn, cancel);
        if (result.OutputPath is not { } output)
            return (null, result.Message);
        cancel.ThrowIfCancellationRequested();
        return (new(ToPng(path), ToPng(output), result.OutputBytes), null);
    }

    /// <summary>Compares the first page.</summary>
    private static (Comparison?, string?) OfPdf(
        string path, string folder, BatchOptions options, ShapeFix fix, CropPlace? crop, CancellationToken cancel)
    {
        var before = ToPng(path);
        if (options.KeepsPdfs)
            return (new(before, before, new FileInfo(path).Length), null);
        using var pdf = PdfFile.Open(path);
        var page = Path.Combine(folder, "page.bmp");
        using (var image = pdf.Render(0, PdfConverter.DotsPerInch(options.Quality)))
            image.Write(page, MagickFormat.Bmp3);
        var result = Convert(page, options with { Destination = options.Destination with { AcceptedAsIs = new HashSet<PhotoFormat>() } }, fix, null, crop, Turn.None, cancel);
        return result.OutputPath is { } output
            ? (new(before, ToPng(output), result.OutputBytes * pdf.Pages), null)
            : (null, result.Message);
    }

    private static (Comparison?, string?) OfVideo(string path, BatchOptions options, ShapeFix fix, Trim? trim, CropPlace? crop, Turn turn, CancellationToken cancel)
    {
        if (options.VideoFormat.IsSound())
            return (null, "There is no picture to compare, because only the sound is saved.");
        if (VideoTool.Read(path, cancel) is not { } video || (trim ?? new()).In(video.Duration) is not { } part)
            return (null, "This video couldn't be read.");

        var middle = part.Start + part.Length / 2;
        var size = new FileInfo(path).Length;
        if (FileSample.Take(path, cancel)?.EstimateFor(options, 1, fix, trim, crop, turn) is { } estimate && (estimate.Unchanged || estimate.KeepsPicture))
        {
            // The picture is kept exactly as it is.
            var same = FrameReader.Read(path, middle, null, exactColors: true, cancel: cancel);
            return same is null ? (null, NoPicture) : (new(same, same, estimate.Bytes), null);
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
            MaxFrameRate = options.RecipeFor(path, null, fix, trim, crop).MaxFrameRate,
        };
        if (share.LimitBytes is null)
            share = share with { Destination = share.Destination with { LimitBytes = null } };
        if (share.MaxPicture is null)
            share = share with { Destination = share.Destination with { MaxPicture = null } };
        var result = Convert(
            path, share, fix,
            new(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(start + piece)), crop, turn, cancel);
        if (result.OutputPath is not { } output)
            return (null, result.Message);

        var before = FrameReader.Read(path, TimeSpan.FromSeconds(start + piece / 2), null, exactColors: true, cancel: cancel);
        var after = FrameReader.Read(output, TimeSpan.FromSeconds(output == path ? start + piece / 2 : piece / 2), null, exactColors: true, cancel: cancel);
        if (before is null || after is null)
            return (null, NoPicture);
        return (new(before, after, (long)(result.OutputBytes * length / piece)), null);
    }

    private static ConversionResult Convert(
        string path, BatchOptions options, ShapeFix fix, Trim? trim, CropPlace? crop, Turn turn, CancellationToken cancel)
    {
        ConversionResult? result = null;
        BatchConverter.Run([path], options, _ => { }, (_, r) => result = r, cancel, fixes: [fix], trims: [trim], crops: [crop], turns: [turn]);
        return result!;
    }

    /// <summary>A picture to choose a crop on: the photo, or one frame of the part of the video that is kept.</summary>
    public static byte[]? ToCrop(string path, Trim? trim, uint longSide, Turn turn = Turn.None, CancellationToken cancel = default)
    {
        try
        {
            if (!VideoFormats.HasVideoExtension(path))
                return ToPng(path, new(LongSide: longSide), turn);
            if (VideoTool.Read(path, cancel) is not { } video || (trim ?? new()).In(video.Duration) is not { } part)
                return null;
            var width = new PictureLimit(LongSide: longSide).Fit(video.Width, video.Height).Width;
            return FrameReader.Read(path, part.Start + part.Length / 2, width, turn: turn, cancel: cancel);
        }
        catch (Exception e) when (e is PdfException or IOException or UnauthorizedAccessException or MagickException)
        {
            return null;
        }
    }

    private static MagickImage Open(string path)
    {
        if (FileKinds.Of(path) != FileKind.Pdf)
            return PhotoConverter.Open(path)!.Value.Image;
        using var pdf = PdfFile.Open(path);
        return pdf.Render(0, PdfConverter.DotsPerInch(PhotoQuality.High));
    }

    private static byte[] ToPng(string path, PictureLimit? max = null, Turn turn = Turn.None)
    {
        using var image = Open(path);
        image.AutoOrient();
        PhotoConverter.TurnPicture(image, turn);
        if (image.GetColorProfile() is not null || image.ColorSpace == ColorSpace.CMYK)
            image.TransformColorSpace(ColorProfiles.SRGB);
        if (max?.Fit(image.Width, image.Height) is { } size && size != (image.Width, image.Height))
            image.Resize(new MagickGeometry(size.Width, size.Height) { IgnoreAspectRatio = true });
        image.Strip();
        image.Quality = 10; // Quick instead of small. It's only shown once.
        return image.ToByteArray(MagickFormat.Png);
    }
}
