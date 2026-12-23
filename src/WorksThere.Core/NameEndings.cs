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
    public static NameEndings None { get; } = new("", "");

    public static NameEndings For(DestinationKind destination, MetadataKinds removed, NameStyle style)
    {
        if (style == NameStyle.Original)
            return None;

        var (place, shortPlace) = destination switch
        {
            DestinationKind.Discord => ("_discord", "_di"),
            DestinationKind.Email => ("_email", "_em"),
            DestinationKind.Form => ("_form", "_fo"),
            _ => ("", ""),
        };
        var (metadata, shortMetadata) = removed switch
        {
            MetadataKinds.None => ("", ""),
            MetadataKinds.All => ("_nometa", "_nm"),
            _ => ("_lessmeta", "_lm"), // Some details are still there, so the name must not say otherwise.
        };
        return style == NameStyle.Short ? new(shortPlace, shortMetadata) : new(place, metadata);
    }

    /// <summary>Adds the endings, without repeating one the photo has from an earlier conversion.</summary>
    public string AddTo(string name)
    {
        if (name.EndsWith(Place + Metadata, StringComparison.OrdinalIgnoreCase))
            return name;
        return name.EndsWith(Place, StringComparison.OrdinalIgnoreCase) ? name + Metadata : name + Place + Metadata;
    }
}
