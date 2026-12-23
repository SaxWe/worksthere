using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace WorksThere.Core;

/// <summary>
/// Has Word, PowerPoint or LibreOffice save a file as a PDF. They come with the PC, not with
/// WorksThere, because only they know how these files should look, and they are very large.
/// </summary>
internal static class OfficeApp
{
    public const string Link = "https://www.libreoffice.org/download/download-libreoffice/";

    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);
    private static readonly string[] SlideExtensions = [".pptx", ".ppt", ".pptm", ".ppsx", ".odp"];

    /// <summary>Makes a PDF. Returns false if that didn't work.</summary>
    internal delegate bool Maker(string input, string pdf, CancellationToken cancel);

    public static void MakePdf(string path, string pdf, CancellationToken cancel) => MakePdf(path, pdf, Find(path), cancel);

    internal static void MakePdf(string path, string pdf, IReadOnlyList<Maker> makers, CancellationToken cancel)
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
            throw new DocumentException($"This needs {(IsSlides(path) ? "Microsoft PowerPoint" : "Microsoft Word")} or LibreOffice on this PC. LibreOffice is free. Install it, then convert again.") { Link = Link };

        // They get a copy, so nothing happens to the original and no extra files appear beside it.
        using var scratch = new ScratchFolder();
        var copy = Path.Combine(scratch.Path, "document" + extension);
        File.Copy(path, copy);
        File.SetAttributes(copy, FileAttributes.Normal);
        foreach (var make in makers)
        {
            if (make(copy, pdf, cancel) && File.Exists(pdf) && new FileInfo(pdf).Length > 0)
                return;
            cancel.ThrowIfCancellationRequested();
        }
        throw new DocumentException("This file couldn't be opened. It may be damaged, or have a password.");
    }

    private static bool IsSlides(string path) => SlideExtensions.Has(path);

    public static bool CanRead(string path) => Find(path).Count > 0;

    private static IReadOnlyList<Maker> Find(string path)
    {
        List<Maker> makers = [];
        if (OperatingSystem.IsWindows() && MicrosoftMaker(IsSlides(path)) is { } microsoft)
            makers.Add(microsoft);
        if (FindLibreOffice() is { } program)
            makers.Add((input, pdf, cancel) => RunLibreOffice(program, input, pdf, cancel));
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

    private static bool RunLibreOffice(string program, string input, string pdf, CancellationToken cancel)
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
            ["-env:UserInstallation=" + new Uri(profile.Path).AbsoluteUri, "--headless", "--norestore", "--convert-to", "pdf", "--outdir", Path.GetDirectoryName(input)!, input])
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
        var made = Path.ChangeExtension(input, ".pdf");
        if (!File.Exists(made))
            return false;
        File.Move(made, pdf, overwrite: true);
        return true;
    }

    [SupportedOSPlatform("windows")]
    private static Maker? MicrosoftMaker(bool isSlides)
    {
        if (Type.GetTypeFromProgID(isSlides ? "PowerPoint.Application" : "Word.Application") is not { } type)
            return null;
        return (input, pdf, cancel) =>
        {
            var name = isSlides ? "POWERPNT" : "WINWORD";
            var before = Running(name);
            var worked = false;
            // Office apps only answer the kind of thread that windows use.
            var thread = new Thread(() =>
            {
                try
                {
                    if (isSlides)
                        RunPowerPoint(type, input, pdf, wasOpen: before.Count > 0);
                    else
                        RunWord(type, input, pdf);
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
    private static void RunWord(Type type, string input, string pdf)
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
            document.ExportAsFixedFormat(OutputFileName: pdf, ExportFormat: 17, OpenAfterExport: false);
            document.Close(SaveChanges: 0);
        }
        finally
        {
            word.Quit(SaveChanges: 0);
            Marshal.FinalReleaseComObject(word);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void RunPowerPoint(Type type, string input, string pdf, bool wasOpen)
    {
        dynamic powerPoint = Activator.CreateInstance(type)!;
        var security = powerPoint.AutomationSecurity;
        try
        {
            powerPoint.AutomationSecurity = NoMacros;
            dynamic slides = powerPoint.Presentations.Open(FileName: input, ReadOnly: -1, Untitled: 0, WithWindow: 0);
            slides.SaveAs(FileName: pdf, FileFormat: 32);
            slides.Close();
        }
        finally
        {
            if (wasOpen)
                powerPoint.AutomationSecurity = security;
            else
                powerPoint.Quit();
            Marshal.FinalReleaseComObject(powerPoint);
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
