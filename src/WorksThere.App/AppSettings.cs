using System.Text.Json;
using System.Text.Json.Serialization;
using WorksThere.App.Theme;
using WorksThere.App.ViewModels;
using WorksThere.Core;

namespace WorksThere.App;

/// <summary>Choices the app remembers, kept in a small file on this PC.</summary>
public sealed class AppSettings
{
    private string? _path;

    public NameStyle NameStyle { get; set; } = NameStyle.Full;

    /// <summary>Whether new files go to Pictures\WorksThere instead of the original's folder.</summary>
    public bool SaveToPictures { get; set; }

    /// <summary>Whether every file in the list shows where its new file goes, and can get a folder of its own.</summary>
    public bool FolderPerFile { get; set; }

    /// <summary>The site last picked under "Ready for Social Media".</summary>
    public SocialSiteKind Site { get; set; } = SocialSiteKind.Discord;

    /// <summary>The name of the option picked for each site's own setting, such as the Discord plan.</summary>
    public Dictionary<SocialSiteKind, string> SiteChoices { get; set; } = [];

    /// <summary>What videos become on Discord, and with "Format/Resize".</summary>
    public bool DiscordGifs { get; set; }
    public VideoFormat FormatVideos { get; set; }

    /// <summary>What sound files become with "Format/Resize".</summary>
    public VideoFormat FormatSound { get; set; } = VideoFormat.Mp3;

    /// <summary>The same for spreadsheets, and for text files and ebooks.</summary>
    public SheetFormat FormatSheets { get; set; }
    public TextFormat FormatText { get; set; }

    /// <summary>What photos become on Discord. Null picks by itself.</summary>
    public PhotoFormat? DiscordPhotos { get; set; }

    /// <summary>The advanced video choices of "Format/Resize". Null means the usual one.</summary>
    public VideoEncoding? Encoding { get; set; }
    public int? FrameRate { get; set; }
    public double? Megabits { get; set; }

    /// <summary>The aspect ratio and resolution picked for each destination and site, by its name in the code.</summary>
    public Dictionary<string, PictureChoices> Pictures { get; set; } = [];

    /// <summary>The color of borders added to photos.</summary>
    public BorderColor Border { get; set; }

    public Dictionary<SocialSiteKind, PhotoQuality> SiteQualities { get; set; } = [];
    public long EmailLimitBytes { get; set; } = 14 * Core.Destination.Megabyte;

    public bool ZipEmails { get; set; }

    /// <summary>What photos become with "Ready for Email", and whether videos keep their format instead of becoming MP4.</summary>
    public EmailPhotos EmailPhotos { get; set; }
    public bool EmailKeepsVideos { get; set; }

    /// <summary>The optional limit of "Format/Resize". Null means no limit.</summary>
    public long? ResizeLimitBytes { get; set; }

    public PhotoQuality EverywhereQuality { get; set; } = PhotoQuality.High;
    public PhotoQuality FormatQuality { get; set; } = PhotoQuality.High;
    public PhotoFormat Format { get; set; } = PhotoFormat.Jpeg;

    /// <summary>Whether "Format/Resize" makes PDFs of photos, how large the pages are, and whether it's all one PDF.</summary>
    public bool PhotosAsPdf { get; set; }
    public PaperSize Paper { get; set; }
    public bool CombinePdf { get; set; }

    /// <summary>The only thing the app ever goes online for.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>The look of the app. Mode and color are for the Standard theme.</summary>
    public ThemeKind Theme { get; set; }
    public ThemeMode Mode { get; set; }
    public ThemeColor Color { get; set; }
    public string CustomColor { get; set; } = FirstCustomColor;
    public const string FirstCustomColor = "#E0B400";

    public DestinationKind Destination { get; set; }

    /// <summary>Which hidden details go when "Remove Metadata" is ticked.</summary>
    public MetadataKinds MetadataKinds { get; set; } = MetadataKinds.All;
    public bool RemoveMetadata { get; set; }

    /// <summary>Whether new files take the place of the originals.</summary>
    public bool ReplaceOriginals { get; set; }

    /// <summary>Whether everything goes back to the defaults when the app closes.</summary>
    public bool ResetWhenClosed { get; set; }

    /// <summary>
    /// Whether File Explorer's right-click menu has "Open in WorksThere". It has a new name in the file because it was off
    /// at first until version 1.0.0, and that was saved with every other choice. An old "off" doesn't mean someone chose it.
    /// </summary>
    [JsonPropertyName("RightClickMenu")]
    public bool ExplorerMenu { get; set; } = true;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WorksThere", "settings.json");

