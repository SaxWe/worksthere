using System.ComponentModel;
using ImageMagick;

namespace WorksThere.Core;

/// <summary>An estimate of what converting a file will give.</summary>
/// <param name="Unchanged">True when the file already works there and stays as it is.</param>
public sealed record Estimate(long Bytes, bool Unchanged = false);

/// <summary>
/// What a small part of a file says about the size it will have after converting. A photo
/// gives estimates for any choices at once. A video first needs <see cref="Measure"/>.
/// </summary>
public sealed class FileSample
{
    private const uint Tile = 256;
    private const uint Tiles = 3; // Across and down.
    private const double ClipSeconds = 1;

    private readonly long _length;
    private readonly uint _width;
    private readonly uint _height;
    private readonly string _path;
    private PhotoFormat? _photo;
    private readonly Dictionary<(PhotoFormat, PhotoQuality), double> _bytesPerPixel = [];
    private VideoInfo? _video;
    private double? _mp4Rate; // Bytes per second at full size and high quality.
    private double? _gifRate;

    /// <summary>How long the video is, or null for a photo.</summary>
    public TimeSpan? Duration => _video?.Duration;

    private FileSample(string path, uint width, uint height)
    {
        _path = path;
        _length = new FileInfo(path).Length;
        (_width, _height) = (width, height);
    }

