namespace WorksThere.Core;

/// <param name="Folder">Where to save, or null for the original's folder.</param>
/// <param name="Fallback">Where to save when that folder is read-only, or null for Pictures\WorksThere.</param>
/// <param name="KeepsDate">Whether the new file gets the original's date, which keeps files in order.</param>
/// <param name="IsResized">Tells, once the file is written, if its picture has a new width or height. Null means no.</param>
/// <param name="IsFromInternet">Whether the new file gets Windows' internet mark even if the original has none.</param>
internal sealed record SaveOptions(
    NameEndings Endings, string Extension, string? Folder, string? Fallback, bool KeepsDate, Func<bool>? IsResized = null, bool IsFromInternet = false);

/// <summary>Saves new files without ever replacing one.</summary>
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
    internal static (string? Path, string? Note) Save(
        string inputPath, SaveOptions options, Func<string, bool> write, CancellationToken cancel) =>
        Save(inputPath, options, isFolder: false, write, cancel);

    /// <summary>The same for a new folder that <paramref name="fill"/> puts files in.</summary>
    internal static (string? Path, string? Note) SaveFolder(
        string inputPath, SaveOptions options, Func<string, bool> fill, CancellationToken cancel) =>
        Save(inputPath, options, isFolder: true, fill, cancel);

    private static (string? Path, string? Note) Save(
        string inputPath, SaveOptions options, bool isFolder, Func<string, bool> write, CancellationToken cancel)
    {
        string Name(bool isResized) => options.Endings.After(resizing: isResized).AddTo(Path.GetFileNameWithoutExtension(inputPath));
        if (Math.Max(Name(false).Length, Name(true).Length) + options.Extension.Length > LongestName)
            throw new PathTooLongException();

        // Checked before the work starts, because converting a video can take minutes.
        string? note = null;
        string temporary;
        try
        {
            temporary = CreateTemporary(options.Folder ?? Path.GetDirectoryName(Path.GetFullPath(inputPath))!, isFolder);
        }
        catch (Exception e) when (IsReadOnlyFolder(e))
        {
            try
            {
                temporary = CreateTemporary(options.Fallback ?? PicturesFolder, isFolder);
                note = "It's in Pictures > WorksThere because the original folder is locked.";
            }
            catch (Exception again) when (IsReadOnlyFolder(again))
            {
                return (null, "Windows didn't allow saving this file. Try the other folder under Save To in Settings.");
            }
        }

        try
        {
            if (!write(temporary))
                return (null, null);
            // A folder has no ending. It holds the pages of a PDF, the sheets of a spreadsheet, or a text with its pictures.
            if (InternetMark.IsNeededOn(options.Extension) && (options.IsFromInternet || InternetMark.Has(inputPath)))
                InternetMark.Add(temporary);
            if (options.KeepsDate)
                File.SetLastWriteTimeUtc(temporary, File.GetLastWriteTimeUtc(inputPath));
            cancel.ThrowIfCancellationRequested();
            return (GiveName(temporary, Name(options.IsResized?.Invoke() ?? false), options.Extension), note);
        }
        finally
        {
            if (!isFolder)
                File.Delete(temporary);
            else if (Directory.Exists(temporary))
                Directory.Delete(temporary, recursive: true);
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

    /// <summary>Adds a number to the name instead of replacing anything.</summary>
    private static string GiveName(string temporary, string name, string extension)
    {
        var folder = Path.GetDirectoryName(temporary)!;
        for (var number = 1; ; number++)
        {
            var candidate = Path.Combine(folder, number == 1 ? name + extension : $"{name} ({number}){extension}");
            if (File.Exists(candidate) || Directory.Exists(candidate))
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
