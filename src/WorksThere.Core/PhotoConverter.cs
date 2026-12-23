using ImageMagick;

namespace WorksThere.Core;

/// <summary>What one conversion should produce.</summary>
public sealed record PhotoRecipe(
    PhotoFormat Format,
    IReadOnlySet<PhotoFormat> AcceptedAsIs,
    long? MaxBytes = null,
    bool RemoveLocation = false,
    bool NeedsUpright = false);

public enum Outcome
{
    Converted,
    AlreadyWorks,
    Failed,
}

/// <param name="OutputPath">The file to use: the new one, or the original if it already works.</param>
/// <param name="Message">A note for the person, in plain words. Null when there is nothing to add.</param>
public sealed record ConversionResult(Outcome Outcome, string? OutputPath, long OutputBytes, string? Message = null)
{
    public static ConversionResult Fail(string message) => new(Outcome.Failed, null, 0, message);
}

/// <summary>Converts one photo at a time. Never changes the original and never uses the network.</summary>
public static class PhotoConverter
{
    private const uint BestQuality = 92;
    private const uint LowestQuality = 60;
    private const uint ShrunkQuality = 80;
    private const uint SmallestSide = 200;
    private const long LargestInput = 1_000_000_000;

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
            return ConversionResult.Fail("Windows didn't allow access to this file or its folder.");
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

        if (AlreadyWorks(inputPath, data, source, recipe))
            return new(Outcome.AlreadyWorks, inputPath, data.Length, "Already works there, so no copy was needed.");

        cancel.ThrowIfCancellationRequested();

        using var image = new MagickImage();
        var damaged = false;
        image.Warning += (_, e) => damaged |= e.Exception is MagickCorruptImageWarningException;
        image.Read(data, ReadSettings(source));

        Prepare(image, recipe);
        cancel.ThrowIfCancellationRequested();

        var (encoded, shrunk) = Encode(image, recipe, cancel);
        if (encoded is null)
            return ConversionResult.Fail("This photo can't be made that small. Try a larger size limit.");

        var output = SaveBeside(inputPath, encoded, PhotoFormats.ExtensionFor(recipe.Format), cancel);

        var message = damaged ? "Part of this photo may be damaged, so check the result."
            : HasMorePages(data, source) ? "Only the first picture in this file was converted."
            : shrunk ? $"Made smaller to fit ({image.Width} × {image.Height} before)."
            : null;
        return new(Outcome.Converted, output, encoded.Length, message);
    }

    private static bool AlreadyWorks(string path, byte[] data, PhotoFormat source, PhotoRecipe recipe)
    {
        if (!recipe.AcceptedAsIs.Contains(source) || !PhotoFormats.ExtensionMatches(path, source))
            return false;
        if (data.Length > recipe.MaxBytes)
            return false;
        if (!recipe.NeedsUpright && !recipe.RemoveLocation)
            return true;

        using var image = new MagickImage();
        image.Ping(data, ReadSettings(source));
        if (recipe.NeedsUpright && image.Orientation is not (ImageMagick.Orientation.Undefined or ImageMagick.Orientation.TopLeft))
            return false;
        return !recipe.RemoveLocation || !MayHaveLocation(image);
    }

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

    private static void Prepare(MagickImage image, PhotoRecipe recipe)
    {
        image.AutoOrient();

        // iPhones save wider colors than many apps and sites understand. sRGB looks right everywhere.
        if (image.GetColorProfile() is not null || image.ColorSpace == ColorSpace.CMYK)
            image.TransformColorSpace(ColorProfiles.SRGB);

        if (recipe.Format == PhotoFormat.Jpeg && image.HasAlpha)
        {
            image.BackgroundColor = MagickColors.White;
            image.Alpha(AlphaAction.Remove);
        }

        if (image.GetExifProfile() is { } exif)
        {
            exif.SetValue(ExifTag.Orientation, (ushort)1);
            exif.RemoveThumbnail(); // It would still show the old rotation.
            if (recipe.RemoveLocation)
            {
                foreach (var tag in exif.Values.Select(v => v.Tag).Where(IsLocation).ToList())
                    exif.RemoveValue(tag);
            }
            image.SetProfile(exif);
        }

        // ImageMagick keeps a second copy of these details, and PNG files would include it.
        foreach (var name in image.AttributeNames.Where(n => n.StartsWith("exif:", StringComparison.Ordinal)).ToList())
            image.RemoveAttribute(name);

        if (recipe.RemoveLocation)
        {
            image.RemoveProfile("xmp");
            image.RemoveProfile("iptc");
        }
    }

    private static bool IsLocation(ExifTag tag) => tag.ToString().StartsWith("GPS", StringComparison.Ordinal);

    private static bool MayHaveLocation(MagickImage image) =>
        image.HasProfile("xmp")
        || image.HasProfile("iptc")
        || image.GetExifProfile()?.Values.Any(v => IsLocation(v.Tag)) == true;

    /// <summary>
    /// Keeps the best quality that fits. Lowers quality first, because it shows less than
    /// losing pixels, then shrinks the picture. Returns null if nothing sensible fits.
    /// </summary>
    private static (byte[]? Data, bool Shrunk) Encode(MagickImage image, PhotoRecipe recipe, CancellationToken cancel)
    {
        var data = EncodeAt(image, recipe.Format, BestQuality);
        if (recipe.MaxBytes is not { } max || data.Length <= max)
            return (data, false);

        if (recipe.Format != PhotoFormat.Png) // PNG has no quality to lower.
        {
            byte[]? best = null;
            uint low = LowestQuality, high = BestQuality - 1;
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
                return (best, false);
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
                return (null, true);

            using var smaller = (MagickImage)image.Clone();
            smaller.Resize(new MagickGeometry(Math.Max(1, width), Math.Max(1, height)) { IgnoreAspectRatio = true });
            data = EncodeAt(smaller, recipe.Format, ShrunkQuality);
            if (data.Length <= max)
                return (data, true);
        }
    }

    private static byte[] EncodeAt(MagickImage image, PhotoFormat format, uint quality)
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
            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, "The app can't save this format.");
        }
    }

    /// <summary>Saves next to the original, adding a number instead of replacing anything.</summary>
    private static string SaveBeside(string inputPath, byte[] data, string extension, CancellationToken cancel)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(inputPath))!;
        var name = Path.GetFileNameWithoutExtension(inputPath);

        // Written under a temporary name first, so a half-saved photo never looks finished.
        var temporary = Path.Combine(folder, $".worksthere-{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(temporary, data);
            File.SetLastWriteTimeUtc(temporary, File.GetLastWriteTimeUtc(inputPath));
            cancel.ThrowIfCancellationRequested();

            for (var number = 1; ; number++)
            {
                var candidate = Path.Combine(folder, number == 1 ? name + extension : $"{name} ({number}){extension}");
                if (File.Exists(candidate) || Directory.Exists(candidate))
                    continue;
                try
                {
                    File.Move(temporary, candidate, overwrite: false);
                    return candidate;
                }
                catch (IOException) when (File.Exists(candidate))
                {
                    // Another program just took this name. Try the next one.
                }
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
