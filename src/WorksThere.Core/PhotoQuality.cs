namespace WorksThere.Core;

public enum PhotoQuality
{
    Low,
    Medium,
    High,
    Highest,
}

public static class PhotoQualities
{
    /// <summary>The JPG and WebP quality number, from 1 to 100.</summary>
    public static uint Number(this PhotoQuality quality) => quality switch
    {
        PhotoQuality.Highest => 98,
        PhotoQuality.Medium => 80,
        PhotoQuality.Low => 65,
        _ => 92,
    };
}
