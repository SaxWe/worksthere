namespace WorksThere.Core;

/// <param name="Folder">Where to save, or null for the original's folder.</param>
/// <param name="Fallback">Where to save when that folder is read-only, or null for Pictures\WorksThere.</param>
/// <param name="KeepsDate">Whether the new file gets the original's date, which keeps files in order.</param>
/// <param name="IsResized">Tells, once the file is written, if its picture has a new width or height. Null means no.</param>
/// <param name="IsFromInternet">Whether the new file gets Windows' internet mark even if the original has none.</param>
/// <param name="Replaces">The original that the new file takes the place of, or null to save a separate file.</param>
internal sealed record SaveOptions(
    NameEndings Endings, string Extension, string? Folder, string? Fallback, bool KeepsDate, Func<bool>? IsResized = null, bool IsFromInternet = false,
    OriginalFile? Replaces = null);

/// <summary>An original that the person wants replaced, as it was just before converting it.</summary>
public sealed record OriginalFile(string Path, long Length, DateTime Changed)
{
    /// <summary>What the new file doesn't have, if that's more than hidden details. Then the original stays.</summary>
    internal string? Loss { get; init; }

    /// <summary>The folder picked for the new file, or null to save it in the original's place.</summary>
    internal string? NewFolder { get; init; }

    /// <summary>Null when the file can't be looked at. Converting it says why.</summary>
    internal static OriginalFile? At(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return new(path, file.Length, file.LastWriteTimeUtc);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Moves the original to the Recycle Bin. Returns null if that worked, or else why it's still there.
    /// </summary>
    internal string? Remove()
    {
        for (var tries = 1; ; tries++)
        {
            if (Problem() is { } problem)
                return problem;
            switch (RecycleBin.Send(Path))
            {
                case RecycleResult.Moved:
                    return null;
                case RecycleResult.NoBin:
                    return "this drive has no Recycle Bin for it";
            }
            // Virus scanners and File Explorer often hold a file for a moment.
            if (tries == 5)
                return "Windows couldn't move it to the Recycle Bin. Another program may be using it";
            Thread.Sleep(200);
        }
    }

    private string? Problem()
    {
        if (Loss is not null)
            return Loss;
        var now = new FileInfo(Path);
        return !now.Exists || now.Length != Length || now.LastWriteTimeUtc != Changed ? "it was changed in the meantime"
            // The file it points to would stay as it was, hidden details included.
            : now.LinkTarget is not null ? "it's a link to another file"
            : now.IsReadOnly ? "it's write-protected"
            : null;
    }

    /// <summary>
    /// True when a file with this ending can stand in for the original. A photo can for a photo, whatever its format.
    /// A song can't for a video, and a PDF or CSV can't for the document that someone still wants to edit.
    /// </summary>
    internal static bool CanBecome(string path, string extension) =>
        HasSameEnding(path, extension)
        || (FileKinds.Of(path) is (FileKind.Photo or FileKind.Video or FileKind.Sound) and var kind && FileKinds.Of("file" + extension) == kind);

    /// <summary>True when the endings mean the same, so the new file can keep the one it had.</summary>
    internal static bool HasSameEnding(string path, string extension)
    {
        static string Usual(string extension) => extension.ToLowerInvariant() switch
        {
            ".jpeg" => ".jpg",
            ".tiff" => ".tif",
            ".htm" => ".html",
            ".markdown" => ".md",
            var other => other,
        };
        return Usual(System.IO.Path.GetExtension(path)) == Usual(extension);
    }
}

/// <summary>Saves new files. Never writes over one, and only moves an original away when <see cref="SaveOptions.Replaces"/> asks for it.</summary>
public static class FileSaver
{
    private const int LongestName = 250; // Windows allows 255. This leaves room for a number.
    private const int WriteProtected = unchecked((int)0x80070013);

    /// <summary>The WorksThere folder inside Pictures.</summary>
    public static string PicturesFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "WorksThere");

    /// <summary>
    /// Lets <paramref name="write"/> fill a temporary file, then gives it its real name. A half-saved
    /// file never looks finished. If it returns false, nothing is kept. The path is null if nothing could be saved, and the note says why.
    /// </summary>
    internal static (string? Path, string? Note, bool IsReplaced) Save(
        string inputPath, SaveOptions options, Func<string, bool> write, CancellationToken cancel) =>
        Save(inputPath, options, isFolder: false, write, cancel);

    /// <summary>The same for a new folder that <paramref name="fill"/> puts files in.</summary>
    internal static (string? Path, string? Note, bool IsReplaced) SaveFolder(
        string inputPath, SaveOptions options, Func<string, bool> fill, CancellationToken cancel) =>
        Save(inputPath, options, isFolder: true, fill, cancel);

