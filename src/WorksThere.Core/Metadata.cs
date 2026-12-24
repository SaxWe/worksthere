using ImageMagick;

namespace WorksThere.Core;

/// <summary>Kinds of hidden details a photo can carry.</summary>
[Flags]
public enum MetadataKinds
{
    None = 0,
    Location = 1,
    DateTaken = 2,
    Camera = 4,
    NamesAndNotes = 8,
    All = Location | DateTaken | Camera | NamesAndNotes,
}

/// <summary>
/// Removes hidden details. When unsure what a detail is, it goes: leaving something
/// private behind is worse than losing something harmless.
/// </summary>
public static class Metadata
{
    // Needed to show the photo properly. These say nothing about the person.
    private static readonly HashSet<string> Structural =
    [
        "Orientation", "ColorSpace", "ComponentsConfiguration", "ExifVersion", "FlashpixVersion",
        "XResolution", "YResolution", "ResolutionUnit", "YCbCrPositioning", "YCbCrSubsampling",
        "YCbCrCoefficients", "PixelXDimension", "PixelYDimension", "ReferenceBlackWhite",
        "PrimaryChromaticities", "WhitePoint", "SubIFDOffset", "GPSIFDOffset",
    ];

    private static readonly HashSet<string> Dates =
    [
        "DateTime", "DateTimeOriginal", "DateTimeDigitized", "OffsetTime", "OffsetTimeOriginal",
        "OffsetTimeDigitized", "SubsecTime", "SubsecTimeOriginal", "SubsecTimeDigitized",
        "TimeZoneOffset", "GPSDateStamp", "GPSTimestamp", "FaxRecvTime", "MDPrepDate", "MDPrepTime",
    ];

    private static readonly HashSet<string> NamesAndNotes =
    [
        "Artist", "Copyright", "ImageDescription", "UserComment", "OwnerName", "DocumentName", "PageName",
        "XPAuthor", "XPComment", "XPKeywords", "XPSubject", "XPTitle", "ImageUniqueID", "ImageID",
        "ImageHistory", "RelatedSoundFile", "SecurityClassification", "Rating", "RatingPercent",
    ];

    // Notes ImageMagick makes about the file itself, not details from the photo.
    private static readonly string[] TechnicalNotes = ["jpeg:", "png:", "webp:", "heic:", "bmp:", "icc:", "date:"];

    public static void Remove(MagickImage image, MetadataKinds kinds)
    {
        // ImageMagick keeps a second copy of the EXIF details, and PNG files would include it.
        // Its "date:" notes only say when the conversion ran.
        foreach (var name in image.AttributeNames.Where(n => n.StartsWith("exif:") || n.StartsWith("date:")).ToList())
            image.RemoveAttribute(name);

        if (kinds == MetadataKinds.None)
            return;

        foreach (var name in image.AttributeNames.Where(IsDetail).ToList())
            image.RemoveAttribute(name);

        // XMP, IPTC and the rest can repeat any detail, so they go whichever kind was chosen.
        foreach (var name in image.ProfileNames.Where(n => !IsColorProfile(n) && n != "exif").ToList())
            image.RemoveProfile(name);

        if (kinds == MetadataKinds.All)
        {
            image.RemoveProfile("exif");
        }
        else if (image.GetExifProfile() is { } exif)
        {
            foreach (var tag in exif.Values.Select(v => v.Tag).Where(t => Covers(kinds, t)).ToList())
                exif.RemoveValue(tag);
            image.SetProfile(exif);
        }
    }

    /// <summary>Whether <see cref="Remove"/> would have something to remove.</summary>
    public static bool Has(MagickImage image, MetadataKinds kinds) =>
        kinds != MetadataKinds.None
        && (image.ProfileNames.Any(n => !IsColorProfile(n) && n != "exif")
            || image.AttributeNames.Any(IsDetail)
            || image.GetExifProfile()?.Values.Any(v => Covers(kinds, v.Tag)) == true);

    /// <summary>The kinds of details found in a photo, for showing to a person.</summary>
    public static MetadataKinds Find(MagickImage image)
    {
        var found = MetadataKinds.None;
        foreach (var tag in image.GetExifProfile()?.Values.Select(v => v.Tag.ToString()) ?? [])
        {
            if (!Structural.Contains(tag))
                found |= tag == "MakerNote" ? MetadataKinds.Camera : KindOf(tag);
        }
        if (image.ProfileNames.Any(n => !IsColorProfile(n) && n != "exif") || image.AttributeNames.Any(IsDetail))
            found |= MetadataKinds.NamesAndNotes;
        return found;
    }

    private static bool IsColorProfile(string name) => name is "icc" or "icm";

    private static bool IsDetail(string attribute) =>
        !attribute.StartsWith("exif:") && !TechnicalNotes.Any(attribute.StartsWith);

    private static bool Covers(MetadataKinds kinds, ExifTag tag)
    {
        var name = tag.ToString();
        if (Structural.Contains(name))
            return false;
        // The camera maker's private notes can hold anything.
        return name == "MakerNote" || (kinds & KindOf(name)) != 0;
    }

    private static MetadataKinds KindOf(string name)
    {
        var kind = MetadataKinds.None;
        if (name.StartsWith("GPS", StringComparison.Ordinal))
            kind |= MetadataKinds.Location;
        if (Dates.Contains(name))
            kind |= MetadataKinds.DateTaken;
        if (NamesAndNotes.Contains(name) || name == "XMP")
            kind |= MetadataKinds.NamesAndNotes;
        return kind == MetadataKinds.None ? MetadataKinds.Camera : kind;
    }
}