    /// <summary>Reads the saved choices. A missing or damaged file just means the defaults.</summary>
    public static AppSettings Load(string path)
    {
        AppSettings? settings = null;
        try
        {
            // Medium was called Smaller, and Works Everywhere was Any PC, until version 0.1.3.
            settings = JsonSerializer.Deserialize(
                File.ReadAllText(path).Replace("\"Smaller\"", "\"Medium\"").Replace("\"AnyPcQuality\"", "\"EverywhereQuality\""), SettingsJson.Default.AppSettings);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        if (settings is null || !settings.IsValid())
            settings = new AppSettings();
        if (settings.ResetWhenClosed)
        {
            // Done when opening, so it also works if the PC was turned off. Only choices about converting are reset.
            settings = new AppSettings
            {
                ResetWhenClosed = true,
                ExplorerMenu = settings.ExplorerMenu,
                Theme = settings.Theme,
                Mode = settings.Mode,
                Color = settings.Color,
                CustomColor = settings.CustomColor,
                CheckForUpdates = settings.CheckForUpdates,
            };
        }
        settings._path = path;
        return settings;
    }

    private bool IsValid() =>
        Enum.IsDefined(NameStyle)
        && Enum.IsDefined(Site)
        && Enum.IsDefined(Destination)
        && Enum.IsDefined(FormatVideos) && FormatVideos != VideoFormat.Sticker
        && FormatSound.IsSound()
        && Enum.IsDefined(Theme)
        && Enum.IsDefined(Mode)
        && Enum.IsDefined(Color)
        && Avalonia.Media.Color.TryParse(CustomColor, out _)
        && Enum.IsDefined(FormatSheets)
        && Enum.IsDefined(FormatText)
        && DiscordPhotos is (null or PhotoFormat.Jpeg or PhotoFormat.Png or PhotoFormat.WebP)
        && (Encoding is null || Enum.IsDefined(Encoding.Value))
        && (FrameRate is null or (>= 1 and <= 240))
        && (Megabits is null || Sizes.IsMegabits(Megabits.Value))
        && MetadataKinds is > MetadataKinds.None and <= MetadataKinds.All
        && SiteChoices is not null
        && Pictures is not null
        && Pictures.Values.All(p => p is not null && p.IsValid())
        && Enum.IsDefined(Border)
        && SiteQualities is not null
        && SiteQualities.Values.All(Enum.IsDefined)
        && Enum.IsDefined(EverywhereQuality)
        && Enum.IsDefined(FormatQuality)
        && Enum.IsDefined(Format) && Format != PhotoFormat.Heic
        && Enum.IsDefined(Paper)
        && Enum.IsDefined(EmailPhotos)
        && EmailLimitBytes is >= Sizes.Smallest and <= Sizes.Largest
        && (ResizeLimitBytes is null or (>= Sizes.Smallest and <= Sizes.Largest));

    /// <summary>Removes the saved choices when the app is uninstalled.</summary>
    public static void DeleteFolder()
    {
        try
        {
            Directory.Delete(Path.GetDirectoryName(DefaultPath)!, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Saves the choices. If that isn't possible they still apply until the app closes.</summary>
    public void Save()
    {
        if (_path is null)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(this, SettingsJson.Default.AppSettings));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}

public enum EmailPhotos
{
    /// <summary>JPG and PNG photos stay, and the rest become JPG.</summary>
    Automatic,

    /// <summary>Every photo keeps its format.</summary>
    Original,

    /// <summary>Every photo becomes JPG.</summary>
    Jpeg,
}

/// <summary>An aspect ratio and resolution, by the names in their lists. Null means the usual choice.</summary>
public sealed class PictureChoices
{
    public string? Ratio { get; set; }

    /// <summary>The two numbers of a custom aspect ratio, such as 3 and 2.</summary>
    public double? RatioWidth { get; set; }
    public double? RatioHeight { get; set; }

    /// <summary>What happens to files with another shape, unless one gets its own choice in the list.</summary>
    public ShapeFix? Fix { get; set; }

    public string? Resolution { get; set; }

    /// <summary>The largest sides of a custom resolution. Null means no limit.</summary>
    public uint? Width { get; set; }
    public uint? Height { get; set; }

    public bool IsValid() =>
        (RatioWidth is null || Sizes.IsRatioPart(RatioWidth.Value))
        && (RatioHeight is null || Sizes.IsRatioPart(RatioHeight.Value))
        && (Fix is null || Enum.IsDefined(Fix.Value))
        && Width is (null or (>= 1 and <= Sizes.LongestSide))
        && Height is (null or (>= 1 and <= Sizes.LongestSide));
}