    private static (string? Path, string? Note, bool IsReplaced) Save(
        string inputPath, SaveOptions options, bool isFolder, Func<string, bool> write, CancellationToken cancel)
    {
        string Name(bool isResized) => options.Endings.After(resizing: isResized).AddTo(options.Endings.StartFrom(inputPath));
        if (Math.Max(Name(false).Length, Name(true).Length) + options.Extension.Length > LongestName)
            throw new PathTooLongException();

        // Checked before the work starts, because converting a video can take minutes.
        string? note = null;
        var isReplaced = false;
        string temporary;
        var replaces = !isFolder && options.Replaces is { } wanted && OriginalFile.CanBecome(inputPath, options.Extension) ? wanted : null;
        try
        {
            temporary = CreateTemporary((replaces is null or { Loss: not null } ? options.Folder : replaces.NewFolder) ?? Path.GetDirectoryName(Path.GetFullPath(inputPath))!, isFolder);
        }
        catch (Exception e) when (IsReadOnlyFolder(e))
        {
            try
            {
                temporary = CreateTemporary(options.Fallback ?? PicturesFolder, isFolder);
                note = $"It's in Pictures > WorksThere because the {(options.Folder is null ? "original" : "chosen")} folder is locked.";
                replaces = null;
            }
            catch (Exception again) when (IsReadOnlyFolder(again))
            {
                return (null, "Windows didn't allow saving this file. Try the other folder under Save To in Settings.", false);
            }
        }

        try
        {
            if (!write(temporary))
                return (null, null, false);
            // A folder has no ending. It holds the pages of a PDF, the sheets of a spreadsheet, or a text with its pictures.
            if (InternetMark.IsNeededOn(options.Extension) && (options.IsFromInternet || InternetMark.Has(inputPath)))
                InternetMark.Add(temporary);
            if (options.KeepsDate)
                File.SetLastWriteTimeUtc(temporary, File.GetLastWriteTimeUtc(inputPath));
            cancel.ThrowIfCancellationRequested();
            // It has a name of its own first, so there is a finished file at every moment.
            var name = Name(options.IsResized?.Invoke() ?? false);
            var path = GiveName(temporary, name, options.Extension);
            if (replaces?.Remove() is { } problem)
                note = $"The original is still there, because {problem}.";
            else if (replaces is not null)
                (path, isReplaced) = (options.Endings.Name is { } typed
                    ? TakeTypedName(path, typed, replaces, options.Extension) : TakePlace(path, name, replaces, options.Extension), true);
            return (path, note, isReplaced);
        }
        finally
        {
            if (!isFolder)
                File.Delete(temporary);
            else if (Directory.Exists(temporary))
                Directory.Delete(temporary, recursive: true);
        }
    }

    /// <summary>Saves a copy under another name, for a file that needs no converting.</summary>
    internal static ConversionResult Copy(string inputPath, NameEndings name, string? folder, CancellationToken cancel, OriginalFile? replaces = null)
    {
        try
        {
            long bytes = 0;
            var saved = Save(inputPath, new(name, Path.GetExtension(inputPath), folder, null, KeepsDate: true, Replaces: replaces), temporary =>
            {
                using (var from = File.OpenRead(inputPath))
                using (var to = File.Create(temporary))
                    from.CopyToAsync(to, cancel).GetAwaiter().GetResult(); // A large video can still be cancelled.
                bytes = new FileInfo(temporary).Length;
                return true;
            }, cancel);
            return saved.Path is { } output
                ? new(Outcome.Converted, output, bytes, (name.Name is null ? "Already works there, so it was only copied." : "Already works there, so only the name is new.") + (saved.Note is { } note ? " " + note : "")) { ReplacedOriginal = saved.IsReplaced }
                : ConversionResult.Fail(saved.Note!);
        }
        catch (PathTooLongException)
        {
            return ConversionResult.Fail("The new file name is too long for Windows. Type a shorter one.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ConversionResult.Fail($"The file couldn't be copied. {e.Message}");
        }
    }

    private static string CreateTemporary(string folder, bool isFolder)
    {
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $".worksthere-{Guid.NewGuid():N}.tmp");
        if (isFolder)
            Directory.CreateDirectory(path);
        else
            File.Create(path).Dispose();
        return path;
    }

    /// <summary>Gives a finished file the name of the original, which is gone from the folder.</summary>
    private static string TakePlace(string path, string given, OriginalFile original, string extension)
    {
        var name = Path.GetFileNameWithoutExtension(original.Path);
        var ending = extension;
        if (OriginalFile.HasSameEnding(original.Path, extension))
            ending = Path.GetExtension(original.Path);
        else if (given == name)
            return path; // It has the best free name already.
        return Rename(path, name, ending);
    }

    /// <summary>A typed name is right already, unless the original was in its way, as when only capitals change.</summary>
    private static string TakeTypedName(string path, string typed, OriginalFile original, string extension) =>
        Path.GetFileName(original.Path).Equals(typed + extension, StringComparison.OrdinalIgnoreCase)
        && !Path.GetFileName(path).Equals(typed + extension, StringComparison.Ordinal)
            ? Rename(path, typed, extension) : path;

    private static string Rename(string path, string name, string ending)
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                return GiveName(path, name, ending);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (tries == 5)
                    return path; // Only the name is different.
                Thread.Sleep(200);
            }
        }
    }

    /// <summary>Adds a number to the name instead of replacing anything.</summary>
    private static string GiveName(string temporary, string name, string extension)
    {
        var folder = Path.GetDirectoryName(temporary)!;
        for (var number = 1; ; number++)
        {
            var candidate = Path.Combine(folder, number == 1 ? name + extension : $"{name} ({number}){extension}");
            if (candidate == temporary)
                return candidate; // In another folder than the original, the file can have the right name from the start.
            // Windows finds the file itself when only capitals change, and can still rename it.
            if (!candidate.Equals(temporary, StringComparison.OrdinalIgnoreCase) && (File.Exists(candidate) || Directory.Exists(candidate)))
                continue;
            try
            {
                if (Directory.Exists(temporary))
                    Directory.Move(temporary, candidate);
                else
                    File.Move(temporary, candidate, overwrite: false);
                return candidate;
            }
            catch (IOException) when (File.Exists(candidate) || Directory.Exists(candidate))
            {
                // Another program just took this name. Try the next one.
            }
        }
    }

    // Access denied, or a write-protected drive such as a locked memory card.
    private static bool IsReadOnlyFolder(Exception e) =>
        e is UnauthorizedAccessException || e is IOException { HResult: WriteProtected };
}