    /// <summary>Samples a file, or returns null if it can't be read. Converting it says why.</summary>
    public static FileSample? Take(string path, CancellationToken cancel = default)
    {
        try
        {
            return VideoFormats.HasVideoExtension(path) ? TakeVideo(path, cancel) : TakePhoto(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or MagickException or Win32Exception or OutOfMemoryException)
        {
            return null;
        }
    }

    private static FileSample? TakePhoto(string path)
    {
        if (PhotoConverter.Open(path) is not { } opened)
            return null;
        using var image = opened.Image;
        image.AutoOrient();
        var sample = new FileSample(path, image.Width, image.Height) { _photo = opened.Format };

        using var part = Mosaic(image);
        part.Strip();
        foreach (var format in (PhotoFormat[])[PhotoFormat.Jpeg, PhotoFormat.WebP, PhotoFormat.Png])
            foreach (var quality in format == PhotoFormat.Png ? [PhotoQuality.High] : Enum.GetValues<PhotoQuality>())
                sample._bytesPerPixel[(format, quality)] =
                    PhotoConverter.EncodeAt(part, format, quality.Number()).Length / ((double)part.Width * part.Height);
        return sample;
    }

    /// <summary>Puts pieces from all over the photo together, or copies the whole photo if it is small.</summary>
    private static MagickImage Mosaic(MagickImage image)
    {
        const uint side = Tile * Tiles;
        if (image.Width < side || image.Height < side)
            return (MagickImage)image.Clone();
        var mosaic = new MagickImage(MagickColors.White, side, side);
        for (uint x = 0; x < Tiles; x++)
        {
            for (uint y = 0; y < Tiles; y++)
            {
                using var tile = image.CloneArea(new MagickGeometry(
                    (int)((image.Width - Tile) * x / (Tiles - 1)), (int)((image.Height - Tile) * y / (Tiles - 1)), Tile, Tile));
                mosaic.Composite(tile, (int)(x * Tile), (int)(y * Tile), CompositeOperator.Copy);
            }
        }
        return mosaic;
    }

    private static FileSample? TakeVideo(string path, CancellationToken cancel)
    {
        if (VideoTool.Read(path, cancel) is not { } video || video.Duration <= TimeSpan.Zero)
            return null;
        return new FileSample(path, video.Width, video.Height) { _video = video };
    }

    /// <summary>Encodes short pieces of a video, which can take a few seconds. Only what the choices need, and only once.</summary>
    public void Measure(BatchOptions options, CancellationToken cancel = default)
    {
        if (_video is null)
            return;
        try
        {
            if (options.VideoFormat == VideoFormat.Gif)
                _gifRate ??= VideoConverter.SampleGifRate(_path, _video, ClipSeconds, cancel);
            else
                _mp4Rate ??= VideoConverter.SampleMp4Rate(_path, _video, ClipSeconds, cancel);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Win32Exception)
        {
            // Converting the video says what's wrong.
        }
    }

    /// <summary>False when this file has another shape than the site shows or the person picked.</summary>
    public bool Matches(BatchOptions options) =>
        options.Destination.Shape is not { } shape
        || (_video is not null && (shape.PhotosOnly || options.VideoFormat == VideoFormat.Mp3))
        || shape.Shows(_width, _height);

    /// <summary>The expected result, or null when it needs measuring first. This is one of <paramref name="files"/> files with the same choices.</summary>
    public Estimate? EstimateFor(BatchOptions options, int files = 1, ShapeFix fix = ShapeFix.LeaveAsIs, Trim? trim = null, CropPlace? crop = null)
    {
        var max = _video is null ? options.PhotoLimit : options.MovieLimit;
        if (options.Destination.LimitCoversAllFiles)
            max /= files;
        var picture = (_video is null ? options.PhotoPicture : options.MoviePicture) ?? new();
        if (options.Destination.MakesStickers)
            return new(max ?? 0); // Only the limit is known, and stickers are small anyway.
        var fixing = fix != ShapeFix.LeaveAsIs && !Matches(options);
        var (fixedWidth, fixedHeight) = fixing ? options.Destination.Shape!.Apply(fix, _width, _height, crop) : (_width, _height);
        var (width, height) = picture.Fit(fixedWidth, fixedHeight);
        var pixels = (double)width * height;
        if (fixing && fix == ShapeFix.AddBorders)
            pixels *= (double)_width * _height / ((double)fixedWidth * fixedHeight); // Plain borders take almost nothing.
        // Shrinking packs more detail into each pixel, so size falls more slowly than the number of pixels.
        var shrunk = Math.Pow(pixels / ((double)_width * _height), 0.8);

        double bytes;
        Estimate? works = null; // Set when the file could stay as it is.
        if (_video is { } video)
        {
            var length = (trim ?? new()).In(video.Duration)?.Length ?? TimeSpan.Zero;
            if (options.VideoFormat == VideoFormat.Mp3)
                return new((long)Math.Min(VideoConverter.Mp3Rate(options.Quality) / 8.0 * length.TotalSeconds, max ?? double.MaxValue));
            var isGif = options.VideoFormat == VideoFormat.Gif;
            if (!isGif && !fixing && length == video.Duration && VideoConverter.PlaysAnywhere(video, _length, max, picture))
            {
                works = new(_length, options.Remove == MetadataKinds.None && VideoConverter.IsMp4(_path, video));
                if (!options.Compresses)
                    return works;
            }
            if ((isGif ? _gifRate : _mp4Rate) is not { } rate)
                return null;
            bytes = isGif
                ? rate * length.TotalSeconds * GifPixels(width, height) / GifPixels(_width, _height)
                : (rate * shrunk * VideoConverter.SizeFactor(options.Quality) + (video.AudioCodec is null ? 0 : 20_000))
                    * length.TotalSeconds;
        }
        else
        {
            if (!fixing && options.AcceptedAsIs.Contains(_photo!.Value) && options.Remove == MetadataKinds.None && _length <= (max ?? long.MaxValue)
                && PhotoFormats.ExtensionMatches(_path, _photo!.Value) && (width, height) == (_width, _height))
            {
                works = new(_length, true);
                if (!options.Compresses || _photo != options.PhotoFormatInUse || _photo == PhotoFormat.Png)
                    return works;
            }
            var format = options.PhotoFormatInUse;
            var quality = format == PhotoFormat.Png ? PhotoQuality.High : options.Quality;
            bytes = _bytesPerPixel[(format, quality)] * _width * _height * shrunk;
        }
        return works is not null && bytes >= _length ? works : new((long)Math.Min(bytes, max ?? double.MaxValue));

        static double GifPixels(uint width, uint height)
        {
            var size = VideoConverter.GifSize.Fit(width, height);
            return (double)size.Width * size.Height;
        }
    }
}
