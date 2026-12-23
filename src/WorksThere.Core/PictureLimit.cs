namespace WorksThere.Core;

/// <summary>The largest picture allowed, in pixels. Parts that are null have no limit.</summary>
/// <param name="ShortSide">Limits the shorter side, whichever way the picture is turned.</param>
/// <param name="LongSide">Limits the longer side, whichever way the picture is turned.</param>
/// <param name="Sides">Limits the width and height added together.</param>
/// <param name="Pixels">Limits the width times the height.</param>
public sealed record PictureLimit(
    uint? Width = null,
    uint? Height = null,
    uint? ShortSide = null,
    uint? LongSide = null,
    uint? Sides = null,
    ulong? Pixels = null)
{
    /// <summary>Applies both limits.</summary>
    public static PictureLimit? Both(PictureLimit? one, PictureLimit? other) => one is null || other is null ? one ?? other : new(
        Least(one.Width, other.Width), Least(one.Height, other.Height), Least(one.ShortSide, other.ShortSide),
        Least(one.LongSide, other.LongSide), Least(one.Sides, other.Sides), Least(one.Pixels, other.Pixels));

    private static T? Least<T>(T? one, T? other) where T : struct, IComparable<T> =>
        one is null || other is null ? one ?? other : one.Value.CompareTo(other.Value) < 0 ? one : other;

    public bool Allows(uint width, uint height) => Fit(width, height) == (width, height);

    /// <summary>The largest size with the same shape that is allowed. Never larger than the picture.</summary>
    public (uint Width, uint Height) Fit(uint width, uint height)
    {
        double w = width, h = height;
        var scale = 1.0;
        void Limit(double? max, double actual) => scale = max < actual * scale ? max.Value / actual : scale;
        Limit(Width, w);
        Limit(Height, h);
        Limit(ShortSide, Math.Min(w, h));
        Limit(LongSide, Math.Max(w, h));
        Limit(Sides, w + h);
        if (Pixels is { } pixels && w * h * scale * scale > pixels)
            scale = Math.Sqrt(pixels / (w * h));
        if (scale >= 1)
            return (width, height);

        // The tiny addition stops 1440 from becoming 1439 through rounding errors.
        uint Side(double side) => (uint)Math.Max(1, Math.Floor(side * scale + 0.0001));
        return (Side(w), Side(h));
    }
}
