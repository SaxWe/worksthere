using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace WorksThere.Core;

/// <summary>
/// Has Word, PowerPoint, Excel or LibreOffice save a file as a PDF or as the newer kind of file. They come with the PC, not with
/// WorksThere, because only they know how these files should look, and they are very large.
/// </summary>
// The packaged app keeps all of what "dynamic" uses. See WorksThere.App.csproj. A "dynamic" passed to a method of .NET has
// to be cast first. Otherwise the method is looked up while running, and may have been left out.
[UnconditionalSuppressMessage("Trimming", "IL2026")]
[UnconditionalSuppressMessage("Trimming", "IL2067")]
internal static class OfficeApp
{
    public const string Link = "https://www.libreoffice.org/download/download-libreoffice/";

    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);
    private static readonly string[] SlideExtensions = [".pptx", ".ppt", ".pptm", ".ppsx", ".odp"];

    /// <summary>Makes the kind of file that the output's ending says. Returns false if that didn't work.</summary>
    internal delegate bool Maker(string input, string output, CancellationToken cancel);

    public static void Make(string path, string output, CancellationToken cancel)
    {
        var makers = Find(path);
        // LibreOffice is told not to get anything. Word can't be, so it doesn't get such a file.
        if (OfficeLinks.AreIn(path) && FindLibreOffice() is null && makers.Count > 0)
            throw new DocumentException("This older file gets a picture or text from the internet or another PC, so it wasn't opened. Save it as .docx in Word, then convert that.");
        Make(path, output, makers, cancel);
    }

    internal static void Make(string path, string output, IReadOnlyList<Maker> makers, CancellationToken cancel)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        using (var file = File.OpenRead(path))
        {
            var start = new byte[4];
            // Newer files are zips. With a password they are packed in the old kind of file.
            if (file.ReadAtLeast(start, 4, throwOnEndOfStream: false) == 4 && start is [0xD0, 0xCF, 0x11, 0xE0]
                && extension is ".docx" or ".docm" or ".pptx" or ".pptm" or ".ppsx")
                throw new DocumentException("This file has a password. Open it in the app it was made with and save a copy without one.");
        }
        if (makers.Count == 0)
            throw new DocumentException(Missing(path)) { Link = Link };

        // They get a copy, so nothing happens to the original and no extra files appear beside it.
        using var scratch = new ScratchFolder();
        var copy = Path.Combine(scratch.Path, "document" + extension);
        File.Copy(path, copy);
        File.SetAttributes(copy, FileAttributes.Normal);
        OfficeLinks.Remove(copy, cancel);
        foreach (var make in makers)
        {
            if (make(copy, output, cancel) && File.Exists(output) && new FileInfo(output).Length > 0)
                return;
            cancel.ThrowIfCancellationRequested();
        }
        throw new DocumentException("This file couldn't be opened. It may be damaged, or have a password.");
    }

    /// <summary>Says what to install when nothing on this PC can open the file.</summary>
    internal static string Missing(string path) =>
        $"This needs {(IsSlides(path) ? "Microsoft PowerPoint" : "Microsoft Word")} or LibreOffice on this PC. LibreOffice is free. Install it, then convert this file.";

    private static bool IsPdf(string path) => Path.GetExtension(path) == PdfFormat.Extension;

    private static bool IsSlides(string path) => SlideExtensions.Has(path);

    public static bool CanRead(string path) => Find(path).Count > 0;

    private static IReadOnlyList<Maker> Find(string path)
    {
        List<Maker> makers = [];
        if (OperatingSystem.IsWindows() && !(OfficeLinks.AreIn(path) && FindLibreOffice() is not null) && MicrosoftMaker(path) is { } microsoft)
            makers.Add(microsoft);
        if (FindLibreOffice() is { } program)
            makers.Add((input, output, cancel) => RunLibreOffice(program, input, output, cancel));
        return makers;
    }

    internal static string? FindLibreOffice()
    {
        if (!OperatingSystem.IsWindows())
            return new[] { "/usr/bin/soffice", "/Applications/LibreOffice.app/Contents/MacOS/soffice" }.FirstOrDefault(File.Exists);
        IEnumerable<string?> folders =
        [
            Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\LibreOffice\UNO\InstallPath", "", null) as string,
            Registry.GetValue(@"HKEY_CURRENT_USER\SOFTWARE\LibreOffice\UNO\InstallPath", "", null) as string,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "LibreOffice", "program"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "LibreOffice", "program"),
        ];
        // The .com one waits until the work is done.
        return folders.OfType<string>().Select(f => Path.Combine(f, "soffice.com")).FirstOrDefault(File.Exists);
    }

    private static bool RunLibreOffice(string program, string input, string output, CancellationToken cancel)
    {
        // Its own settings, so an open LibreOffice isn't disturbed and macros stay off.
        using var profile = new ScratchFolder();
        var user = Directory.CreateDirectory(Path.Combine(profile.Path, "user")).FullName;
        // Files can point to pictures on the internet. This leaves them out.
        File.WriteAllText(Path.Combine(user, "registrymodifications.xcu"), """
            <?xml version="1.0" encoding="UTF-8"?>
            <oor:items xmlns:oor="http://openoffice.org/2001/registry" xmlns:xs="http://www.w3.org/2001/XMLSchema" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">
            <item oor:path="/org.openoffice.Office.Common/Security/Scripting"><prop oor:name="BlockUntrustedRefererLinks" oor:op="fuse"><value>true</value></prop></item>
            <item oor:path="/org.openoffice.Office.Common/Security/Scripting"><prop oor:name="DisableMacrosExecution" oor:op="fuse"><value>true</value></prop></item>
            </oor:items>
            """);
        var start = new ProcessStartInfo(program) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in (string[])
            ["-env:UserInstallation=" + new Uri(profile.Path).AbsoluteUri, "--headless", "--norestore", "--convert-to", Path.GetExtension(output)[1..], "--outdir", Path.GetDirectoryName(input)!, input])
            start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start)!;
            // Nothing in its messages is needed, but they must be read or it would wait.
            process.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, _) => { };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            var clock = Stopwatch.StartNew();
            while (!process.WaitForExit(100))
            {
                if (!cancel.IsCancellationRequested && clock.Elapsed < Longest)
                    continue;
                process.Kill(entireProcessTree: true);
                process.WaitForExit();
                cancel.ThrowIfCancellationRequested();
                return false;
            }
        }
        catch (Win32Exception)
        {
            return false;
        }
        var made = Path.ChangeExtension(input, Path.GetExtension(output));
        if (!File.Exists(made))
            return false;
        File.Move(made, output, overwrite: true);
        return true;
    }

    [SupportedOSPlatform("windows")]
    private static Maker? MicrosoftMaker(string path)
    {
        var isSlides = IsSlides(path);
        var isSheet = DocumentFormats.SheetExtensions.Has(path);
        if (Type.GetTypeFromProgID(isSlides ? "PowerPoint.Application" : isSheet ? "Excel.Application" : "Word.Application") is not { } type)
            return null;
        return (input, output, cancel) =>
        {
            var name = isSlides ? "POWERPNT" : isSheet ? "EXCEL" : "WINWORD";
            var before = Running(name);
            var worked = false;
            // Office apps only answer the kind of thread that windows use.
            var thread = new Thread(() =>
            {
                try
                {
                    if (isSlides)
                        RunPowerPoint(type, input, output, wasOpen: before.Count > 0);
                    else if (isSheet)
                        RunExcel(type, input, output);
                    else
                        RunWord(type, input, output);
                    worked = true;
                }
                catch (Exception e) when (e is COMException or TargetInvocationException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
                {
                    // LibreOffice gets a try, if it's there.
                }
            }) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            var clock = Stopwatch.StartNew();
            while (!thread.Join(100))
            {
                if (!cancel.IsCancellationRequested && clock.Elapsed < Longest)
                    continue;
                // Only the one started for this. PowerPoint uses the one that is already open, which must stay.
                if (!isSlides || before.Count == 0)
                    Close(name, before);
                thread.Join(TimeSpan.FromSeconds(5));
                cancel.ThrowIfCancellationRequested();
                return false;
            }
            return worked;
        };
    }

    private const int NoMacros = 3;

    [SupportedOSPlatform("windows")]
    private static void RunWord(Type type, string input, string output)
    {
        dynamic word = Activator.CreateInstance(type)!;
        try
        {
            word.Visible = false;
            word.DisplayAlerts = 0;
            word.AutomationSecurity = NoMacros;
            // A wrong password makes a locked file fail instead of asking behind the window. Others ignore it.
            dynamic document = word.Documents.Open(
                FileName: input, ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false, PasswordDocument: "worksthere");
            if (IsPdf(output))
                document.ExportAsFixedFormat(OutputFileName: output, ExportFormat: 17, OpenAfterExport: false);
            else
                document.SaveAs2(FileName: output, FileFormat: 12, AddToRecentFiles: false);
            document.Close(SaveChanges: 0);
        }
        finally
        {
            word.Quit(SaveChanges: 0);
            Marshal.FinalReleaseComObject((object)word);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void RunExcel(Type type, string input, string output)
    {
        dynamic excel = Activator.CreateInstance(type)!;
        try
        {
            excel.Visible = false;
            excel.DisplayAlerts = false;
            excel.AutomationSecurity = NoMacros;
            dynamic book = excel.Workbooks.Open(Filename: input, UpdateLinks: 0, ReadOnly: true, Password: "worksthere", AddToMru: false);
            book.SaveAs(Filename: output, FileFormat: 51, AddToMru: false);
            book.Close(SaveChanges: false);
        }
        finally
        {
            excel.Quit();
            Marshal.FinalReleaseComObject((object)excel);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void RunPowerPoint(Type type, string input, string output, bool wasOpen)
    {
        dynamic powerPoint = Activator.CreateInstance(type)!;
        var security = powerPoint.AutomationSecurity;
        try
        {
            powerPoint.AutomationSecurity = NoMacros;
            dynamic slides = powerPoint.Presentations.Open(FileName: input, ReadOnly: -1, Untitled: 0, WithWindow: 0);
            slides.SaveAs(FileName: output, FileFormat: IsPdf(output) ? 32 : 24);
            slides.Close();
        }
        finally
        {
            if (wasOpen)
                powerPoint.AutomationSecurity = security;
            else
                powerPoint.Quit();
            Marshal.FinalReleaseComObject((object)powerPoint);
        }
    }

    private static HashSet<int> Running(string name)
    {
        var processes = Process.GetProcessesByName(name);
        var ids = processes.Select(p => p.Id).ToHashSet();
        foreach (var process in processes)
            process.Dispose();
        return ids;
    }

    private static void Close(string name, HashSet<int> before)
    {
        foreach (var process in Process.GetProcessesByName(name))
        {
            using (process)
            {
                try
                {
                    // Without a window, so never one the person opened in the meantime.
                    if (!before.Contains(process.Id) && process.MainWindowHandle == 0)
                        process.Kill();
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                {
                    // It closed by itself.
                }
            }
        }
    }
}
