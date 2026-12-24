using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ImageMagick;

namespace WorksThere.Core;

/// <summary>A PDF that can't be opened, with the reason in plain words.</summary>
internal sealed class PdfException(string message) : Exception(message);

/// <summary>An open PDF. The work is done by PDFium, the library Chrome shows PDFs with.</summary>
internal sealed unsafe partial class PdfFile : IDisposable
{
    public const double PointsPerInch = 72;
    private const double MostPixels = 60_000_000; // A page can claim to be as large as a house.
    private const long LargestInput = 1_500_000_000;

    // PDFium can only do one thing at a time.
    private static readonly Lock Gate = new();
    private static bool _isStarted;

    private nint _document;

    /// <summary>The file itself, kept here because PDFium reads from it while the PDF is open.</summary>
    private byte[]? Data { get; set; }

    private PdfFile()
    {
    }

    public static bool HasSignature(ReadOnlySpan<byte> start) => start.IndexOf("%PDF-"u8) >= 0;

    public static PdfFile Open(string path)
    {
        if (new FileInfo(path).Length > LargestInput)
            throw new PdfException("This PDF is too large to open.");
        var data = GC.AllocateUninitializedArray<byte>((int)new FileInfo(path).Length, pinned: true);
        using (var file = File.OpenRead(path))
            file.ReadExactly(data);
        if (!HasSignature(data.AsSpan(0, Math.Min(data.Length, 1024))))
            throw new PdfException("This isn't a PDF WorksThere can open.");

        lock (Gate)
        {
            Start();
            var document = FPDF_LoadMemDocument64((nint)Unsafe.AsPointer(ref data[0]), (nuint)data.Length, 0);
            if (document == 0)
            {
                throw new PdfException(FPDF_GetLastError().Value switch
                {
                    4 => "This PDF has a password. Save a copy without one first, then try again.",
                    5 => "This PDF is protected in a way WorksThere can't open.",
                    _ => "This PDF couldn't be read. It may be damaged or incomplete.",
                });
            }
            var pdf = new PdfFile { _document = document, Data = data, Pages = FPDF_GetPageCount(document) };
            if (pdf.Pages > 0)
                return pdf;
            pdf.Dispose();
            throw new PdfException("This PDF has no pages.");
        }
    }

    public static PdfFile Create()
    {
        lock (Gate)
        {
            Start();
            return new() { _document = FPDF_CreateNewDocument() };
        }
    }

    public int Pages { get; private set; }

    /// <summary>True when the PDF has bookmarks or fields to type in, which don't survive being put in another PDF.</summary>
    public bool HasExtras
    {
        get
        {
            lock (Gate)
                return FPDF_GetFormType(_document) != 0 || FPDFBookmark_GetFirstChild(_document, 0) != 0;
        }
    }

    /// <summary>Draws a page as it would be printed at this many dots per inch.</summary>
    public MagickImage Render(int page, double dotsPerInch)
    {
        lock (Gate)
        {
            var open = FPDF_LoadPage(_document, page);
            if (open == 0)
                throw new PdfException($"Page {page + 1} of this PDF couldn't be read.");
            try
            {
                double width = FPDF_GetPageWidthF(open), height = FPDF_GetPageHeightF(open);
                var scale = Math.Min(dotsPerInch / PointsPerInch, Math.Sqrt(MostPixels / Math.Max(1, width * height)));
                var (across, down) = (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
                var pixels = new byte[across * 4 * down];
                pixels.AsSpan().Fill(255); // White paper.
                fixed (byte* first = pixels)
                {
                    var bitmap = FPDFBitmap_CreateEx(across, down, 3, (nint)first, across * 4);
                    if (bitmap == 0)
                        throw new PdfException($"Page {page + 1} of this PDF couldn't be shown.");
                    FPDF_RenderPageBitmap(bitmap, open, 0, 0, across, down, 0, 1); // With notes and filled in fields.
                    FPDFBitmap_Destroy(bitmap);
                }
                return new(pixels, new PixelReadSettings((uint)across, (uint)down, StorageType.Char, "BGRP"));
            }
            finally
            {
                FPDF_ClosePage(open);
            }
        }
    }

    public void Add(PdfFile other)
    {
        lock (Gate)
        {
            if (FPDF_ImportPagesByIndex(_document, other._document, null, new(0), Pages) == 0)
                throw new PdfException("The pages of this PDF couldn't be copied. It may be damaged.");
            Pages = FPDF_GetPageCount(_document);
        }
    }

    /// <summary>Adds a page with one JPG on it. The JPG is stored as it is, so it loses nothing.</summary>
    /// <param name="page">The page's size, and where the picture goes on it, in points.</param>
    public void Add(byte[] jpeg, PdfPage page)
    {
        lock (Gate)
        {
            var open = FPDFPage_New(_document, Pages, page.Width, page.Height);
            try
            {
                var picture = FPDFPageObj_NewImageObj(_document);
                var memory = GCHandle.Alloc(jpeg);
                try
                {
                    var access = new FileAccess { Length = new((nuint)jpeg.Length), GetBlock = &ReadBlock, Parameter = GCHandle.ToIntPtr(memory) };
                    if (FPDFImageObj_LoadJpegFileInline(0, 0, picture, &access) == 0)
                    {
                        FPDFPageObj_Destroy(picture);
                        throw new PdfException("This picture couldn't be put in a PDF.");
                    }
                }
                finally
                {
                    memory.Free();
                }
                FPDFImageObj_SetMatrix(picture, page.PictureWidth, 0, 0, page.PictureHeight, page.Left, page.Top);
                FPDFPage_InsertObject(open, picture);
                FPDFPage_GenerateContent(open);
                Pages++;
            }
            finally
            {
                FPDF_ClosePage(open);
            }
        }
    }

    public void Save(string path)
    {
        using var file = File.Create(path);
        var target = new Target(file);
        var handle = GCHandle.Alloc(target);
        try
        {
            lock (Gate)
            {
                var write = new FileWrite { Version = 1, WriteBlock = &WriteBlock, Target = GCHandle.ToIntPtr(handle) };
                var worked = FPDF_SaveAsCopy(_document, &write, new(2)) != 0;
                if (target.Problem is { } problem)
                    throw new IOException(problem.Message, problem);
                if (!worked)
                    throw new PdfException("The PDF couldn't be made.");
            }
        }
        finally
        {
            handle.Free();
        }
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (_document != 0)
                FPDF_CloseDocument(_document);
            _document = 0;
            Data = null;
        }
    }

