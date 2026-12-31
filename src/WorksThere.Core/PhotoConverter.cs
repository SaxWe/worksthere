using ImageMagick;

namespace WorksThere.Core;

/// <summary>What one conversion should produce.</summary>
/// <param name="NeedsUpright">True when the rotation must be in the picture itself, not in a tag.</param>
/// <param name="SaveFolder">Where to save, or null for the original's folder.</param>
/// <param name="FallbackFolder">Where to save when that folder is read-only. Normally Pictures\WorksThere.</param>
/// <param name="KeepsFormat">Whether the photo keeps its own format instead of getting <paramref name="Format"/>, where the app can save it.</param>
/// <param name="Turn">How far to turn the photo before anything else changes.</param>
/// <param name="Replaces">The original that the new photo takes the place of, or null to save a separate file.</param>
public sealed record PhotoRecipe(
    PhotoFormat Format,
    IReadOnlySet<PhotoFormat> AcceptedAsIs,
    long? MaxBytes = null,
    MetadataKinds Remove = MetadataKinds.None,
    bool NeedsUpright = false,
    NameEndings? Endings = null,
    string? SaveFolder = null,
    PhotoQuality Quality = PhotoQuality.High,
    string? FallbackFolder = null,
    PictureLimit? MaxPicture = null,
    PictureShape? Shape = null,
    ShapeFix Fix = ShapeFix.LeaveAsIs,
    BorderColor Border = BorderColor.White,
    bool IsSticker = false,
    bool Compresses = false,
    CropPlace? Crop = null,
    long? LargestPng = null,
    bool KeepsTransparency = false,
    OriginalFile? Replaces = null,
    bool KeepsFormat = false,
    Turn Turn = Turn.None)
{
    /// <summary>Whether a photo that already works gets a smaller copy.</summary>
    internal bool MakesSmaller(PhotoFormat source) => Compresses && !IsSticker && source == Format && !source.IsLossless();
}

public enum Outcome
{
    Converted,
    AlreadyWorks,
    Failed,
}

/// <param name="OutputPath">The file to use: the new one, or the original if it already works.</param>
/// <param name="Message">A note for the person, in plain words. Null when there is nothing to add.</param>
/// <param name="Details">Technical facts about a failure, for the person to send. Never names or places.</param>
public sealed record ConversionResult(Outcome Outcome, string? OutputPath, long OutputBytes, string? Message = null, string? Details = null)
{
    /// <summary>True when the original is in the Recycle Bin and the new file has its name.</summary>
    public bool ReplacedOriginal { get; init; }

    /// <summary>A page that helps with a failure, or null.</summary>
    public string? Link { get; init; }

    internal const string AlreadySmall = "Already as small as this quality makes it, so no copy was needed.";

    public static ConversionResult Fail(string message, string? details = null) =>
        new(Outcome.Failed, null, 0, message, details);
}

/// <summary>A picture with more pixels than any camera makes.</summary>
internal sealed class PictureTooLargeException() : IOException("This picture has too many pixels to convert.");

/// <summary>Converts one photo at a time. Only changes the original if it should be replaced, and never uses the network.</summary>
public static class PhotoConverter
{
    private const uint LowestQuality = 60;
    private const uint ShrunkQuality = 80;
    private const uint SmallestSide = 200;
    private const uint StickerSide = 512;
    private const long LargestInput = 1_000_000_000;

    private const ulong MostPixels = 300_000_000; // The largest phone cameras make 200 million.

    static PhotoConverter()
    {
        // Stops a damaged or hostile file from claiming a gigantic picture.
        ResourceLimits.Width = 50_000;
        ResourceLimits.Height = 50_000;
    }

    public static ConversionResult Convert(string inputPath, PhotoRecipe recipe, CancellationToken cancel = default)
    {
        try
        {
            return ConvertCore(inputPath, recipe, cancel);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return ConversionResult.Fail("This file is no longer there.");
        }
        catch (UnauthorizedAccessException)
        {
            return ConversionResult.Fail("Windows didn't let WorksThere read this photo.");
        }
        catch (PathTooLongException)
        {
            return ConversionResult.Fail("The new file name is too long for Windows. Choose shorter names in Settings.");
        }
        catch (PictureTooLargeException e)
        {
            return ConversionResult.Fail(e.Message);
        }
        catch (IOException e)
        {
            return ConversionResult.Fail($"The file couldn't be read or saved. {e.Message}");
        }
        catch (Exception e) when (e is MagickException or OutOfMemoryException)
        {
            return ConversionResult.Fail("This photo couldn't be read. It may be damaged or incomplete.");
        }
    }

