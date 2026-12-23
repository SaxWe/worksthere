using System.Globalization;

namespace WorksThere.App.ViewModels;

public static class Sizes
{
    public const long Smallest = 1_000;
    public const long Largest = 1_000_000_000;

    public const uint LongestSide = 50_000;

    public static string Describe(long bytes) => bytes >= 1_000_000
        ? (bytes / 1_000_000.0).ToString("0.#", CultureInfo.CurrentCulture) + " MB"
        : Math.Max(1, bytes / 1000).ToString(CultureInfo.CurrentCulture) + " KB";

    /// <summary>Reads a typed size. Accepts both "1.5" and "1,5", whatever the PC's region.</summary>
    public static long? Parse(string? text, string unit)
    {
        var number = (text ?? "").Trim().Replace(',', '.');
        if (!double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
            return null;
        var bytes = value * (unit == "KB" ? 1_000 : 1_000_000);
        return bytes is >= Smallest and <= Largest ? (long)bytes : null;
    }

    /// <summary>Reads a typed width or height in pixels.</summary>
    public static uint? ParsePixels(string? text) =>
        uint.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var pixels)
            && pixels is >= 1 and <= LongestSide ? pixels : null;
}
