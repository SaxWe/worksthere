namespace WorksThere.Core;

public enum NameStyle
{
    /// <summary>photo_discord_nometa.jpg</summary>
    Full,

    /// <summary>photo_di_nm.jpg</summary>
    Short,

    /// <summary>photo.jpg</summary>
    Original,
}

/// <summary>What gets added to a new file's name, to say what was done to it.</summary>
public sealed record NameEndings(string Place, string Metadata)
{
    /// <summary>Replaces <see cref="Place"/> when the picture's width or height changed, or null if that makes no difference.</summary>
    public string? PlaceWhenResized { get; init; }

    /// <summary>Takes the place of the original's name when the person typed one.</summary>
    public string? Name { get; init; }

    public static NameEndings None { get; } = new("", "");

    /// <summary>A name the person typed, which gets no endings.</summary>
    public static NameEndings Exactly(string name) => None with { Name = name };

    /// <summary>What the new file is called before any endings.</summary>
    internal string StartFrom(string path) => Name ?? Path.GetFileNameWithoutExtension(path);

    public static NameEndings For(Destination destination, MetadataKinds removed, NameStyle style)
    {
        if (style == NameStyle.Original)
            return None;

        var (metadata, shortMetadata) = removed switch
        {
            MetadataKinds.None => ("", ""),
            MetadataKinds.All => ("_nometa", "_nm"),
            _ => ("_lessmeta", "_lm"), // Some details are still there, so the name must not say otherwise.
        };
        var isShort = style == NameStyle.Short;
        return new(isShort ? destination.ShortEnding : destination.Ending, isShort ? shortMetadata : metadata)
        {
            // Places have their own ending. Elsewhere it says what happened to the file.
            PlaceWhenResized = destination.Kind is not (DestinationKind.Everywhere or DestinationKind.FormatResize) ? null : isShort ? "_rs" : "_resized",
        };
    }

    internal NameEndings After(bool resizing) => resizing && PlaceWhenResized is { } place ? this with { Place = place } : this;

    /// <summary>Adds the endings, without repeating one the photo has from an earlier conversion.</summary>
    public string AddTo(string name)
    {
        if (name.EndsWith(Place + Metadata, StringComparison.OrdinalIgnoreCase))
            return name;
        return name.EndsWith(Place, StringComparison.OrdinalIgnoreCase) ? name + Metadata : name + Place + Metadata;
    }
}