    private static ConversionResult ConvertCore(string inputPath, PhotoRecipe recipe, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();

        if (new FileInfo(inputPath).Length > LargestInput)
            return ConversionResult.Fail("This file is too large to be a photo.");

        // Bytes, not a path: ImageMagick gives some characters in file names a special meaning.
        var data = File.ReadAllBytes(inputPath);
        if (PhotoFormats.Detect(data, inputPath) is not { } source)
            return ConversionResult.Fail("This isn't a photo WorksThere can open.");

        if (recipe.KeepsFormat)
            recipe = recipe with { Format = PhotoFormats.Keeping(source), AcceptedAsIs = new HashSet<PhotoFormat> { source } };
        var works = AlreadyWorks(inputPath, data, source, recipe);
        if (works && !recipe.MakesSmaller(source))
            return new(Outcome.AlreadyWorks, inputPath, data.Length, "Already works there, so no copy was needed.");

        cancel.ThrowIfCancellationRequested();

        using var image = new MagickImage();
        var damaged = false;
        image.Warning += (_, e) => damaged |= e.Exception is MagickCorruptImageWarningException;
        Load(image, data, source);

        if (recipe.KeepsTransparency && !recipe.Format.IsLossless() && HasTransparency(image))
            recipe = recipe with { Format = PhotoFormat.Png };
        Prepare(image, recipe);
        cancel.ThrowIfCancellationRequested();

        var (width, height) = (image.Width, image.Height);
        var original = (width, height);
        if (recipe.Shape is { } shape && recipe.Fix == ShapeFix.Crop && shape.Changes(recipe.Fix, width, height, recipe.Crop))
        {
            (var x, var y, width, height) = shape.CropPixels(width, height, recipe.Crop);
            image.Crop(new MagickGeometry((int)x, (int)y, width, height));
            image.ResetPage();
        }
        else if (recipe.Shape is { } frame && recipe.Fix == ShapeFix.AddBorders)
        {
            (width, height) = frame.Frame(width, height);
            image.BackgroundColor = recipe.Border == BorderColor.Black ? MagickColors.Black : MagickColors.White;
            image.Extent(width, height, Gravity.Center);
            image.ResetPage();
        }
        if (recipe.IsSticker)
        {
            // One side must be exactly 512 pixels, so small pictures grow.
            var scale = (double)StickerSide / Math.Max(width, height);
            image.Resize(new MagickGeometry(
                Math.Max(1, (uint)Math.Round(width * scale)), Math.Max(1, (uint)Math.Round(height * scale))) { IgnoreAspectRatio = true });
            (width, height) = (image.Width, image.Height);
        }
        if (recipe.MaxPicture?.Fit(width, height) is { } fit && fit != (width, height))
            image.Resize(new MagickGeometry(fit.Width, fit.Height) { IgnoreAspectRatio = true });

        var (encoded, now) = Encode(image, recipe, cancel);
        if (encoded is null)
            return ConversionResult.Fail("This photo can't be made that small. Try a larger size limit.");

        if (works && encoded.Length >= data.Length)
            return new(Outcome.AlreadyWorks, inputPath, data.Length, ConversionResult.AlreadySmall);

        var notes = new List<string>();
        var hasMorePages = HasMorePages(data, source);
        var saved = FileSaver.Save(
            inputPath,
            new((recipe.Endings ?? NameEndings.None).AfterTurning(recipe.Turn), PhotoFormats.ExtensionFor(recipe.Format), recipe.SaveFolder,
                recipe.FallbackFolder, KeepsDate: !recipe.Remove.HasFlag(MetadataKinds.DateTaken),
                IsResized: () => now != original,
                Replaces: !damaged && !hasMorePages ? recipe.Replaces
                    : recipe.Replaces is { } kept ? kept with { Loss = damaged ? "it may be damaged" : "it has more pictures" } : null),
            temporary =>
            {
                File.WriteAllBytes(temporary, encoded);
                return true;
            },
            cancel);
        if (saved.Path is not { } output)
            return ConversionResult.Fail(saved.Note!);
        if (saved.Note is { } note)
            notes.Add(note);

        if (damaged)
            notes.Add("Part of this photo may be damaged, so check the result.");
        if (hasMorePages)
            notes.Add("Only the first picture in this file was converted.");
        if (now != (width, height))
            notes.Add(now != (image.Width, image.Height)
                ? $"Made smaller to fit the size limit ({now.Width} × {now.Height} now, {width} × {height} before)."
                : $"Made smaller to fit ({width} × {height} before).");
        return new(Outcome.Converted, output, encoded.Length, notes.Count == 0 ? null : string.Join(" ", notes)) { ReplacedOriginal = saved.IsReplaced };
    }

