using System.IO.Compression;

namespace WorksThere.Core;

/// <summary>Collects converted files in a temporary folder and puts them in one zip.</summary>
internal sealed class Zipper : IDisposable
{
    private readonly List<string> _files = [];

    /// <summary>Where the converted files wait. It's gone once the zip is made.</summary>
    public string Folder { get; } = Directory.CreateTempSubdirectory("worksthere-zip-").FullName;

    /// <summary>What a zip adds to its files: each name is stored twice, with some details.</summary>
    public static long Overhead(IEnumerable<string> paths) => 100 + paths.Sum(p => 250 + 8L * Path.GetFileName(p).Length);

    public void Add(string path) => _files.Add(path);

    /// <summary>Saves the zip where the first file would have gone, or returns null when there is nothing to zip.</summary>
    public ConversionResult? Save(string firstInput, NameEndings endings, string? folder, CancellationToken cancel)
    {
        if (_files.Count == 0)
            return null;
        var more = _files.Count == 1 ? "" : $" and {_files.Count - 1} more";
        long bytes = 0;
        try
        {
            var saved = FileSaver.Save(
                firstInput,
                new(endings with { Metadata = endings.Metadata + more }, ".zip", folder, null, KeepsDate: false, IsFromInternet: _files.Any(InternetMark.Has)),
                temporary =>
                {
                    File.Delete(temporary);
                    using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
                    {
                        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        foreach (var file in _files)
                        {
                            cancel.ThrowIfCancellationRequested();
                            zip.CreateEntryFromFile(file, FreeName(file, used));
                        }
                    }
                    bytes = new FileInfo(temporary).Length;
                    return true;
                },
                cancel);
            return saved.Path is null
                ? ConversionResult.Fail(saved.Note!)
                : new(Outcome.Converted, saved.Path, bytes, saved.Note);
        }
        catch (PathTooLongException)
        {
            return ConversionResult.Fail("The zip's name is too long for Windows. Choose shorter names in Settings.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ConversionResult.Fail($"The zip couldn't be saved. {e.Message}");
        }
    }

    private static string FreeName(string path, HashSet<string> used)
    {
        var (name, extension) = (Path.GetFileNameWithoutExtension(path), Path.GetExtension(path));
        var free = name + extension;
        for (var number = 2; !used.Add(free); number++)
            free = $"{name} ({number}){extension}";
        return free;
    }

    public void Dispose() => Directory.Delete(Folder, recursive: true);
}
