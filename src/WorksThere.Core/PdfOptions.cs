namespace WorksThere.Core;

/// <summary>How large the pages are that photos go on.</summary>
public enum PaperSize
{
    /// <summary>Exactly the photo, without edges.</summary>
    FitPhoto,
    Letter,
    A4,
}

/// <summary>Turns photos into PDFs.</summary>
/// <param name="Combine">Whether all photos and PDFs go into one PDF, in the order of the list.</param>
public sealed record PdfOptions(PaperSize Paper = PaperSize.FitPhoto, bool Combine = false);

/// <summary>A page and the place of the picture on it, in points. There are 72 in an inch.</summary>
internal sealed record PdfPage(double Width, double Height, double Left, double Top, double PictureWidth, double PictureHeight)
{
    private const double Margin = 36;
    private const double LongSide = 11 * PdfFile.PointsPerInch;

    public static PdfPage For(uint width, uint height, PaperSize paper)
    {
        if (paper == PaperSize.FitPhoto)
        {
            var size = LongSide / Math.Max(width, height);
            return new(width * size, height * size, 0, 0, width * size, height * size);
        }
        var (across, down) = paper == PaperSize.Letter ? (612.0, 792.0) : (595.28, 841.89);
        if (width > height)
            (across, down) = (down, across);
        var scale = Math.Min((across - 2 * Margin) / width, (down - 2 * Margin) / height);
        var (w, h) = (width * scale, height * scale);
        return new(across, down, (across - w) / 2, (down - h) / 2, w, h);
    }
}

public static class PdfFormat
{
    public const string Extension = ".pdf";

    public static bool HasPdfExtension(string path) => Path.GetExtension(path).Equals(Extension, StringComparison.OrdinalIgnoreCase);
}