    /// <summary>True when something can be seen through the picture. Many files only have room for that.</summary>
    internal static bool HasTransparency(MagickImage image) => image.HasAlpha && !image.IsOpaque;

    private static bool AlreadyWorks(string path, byte[] data, PhotoFormat source, PhotoRecipe recipe)
    {
        if (recipe.Turn != Turn.None || !recipe.AcceptedAsIs.Contains(source) || !(recipe.KeepsFormat ? PhotoFormats.IsNamedRight(path, source) : PhotoFormats.ExtensionMatches(path, source)))
            return false;
        if (data.Length > recipe.MaxBytes || (source == PhotoFormat.Png && data.Length > recipe.LargestPng))
            return false;
        if (!recipe.NeedsUpright && recipe.MaxPicture is null && recipe.Fix == ShapeFix.LeaveAsIs && recipe.Remove == MetadataKinds.None)
            return true;

        using var image = new MagickImage();
        // A PNG can keep notes after the picture, where a quick look doesn't reach.
        if (source == PhotoFormat.Png)
            Load(image, data, source);
        else
            image.Ping(data, ReadSettings(source));
        if (recipe.NeedsUpright && image.Orientation is not (ImageMagick.Orientation.Undefined or ImageMagick.Orientation.TopLeft))
            return false;
        var (width, height) = IsSideways(image) ? (image.Height, image.Width) : (image.Width, image.Height);
        if (!(recipe.MaxPicture?.Allows(width, height) ?? true))
            return false;
        if (recipe.Shape?.Changes(recipe.Fix, width, height, recipe.Crop) ?? false)
            return false;
        if (recipe.Remove == MetadataKinds.None)
            return true;

        // Phones can hide extra pictures, with their own details, behind the main one.
        var hasExtraPictures = source == PhotoFormat.Jpeg && data.AsSpan().IndexOf("MPF\0"u8) >= 0;
        return !hasExtraPictures && !Metadata.Has(image, recipe.Remove);
    }

    // A photo stored on its side has its width and height swapped.
    private static bool IsSideways(MagickImage image) =>
        image.Orientation is ImageMagick.Orientation.LeftTop or ImageMagick.Orientation.RightTop
            or ImageMagick.Orientation.RightBottom or ImageMagick.Orientation.LeftBottom;

    // Naming the format stops ImageMagick from guessing and handing the file to another reader.
    private static MagickReadSettings ReadSettings(PhotoFormat format) => new()
    {
        Format = format switch
        {
            PhotoFormat.Jpeg => MagickFormat.Jpeg,
            PhotoFormat.Png => MagickFormat.Png,
            PhotoFormat.WebP => MagickFormat.WebP,
            PhotoFormat.Heic => MagickFormat.Heic,
            PhotoFormat.Avif => MagickFormat.Avif,
            PhotoFormat.Tiff => MagickFormat.Tiff,
            PhotoFormat.Bmp => MagickFormat.Bmp,
            _ => throw new ArgumentOutOfRangeException(nameof(format)),
        },
        FrameIndex = 0,
        FrameCount = 1,
    };

    /// <summary>
    /// Reads a photo, unless it's enormous. A tiny file can hold billions of pixels of one color, which would use up
    /// the PC's memory.
    /// </summary>
    private static void Load(MagickImage image, byte[] data, PhotoFormat format)
    {
        using (var size = new MagickImage())
        {
            size.Ping(data, ReadSettings(format));
            if ((ulong)size.Width * size.Height > MostPixels)
                throw new PictureTooLargeException();
        }
        image.Read(data, ReadSettings(format));
    }

    private static bool HasMorePages(byte[] data, PhotoFormat source)
    {
        if (source is not (PhotoFormat.Tiff or PhotoFormat.WebP))
            return false;
        using var pages = new MagickImageCollection();
        var settings = ReadSettings(source);
        settings.FrameIndex = null;
        settings.FrameCount = null;
        pages.Ping(data, settings);
        return pages.Count > 1;
    }

    internal static void TurnPicture(MagickImage image, Turn turn)
    {
        if (turn == Turn.None)
            return;
        image.Rotate(turn.Degrees());
        image.ResetPage();
    }

