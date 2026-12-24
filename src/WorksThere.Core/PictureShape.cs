namespace WorksThere.Core;

/// <summary>What to do with a photo or video that has another shape.</summary>
public enum ShapeFix
{
    LeaveAsIs,
    Crop,
    AddBorders,
}

public enum BorderColor
{
    White,
    Black,
}

/// <summary>Which part a crop keeps.</summary>
/// <param name="CenterX">The middle of the part, from 0 to 1 across the picture.</param>
/// <param name="CenterY">The middle of the part, from 0 to 1 down the picture.</param>
/// <param name="Scale">Its size compared with the largest part that has the right shape.</param>
public sealed record CropPlace(double CenterX = 0.5, double CenterY = 0.5, double Scale = 1);

/// <summary>The shapes that are wanted, as width divided by height.</summary>
/// <param name="PhotosOnly">True when videos can have any shape.</param>
public sealed record PictureShape(double Tallest, double Widest, bool PhotosOnly = false)
{
    public static PictureShape Exactly(double width, double height) => new(width / height, width / height);

    // Allows for a pixel or two, because sides are whole numbers.
    private const double Tolerance = 0.005;

    public bool Shows(uint width, uint height)
    {
        var shape = (double)width / height;
        return shape >= Tallest * (1 - Tolerance) && shape <= Widest * (1 + Tolerance);
    }

    /// <summary>The part of a picture to keep. It never reaches past the edges.</summary>
    public (double X, double Y, double Width, double Height) CropArea(double width, double height, CropPlace? place)
    {
        place ??= new();
        var shape = Math.Clamp(width / height, Tallest, Widest);
        var (w, h) = width / height < shape ? (width, width / shape) : (height * shape, height);
        (w, h) = (w * place.Scale, h * place.Scale);
        return (Math.Clamp(width * place.CenterX - w / 2, 0, width - w), Math.Clamp(height * place.CenterY - h / 2, 0, height - h), w, h);
    }

    /// <summary>The same in whole pixels.</summary>
    internal (uint X, uint Y, uint Width, uint Height) CropPixels(uint width, uint height, CropPlace? place)
    {
        var (x, y, w, h) = CropArea(width, height, place);
        var (wide, high) = (Math.Clamp((uint)Math.Round(w), 1, width), Math.Clamp((uint)Math.Round(h), 1, height));
        return (Math.Min((uint)Math.Round(x), width - wide), Math.Min((uint)Math.Round(y), height - high), wide, high);
    }

    /// <summary>The smallest frame that holds the whole photo and shows in full.</summary>
    public (uint Width, uint Height) Frame(uint width, uint height) => Shows(width, height) ? (width, height)
        : (double)width / height < Tallest ? ((uint)Math.Round(height * Tallest), height)
        : (width, (uint)Math.Round(width / Widest));

    public (uint Width, uint Height) Apply(ShapeFix fix, uint width, uint height, CropPlace? place = null) => fix switch
    {
        ShapeFix.Crop when !Shows(width, height) => CropPixels(width, height, place) is var part ? (part.Width, part.Height) : default,
        ShapeFix.AddBorders => Frame(width, height),
        _ => (width, height),
    };
}
