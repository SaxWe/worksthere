namespace WorksThere.Core;

/// <summary>What to do with a photo that a site would cut off.</summary>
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

/// <summary>The shapes a site shows in full, as width divided by height.</summary>
public sealed record PhotoShape(double Tallest, double Widest)
{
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