    private static void Prepare(MagickImage image, PhotoRecipe recipe)
    {
        image.AutoOrient();
        TurnPicture(image, recipe.Turn);

        // iPhones save wider colors than many apps and sites understand. sRGB looks right everywhere.
        if (image.GetColorProfile() is not null || image.ColorSpace == ColorSpace.CMYK)
            image.TransformColorSpace(ColorProfiles.SRGB);

        if (recipe.Format is PhotoFormat.Jpeg or PhotoFormat.Bmp && image.HasAlpha)
        {
            image.BackgroundColor = MagickColors.White;
            image.Alpha(AlphaAction.Remove);
        }

        if (image.GetExifProfile() is { } exif)
        {
            exif.SetValue(ExifTag.Orientation, (ushort)1);
            exif.RemoveThumbnail(); // It would still show the old rotation.
            image.SetProfile(exif);
        }

        Metadata.Remove(image, recipe.Remove);
        image.Settings.SetDefine(MagickFormat.Png, "exclude-chunks", "date,tIME"); // The time of conversion.
    }

    /// <summary>
    /// Keeps the best quality that fits. Lowers quality first, because it shows less than
    /// losing pixels, then shrinks the picture. Returns null if nothing sensible fits.
    /// </summary>
    private static (byte[]? Data, (uint Width, uint Height) Size) Encode(MagickImage image, PhotoRecipe recipe, CancellationToken cancel)
    {
        var data = EncodeAt(image, recipe.Format, recipe.Quality.Number());
        if (recipe.MaxBytes is not { } max || data.Length <= max)
            return (data, (image.Width, image.Height));

        if (!recipe.Format.IsLossless())
        {
            byte[]? best = null;
            uint low = LowestQuality, high = recipe.Quality.Number() - 1;
            while (low <= high)
            {
                cancel.ThrowIfCancellationRequested();
                var quality = (low + high) / 2;
                data = EncodeAt(image, recipe.Format, quality);
                if (data.Length <= max)
                {
                    best = data;
                    low = quality + 1;
                }
                else
                {
                    high = quality - 1;
                }
            }
            if (best is not null)
                return (best, (image.Width, image.Height));
        }

        // Size follows the number of pixels, so aim just under the limit and repeat if needed.
        var scale = 1.0;
        while (true)
        {
            cancel.ThrowIfCancellationRequested();
            scale *= Math.Min(0.9, Math.Sqrt((double)max / data.Length) * 0.97);
            var width = (uint)Math.Round(image.Width * scale);
            var height = (uint)Math.Round(image.Height * scale);
            if (Math.Max(width, height) < SmallestSide)
                return (null, default);

            using var smaller = (MagickImage)image.Clone();
            smaller.Resize(new MagickGeometry(Math.Max(1, width), Math.Max(1, height)) { IgnoreAspectRatio = true });
            data = EncodeAt(smaller, recipe.Format, ShrunkQuality);
            if (data.Length <= max)
                return (data, (smaller.Width, smaller.Height));
        }
    }

    /// <summary>Opens a photo only to look at it, or returns null if it isn't one.</summary>
    internal static (MagickImage Image, PhotoFormat Format)? Open(string path)
    {
        if (new FileInfo(path).Length > LargestInput)
            return null;
        var data = File.ReadAllBytes(path);
        if (PhotoFormats.Detect(data, path) is not { } format)
            return null;
        var image = new MagickImage();
        try
        {
            Load(image, data, format);
            return (image, format);
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    // The same number looks better in AVIF than in JPG.
    private static uint AvifQuality(uint quality) => quality switch
    {
        >= 98 => 85,
        >= 92 => 70 + (quality - 92) * 15 / 6,
        >= 80 => 55 + (quality - 80) * 15 / 12,
        _ => 40 + (Math.Clamp(quality, 57, 80) - 57) * 15 / 23,
    };

    internal static byte[] EncodeAt(MagickImage image, PhotoFormat format, uint quality)
    {
        switch (format)
        {
            case PhotoFormat.Jpeg:
                image.Quality = quality;
                return image.ToByteArray(MagickFormat.Jpeg);
            case PhotoFormat.WebP:
                image.Quality = quality;
                return image.ToByteArray(MagickFormat.WebP);
            case PhotoFormat.Png:
                image.Quality = 75; // For PNG this only sets how hard to compress. Nothing is lost.
                return image.ToByteArray(MagickFormat.Png);
            case PhotoFormat.Avif:
                image.Quality = AvifQuality(quality);
                image.Settings.SetDefine(MagickFormat.Heic, "speed", "8"); // Many times quicker, and hardly larger.
                return image.ToByteArray(MagickFormat.Avif);
            case PhotoFormat.Tiff:
                image.Settings.Compression = CompressionMethod.Zip;
                return image.ToByteArray(MagickFormat.Tiff);
            case PhotoFormat.Bmp:
                return image.ToByteArray(MagickFormat.Bmp3);
            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, "The app can't save this format.");
        }
    }
}
