using System.IO.Compression;
using ImageMagick;

namespace WorksThere.Core;

/// <summary>What is really in a file. Reading it fails if the file doesn't work, so tests use it to check new ones.</summary>
/// <param name="Seconds">How long a video or sound is.</param>
/// <param name="Parts">Pages of a PDF, rows of a spreadsheet, or files in a zip.</param>
public sealed record FileFacts(
    uint Width = 0, uint Height = 0, double Seconds = 0, string? VideoCodec = null, string? AudioCodec = null,
    double FramesPerSecond = 0, int Parts = 0, bool HasDetails = false)
{
    /// <summary>Whether this PC has an app that can turn Word and PowerPoint files into PDFs.</summary>
    public static bool CanReadOfficeFiles() => OfficeApp.CanRead(".docx") && OfficeApp.CanRead(".pptx");

    public static FileFacts Read(string path, CancellationToken cancel = default)
    {
        if (Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(path);
            foreach (var entry in zip.Entries)
            {
                using var file = entry.Open();
                file.CopyTo(Stream.Null); // Checks every checksum.
            }
            return new(Parts: zip.Entries.Count);
        }

        switch (FileKinds.Of(path))
        {
            case FileKind.Photo:
                using (var photo = new MagickImage(path))
                    return new(photo.Width, photo.Height, HasDetails: Metadata.Has(photo, MetadataKinds.All));
            case FileKind.Video or FileKind.Sound:
                var info = VideoTool.Read(path, cancel) ?? throw new InvalidDataException("It has no video or sound.");
                return new(info.Width, info.Height, info.Duration.TotalSeconds, info.VideoCodec, info.AudioCodec, info.FramesPerSecond,
                    HasDetails: info.Tags.Keys.Any(t => t is "title" or "artist" or "album" or "location" or "creation_time"));
            case FileKind.Pdf:
                using (var pdf = PdfFile.Open(path))
                using (pdf.Render(0, 36))
                    return new(Parts: pdf.Pages);
            case FileKind.Sheet:
                using (var sheet = SheetReader.Open(path, cancel))
                    return new(Parts: SheetReader.Rows(sheet, cancel).Count());
            default:
                return new FileInfo(path).Length > 0 ? new() : throw new InvalidDataException("The file is empty.");
        }
    }
}
