using ExcelDataReader.Exceptions;

namespace WorksThere.Core;

/// <param name="Extension">What to make, such as ".pdf", or null to keep the kind of file.</param>
internal sealed record DocumentRecipe(
    string? Extension, long? MaxBytes, MetadataKinds Remove, NameEndings Endings, string? SaveFolder = null, string? FallbackFolder = null,
    OriginalFile? Replaces = null)
{
    /// <summary>Documents name people, places in folders and dates. They have nothing about cameras.</summary>
    public bool RemovesNames => RemovesNamesWith(Remove);

    internal static bool RemovesNamesWith(MetadataKinds remove) => (remove & (MetadataKinds.NamesAndNotes | MetadataKinds.DateTaken)) != 0;
}

/// <summary>A problem that is explained to the person as it is.</summary>
internal sealed class DocumentException(string message) : Exception(message)
{
    /// <summary>A page that helps, or null.</summary>
    public string? Link { get; init; }
}

/// <summary>Converts spreadsheets, text, ebooks and office files. Only changes the original if it should be replaced, and never uses the network.</summary>
internal static class DocumentConverter
{
    public static ConversionResult Convert(string path, DocumentRecipe recipe, CancellationToken cancel)
    {
        try
        {
            return PdfConverter.Try(() => recipe.Extension is { } extension ? Make(path, extension, recipe, cancel) : Keep(path, recipe, cancel));
        }
        catch (DocumentException e)
        {
            return ConversionResult.Fail(e.Message) with { Link = e.Link };
        }
        catch (InvalidPasswordException)
        {
            return ConversionResult.Fail("This spreadsheet has a password. Open it in Excel and save a copy without one.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Damaged files can trip the libraries that read them in many ways.
            return ConversionResult.Fail("This file couldn't be read. It may be damaged or incomplete.") with { Details = e.GetType().Name };
        }
    }

    private static ConversionResult Make(string path, string extension, DocumentRecipe recipe, CancellationToken cancel)
    {
        string? csvNote = null;
        return FileKinds.Of(path) switch
        {
            FileKind.Office when extension == PdfFormat.Extension => MakePdf(path, recipe, cancel),
            FileKind.Office => MakeNewer(path, extension, recipe, cancel),
            FileKind.Sheet when extension == ".csv" && SheetReader.NamesOf(path, cancel) is { Count: > 1 } names =>
                SaveFolder(path, recipe, " sheets", () => $"{names.Count} CSV files, one for each sheet. {csvNote}".TrimEnd(),
                    folder => csvNote = SheetWriter.ToCsvs(path, folder, cancel), cancel),
            FileKind.Sheet when extension == ".csv" => Save(path, extension, recipe, () => csvNote, to => csvNote = SheetWriter.ToCsv(path, 0, to, cancel), cancel),
            FileKind.Sheet when DocumentFormats.NewerKindOf(path) == extension && OfficeApp.CanRead(path) => MakeNewer(path, extension, recipe, cancel),
            FileKind.Sheet => MakeSheet(path, extension, recipe, cancel),
            _ => MakeText(path, extension, recipe, cancel),
        };
    }

    private static ConversionResult MakeSheet(string path, string extension, DocumentRecipe recipe, CancellationToken cancel) =>
        Save(
            path, extension, recipe,
            Path.GetExtension(path).ToLowerInvariant() is ".csv" or ".tsv" ? null : "Only the values are in it, without colors, charts or formulas.",
            to => SheetWriter.ToExcel(path, to, cancel), cancel);

    /// <summary>Has an office app save an older kind of file as the newer one, which keeps its looks and formulas.</summary>
    private static ConversionResult MakeNewer(string path, string extension, DocumentRecipe recipe, CancellationToken cancel)
    {
        using var scratch = new ScratchFolder();
        var newer = Path.Combine(scratch.Path, "newer" + extension);
        try
        {
            OfficeApp.Make(path, newer, cancel);
        }
        catch (DocumentException) when (FileKinds.Of(path) == FileKind.Sheet)
        {
            return MakeSheet(path, extension, recipe, cancel); // This finds the values, or a clearer reason.
        }
        catch (DocumentException e) when (e.Link is not null)
        {
            throw new DocumentException(e.Message.Replace("This needs", "Removing the metadata of this older kind of file needs")) { Link = e.Link };
        }
        string? note = null;
        return Save(path, extension, recipe, () => note, to =>
        {
            if (recipe.RemovesNames)
                note = DocumentCleaner.Clean(newer, to, cancel);
            else
                File.Copy(newer, to, overwrite: true);
        }, cancel);
    }

    private static ConversionResult MakeText(string path, string extension, DocumentRecipe recipe, CancellationToken cancel)
    {
        using var text = TextReaders.Read(path, cancel);
        if (recipe.RemovesNames)
            (text.Author, text.RemovesDate) = (null, true);
        if (extension == ".md" && text.HasPictures)
            return SaveFolder(path, recipe, "", () => "The pictures are beside the text.", folder =>
                TextWriters.ToMarkdown(text, Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + ".md"), Path.Combine(folder, "pictures")), cancel);
        return Save(path, extension, recipe, extension == ".txt" && text.HasPictures ? "Plain text can't have pictures." : null, to =>
        {
            switch (extension)
            {
                case ".md": TextWriters.ToMarkdown(text, to, null); break;
                case ".epub": EpubWriter.Write(text, to); break;
                case ".txt": TextWriters.ToPlainText(text, to); break;
                default: TextWriters.ToHtml(text, to); break;
            }
        }, cancel);
    }

