using System.Text.Json;
using System.Text.Json.Serialization;
using WorksThere.Core;

namespace WorksThere.App;

/// <summary>Choices the app remembers, kept in a small file on this PC.</summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private string? _path;

    public NameStyle NameStyle { get; set; } = NameStyle.Full;

    /// <summary>Whether new files go to Pictures\WorksThere instead of the original's folder.</summary>
    public bool SaveToPictures { get; set; }

    /// <summary>Whether File Explorer's right-click menu has "Open in WorksThere".</summary>
    public bool ExplorerMenu { get; set; }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WorksThere", "settings.json");

    /// <summary>Reads the saved choices. A missing or damaged file just means the defaults.</summary>
    public static AppSettings Load(string path)
    {
        AppSettings? settings = null;
        try
        {
            settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
        }
        settings ??= new AppSettings();
        if (!Enum.IsDefined(settings.NameStyle))
            settings.NameStyle = NameStyle.Full;
        settings._path = path;
        return settings;
    }

    /// <summary>Saves the choices. If that isn't possible they still apply until the app closes.</summary>
    public void Save()
    {
        if (_path is null)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