    private static void Start()
    {
        if (!_isStarted)
            FPDF_InitLibrary();
        _isStarted = true;
    }

    private sealed class Target(Stream file)
    {
        public Stream File { get; } = file;
        public Exception? Problem { get; set; }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAccess
    {
        public CULong Length;
        public delegate* unmanaged<nint, CULong, byte*, CULong, int> GetBlock;
        public nint Parameter;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileWrite
    {
        public int Version;
        public delegate* unmanaged<FileWrite*, byte*, CULong, int> WriteBlock;
        public nint Target; // Not PDFium's. It gets the address of all this back, so more can follow.
    }

    [UnmanagedCallersOnly]
    private static int ReadBlock(nint parameter, CULong position, byte* buffer, CULong size)
    {
        var data = (byte[])GCHandle.FromIntPtr(parameter).Target!;
        if (position.Value + size.Value > (nuint)data.Length)
            return 0;
        data.AsSpan((int)position.Value, (int)size.Value).CopyTo(new Span<byte>(buffer, (int)size.Value));
        return 1;
    }

    [UnmanagedCallersOnly]
    private static int WriteBlock(FileWrite* write, byte* data, CULong size)
    {
        var target = (Target)GCHandle.FromIntPtr(write->Target).Target!;
        try
        {
            target.File.Write(new ReadOnlySpan<byte>(data, (int)size.Value));
            return 1;
        }
        catch (Exception e) // It must not reach PDFium. Save reports it.
        {
            target.Problem = e;
            return 0;
        }
    }

    private const string Library = "pdfium";

    [LibraryImport(Library)] private static partial void FPDF_InitLibrary();
    [LibraryImport(Library)] private static partial nint FPDF_LoadMemDocument64(nint data, nuint size, nint password);
    [LibraryImport(Library)] private static partial CULong FPDF_GetLastError();
    [LibraryImport(Library)] private static partial nint FPDF_CreateNewDocument();
    [LibraryImport(Library)] private static partial void FPDF_CloseDocument(nint document);
    [LibraryImport(Library)] private static partial int FPDF_GetPageCount(nint document);
    [LibraryImport(Library)] private static partial int FPDF_GetFormType(nint document);
    [LibraryImport(Library)] private static partial nint FPDFBookmark_GetFirstChild(nint document, nint bookmark);
    [LibraryImport(Library)] private static partial nint FPDF_LoadPage(nint document, int page);
    [LibraryImport(Library)] private static partial void FPDF_ClosePage(nint page);
    [LibraryImport(Library)] private static partial float FPDF_GetPageWidthF(nint page);
    [LibraryImport(Library)] private static partial float FPDF_GetPageHeightF(nint page);
    [LibraryImport(Library)] private static partial nint FPDFBitmap_CreateEx(int width, int height, int format, nint pixels, int stride);
    [LibraryImport(Library)] private static partial void FPDFBitmap_Destroy(nint bitmap);
    [LibraryImport(Library)] private static partial void FPDF_RenderPageBitmap(nint bitmap, nint page, int x, int y, int width, int height, int rotate, int flags);
    [LibraryImport(Library)] private static partial int FPDF_ImportPagesByIndex(nint target, nint source, int* pages, CULong count, int index);
    [LibraryImport(Library)] private static partial nint FPDFPage_New(nint document, int index, double width, double height);
    [LibraryImport(Library)] private static partial nint FPDFPageObj_NewImageObj(nint document);
    [LibraryImport(Library)] private static partial void FPDFPageObj_Destroy(nint item);
    [LibraryImport(Library)] private static partial int FPDFImageObj_LoadJpegFileInline(nint pages, int count, nint picture, FileAccess* access);
    [LibraryImport(Library)] private static partial int FPDFImageObj_SetMatrix(nint picture, double a, double b, double c, double d, double e, double f);
    [LibraryImport(Library)] private static partial void FPDFPage_InsertObject(nint page, nint item);
    [LibraryImport(Library)] private static partial int FPDFPage_GenerateContent(nint page);
    [LibraryImport(Library)] private static partial int FPDF_SaveAsCopy(nint document, FileWrite* write, CULong flags);
}
