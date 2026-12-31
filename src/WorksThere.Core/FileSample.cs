using System.ComponentModel;
using ImageMagick;

namespace WorksThere.Core;

/// <summary>An estimate of what converting a file will give.</summary>
/// <param name="Unchanged">True when the file already works there and stays as it is.</param>
/// <param name="KeepsPicture">True when a video's picture is copied, so it looks exactly the same.</param>
public sealed record Estimate(long Bytes, bool Unchanged = false, bool KeepsPicture = false);

/// <summary>
/// What a small part of a file says about the size it will have after converting. A photo
/// gives estimates for any choices at once. A video first needs <see cref="Measure"/>.
/// </summary>
public sealed class FileSample
{
    private const uint Tile = 256;
    private const uint Tiles = 3; // Across and down.
    private const double ClipSeconds = 1;
    private const double SoundPerSecond = 20_000; // Bytes, in most videos.

    private readonly long _length;
    private readonly uint _width;
    private readonly uint _height;
    private readonly string _path;
    private PhotoFormat? _photo;
    private int? _pages; // Only for PDFs.
    private bool _isDocument; // Spreadsheets, text and office files.
    private string? _missingApp; // What to install before an office file can be opened.
    private readonly Dictionary<(PhotoFormat, PhotoQuality), double> _bytesPerPixel = [];
    private VideoInfo? _video;
    private bool _isTransparent;
    private readonly Dictionary<VideoEncoding, double?> _videoRates = []; // Bytes per second at full size and high quality.
    private double? _gifRate;
    private bool _triedGif;
    private readonly HashSet<PhotoFormat> _tried = [];

    /// <summary>How long the video is, or null for a photo.</summary>
    public TimeSpan? Duration => _video?.Duration;

