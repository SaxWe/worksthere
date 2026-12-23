namespace WorksThere.Core;

public enum PhotoQuality
{
    High,
    Highest,
    Smaller,
}

public static class PhotoQualities
{
    /// <summary>The JPG and WebP quality number, from 1 to 100.</summary>
    public static uint Number(this PhotoQuality quality) => quality switch
    {
        PhotoQuality.Highest => 98,
        PhotoQuality.Smaller => 80,
        _ => 92,
    };
}
