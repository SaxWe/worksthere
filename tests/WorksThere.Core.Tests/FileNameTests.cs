using System.IO.Compression;
using ImageMagick;
using WorksThere.Core;
using Xunit;

namespace WorksThere.Core.Tests;

public sealed class FileNameTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("worksthere-names-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Photo(string name, MagickFormat format = MagickFormat.Jpeg)
    {
        var path = Path.Combine(_folder, name);
        using var image = new MagickImage(MagickColors.SteelBlue, 64, 48);
        image.Write(path, format);
        return path;
    }

    private static Destination Get(DestinationKind kind) => Destination.All.Single(d => d.Kind == kind);

    private static (List<ConversionResult> Files, ConversionResult? Together) Run(IReadOnlyList<string> paths, BatchOptions options, params string?[] names)
    {
        var files = new List<ConversionResult>();
        var together = BatchConverter.Run(
            paths, options, _ => { }, (_, r) => files.Add(r), TestContext.Current.CancellationToken, names: names);
        return (files, together);
    }

    [Theory]
    [InlineData("Beach", "Beach")]
    [InlineData("  Beach trip. ", "Beach trip")]
    [InlineData("a/b\\c:d*e?f\"g<h>i|j\n", "abcdefghij")]
    [InlineData("../../Beach", "....Beach")]
    [InlineData("Beach.JPG", "Beach")]
    [InlineData("Version 1.2", "Version 1.2")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.old", "_nul.old")]
    [InlineData("Console", "Console")]
    [InlineData("..", null)]
    [InlineData(".jpg", null)]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    public void Typed_names_become_names_that_Windows_takes(string? typed, string? expected) =>
        Assert.Equal(expected, FileNames.Clean(typed));

    [Fact]
    public void A_typed_name_is_used_exactly_and_never_replaces_a_file()
    {
        var paths = new[] { Photo("a.png", MagickFormat.Png), Photo("b.png", MagickFormat.Png), Photo("c.png", MagickFormat.Png) };
        var options = new BatchOptions(Get(DestinationKind.FormatResize), Remove: MetadataKinds.All);

        var (files, _) = Run(paths, options, "Beach", "Beach", null);

        Assert.Equal(["Beach.jpg", "Beach (2).jpg", "c_converted_nometa.jpg"], files.Select(f => Path.GetFileName(f.OutputPath)));
        Assert.All(paths, p => Assert.True(File.Exists(p)));
    }

    [Fact]
    public void A_file_that_already_works_is_copied_when_it_gets_a_name()
    {
        var path = Photo("a.jpg");
        var (files, _) = Run([path, path], new(Get(DestinationKind.Everywhere)), "Beach", null);

        Assert.Equal((Outcome.Converted, Path.Combine(_folder, "Beach.jpg")), (files[0].Outcome, files[0].OutputPath));
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(files[0].OutputPath!));
        Assert.Equal((Outcome.AlreadyWorks, path), (files[1].Outcome, files[1].OutputPath));
    }

    [Fact]
    public void Names_are_used_inside_a_zip()
    {
        var (_, zip) = Run([Photo("a.jpg"), Photo("b.png", MagickFormat.Png)], new(Get(DestinationKind.Email), Zip: true), "Beach", null);

        Assert.Equal("Beach and 1 more.zip", Path.GetFileName(zip!.OutputPath));
        using var content = ZipFile.OpenRead(zip.OutputPath!);
        Assert.Equal(["Beach.jpg", "b.png"], content.Entries.Select(e => e.Name));
    }

    [Fact]
    public void The_first_name_goes_to_a_combined_PDF_and_its_pages()
    {
        var options = new BatchOptions(Get(DestinationKind.FormatResize), Pdf: new PdfOptions(Combine: true));
        var (_, pdf) = Run([Photo("a.jpg"), Photo("b.jpg")], options, "Beach", null);
        Assert.Equal("Beach.pdf", Path.GetFileName(pdf!.OutputPath));

        var (pages, _) = Run([pdf.OutputPath!], options with { Pdf = null }, "Trip");
        Assert.Equal(["Trip page 1.jpg", "Trip page 2.jpg"], Directory.GetFiles(pages[0].OutputPath!).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Markdown_with_pictures_gets_the_name_too()
    {
        var page = Path.Combine(_folder, "page.html");
        Photo("dot.png", MagickFormat.Png);
        File.WriteAllText(page, "<p>Hello</p><img src='dot.png'>");
        var (files, _) = Run([page], new(Get(DestinationKind.FormatResize), TextFormat: TextFormat.Markdown), "Notes");
        Assert.Equal("Notes", Path.GetFileName(files[0].OutputPath));
        Assert.True(File.Exists(Path.Combine(files[0].OutputPath!, "Notes.md")));
    }
}
