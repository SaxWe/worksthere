using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace WorksThere.Core;

/// <summary>Works out why a video can't be opened, in plain words and in details to send to whoever makes WorksThere.</summary>
internal static partial class VideoProblem
{
    // How a MOV or MP4 can begin.
    private static readonly string[] Starts = ["ftyp", "wide", "mdat", "moov", "free", "skip"];

    public static ConversionResult Explain(string path, string text, int exitCode)
    {
        var length = new FileInfo(path).Length;
        var start = new byte[Math.Min(length, 32)];
        try
        {
            using var file = File.OpenRead(path);
            file.ReadExactly(start);
            if (length > 0)
            {
                // Some files have a name and a size, but their content never arrived.
                file.Position = length - 1;
                file.ReadExactly(new byte[1]);
            }
        }
        catch (IOException)
        {
            return Fail("Windows couldn't read all of this file. If it's in iCloud, OneDrive or on a phone, copy it to this PC first.");
        }

        var isMovie = start.Length >= 8 && Starts.Contains(Encoding.ASCII.GetString(start, 4, 4));
        if (length == 0)
            return Fail("This file is empty. Copy it again from where it came from.");
        if (start.All(b => b == 0))
            return Fail("This file has a size but no content, so the copy didn't finish. Copy it again from where it came from.");
        if (isMovie && text.Contains("moov atom not found"))
            return Fail("Part of this video is missing, so the copy probably didn't finish. Copy it again from where it came from.");
        if (text.Contains("Permission denied"))
            return Fail("Windows didn't let WorksThere read this video.");
        if (Protected().IsMatch(text))
            return Fail("This video is copy protected, so it can't be converted.");
        var isSound = SoundFormats.HasSoundExtension(path);
        if (isSound && text.Contains("Input #0") && !text.Contains(": Audio: "))
            return Fail("There is no sound in this file.");
        if (!isSound && text.Contains("Input #0") && !text.Contains(": Video: ") && text.Contains(": Audio: "))
            return Fail("This file has sound but no picture.");
        if (isSound)
            return Fail(isMovie || text.Contains(": Audio: ") ? "WorksThere doesn't understand this sound file." : "This isn't a sound file WorksThere can open.");
        return Fail(isMovie || text.Contains(": Video: ")
            ? "WorksThere doesn't understand this video."
            : "This isn't a video WorksThere can open.");

        ConversionResult Fail(string message) => ConversionResult.Fail(message, Details(path, text, exitCode));
    }

    /// <summary>Facts about the file, without its name, its folder or its hidden details, such as where it was filmed.</summary>
    public static string Details(string path, string text, int exitCode)
    {
        var details = new StringBuilder();
        try
        {
            var file = new FileInfo(path);
            details.AppendLine($"File: {file.Extension}, {file.Length} bytes, {file.Attributes}");
            details.AppendLine($"Parts: {Parts(path)}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            details.AppendLine($"The file couldn't be read: {e.GetType().Name} {e.HResult:X8}");
        }
        details.AppendLine($"FFmpeg stopped with {exitCode} and said:");
        // Only the lines about how the file is made. The rest can say who filmed it, and where.
        var lines = text.Split('\n').Select(l => l.TrimEnd())
            .Where(l => Technical().IsMatch(l))
            .Select(l => l.Replace(Path.GetFullPath(path), "the file").Replace(Path.GetFileName(path), "the file"));
        foreach (var line in lines.Take(60))
            details.AppendLine(line.Length > 400 ? line[..400] : line);
        return details.ToString().TrimEnd();
    }

    /// <summary>The first parts of a MOV or MP4 with their sizes, which shows if its end is missing.</summary>
    private static string Parts(string path)
    {
        using var file = File.OpenRead(path);
        var names = new List<string>();
        var head = new byte[16];
        long position = 0;
        while (position < file.Length && names.Count < 12)
        {
            file.Position = position;
            var read = file.ReadAtLeast(head, 16, throwOnEndOfStream: false);
            if (read < 8)
                break;
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            if (size == 1 && read == 16)
                size = BinaryPrimitives.ReadInt64BigEndian(head.AsSpan(8));
            else if (size == 0)
                size = file.Length - position;
            if (size < 8 || !head.AsSpan(4, 4).ToArray().All(b => b is >= 0x20 and < 0x7F))
            {
                names.Add("starts with " + System.Convert.ToHexString(head, 0, read));
                break;
            }
            names.Add($"{Encoding.ASCII.GetString(head, 4, 4)} {size}");
            if (size > file.Length - position)
            {
                names.Add($"{size - (file.Length - position)} bytes missing");
                break;
            }
            position += size;
        }
        return names.Count == 0 ? "none" : string.Join(", ", names);
    }

    [GeneratedRegex(@"\((?:drmi|drms|encv|enca) /")]
    private static partial Regex Protected();

    [GeneratedRegex(@"^(?:Input #|Output #|  Duration:| +Stream |\[|Error|Conversion|Unknown|Unsupported|Invalid|Could not)")]
    private static partial Regex Technical();
}
