using ImageMagick;
using WorksThere.Core;
using Xunit;

namespace WorksThere.Core.Tests;

public sealed class PdfConverterTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("worksthere-pdf-test-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string At(string name) => Path.Combine(_folder, name);

    private static Destination Place(DestinationKind kind) => Destination.All.Single(d => d.Kind == kind);
    private static Destination On(SocialSiteKind site) => SocialSite.Get(site).For(SocialSite.Get(site).Choices[0]);
    private static BatchOptions Picked(PdfOptions? pdf = null) => new(Place(DestinationKind.FormatResize), Pdf: pdf);

    private static (List<ConversionResult> Files, ConversionResult? Whole) Run(BatchOptions options, params string[] paths)
    {
        var results = new List<ConversionResult>();
        var whole = BatchConverter.Run(paths, options, _ => { }, (_, r) => results.Add(r), TestContext.Current.CancellationToken);
        return (results, whole);
    }

    private string Photo(string name, MagickColor color, uint width = 600, uint height = 400, bool noise = false)
    {
        using var image = new MagickImage(color, width, height);
        if (noise)
            image.AddNoise(NoiseType.Gaussian, 5);
        var exif = new ExifProfile();
        exif.SetValue(ExifTag.Artist, "Secret Person");
        image.SetProfile(exif);
        image.Write(At(name));
        return At(name);
    }

    /// <summary>A PDF written by hand, one page for each text, with an author and optional bookmark.</summary>
    private string Document(string name, params string[] texts)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R /Outlines 4 0 R >>",
            $"<< /Type /Pages /Count {texts.Length} /Kids [{string.Join(" ", texts.Select((_, i) => $"{7 + 2 * i} 0 R"))}] >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Type /Outlines /First 5 0 R /Last 5 0 R /Count 1 >>",
            "<< /Title (Start) /Parent 4 0 R /Dest [7 0 R /Fit] >>",
            "<< /Author (Secret Person) >>",
        };
        foreach (var text in texts)
        {
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {objects.Count + 2} 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
            var content = $"BT /F1 72 Tf 60 600 Td ({text}) Tj ET";
            objects.Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        }
        var pdf = "%PDF-1.7\n";
        var places = new List<int>();
        for (var i = 0; i < objects.Count; i++)
        {
            places.Add(pdf.Length);
            pdf += $"{i + 1} 0 obj\n{objects[i]}\nendobj\n";
        }
        var start = pdf.Length;
        pdf += $"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n" + string.Concat(places.Select(p => $"{p:D10} 00000 n \n"))
            + $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R /Info 6 0 R >>\nstartxref\n{start}\n%%EOF\n";
        File.WriteAllText(At(name), pdf);
        return At(name);
    }

    private static (byte R, byte G, byte B) Middle(PdfFile pdf, int page)
    {
        using var image = pdf.Render(page, 72);
        var color = image.GetPixels().GetPixel((int)image.Width / 2, (int)image.Height / 2).ToColor()!;
        return (color.R, color.G, color.B);
    }

    [Theory]
    [InlineData(PaperSize.FitPhoto, 792, 528)]
    [InlineData(PaperSize.Letter, 792, 612)]
    [InlineData(PaperSize.A4, 842, 595)]
    public void A_photo_becomes_a_pdf_without_its_hidden_details(PaperSize paper, uint width, uint height)
    {
        var (files, whole) = Run(Picked(new(paper)), Photo("blue.jpg", MagickColors.Blue));
        Assert.Null(whole);
        Assert.Equal((Outcome.Converted, At("blue_converted.pdf")), (files[0].Outcome, files[0].OutputPath));
        using var pdf = PdfFile.Open(At("blue_converted.pdf"));
        using var page = pdf.Render(0, 72);
        Assert.Equal((1, width, height), (pdf.Pages, page.Width, page.Height));
        var (r, _, b) = Middle(pdf, 0);
        Assert.True(r < 10 && b > 245);
        Assert.Equal(paper == PaperSize.FitPhoto ? 0 : 255, page.GetPixels().GetPixel(3, 3).ToColor()!.R);
        Assert.DoesNotContain("Secret", File.ReadAllText(At("blue_converted.pdf")));
        Assert.Equal(2, Directory.GetFileSystemEntries(_folder).Length); // Nothing temporary is left.
    }

    [Fact]
    public void Photos_and_pdfs_are_combined_in_order()
    {
        var bad = At("bad.pdf");
        File.WriteAllText(bad, "not a pdf");
        var (files, whole) = Run(
            Picked(new(Combine: true)),
            Photo("red.png", MagickColors.Red), Document("doc.pdf", "One", "Two"), bad, Photo("blue.jpg", MagickColors.Blue, 400, 600));

        Assert.Equal([Outcome.Converted, Outcome.Converted, Outcome.Failed, Outcome.Converted], files.Select(f => f.Outcome));
        Assert.All(files, f => Assert.Null(f.OutputPath));
        Assert.Contains("bookmarks", files[1].Message);
        Assert.Equal((At("red_combined.pdf"), "4 pages."), (whole!.OutputPath, whole.Message));
        using var pdf = PdfFile.Open(whole.OutputPath!);
        Assert.Equal(4, pdf.Pages);
        Assert.True(Middle(pdf, 0) is { R: > 245, B: < 10 });
        Assert.True(Middle(pdf, 1) is { R: 255, B: 255 });
        Assert.True(Middle(pdf, 3) is { R: < 10, B: > 245 });
        Assert.DoesNotContain("Secret", File.ReadAllText(whole.OutputPath!));
    }

    [Fact]
    public void A_combined_pdf_fits_its_limit()
    {
        var photos = Enumerable.Range(0, 3).Select(i => Photo($"{i}.png", MagickColors.Gray, 1500, 1000, noise: true)).ToArray();
        var (_, whole) = Run(Picked(new(Combine: true)) with { LimitBytes = 600_000 }, [.. photos, Document("doc.pdf", "One")]);
        Assert.Equal(Outcome.Converted, whole!.Outcome);
        Assert.InRange(whole.OutputBytes, 300_000, 600_000);
        Assert.Contains("small", Run(Picked(new(Combine: true)) with { LimitBytes = 500 }, Document("other.pdf", "One")).Whole!.Message);
    }

    [Fact]
    public void Pages_become_pictures_in_a_folder()
    {
        var path = Document("My Paper.pdf", [.. Enumerable.Range(1, 11).Select(i => $"Page {i}")]);
        var steps = new List<double>();
        ConversionResult? result = null;
        BatchConverter.Run([path], Picked(), _ => { }, (_, r) => result = r, TestContext.Current.CancellationToken, (_, share) => steps.Add(share));
        Assert.Equal((Outcome.Converted, At("My Paper_converted pages")), (result!.Outcome, result.OutputPath));
        var pictures = Directory.GetFiles(result.OutputPath!).Order().ToList();
        Assert.Equal((11, "My Paper page 01.jpg", "My Paper page 11.jpg"), (pictures.Count, Path.GetFileName(pictures[0]), Path.GetFileName(pictures[^1])));
        Assert.Equal(pictures.Sum(p => new FileInfo(p).Length), result.OutputBytes);
        Assert.Equal((11, 1.0), (steps.Count, steps[^1]));
        using var first = new MagickImage(pictures[0]);
        Assert.Equal((1700u, 2200u), (first.Width, first.Height));
        Assert.True(first.Clone() is var copy && copy.TotalColors > 1); // The text is there.
        Assert.Equal(2, Directory.GetFileSystemEntries(_folder).Length);

        var single = Run(Picked() with { Format = PhotoFormat.Png, Resolution = new(ShortSide: 480) }, Document("one.pdf", "One")).Files[0];
        Assert.Equal(At("one_converted.png"), single.OutputPath);
        Assert.Equal((480u, 621u), new MagickImageInfo(single.OutputPath!) is var info ? (info.Width, info.Height) : default);
    }

    [Fact]
    public void Pdfs_stay_pdfs_where_they_can_be_sent()
    {
        var path = Document("doc.pdf", "One");
        foreach (var place in (Destination[])[Place(DestinationKind.Everywhere), Place(DestinationKind.Email), On(SocialSiteKind.Discord), On(SocialSiteKind.LinkedIn)])
            Assert.Equal((Outcome.AlreadyWorks, path), Run(new(place), path).Files[0] is var r ? (r.Outcome, r.OutputPath) : default);
        Assert.Equal(At("doc_instagram.jpg"), Run(new(On(SocialSiteKind.Instagram)), path).Files[0].OutputPath);
        Assert.StartsWith("This PDF is over the size limit", Run(new(Place(DestinationKind.Email), LimitBytes: 200), path).Files[0].Message);

        var clean = Run(new(Place(DestinationKind.Everywhere), Remove: MetadataKinds.All), path).Files[0];
        Assert.Equal((At("doc_nometa.pdf"), "Bookmarks, and fields to type in, are gone too."), (clean.OutputPath, clean.Message));
        Assert.DoesNotContain("Secret", File.ReadAllText(clean.OutputPath!));
    }

    [Fact]
    public void Pdfs_that_cant_be_opened_are_explained()
    {
        File.WriteAllText(At("notes.pdf"), "just text");
        File.WriteAllText(At("empty.pdf"), "");
        File.WriteAllText(At("cut.pdf"), "%PDF-1.7\n1 0 obj\n<<");
        Assert.Equal("This isn't a PDF WorksThere can open.", Run(Picked(), At("notes.pdf")).Files[0].Message);
        Assert.Equal("This isn't a PDF WorksThere can open.", Run(Picked(), At("empty.pdf")).Files[0].Message);
        Assert.StartsWith("This PDF couldn't be read", Run(Picked(), At("cut.pdf")).Files[0].Message);
        Assert.Equal("This file is no longer there.", Run(Picked(), At("gone.pdf")).Files[0].Message);
    }

    [Fact]
    public void Estimates_and_previews_work_for_pdfs()
    {
        var path = Document("doc.pdf", "One", "Two");
        var sample = FileSample.Take(path, TestContext.Current.CancellationToken)!;
        Assert.Equal(new Estimate(new FileInfo(path).Length, true), sample.EstimateFor(new(Place(DestinationKind.Everywhere))));
        foreach (var quality in (PhotoQuality[])[PhotoQuality.High, PhotoQuality.Low])
        {
            var options = Picked() with { Quality = quality };
            var real = Run(options, path).Files[0].OutputBytes;
            Assert.InRange(sample.EstimateFor(options)!.Bytes, real * 0.6, real * 1.7);
        }
        var (preview, problem) = PreviewMaker.Make(path, Picked(), 1, ShapeFix.LeaveAsIs, null, null, cancel: TestContext.Current.CancellationToken);
        Assert.Null(problem);
        Assert.NotEmpty(preview!.After);
        Assert.NotNull(PreviewMaker.ToCrop(path, null, 500, cancel: TestContext.Current.CancellationToken));
        var photo = Photo("a.jpg", MagickColors.Red);
        Assert.Null(PreviewMaker.Make(photo, Picked(new()), 1, ShapeFix.LeaveAsIs, null, null, cancel: TestContext.Current.CancellationToken).Problem);
    }
}