    private static ConversionResult MakePdf(string path, DocumentRecipe recipe, CancellationToken cancel)
    {
        using var scratch = new ScratchFolder();
        var pdf = Path.Combine(scratch.Path, "document.pdf");
        OfficeApp.Make(path, pdf, cancel);
        string? note = null;
        return Save(path, PdfFormat.Extension, recipe, () => note, to =>
        {
            if (!recipe.RemovesNames)
            {
                File.Copy(pdf, to, overwrite: true);
                return;
            }
            // The author, dates and program are kept beside the pages, so a new PDF with the same pages doesn't have them.
            using var source = PdfFile.Open(pdf);
            using var clean = PdfFile.Create();
            clean.Add(source);
            clean.Save(to);
            note = source.HasExtras ? "Bookmarks are gone too." : null;
        }, cancel);
    }

    private static ConversionResult Keep(string path, DocumentRecipe recipe, CancellationToken cancel)
    {
        var length = new FileInfo(path).Length;
        if (length > recipe.MaxBytes)
            return ConversionResult.Fail("This file is over the size limit, and WorksThere can't make this kind smaller.");
        if (!recipe.RemovesNames || !DocumentCleaner.CanHaveDetails(path))
            return new(Outcome.AlreadyWorks, path, length, "Already works there, so no copy was needed.");
        string? note = null;
        return Save(path, Path.GetExtension(path), recipe, () => note, to => note = DocumentCleaner.Clean(path, to, cancel), cancel);
    }

    private static ConversionResult Save(string path, string extension, DocumentRecipe recipe, string? note, Action<string> write, CancellationToken cancel) =>
        Save(path, extension, recipe, () => note, write, cancel);

    private static ConversionResult Save(
        string path, string extension, DocumentRecipe recipe, Func<string?> note, Action<string> write, CancellationToken cancel)
    {
        long bytes = 0;
        var saved = FileSaver.Save(path, Place(recipe, extension), temporary =>
        {
            write(temporary);
            bytes = new FileInfo(temporary).Length;
            return bytes <= (recipe.MaxBytes ?? long.MaxValue);
        }, cancel);
        return Finish(saved, bytes, note());
    }

    private static ConversionResult SaveFolder(
        string path, DocumentRecipe recipe, string ending, Func<string?> note, Action<string> fill, CancellationToken cancel)
    {
        long bytes = 0;
        var named = recipe with { Endings = recipe.Endings with { Metadata = recipe.Endings.Metadata + ending } };
        var saved = FileSaver.SaveFolder(path, Place(named, ""), folder =>
        {
            fill(folder);
            bytes = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            return bytes <= (recipe.MaxBytes ?? long.MaxValue);
        }, cancel);
        return Finish(saved, bytes, note());
    }

    private static SaveOptions Place(DocumentRecipe recipe, string extension) =>
        new(recipe.Endings, extension, recipe.SaveFolder, recipe.FallbackFolder, KeepsDate: false, Replaces: recipe.Replaces);

    private static ConversionResult Finish((string? Path, string? Note, bool IsReplaced) saved, long bytes, string? note) => saved.Path is { } output
        ? new(Outcome.Converted, output, bytes, string.Join(" ", new[] { note, saved.Note }.OfType<string>()) is { Length: > 0 } text ? text : null) { ReplacedOriginal = saved.IsReplaced }
        : ConversionResult.Fail(saved.Note ?? "The new file is over the size limit, and WorksThere can't make this kind smaller.");
}

/// <summary>A folder for unfinished work that is gone afterwards.</summary>
internal sealed class ScratchFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("worksthere-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Another program can hold a file a little longer. Windows clears this folder in time.
        }
    }
}
