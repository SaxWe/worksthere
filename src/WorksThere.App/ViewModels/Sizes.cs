using System.Globalization;

namespace WorksThere.App.ViewModels;

public static class Sizes
{
    public const long Smallest = 1_000;
    public const long Largest = 1_000_000_000;

    public const uint LongestSide = 50_000;

    public static string Describe(long bytes) => bytes >= 1_000_000_000
        ? (bytes / 1_000_000_000.0).ToString("0.##", CultureInfo.CurrentCulture) + " GB"
        : bytes >= 1_000_000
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

    /// <summary>Reads a typed time such as "5", "1:30" or "1:02:03.5".</summary>
    public static TimeSpan? ParseTime(string? text)
    {
        var parts = (text ?? "").Trim().Replace(',', '.').Split(':');
        if (parts.Length > 3)
            return null;
        double seconds = 0;
        for (var i = 0; i < parts.Length; i++)
        {
            var style = i == parts.Length - 1 ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
            if (!double.TryParse(parts[i], style, CultureInfo.InvariantCulture, out var number) || (i > 0 && number >= 60))
                return null;
            seconds = seconds * 60 + number;
        }
        return seconds < 1_000_000 ? TimeSpan.FromSeconds(seconds) : null;
    }

    public static string DescribeTime(TimeSpan time, bool tenths = false)
    {
        if (tenths)
            time = TimeSpan.FromSeconds(Math.Round(time.TotalSeconds, 1));
        var part = tenths && time.Milliseconds > 0 ? $".{time.Milliseconds / 100}" : "";
        return (time.TotalHours >= 1
            ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}"
            : $"{time.Minutes}:{time.Seconds:00}") + part;
    }

    public static bool IsRatioPart(double number) => number is >= 0.1 and <= 10_000;

    /// <summary>Reads one side of an aspect ratio such as "3" or "2.35".</summary>
    public static double? ParseRatioPart(string? text) =>
        double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            && IsRatioPart(number) ? number : null;

    public static bool IsMegabits(double number) => number is >= 0.1 and <= 500;

    /// <summary>Reads a typed video bitrate in megabits per second.</summary>
    public static double? ParseMegabits(string? text) =>
        double.TryParse((text ?? "").Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            && IsMegabits(number) ? number : null;

    /// <summary>Reads a typed width or height in pixels.</summary>
    public static uint? ParsePixels(string? text) =>
        uint.TryParse((text ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var pixels)
            && pixels is >= 1 and <= LongestSide ? pixels : null;
}
