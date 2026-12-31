namespace WorksThere.Core;

/// <summary>How far the person turned a photo or video, clockwise from how it looks now.</summary>
public enum Turn
{
    None,
    Right,
    UpsideDown,
    Left,
}

public static class Turns
{
    /// <summary>One more quarter turn.</summary>
    public static Turn ToTheRight(this Turn turn) => (Turn)(((int)turn + 1) % 4);
    public static Turn ToTheLeft(this Turn turn) => (Turn)(((int)turn + 3) % 4);

    public static int Degrees(this Turn turn) => (int)turn * 90;

    /// <summary>The size after turning.</summary>
    internal static (uint Width, uint Height) Apply(this Turn turn, uint width, uint height) =>
        turn is Turn.Right or Turn.Left ? (height, width) : (width, height);

    /// <summary>An FFmpeg filter that ends with a comma, or nothing.</summary>
    internal static string Filter(this Turn turn) => turn switch
    {
        Turn.Right => "transpose=clock,",
        Turn.UpsideDown => "hflip,vflip,",
        Turn.Left => "transpose=cclock,",
        _ => "",
    };
}
