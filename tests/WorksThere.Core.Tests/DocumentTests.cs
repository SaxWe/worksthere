using System.IO.Compression;
using System.Text;
using System.Xml;
using WorksThere.Core;
using Xunit;

namespace WorksThere.Core.Tests;

public sealed class DocumentTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("worksthere-document-test-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string At(string name) => Path.Combine(_folder, name);

    private string Make(string name, string text)
    {
        File.WriteAllText(At(name), text.ReplaceLineEndings("\n"));
        return At(name);
    }

    private string Zip(string name, params (string Name, string Text)[] files)
    {
        using var zip = ZipFile.Open(At(name), ZipArchiveMode.Create);
        foreach (var (entry, text) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(entry).Open(), new UTF8Encoding(false));
            writer.Write(text);
        }
        return At(name);
    }

    private static string Unzip(string path, string entry)
    {
        using var zip = ZipFile.OpenRead(path);
        using var reader = new StreamReader(zip.GetEntry(entry)!.Open());
        return reader.ReadToEnd();
    }

    private static Destination Place(DestinationKind kind) => Destination.All.Single(d => d.Kind == kind);
    private static BatchOptions To(SheetFormat format) => new(Place(DestinationKind.FormatResize), SheetFormat: format);
    private static BatchOptions To(TextFormat format, MetadataKinds remove = MetadataKinds.None) =>
        new(Place(DestinationKind.FormatResize), TextFormat: format, Remove: remove);

    private static ConversionResult Run(BatchOptions options, string path)
    {
        ConversionResult? result = null;
        BatchConverter.Run([path], options, _ => { }, (_, r) => result = r, TestContext.Current.CancellationToken);
        return result!;
    }

    private static string Converted(BatchOptions options, string path)
    {
        var result = Run(options, path);
        Assert.True(result.Outcome == Outcome.Converted, result.Message + result.Details);
        return result.OutputPath!;
    }

    [Fact]
    public void A_csv_survives_a_trip_through_excel()
    {
        File.WriteAllBytes(At("list.csv"), Encoding.Latin1.GetBytes("Name;Code;Price;Day;Card;Yes\nJos\u00e9;01234;1.5;2026-12-23;1234567890123456789;TRUE\n\"a;b \"\"q\"\"\n2\";-3;x;;+44 20;\n;;;;;\n"));
        var excel = Converted(To(SheetFormat.Excel), At("list.csv"));
        Assert.Equal(At("list_converted.xlsx"), excel);
        var sheet = Unzip(excel, "xl/worksheets/sheet1.xml");
        Assert.Contains("<t>01234</t>", sheet); // Zeros in front stay.
        Assert.Contains("<v>1.5</v>", sheet);
        Assert.Contains("s=\"1\"><v>46379</v>", sheet); // A real date.
        Assert.Contains("<t>1234567890123456789</t>", sheet); // As a number it would lose its end.

        var csv = Converted(To(SheetFormat.Csv), excel);
        Assert.Equal(At("list_converted.csv"), csv);
        Assert.Equal(
            "\uFEFFName,Code,Price,Day,Card,Yes\r\nJosé,01234,1.5,2026-12-23,1234567890123456789,TRUE\r\n\"a;b \"\"q\"\"\n2\",-3,x,,+44 20,\r\n",
            Encoding.UTF8.GetString(File.ReadAllBytes(csv)));
    }

    [Fact]
    public void Each_sheet_becomes_its_own_csv()
    {
        const string main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string links = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        string Sheet(string cell) => $"""<worksheet xmlns="{main}"><sheetData>{cell}</sheetData></worksheet>""";
        var excel = Zip("book.xlsx",
            ("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>"),
            ("_rels/.rels", $"""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="r1" Type="{links}/officeDocument" Target="xl/workbook.xml"/></Relationships>"""),
            ("xl/workbook.xml", $"""<workbook xmlns="{main}" xmlns:r="{links}"><sheets><sheet name="CON" sheetId="1" r:id="r1"/><sheet name="Empty" sheetId="2" r:id="r2"/><sheet name="In &lt;&amp; Out" sheetId="3" r:id="r3"/></sheets></workbook>"""),
            ("xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{string.Concat(Enumerable.Range(1, 3).Select(i => $"<Relationship Id=\"r{i}\" Type=\"{links}/worksheet\" Target=\"worksheets/sheet{i}.xml\"/>"))}</Relationships>"""),
            ("xl/worksheets/sheet1.xml", Sheet("""<row r="1"><c r="A1"><v>1</v></c><c r="B1"><f>A1*2</f><v>2</v></c></row>""")),
            ("xl/worksheets/sheet2.xml", Sheet("")),
            ("xl/worksheets/sheet3.xml", Sheet("""<row r="2"><c r="B2" t="b"><v>1</v></c></row>""")));

        var folder = Converted(To(SheetFormat.Csv), excel);
        Assert.Equal(At("book_converted sheets"), folder);
        Assert.Equal(["In _& Out.csv", "Sheet CON.csv"], Directory.GetFiles(folder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("1,2\r\n", File.ReadAllText(Path.Combine(folder, "Sheet CON.csv")));
        Assert.Equal(Outcome.AlreadyWorks, Run(To(SheetFormat.Excel), excel).Outcome);
    }

    [Theory]
    [InlineData("12", 12.0)]
    [InlineData("-0.5", -0.5)]
    [InlineData("007", "007")]
    [InlineData("1e5", "1e5")]
    [InlineData("1,5", "1,5")]
    [InlineData("=1+1", "=1+1")]
    [InlineData("2026-13-01", "2026-13-01")]
    [InlineData("TRUE", true)]
    public void Only_clear_numbers_become_numbers(string text, object expected) => Assert.Equal(expected, SheetWriter.Understand(text));

    [Theory]
    [InlineData(0, "A")]
    [InlineData(25, "Z")]
    [InlineData(26, "AA")]
    [InlineData(701, "ZZ")]
    [InlineData(702, "AAA")]
    public void Columns_are_named_like_in_excel(int index, string name) => Assert.Equal(name, SheetWriter.ColumnName(index));

    private const string Notes = """
        ---
        title: "Trip Notes"
        author: Someone
        ---
        # First

        Hello **world**, see [the plan](#second).<script>alert(1)</script>

        ![Red](pictures/red.png) ![Private](../private.png) ![Online](https://example.com/a.png)

        # Second

        - [x] Pack
        - Go

        | Day | Cost |
        |-----|------|
        | Mon | 5 |
        """;

    private string MakeNotes()
    {
        Directory.CreateDirectory(At("in/pictures"));
        using var red = new ImageMagick.MagickImage(ImageMagick.MagickColors.Red, 8, 8);
        red.Write(At("in/pictures/red.png"));
        red.Write(At("private.png"));
        return Make("in/notes.md", Notes);
    }

    [Fact]
    public void Markdown_becomes_a_page_with_its_pictures_inside()
    {
        var html = File.ReadAllText(Converted(new(Place(DestinationKind.Everywhere)), MakeNotes()));
        Assert.Contains("<title>Trip Notes</title>", html);
        Assert.Contains("content=\"Someone\"", html);
        Assert.Contains("<strong>world</strong>", html);
        Assert.Contains("src=\"data:image/png;base64,", html);
        Assert.Contains("<td>Mon</td>", html);
        Assert.Contains("[Private]", html); // Only files beside the text are opened.
        Assert.DoesNotContain("script", html);
        Assert.DoesNotContain("Someone", File.ReadAllText(Converted(To(TextFormat.Html, MetadataKinds.All), At("in/notes.md"))));
    }

    [Fact]
    public void Markdown_survives_a_trip_through_an_ebook()
    {
        var book = Converted(To(TextFormat.Epub), MakeNotes());
        using (var zip = ZipFile.OpenRead(book))
        {
            Assert.Equal("mimetype", zip.Entries[0].FullName);
            Assert.Equal(zip.Entries[0].Length, zip.Entries[0].CompressedLength);
            foreach (var entry in zip.Entries.Where(e => Path.GetExtension(e.Name) is ".xhtml" or ".opf" or ".xml"))
            {
                using var reader = XmlReader.Create(entry.Open(), new() { DtdProcessing = DtdProcessing.Ignore });
                while (reader.Read()) { } // Readers refuse a book with one mistake in it.
            }
        }
        Assert.Contains("href=\"chapter2.xhtml#second\"", Unzip(book, "book/chapter1.xhtml"));
        Assert.Contains("<dc:creator>Someone</dc:creator>", Unzip(book, "book/book.opf"));

        var folder = Converted(To(TextFormat.Markdown), book);
        Assert.Equal(Path.GetFullPath(At("in/notes_converted")), folder);
        var text = File.ReadAllText(Path.Combine(folder, "notes_converted.md"));
        Assert.Contains("# First", text);
        Assert.Contains("Hello **world**, see [the plan](#c2-second)", text);
        Assert.Contains("](pictures/picture%2001.png)", text);
        Assert.Contains("| Mon | 5 |", text);
        Assert.True(File.Exists(Path.Combine(folder, "pictures", "picture 01.png")));

        var plain = File.ReadAllText(Converted(To(TextFormat.PlainText), book));
        Assert.Contains("- [x] Pack\r\n- Go\r\n", plain);
        Assert.Contains("Day\tCost\r\nMon\t5", plain);
        Assert.StartsWith("First\r\n\r\nHello world, see the plan.", plain);

        var clean = Unzip(Converted(new(Place(DestinationKind.Email), Remove: MetadataKinds.All), book), "book/book.opf");
        Assert.DoesNotContain("Someone", clean);
        Assert.Contains("Trip Notes", clean);
    }

    [Fact]
    public void Ebooks_can_be_locked_damaged_or_tricky()
    {
        var locked = Zip("locked.epub", ("META-INF/encryption.xml", "<e><CipherReference URI=\"OEBPS/one.xhtml\"/></e>"));
        Assert.Equal("This ebook is locked by the shop it came from, so it can't be converted.", Run(To(TextFormat.Html), locked).Message);
        Assert.Equal("This file is damaged, or its name has the wrong ending.", Run(To(TextFormat.Html), Make("not.epub", "text")).Message);

        var book = Zip("tricky.epub",
            ("META-INF/container.xml", "<container><rootfiles><rootfile full-path=\"a/b.opf\"/></rootfiles></container>"),
            ("a/b.opf", "<package><manifest><item id=\"1\" href=\"t/one%20x.xhtml\"/><item id=\"2\" href=\"t/two.xhtml\"/></manifest><spine><itemref idref=\"1\"/><itemref idref=\"2\"/><itemref idref=\"3\"/></spine></package>"),
            ("a/t/one x.xhtml", "<?xml version=\"1.0\"?><html xmlns=\"http://www.w3.org/1999/xhtml\"><head><title>x</title></head><body><p><a id=\"top\"/>Before</p><p>After <a href=\"two.xhtml#here\">next</a></p></body></html>"),
            ("a/t/two.xhtml", "<html><body><p id=\"here\">End &nbsp; <a href=\"javascript:alert(1)\" onclick=\"x()\">bad</a></body></html>"));
        var html = File.ReadAllText(Converted(To(TextFormat.Html), book));
        Assert.Contains("<a id=\"c1-top\"></a>Before</p>", html);
        Assert.Contains("href=\"#c2-here\"", html);
        Assert.Contains("id=\"c2-here\"", html);
        Assert.DoesNotContain("alert", html);
        Assert.DoesNotContain("onclick", html);
    }

    [Fact]
    public void Endless_nesting_does_not_crash()
    {
        var page = Make("deep.html", string.Concat(Enumerable.Repeat("<div>", 20_000)) + "x");
        Assert.Equal(Outcome.Failed, Run(To(TextFormat.Epub), page).Outcome);
        Assert.Equal(Outcome.Failed, Run(To(TextFormat.Html), Make("deep.md", new string('>', 20_000) + "x")).Outcome);
    }

    [Fact]
    public void Sound_and_documents_are_converted_not_resized()
    {
        VideoTool.Program = Environment.GetEnvironmentVariable("WORKSTHERE_FFMPEG") ?? "ffmpeg";
        var song = At("song.mp3");
        File.Copy(Path.Combine(Samples, "Sound", "MP3 song.mp3"), song);
        var resize = To(SheetFormat.Csv) with { Resolution = new(ShortSide: 480), LimitBytes = 5_000_000, SoundFormat = VideoFormat.Wav };
        Assert.Equal(At("song_converted.wav"), Converted(resize, song));
        Assert.Equal(At("song_cv.wav"), Converted(resize with { NameStyle = NameStyle.Short }, song));
        Assert.Equal(At("song_nometa.mp3"), Converted(resize with { Destination = Place(DestinationKind.Everywhere), SoundFormat = VideoFormat.Mp3, Remove = MetadataKinds.All }, song));
    }

    [Fact]
    public void Text_files_keep_their_lines()
    {
        var html = File.ReadAllText(Converted(To(TextFormat.Html), Make("poem.txt", "One <1>\nTwo\n\nThree")));
        Assert.Contains("<p>One &lt;1&gt;<br>Two</p>", html);
        Assert.Contains("<p>Three</p>", html);
        Assert.Equal(Outcome.AlreadyWorks, Run(new(Place(DestinationKind.Everywhere)), At("poem.txt")).Outcome);
    }

    private const string Word = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private string MakeWord() => Zip("letter.docx",
        ("[Content_Types].xml", """<?xml version="1.0"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/></Types>"""),
        ("_rels/.rels", """<?xml version="1.0"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="r1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/><Relationship Id="r2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/></Relationships>"""),
        ("word/document.xml", $"""<?xml version="1.0"?><w:document xmlns:w="{Word}"><w:body><w:p><w:r><w:t>Hello</w:t></w:r><w:ins w:id="1" w:author="Someone" w:date="2026-01-02T03:04:05Z"><w:r><w:t> there</w:t></w:r></w:ins></w:p><w:p><w:r><w:br w:type="page"/><w:t>Page two</w:t></w:r></w:p></w:body></w:document>"""),
        ("docProps/core.xml", """<?xml version="1.0"?><cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/"><dc:creator>Someone</dc:creator></cp:coreProperties>"""));

    [Fact]
    public void Office_files_lose_the_names_in_them()
    {
        var clean = Converted(new(Place(DestinationKind.Email), Remove: MetadataKinds.All), MakeWord());
        Assert.Equal(At("letter_email_nometa.docx"), clean);
        var text = Unzip(clean, "word/document.xml");
        Assert.Contains("<w:t> there</w:t>", text);
        Assert.DoesNotContain("Someone", text + Unzip(clean, "docProps/core.xml"));
        Assert.DoesNotContain("2026", text);
    }

    private static readonly string Samples = Path.Combine(AppContext.BaseDirectory, "AllSamples");

    [Theory]
    [InlineData("Spreadsheets", "Old Excel orders.xls", ".xlsx")]
    [InlineData("Spreadsheets", "Excel binary orders.xlsb", ".xlsx")]
    [InlineData("Documents", "Old Word letter.doc", ".docx")]
    [InlineData("Documents", "RTF letter.rtf", ".docx")]
    [InlineData("Documents", "LibreOffice letter.odt", ".docx")]
    [InlineData("Documents", "Old PowerPoint slides.ppt", ".pptx")]
    [InlineData("Documents", "LibreOffice slides.odp", ".pptx")]
    public void Older_files_become_the_newer_kind_to_lose_their_details(string folder, string name, string extension)
    {
        var path = At("old" + Path.GetExtension(name));
        File.Copy(Path.Combine(Samples, folder, name), path);
        var before = File.ReadAllBytes(path);
        var isSheet = folder == "Spreadsheets";
        if (isSheet)
            Assert.Equal(Outcome.AlreadyWorks, Run(new(Place(DestinationKind.Everywhere)), path).Outcome);
        else
            Assert.SkipWhen(OfficeApp.FindLibreOffice() is null, "LibreOffice isn't installed.");

        var result = Run(new(Place(isSheet ? DestinationKind.Everywhere : DestinationKind.Email), Remove: MetadataKinds.All), path);
        Assert.Equal((At((isSheet ? "old_nometa" : "old_email_nometa") + extension), Outcome.Converted), (result.OutputPath, result.Outcome));
        Assert.Equal(before, File.ReadAllBytes(path));
        if (isSheet)
            Assert.NotEmpty(SheetReader.NamesOf(result.OutputPath!, TestContext.Current.CancellationToken));
        using var zip = ZipFile.OpenRead(result.OutputPath!);
        foreach (var part in zip.Entries.Where(e => e.FullName.StartsWith("docProps/") && e.Length > 0))
            Assert.DoesNotContain("creator>", Unzip(result.OutputPath!, part.FullName));
        if (isSheet && OfficeApp.FindLibreOffice() is not null)
            Assert.Null(result.Message); // Without one, the note says that only the values are kept.
    }

    [Fact]
    public void Word_files_become_pdfs()
    {
        Assert.SkipWhen(OfficeApp.FindLibreOffice() is null, "LibreOffice isn't installed.");
        var pdf = Converted(new(Place(DestinationKind.Everywhere)), MakeWord());
        Assert.Equal(At("letter.pdf"), pdf);
        using (var opened = PdfFile.Open(pdf))
            Assert.Equal(2, opened.Pages);
        Assert.Equal(At("letter_converted_nometa.pdf"), Converted(new(Place(DestinationKind.FormatResize), Remove: MetadataKinds.All), At("letter.docx")));
        Assert.Equal(3, Directory.GetFileSystemEntries(_folder).Length); // The letter and its two PDFs, and nothing left behind.
    }

    [Fact]
    public void A_missing_office_app_is_explained()
    {
        void Fails(string path, string expected, string? link)
        {
            var problem = Assert.Throws<DocumentException>(() => OfficeApp.Make(path, At("out.pdf"), [], TestContext.Current.CancellationToken));
            Assert.Equal((expected, link), (problem.Message, problem.Link));
        }
        Fails(MakeWord(), "This needs Microsoft Word or LibreOffice on this PC. LibreOffice is free. Install it, then convert this file.", OfficeApp.Link);
        Fails(Make("talk.odp", "x"), "This needs Microsoft PowerPoint or LibreOffice on this PC. LibreOffice is free. Install it, then convert this file.", OfficeApp.Link);
        File.WriteAllBytes(At("secret.docx"), [0xD0, 0xCF, 0x11, 0xE0, 0, 0]);
        Fails(At("secret.docx"), "This file has a password. Open it in the app it was made with and save a copy without one.", null);
    }

    [Fact]
    public void Documents_go_only_where_they_can_be_sent()
    {
        static Destination On(SocialSiteKind site, int choice = 0) => SocialSite.Get(site).For(SocialSite.Get(site).Choices[choice]);
        var word = MakeWord();
        var sheet = Make("a.csv", "1,2");
        foreach (var place in (Destination[])[Place(DestinationKind.Email), On(SocialSiteKind.Discord), On(SocialSiteKind.WhatsApp)])
        {
            Assert.Equal(Outcome.AlreadyWorks, Run(new(place), word).Outcome);
            Assert.Equal(Outcome.AlreadyWorks, Run(new(place), sheet).Outcome);
            Assert.True(FileSample.Take(sheet, TestContext.Current.CancellationToken)!.EstimateFor(new(place))!.Unchanged);
        }
        Assert.Equal(Outcome.AlreadyWorks, Run(new(On(SocialSiteKind.LinkedIn)), word).Outcome);
        Assert.Equal("LinkedIn doesn't take this kind of file.", Run(new(On(SocialSiteKind.LinkedIn)), sheet).Message);
        Assert.StartsWith("Instagram doesn't take this kind of file. Save it as a PDF", Run(new(On(SocialSiteKind.Instagram)), word).Message);
        Assert.Equal("A document can't become a sticker.", Run(new(On(SocialSiteKind.Telegram, 2)), sheet).Message);
        Assert.StartsWith("This file is over the size limit", Run(new(Place(DestinationKind.Email), LimitBytes: 2), sheet).Message);
    }
}
