using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using WorksThere.Core;
using Xunit;

namespace WorksThere.Core.Tests;

/// <summary>Files made to harm the PC or to find something out about it.</summary>
public sealed class HostileFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("worksthere-hostile-test-").FullName;

    static HostileFileTests() => VideoTool.Program = Environment.GetEnvironmentVariable("WORKSTHERE_FFMPEG") ?? "ffmpeg";

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string At(string name) => Path.Combine(_folder, name);

    private static BatchOptions To(DestinationKind kind) => new(Destination.All.Single(d => d.Kind == kind));

    private static ConversionResult Run(BatchOptions options, string path)
    {
        ConversionResult? result = null;
        BatchConverter.Run([path], options, _ => { }, (_, r) => result = r, TestContext.Current.CancellationToken);
        return result!;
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

    private string Sheet(string rows)
    {
        const string office = "http://schemas.openxmlformats.org/";
        return Zip("book.xlsx",
            ("[Content_Types].xml", $"""<Types xmlns="{office}package/2006/content-types"><Default Extension="xml" ContentType="application/xml"/></Types>"""),
            ("_rels/.rels", $"""<Relationships xmlns="{office}package/2006/relationships"><Relationship Id="r1" Type="{office}officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>"""),
            ("xl/workbook.xml", $"""<workbook xmlns="{office}spreadsheetml/2006/main" xmlns:r="{office}officeDocument/2006/relationships"><sheets><sheet name="S" sheetId="1" r:id="r1"/></sheets></workbook>"""),
            ("xl/_rels/workbook.xml.rels", $"""<Relationships xmlns="{office}package/2006/relationships"><Relationship Id="r1" Type="{office}officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/></Relationships>"""),
            ("xl/worksheets/sheet1.xml", $"""<worksheet xmlns="{office}spreadsheetml/2006/main"><sheetData>{rows}</sheetData></worksheet>"""));
    }

    [Theory]
    [InlineData("""<row r="1"><c r="ZZZZZZ1"><v>1</v></c></row>""", "This has more rows or columns than an Excel file can hold.")]
    [InlineData("""<row r="2000000000"><c r="A2000000000"><v>1</v></c></row>""", "This has more rows or columns than an Excel file can hold.")]
    [InlineData(null, "This spreadsheet is too large to convert.")]
    public void Spreadsheets_cannot_fill_the_memory(string? rows, string message)
    {
        rows ??= $"""<row r="1"><c r="A1" t="inlineStr"><is><t>{new string('a', 5_000_000)}</t></is></c></row>""";
        Assert.Equal(message, Run(To(DestinationKind.FormatResize) with { SheetFormat = SheetFormat.Csv }, Sheet(rows)).Message);
    }

    [Fact]
    public void Text_does_not_become_a_formula_in_a_csv()
    {
        static string Cell(char column, string text) => $"""<c r="{column}1" t="inlineStr"><is><t>{text}</t></is></c>""";
        var book = Sheet($"""<row r="1">{Cell('A', "=1+1")}{Cell('B', "+46 (0)70-123")}{Cell('C', "-1+cmd|x")}{Cell('D', "plain = text")}<c r="E1"><v>-5</v></c></row>""");
        var result = Run(To(DestinationKind.FormatResize) with { SheetFormat = SheetFormat.Csv }, book);
        Assert.Equal("Text that a spreadsheet app would run as a formula has a ' in front.", result.Message);
        Assert.Equal("'=1+1,+46 (0)70-123,'-1+cmd|x,plain = text,-5", File.ReadAllText(result.OutputPath!).Trim());
    }

    [Fact]
    public void Photos_with_billions_of_pixels_are_refused()
    {
        // The start of a PNG that says it's 49,000 pixels wide and high.
        byte[] size = new byte[17];
        "IHDR"u8.CopyTo(size);
        BinaryPrimitives.WriteInt32BigEndian(size.AsSpan(4), 49_000);
        BinaryPrimitives.WriteInt32BigEndian(size.AsSpan(8), 49_000);
        size[12] = 1;
        using var file = new MemoryStream();
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Part(size);
        using (var data = new MemoryStream())
        {
            data.Write("IDAT"u8);
            using (var packed = new ZLibStream(data, CompressionLevel.Fastest, leaveOpen: true))
                packed.Write(new byte[100_000]);
            Part(data.ToArray());
        }
        Part("IEND"u8.ToArray());
        File.WriteAllBytes(At("large.png"), file.ToArray());

        Assert.Equal("This picture has too many pixels to convert.", Run(To(DestinationKind.FormatResize), At("large.png")).Message);
        Assert.Null(FileSample.Take(At("large.png"), TestContext.Current.CancellationToken));

        void Part(byte[] part)
        {
            Span<byte> number = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(number, part.Length - 4);
            file.Write(number);
            file.Write(part);
            var check = 0xFFFFFFFFu;
            foreach (var b in part)
            {
                check ^= b;
                for (var i = 0; i < 8; i++)
                    check = (check >> 1) ^ (0xEDB88320u & (0u - (check & 1)));
            }
            BinaryPrimitives.WriteUInt32BigEndian(number, ~check);
            file.Write(number);
        }
    }

    [Fact]
    public void Rare_kinds_of_video_are_not_opened()
    {
        var (worked, text) = VideoTool.Run(
            ["-y", "-f", "lavfi", "-i", "testsrc=s=64x64:d=1", "-c:v", "cinepak", At("old.avi")], TestContext.Current.CancellationToken);
        Assert.True(worked, text);
        Assert.Equal("This video is of a rare kind that WorksThere doesn't open.", Run(To(DestinationKind.Everywhere), At("old.avi")).Message);
    }

    [Fact]
    public void Lists_in_endless_lists_are_refused_quickly()
    {
        File.WriteAllText(At("deep.md"), string.Concat(Enumerable.Range(0, 3_000).Select(i => new string(' ', i * 2) + "- x\n")));
        Assert.Equal("This file is too complicated to convert.",
            Run(To(DestinationKind.FormatResize) with { TextFormat = TextFormat.Html }, At("deep.md")).Message);
    }

    [Fact]
    public void Pictures_on_the_internet_become_links()
    {
        File.WriteAllText(At("page.md"), "![Online](https://example.com/a.png) [![Badge](https://example.com/b.png)](https://example.com/)");
        var html = File.ReadAllText(Run(To(DestinationKind.FormatResize) with { TextFormat = TextFormat.Html }, At("page.md")).OutputPath!);
        Assert.Contains("<a href=\"https://example.com/a.png\">Online</a> <a href=\"https://example.com/\">Badge</a>", html);
        Assert.DoesNotContain("<img", html);
    }

    [Fact]
    public void Office_gets_nothing_from_elsewhere()
    {
        const string kind = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
        var word = Zip("letter.docx",
            ("word/_rels/document.xml.rels", $"""<Relationships><Relationship Id="a" Type="{kind}image" Target="http://a.example/x.png" TargetMode="External"/><Relationship TargetMode='External' Target='\\b.example\t.dotm' Type='{kind}attachedTemplate' Id='b'/><Relationship Id="c" Type="{kind}hyperlink" Target="https://c.example/" TargetMode="External"/><Relationship Id="d" Type="{kind}image" Target="media/d.png"/></Relationships>"""),
            ("word/document.xml", """<w:p><w:instrText xml:space="preserve"> INCLUDEPICTURE "http://a.example/y.png" \d </w:instrText><w:fldSimple w:instr=" HYPERLINK &quot;https://c.example/&quot;"/><w:t>INCLUDEPICTURE</w:t></w:p>"""),
            ("word/media/d.png", "picture"));
        OfficeLinks.Remove(word, TestContext.Current.CancellationToken);
        using (var zip = ZipFile.OpenRead(word))
        {
            string Read(string name)
            {
                using var reader = new StreamReader(zip.GetEntry(name)!.Open());
                return reader.ReadToEnd();
            }
            var links = Read("word/_rels/document.xml.rels");
            Assert.DoesNotContain("a.example", links);
            Assert.DoesNotContain("b.example", links);
            Assert.Contains("https://c.example/", links);
            Assert.Contains("media/d.png", links);
            Assert.Contains("> QUOTE \"http", Read("word/document.xml"));
            Assert.Contains("<w:t>INCLUDEPICTURE</w:t>", Read("word/document.xml"));
            Assert.Contains("HYPERLINK", Read("word/document.xml"));
            Assert.Equal("picture", Read("word/media/d.png"));
        }

        var open = Zip("letter.odt", ("content.xml", """<x><draw:image xlink:type="simple" xlink:href="http://a.example/x.png"/><text:a xlink:type="simple" xlink:href="https://c.example/">c</text:a><draw:image xlink:href="Pictures/d.png"/></x>"""));
        OfficeLinks.Remove(open, TestContext.Current.CancellationToken);
        using (var zip = ZipFile.OpenRead(open))
        using (var reader = new StreamReader(zip.GetEntry("content.xml")!.Open()))
        {
            var text = reader.ReadToEnd();
            Assert.DoesNotContain("a.example", text);
            Assert.Contains("https://c.example/", text);
            Assert.Contains("Pictures/d.png", text);
        }

        File.WriteAllText(At("old.rtf"), """{\rtf1 Hi {\field{\*\fldinst INCLUDEPICTURE "http://a.example/r.png" \\d}{\fldrslt x}}}""");
        File.WriteAllBytes(At("old.doc"), Encoding.Unicode.GetBytes("\u0013 INCLUDEPICTURE \"http://a.example/r.png\" \u0014"));
        File.WriteAllText(At("fine.rtf"), """{\rtf1 Hi {\field{\*\fldinst HYPERLINK "http://a.example/"}{\fldrslt x}}}""");
        Assert.True(OfficeLinks.AreIn(At("old.rtf")));
        Assert.True(OfficeLinks.AreIn(At("old.doc")));
        Assert.False(OfficeLinks.AreIn(At("fine.rtf")));
    }

    [Fact]
    public void The_internet_mark_stays_on_documents()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows has it.");
        var macros = Zip("macros.docm", ("word/document.xml", "<w:document/>"), ("word/vbaProject.bin", "macros"));
        var options = To(DestinationKind.Email) with { Remove = MetadataKinds.All };
        Assert.False(InternetMark.Has(Run(options, macros).OutputPath!));

        File.WriteAllText(macros + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nHostUrl=https://secret.example/\r\n");
        var clean = Run(options, macros).OutputPath!;
        Assert.True(InternetMark.Has(clean));
        Assert.DoesNotContain("secret", File.ReadAllText(clean + ":Zone.Identifier"));

        var zip = BatchConverter.Run([macros], options with { Zip = true }, _ => { }, (_, _) => { }, TestContext.Current.CancellationToken);
        Assert.True(InternetMark.Has(zip!.OutputPath!));
    }
}
