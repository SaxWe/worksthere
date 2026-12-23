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

    /// <summary>The largest part of the photo that shows in full.</summary>
    public (uint Width, uint Height) Crop(uint width, uint height) => Shows(width, height) ? (width, height)
        : (double)width / height < Tallest ? (width, Math.Max(1, (uint)Math.Round(width / Tallest)))
        : (Math.Max(1, (uint)Math.Round(height * Widest)), height);

    /// <summary>The smallest frame that holds the whole photo and shows in full.</summary>
    public (uint Width, uint Height) Frame(uint width, uint height) => Shows(width, height) ? (width, height)
        : (double)width / height < Tallest ? ((uint)Math.Round(height * Tallest), height)
        : (width, (uint)Math.Round(width / Widest));

    public (uint Width, uint Height) Apply(ShapeFix fix, uint width, uint height) => fix switch
    {
        ShapeFix.Crop => Crop(width, height),
        ShapeFix.AddBorders => Frame(width, height),
        _ => (width, height),
    };
}
