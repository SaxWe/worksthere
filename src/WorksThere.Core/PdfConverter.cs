using ImageMagick;

namespace WorksThere.Core;

/// <summary>Converts photos to PDFs, and PDFs to pictures. Only changes the original if it should be replaced, and never uses the network.</summary>
internal static class PdfConverter
{
    /// <summary>Turns one photo into a PDF.</summary>
    public static ConversionResult FromPhoto(string path, PhotoRecipe recipe, PaperSize paper, CancellationToken cancel) => Try(() =>
    {
        using var pdf = PdfFile.Create();
        // The page around the picture takes about a thousand bytes.
        var added = AddPhoto(pdf, path, recipe with { MaxBytes = recipe.MaxBytes - 2_000 }, paper, cancel);
        return added.Outcome == Outcome.Failed ? added : Save(pdf, path, recipe, added.Message, cancel);
    });

    /// <summary>Adds a photo as the last page. The result has the bytes it took, and no file.</summary>
    public static ConversionResult AddPhoto(PdfFile pdf, string path, PhotoRecipe recipe, PaperSize paper, CancellationToken cancel)
    {
        var folder = Directory.CreateTempSubdirectory("worksthere-pdf-").FullName;
        try
        {
            // PDFs can only keep JPGs as they are. Hidden details have no use in there.
            var photo = PhotoConverter.Convert(path, recipe with
            {
                Format = PhotoFormat.Jpeg,
                AcceptedAsIs = new HashSet<PhotoFormat>(),
                Remove = MetadataKinds.All,
                SaveFolder = folder,
                Endings = NameEndings.None,
                Compresses = false,
            }, cancel);
            if (photo.OutputPath is not { } output)
                return photo;
            var info = new MagickImageInfo(output);
            pdf.Add(File.ReadAllBytes(output), PdfPage.For(info.Width, info.Height, paper));
            return photo with { OutputPath = null };
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Keeps a PDF as a PDF.</summary>
    /// <param name="recipe">Its limit, and what to remove.</param>
    public static ConversionResult Keep(string path, PhotoRecipe recipe, CancellationToken cancel) => Try(() =>
    {
        var length = new FileInfo(path).Length;
        if (length > recipe.MaxBytes)
            return ConversionResult.Fail("This PDF is over the size limit, and WorksThere can't make PDFs smaller. Its pages can be saved as pictures with Format/Resize.");
        if (recipe.Remove == MetadataKinds.None)
        {
            var start = new byte[Math.Min(length, 1024)];
            using (var file = File.OpenRead(path))
                file.ReadExactly(start);
            return PdfFile.HasSignature(start)
                ? new(Outcome.AlreadyWorks, path, length, "Already works there, so no copy was needed.")
                : ConversionResult.Fail("This isn't a PDF WorksThere can open.");
        }

        // The author, dates and program are kept beside the pages, so a new PDF with the same pages doesn't have them.
        using var source = PdfFile.Open(path);
        using var clean = PdfFile.Create();
        clean.Add(source);
        return Save(clean, path, recipe, source.HasExtras ? "Bookmarks, and fields to type in, are gone too." : null, cancel,
            source.HasExtras && recipe.Replaces is { } original ? original with { Loss = "it has more than its pages" } : recipe.Replaces);
    });

    /// <summary>Saves each page as a picture. More than one page gets a folder.</summary>
    public static ConversionResult ToPictures(string path, PhotoRecipe recipe, Action<double> progress, CancellationToken cancel) => Try(() =>
    {
        using var pdf = PdfFile.Open(path);
        var scratch = Directory.CreateTempSubdirectory("worksthere-pdf-").FullName;
        try
        {
            string? problem = null;
            var endings = recipe.Endings ?? NameEndings.None;
            var name = endings.StartFrom(path);
            long bytes = 0;
            bool Convert(int page, string pageName, string folder)
            {
                cancel.ThrowIfCancellationRequested();
                var picture = Path.Combine(scratch, pageName + ".bmp");
                using (var image = pdf.Render(page, DotsPerInch(recipe.Quality)))
                    image.Write(picture, MagickFormat.Bmp3);
                var result = PhotoConverter.Convert(picture, recipe with
                {
                    AcceptedAsIs = new HashSet<PhotoFormat>(),
                    Remove = MetadataKinds.All, // The page has none. This leaves out today's date.
                    SaveFolder = folder,
                    Endings = NameEndings.None,
                }, cancel);
                File.Delete(picture);
                bytes += result.OutputBytes;
                problem = result.Outcome == Outcome.Failed ? result.Message : null;
                progress((page + 1.0) / pdf.Pages);
                return problem is null;
            }

            (string? Path, string? Note, bool IsReplaced) saved;
            if (pdf.Pages == 1)
            {
                var extension = PhotoFormats.ExtensionFor(recipe.Format);
                saved = FileSaver.Save(path, new(endings, extension, recipe.SaveFolder, recipe.FallbackFolder, KeepsDate: false), temporary =>
                {
                    if (!Convert(0, name, scratch))
                        return false;
                    File.Move(Path.Combine(scratch, name + extension), temporary, overwrite: true);
                    return true;
                }, cancel);
            }
            else
            {
                var digits = pdf.Pages.ToString().Length;
                saved = FileSaver.SaveFolder(
                    path, new(endings with { Metadata = endings.Metadata + " pages" }, "", recipe.SaveFolder, recipe.FallbackFolder, KeepsDate: false),
                    folder => Enumerable.Range(0, pdf.Pages).All(i => Convert(i, $"{name} page {(i + 1).ToString().PadLeft(digits, '0')}", folder)), cancel);
            }
            if (saved.Path is not { } output)
                return ConversionResult.Fail(problem ?? saved.Note!);
            var pages = pdf.Pages == 1 ? null : $"{pdf.Pages} pictures, one for each page.";
            return new(Outcome.Converted, output, bytes, string.Join(" ", new[] { pages, saved.Note }.OfType<string>()) is { Length: > 0 } note ? note : null);
        }
        finally
        {
            Directory.Delete(scratch, recursive: true);
        }
    });

    /// <summary>Printers use 300. On a screen, 200 already looks sharp when zoomed in.</summary>
    internal static double DotsPerInch(PhotoQuality quality) => quality switch
    {
        PhotoQuality.Highest => 300,
        PhotoQuality.High => 200,
        PhotoQuality.Medium => 150,
        _ => 110,
    };

    public static ConversionResult Save(PdfFile pdf, string firstInput, PhotoRecipe recipe, string? note, CancellationToken cancel, OriginalFile? replaces = null)
    {
        long bytes = 0;
        var saved = FileSaver.Save(
            firstInput,
            new(recipe.Endings ?? NameEndings.None, PdfFormat.Extension, recipe.SaveFolder, recipe.FallbackFolder, KeepsDate: false, Replaces: replaces),
            temporary =>
            {
                pdf.Save(temporary);
                bytes = new FileInfo(temporary).Length;
                return bytes <= (recipe.MaxBytes ?? long.MaxValue);
            },
            cancel);
        return saved.Path is not { } output
            ? ConversionResult.Fail(saved.Note ?? "The PDF can't be made that small. Try a larger size limit.")
            : new(Outcome.Converted, output, bytes, string.Join(" ", new[] { note, saved.Note }.OfType<string>()) is { Length: > 0 } text ? text : null) { ReplacedOriginal = saved.IsReplaced };
    }

    public static ConversionResult Try(Func<ConversionResult> work)
    {
        try
        {
            return work();
        }
        catch (PdfException e)
        {
            return ConversionResult.Fail(e.Message);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException)
        {
            return ConversionResult.Fail("This file is no longer there.");
        }
        catch (UnauthorizedAccessException)
        {
            return ConversionResult.Fail("Windows didn't let WorksThere read this file.");
        }
        catch (PathTooLongException)
        {
            return ConversionResult.Fail("The new file name is too long for Windows. Choose shorter names in Settings.");
        }
        catch (IOException e)
        {
            return ConversionResult.Fail($"The file couldn't be read or saved. {e.Message}");
        }
        catch (Exception e) when (e is MagickException or OutOfMemoryException)
        {
            return ConversionResult.Fail("This file needs more memory than this PC has free.");
        }
        catch (DllNotFoundException)
        {
            return ConversionResult.Fail("The part that opens PDFs is missing. Try downloading WorksThere again.");
        }
    }
}

/// <summary>Collects photos and PDFs, and saves them as one PDF.</summary>
internal sealed class PdfMaker(PdfOptions options, long? maxBytes) : IDisposable
{
    private readonly PdfFile _pdf = PdfFile.Create();
    private string? _first;

    /// <summary>The first file in the PDF, which gives it its name.</summary>
    public string? First => _first;

    /// <summary>What is still free for photos. PDFs keep the size they have.</summary>
    private double? _left = maxBytes - 5_000;

    /// <summary>Adds a file. The result has no path, because the file has no place of its own.</summary>
    /// <param name="share">The part of the free space that a photo may use.</param>
    public ConversionResult Add(string path, PhotoRecipe recipe, double share, CancellationToken cancel) => PdfConverter.Try(() =>
    {
        ConversionResult result;
        if (FileKinds.Of(path) == FileKind.Pdf)
        {
            using var source = PdfFile.Open(path);
            _pdf.Add(source);
            result = new(Outcome.Converted, null, new FileInfo(path).Length,
                source.HasExtras ? "Its bookmarks, and fields to type in, are left out." : null);
        }
        else
        {
            result = PdfConverter.AddPhoto(_pdf, path, recipe with { MaxBytes = (long?)(_left * share) }, options.Paper, cancel);
            if (result.Outcome != Outcome.Failed)
                _left -= result.OutputBytes + 1_000;
        }
        if (result.Outcome != Outcome.Failed)
            _first ??= path;
        return result;
    });

    /// <summary>Takes the PDFs that are coming off the free space.</summary>
    public void Reserve(long bytes) => _left -= bytes;

    /// <summary>Returns null when nothing could be added.</summary>
    public ConversionResult? Save(PhotoRecipe recipe, CancellationToken cancel) => _first is null ? null : PdfConverter.Try(() =>
        PdfConverter.Save(_pdf, _first, recipe with { MaxBytes = maxBytes }, _pdf.Pages == 1 ? "1 page." : $"{_pdf.Pages} pages.", cancel));

    public void Dispose() => _pdf.Dispose();
}
