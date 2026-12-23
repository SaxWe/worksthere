using WorksThere.Core;
using Xunit;

namespace WorksThere.Core.Tests;

/// <summary>Converts the files that come with test versions, one in every format.</summary>
public sealed class SampleFileTests : IDisposable
{
    private static readonly string Samples = Path.Combine(AppContext.BaseDirectory, "AllSamples");
    private const string Broken = "Should Not Open";

    private readonly string _folder = Directory.CreateTempSubdirectory("worksthere-samples-test-").FullName;

    static SampleFileTests() => VideoTool.Program = Environment.GetEnvironmentVariable("WORKSTHERE_FFMPEG") ?? "ffmpeg";

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void There_is_a_sample_for_every_format()
    {
        var formats = Directory.GetFiles(Samples, "*", SearchOption.AllDirectories).Select(f => Path.GetExtension(f).ToLowerInvariant()).ToHashSet();
        Assert.Empty(FileKinds.Extensions.Except(formats));
    }

    [Theory]
    [InlineData("Photos")]
    [InlineData("Videos")]
    [InlineData("Sound")]
    [InlineData("Spreadsheets")]
    [InlineData("Text and Ebooks")]
    [InlineData("Documents")]
    public void Every_sample_converts(string folder)
    {
        var files = Directory.GetFiles(Path.Combine(Samples, folder));
        if (OfficeApp.FindLibreOffice() is null)
            files = [.. files.Where(f => FileKinds.Of(f) != FileKind.Office)];
        foreach (var kind in (DestinationKind[])[DestinationKind.Everywhere, DestinationKind.FormatResize])
        {
            var destination = Destination.All.Single(d => d.Kind == kind);
            if (kind == DestinationKind.FormatResize)
                files = [.. files.Where(f => FileKinds.Of(f) != FileKind.Office)]; // The same PDFs again.
            List<string> problems = [];
            BatchConverter.Run(files, new(destination, SaveFolder: Path.Combine(_folder, kind.ToString()), SheetFormat: SheetFormat.Csv, TextFormat: TextFormat.Epub),
                _ => { }, (i, result) =>
                {
                    if (result.Outcome == Outcome.Failed || !Path.Exists(result.OutputPath))
                        problems.Add($"{Path.GetFileName(files[i])}: {result.Message} {result.Details}");
                }, TestContext.Current.CancellationToken);
            Assert.Empty(problems);
        }
    }

    [Fact]
    public void Broken_samples_are_explained()
    {
        List<string?> messages = [];
        BatchConverter.Run([.. Directory.GetFiles(Path.Combine(Samples, Broken)).Order()], new(Destination.All[0], SaveFolder: _folder),
            _ => { }, (_, result) => messages.Add(result.Outcome == Outcome.Failed ? result.Message : null), TestContext.Current.CancellationToken);
        Assert.Equal(2, messages.Count);
        Assert.DoesNotContain(null, messages);
    }
}