    /// <summary>True for a video with sound that can be taken out.</summary>
    public bool HasSoundToRemove => _video is { IsSound: false, AudioCodec: not null };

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
            return FileKinds.Of(path) switch
            {
                FileKind.Video or FileKind.Sound => TakeVideo(path, cancel),
                FileKind.Pdf => TakePdf(path),
                FileKind.Office when !OfficeApp.CanRead(path) => new(path, 0, 0) { _isDocument = true, _missingApp = OfficeApp.Missing(path) },
                FileKind.Sheet or FileKind.Text or FileKind.Office => new(path, 0, 0) { _isDocument = true },
                _ => TakePhoto(path),
            };
        }
        catch (Exception e) when (e is PdfException or DllNotFoundException or IOException or UnauthorizedAccessException or MagickException or Win32Exception or OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>Looks at the first page, and takes the others to be like it.</summary>
    private static FileSample TakePdf(string path)
    {
        using var pdf = PdfFile.Open(path);
        using var image = pdf.Render(0, PdfConverter.DotsPerInch(PhotoQuality.High));
        return TakePicture(new FileSample(path, image.Width, image.Height) { _pages = pdf.Pages }, image);
    }

    private static FileSample? TakePhoto(string path)
    {
        if (PhotoConverter.Open(path) is not { } opened)
            return null;
        using var image = opened.Image;
        image.AutoOrient();
        return TakePicture(new FileSample(path, image.Width, image.Height) { _photo = opened.Format }, image);
    }

    private static FileSample TakePicture(FileSample sample, MagickImage image)
    {
        using var part = Mosaic(image);
        part.Strip();
        sample._isTransparent = PhotoConverter.HasTransparency(image);
        foreach (var format in (PhotoFormat[])[PhotoFormat.Jpeg, PhotoFormat.WebP, PhotoFormat.Png])
            sample.Measure(part, format);
        return sample;
    }

    private void Measure(MagickImage part, PhotoFormat format)
    {
        _tried.Add(format);
        foreach (var quality in format.IsLossless() ? [PhotoQuality.High] : Enum.GetValues<PhotoQuality>())
            _bytesPerPixel[(format, quality)] =
                PhotoConverter.EncodeAt(part, format, quality.Number()).Length / ((double)part.Width * part.Height);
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

    private MagickImage? OpenPicture()
    {
        if (_pages is null)
            return PhotoConverter.Open(_path)?.Image;
        using var pdf = PdfFile.Open(_path);
        return pdf.Render(0, PdfConverter.DotsPerInch(PhotoQuality.High));
    }

    private PhotoFormat FormatFor(BatchOptions options) =>
        options.Destination.KeepsTransparency && _isTransparent && !options.PhotoFormatInUse.IsLossless()
            ? PhotoFormat.Png
            : options.Pdf is not null && _pages is null ? PhotoFormat.Jpeg // The only kind a PDF keeps as it is.
            : options.KeepsPhotoFormat && _photo is { } own ? PhotoFormats.Keeping(own)
            : options.PhotoFormatInUse;

    /// <summary>True when an app was missing when this file was looked at. It may have been installed since.</summary>
    public bool MissesApp => _missingApp is not null;

    /// <summary>What to install before this file can become what the choices ask for, with a page that helps, or null.</summary>
    public (string Message, string Link)? MissingAppFor(BatchOptions options) =>
        _missingApp is { } message && options.NeedsOffice(_path) ? (message, OfficeApp.Link) : null;

    /// <summary>True when an estimate for these choices needs <see cref="Measure(BatchOptions, CancellationToken)"/> first.</summary>
    public bool NeedsMeasuring(BatchOptions options)
    {
        if (_isDocument)
            return false;
        if (_video is null)
            return !_tried.Contains(FormatFor(options));
        var format = options.VideoFormatFor(_path);
        if (_video.IsSound)
            return false; // Its size follows from its length.
        return format == VideoFormat.Gif ? !_triedGif : !_videoRates.ContainsKey(VideoEncodings.Pick(format, options.Encoding));
    }

    /// <summary>Encodes small parts of the file, which can take a few seconds. Only what the choices need, and only once.</summary>
    public void Measure(BatchOptions options, CancellationToken cancel = default)
    {
        if (!NeedsMeasuring(options))
            return;
        var format = options.VideoFormatFor(_path);
        var encoding = VideoEncodings.Pick(format, options.Encoding);
        try
        {
            if (_video is null)
            {
                using var image = OpenPicture();
                if (image is null)
                    return;
                image.AutoOrient();
                using var part = Mosaic(image);
                part.Strip();
                Measure(part, FormatFor(options));
            }
            else if (format == VideoFormat.Gif)
            {
                _gifRate = VideoConverter.SampleGifRate(_path, _video, ClipSeconds, cancel);
            }
            else
            {
                _videoRates[encoding] = VideoConverter.SampleVideoRate(_path, _video, encoding, ClipSeconds, cancel);
            }
        }
        catch (Exception e) when (e is PdfException or IOException or UnauthorizedAccessException or Win32Exception or MagickException)
        {
            // Converting the file says what's wrong.
        }
        // Nothing is tried twice. Being cancelled doesn't count.
        _tried.Add(FormatFor(options));
        _triedGif |= format == VideoFormat.Gif;
        if (_video is not null && format != VideoFormat.Gif)
            _videoRates.TryAdd(encoding, null);
    }

    /// <summary>False when this file has another shape than the site shows or the person picked.</summary>
    public bool Matches(BatchOptions options, Turn turn = Turn.None) =>
        _isDocument
        || options.Destination.Shape is not { } shape
        || (_video is not null && (shape.PhotosOnly || options.VideoFormatFor(_path).IsSound()))
        || (turn.Apply(_width, _height) is var (width, height) && shape.Shows(width, height));

    /// <summary>The shape this file could be cropped to, or null when it has it already.</summary>
    public PictureShape? ShapeToOffer(BatchOptions options, Turn turn = Turn.None) =>
        _isDocument || (_video is not null && options.VideoFormatFor(_path).IsSound()) ? null
        : options.Destination.ShapeFor(_video is not null) is { } shape
            && (shape.IsFree ? _pages is null || !options.KeepsPdfs : turn.Apply(_width, _height) is var (width, height) && !shape.Shows(width, height)) ? shape
        : null;

    /// <summary>The expected result, or null when it needs measuring first. This is one of <paramref name="files"/> files with the same choices.</summary>
    public Estimate? EstimateFor(BatchOptions options, int files = 1, ShapeFix fix = ShapeFix.LeaveAsIs, Trim? trim = null, CropPlace? crop = null, Turn turn = Turn.None)
    {
        var (ownWidth, ownHeight) = turn.Apply(_width, _height);
        // How small a document gets can't be said without converting it.
        if (_isDocument)
            return options.Takes(_path) && !options.Destination.MakesStickers && options.DocumentExtensionFor(_path) is null
                && options.Remove == MetadataKinds.None && (options.Destination.LimitCoversAllFiles || _length <= (options.DocumentLimit ?? long.MaxValue))
                ? new(_length, true) : null;
        if (_video is { IsSound: true } && !options.Destination.TakesSound)
            return null; // Converting says why.
        var max = _video is null ? options.PhotoLimit : _video.IsSound ? options.DocumentLimit : options.MovieLimit;
        if (options.Destination.LimitCoversAllFiles)
            max /= files;
        if (_pages is not null && options.KeepsPdfs)
            return new(_length, options.Remove == MetadataKinds.None && !options.Combines(_path));
        var picture = (_video is null ? options.PhotoPicture : options.MoviePicture) ?? new();
        if (options.Destination.MakesStickers)
            return new(max ?? 0); // Only the limit is known, and stickers are small anyway.
        var shape = ShapeToOffer(options, turn) is { } offered && offered.Changes(fix, ownWidth, ownHeight, crop) ? offered : null;
        var (fixedWidth, fixedHeight) = shape?.Apply(fix, ownWidth, ownHeight, crop) ?? (ownWidth, ownHeight);
        var (width, height) = picture.Fit(fixedWidth, fixedHeight);
        var pixels = (double)width * height;
        if (shape is not null && fix == ShapeFix.AddBorders)
            pixels *= (double)ownWidth * ownHeight / ((double)fixedWidth * fixedHeight); // Plain borders take almost nothing.
        var isWhole = shape is null && turn == Turn.None;
        // Shrinking packs more detail into each pixel, so size falls more slowly than the number of pixels.
        var shrunk = Math.Pow(pixels / ((double)ownWidth * ownHeight), 0.8);

        double bytes;
        Estimate? works = null; // Set when the file could stay as it is.
        if (_video is { } video)
        {
            var length = (trim ?? new()).In(video.Duration)?.Length ?? TimeSpan.Zero;
            var format = options.VideoFormatFor(_path);
            if (format.IsSound())
            {
                var plain = video.SampleRate * 16.0 * video.Channels; // Bits per second of a WAV. FLAC saves about a third.
                var speed = format switch
                {
                    VideoFormat.Wav => plain,
                    VideoFormat.Flac => plain * 0.65,
                    _ => VideoConverter.SoundRate(options.Quality),
                };
                if (video.IsSound && length == video.Duration && options.Remove == MetadataKinds.None && _length <= (max ?? long.MaxValue)
                    && (SoundFormats.IsKind(_path, video, format) || (!options.IsPicked && SoundFormats.IsKind(_path, video, VideoFormat.M4a)))
                    && (!options.Compresses || format.IsLossless() || speed / 8 * length.TotalSeconds >= _length))
                    return new(_length, true);
                // Sound that keeps every detail can't be squeezed under a limit.
                return new((long)Math.Min(speed / 8 * length.TotalSeconds, format.IsLossless() ? double.MaxValue : max ?? double.MaxValue));
            }
            var silences = options.RemovesSound && video.AudioCodec is not null;
            if (silences)
                video = video with { AudioCodec = null };
            var recipe = (options.RecipeFor(_path, max, ShapeFix.LeaveAsIs, trim, null, turn) with { MaxPicture = picture }).KeepingEncodingOf(video, _length);
            var isGif = format == VideoFormat.Gif;
            if (isWhole && isGif && video.VideoCodec == "gif" && VideoConverter.KeepsGif(video, _path, recipe))
                return new(_length, true);
            if (isWhole && !silences && !isGif && length == video.Duration && VideoConverter.StaysAsIs(_path, video, _length, recipe))
                return new(_length, true);
            if (isWhole && length == video.Duration && VideoConverter.Fits(video, _length, recipe))
            {
                // Only the sound goes, which is a small part of most videos.
                var rest = silences ? Math.Max(_length - (long)(SoundPerSecond * length.TotalSeconds), _length / 2) : _length;
                works = new(rest, !silences && options.Remove == MetadataKinds.None && VideoConverter.IsKind(_path, video, format), KeepsPicture: true);
                if (!recipe.Compresses)
                    return works;
            }
            var encoding = recipe.EncodingInUse;
            if (isGif)
            {
                if (_gifRate is not { } rate)
                    return null;
                bytes = rate * length.TotalSeconds * GifPixels(width, height) / GifPixels(ownWidth, ownHeight);
            }
            else
            {
                double picturePerSecond;
                if (options.VideoRate is { } picked)
                    picturePerSecond = picked / 8.0;
                else if (_videoRates.GetValueOrDefault(encoding) is { } rate)
                    picturePerSecond = rate * shrunk * encoding.SizeFactor(options.Quality);
                else
                    return null;
                // Half the frames need more than half the data, because each one has changed more.
                if (options.VideoRate is null && recipe.MaxFrameRate < video.FramesPerSecond)
                    picturePerSecond *= Math.Pow(recipe.MaxFrameRate.Value / video.FramesPerSecond, 0.6);
                bytes = (picturePerSecond + (video.AudioCodec is null ? 0 : SoundPerSecond)) * length.TotalSeconds;
                if (works is null)
                    bytes = Math.Min(bytes, VideoConverter.UsefulBytes(video, _length, length, recipe) ?? double.MaxValue);
            }
        }
        else
        {
            if (isWhole && options.Pdf is null && _photo is { } photo && (options.KeepsPhotoFormat || options.AcceptedAsIs.Contains(photo)) && options.Remove == MetadataKinds.None && _length <= (max ?? long.MaxValue)
                && (_photo != PhotoFormat.Png || _length <= (options.Destination.LargestPng ?? long.MaxValue))
                && (options.KeepsPhotoFormat ? PhotoFormats.IsNamedRight(_path, photo) : PhotoFormats.ExtensionMatches(_path, photo)) && (width, height) == (ownWidth, ownHeight))
            {
                works = new(_length, true);
                if (!options.Compresses || _photo != options.PhotoFormatInUse || photo.IsLossless())
                    return works;
            }
            var format = FormatFor(options);
            var quality = format.IsLossless() ? PhotoQuality.High : options.Quality;
            if (!_bytesPerPixel.TryGetValue((format, quality), out var perPixel))
                return null;
            bytes = perPixel * ownWidth * ownHeight * (format == PhotoFormat.Bmp ? pixels / ((double)ownWidth * ownHeight) : shrunk);
            if (_pages is { } pages)
            {
                // Quality decides how sharp pages are drawn, unless a resolution makes them smaller anyway.
                var sharpness = PdfConverter.DotsPerInch(options.Quality) / PdfConverter.DotsPerInch(PhotoQuality.High);
                return new((long)Math.Min(bytes * (picture.Fit(fixedWidth, fixedHeight) == (fixedWidth, fixedHeight) ? sharpness * sharpness : 1), max ?? double.MaxValue) * pages);
            }
        }
        return works is not null && bytes >= works.Bytes ? works : new((long)Math.Min(bytes, max ?? double.MaxValue));

        static double GifPixels(uint width, uint height)
        {
            var size = VideoConverter.GifSize.Fit(width, height);
            return (double)size.Width * size.Height;
        }
    }
}
