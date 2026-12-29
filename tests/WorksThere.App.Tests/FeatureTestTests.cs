using System.Text.Json;
using System.Xml.Linq;
using Avalonia.Headless.XUnit;
using WorksThere.App.Theme;
using WorksThere.App.ViewModels;
using WorksThere.App.Views;
using WorksThere.Core;
using Xunit;

namespace WorksThere.App.Tests;

public sealed class FeatureTestTests
{
    /// <summary>The same steps as "Test Every Feature in Windows Sandbox", without the ones that need Windows.</summary>
    [AvaloniaFact(Timeout = 600_000)]
    public async Task Every_feature_works()
    {
        VideoTool.Program = Environment.GetEnvironmentVariable("WORKSTHERE_FFMPEG") ?? "ffmpeg";
        MainWindowTests.UseOwnBin();
        var work = FeatureTest.CreateWorkFolder();
        var results = Environment.GetEnvironmentVariable("WORKSTHERE_RESULTS") is { Length: > 0 } folder ? folder : Path.Combine(work, "results");
        try
        {
            var settings = AppSettings.Load(Path.Combine(work, "settings.json"));
            var model = new MainViewModel(settings, picturesFolder: Path.Combine(work, "Pictures"));
            var window = new MainWindow { DataContext = model };
            ((App)Avalonia.Application.Current!).Follow(model.Appearance, window);
            window.Show();
            await new FeatureTest(window, model, Path.Combine(AppContext.BaseDirectory, "AllSamples"), results, work).RunAsync();
            await model.FinishAsync();

            var rows = File.ReadAllLines(Path.Combine(results, "results.jsonl")).Select(l => JsonDocument.Parse(l).RootElement).ToList();
            Assert.True(rows.Count > 80);
            Assert.Empty(rows.Where(r => r.GetProperty("Result").GetString() == "Failed").Select(r => $"{r.GetProperty("Name")}: {r.GetProperty("Note")}"));
        }
        finally
        {
            ThemeApplier.Apply(Avalonia.Application.Current!, new AppearanceViewModel(new()).Current);
            Directory.Delete(work, recursive: true);
        }
    }

    [Fact]
    public void The_main_menu_covers_every_format()
    {
        var types = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "AppxManifest.xml")).Descendants()
            .Where(e => e.Name.LocalName == "ItemType").Select(e => e.Attribute("Type")!.Value);
        Assert.Equal(FileKinds.Extensions.Order(), types.Order());
    }
}
