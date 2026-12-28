using System.Text.Json.Serialization;

namespace WorksThere.App;

// How the app's own files are read and written is worked out while building. Doing it while the app runs would need parts
// of .NET that packaging leaves out to keep the app small.

/// <summary>For the settings file, which people may open.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;

/// <summary>For messages between copies of the app, and the results of the feature test.</summary>
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(FeatureTest.Row))]
internal sealed partial class PlainJson : JsonSerializerContext;
