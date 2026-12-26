using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace WorksThere.Menu;

/// <summary>"Open in WorksThere" in the main right-click menu of Windows 11.</summary>
[GeneratedComClass]
internal sealed partial class OpenCommand : IExplorerCommand
{
    /// <summary>Also in packaging/menu/AppxManifest.xml.</summary>
    public static readonly Guid Id = new("6f0c4a0e-1f7b-4e53-9f0a-3c1a3f0f7d52");

    private const int Ok = 0;
    private const int Failed = unchecked((int)0x80004005);
    private const int NotImplemented = unchecked((int)0x80004001);
    private const uint FilePath = 0x80058000;

    // Windows allows about 32,000 characters. More files than fit are handed over in several rounds,
    // and the app collects them in one window.
    private const int LongestCommand = 30_000;

    public int GetTitle(IShellItemArray? items, out nint title)
    {
        title = Marshal.StringToCoTaskMemUni("Open in WorksThere");
        return Ok;
    }

    public int GetIcon(IShellItemArray? items, out nint icon)
    {
        icon = Marshal.StringToCoTaskMemUni(Library.App);
        return Ok;
    }

    public int GetToolTip(IShellItemArray? items, out nint tip)
    {
        tip = 0;
        return NotImplemented;
    }

    public int GetCanonicalName(out Guid name)
    {
        name = Id;
        return Ok;
    }

    public int GetState(IShellItemArray? items, bool canBeSlow, out int state)
    {
        const int shown = 0, hidden = 2;
        // The manifest lists the file types it's shown for. The Store's package is always registered, so there the
        // choice in Settings hides the entry instead.
        state = Library.IsFromStore && !StoreMenu.IsOn(Library.Package) ? hidden : shown;
        return Ok;
    }

    public int Invoke(IShellItemArray? items, nint context)
    {
        try
        {
            if (items is null || items.GetCount(out var count) != Ok)
                return Failed;
            var round = new List<string>();
            var length = 0;
            for (var i = 0; i < count; i++)
            {
                if (items.GetItemAt(i, out var item) != Ok || item is null || item.GetDisplayName(FilePath, out var text) != Ok)
                    continue;
                var path = Marshal.PtrToStringUni(text)!;
                Marshal.FreeCoTaskMem(text);
                if (length + path.Length > LongestCommand)
                {
                    Open(round);
                    round.Clear();
                    length = 0;
                }
                round.Add(path);
                length += path.Length + 3;
            }
            if (round.Count > 0)
                Open(round);
            return Ok;
        }
        catch (Exception)
        {
            return Failed; // An error must never reach File Explorer.
        }
    }

    private static void Open(List<string> paths) => Process.Start(new ProcessStartInfo(Library.App, paths) { UseShellExecute = false })?.Dispose();

    public int GetFlags(out int flags)
    {
        flags = 0;
        return Ok;
    }

    public int EnumSubCommands(out nint commands)
    {
        commands = 0;
        return NotImplemented;
    }
}

[GeneratedComClass]
internal sealed partial class OpenCommandFactory : IClassFactory
{
    public int CreateInstance(nint outer, in Guid id, out nint instance)
    {
        instance = 0;
        const int noAggregation = unchecked((int)0x80040110);
        return outer != 0 ? noAggregation : Library.Give(new OpenCommand(), id, out instance);
    }

    public int LockServer(bool locked) => 0;
}

/// <summary>What Windows calls after it loads the library.</summary>
internal static unsafe partial class Library
{
    private static readonly StrategyBasedComWrappers Wrappers = new();

    /// <summary>The folder above this library's own. In the Store's package, that's the app's folder.</summary>
    public static string Package { get; } = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(OwnPath())!, ".."));

    public static bool IsFromStore { get; } = File.Exists(Path.Combine(Package, "WorksThere.exe"));

    /// <summary>The app. Its installer puts this library in "right-click-menu\(name)" next to the "current" folder.</summary>
    public static string App { get; } = Path.GetFullPath(Path.Combine(Package, IsFromStore ? "WorksThere.exe" : @"..\current\WorksThere.exe"));

    public static int Give(object thing, in Guid id, out nint instance)
    {
        var unknown = Wrappers.GetOrCreateComInterfaceForObject(thing, CreateComInterfaceFlags.None);
        var result = Marshal.QueryInterface(unknown, in id, out instance);
        Marshal.Release(unknown);
        return result;
    }

    [UnmanagedCallersOnly(EntryPoint = "DllGetClassObject")]
    private static int GetClassObject(Guid* classId, Guid* id, nint* result)
    {
        try
        {
            *result = 0;
            const int unknownClass = unchecked((int)0x80040111);
            if (*classId != OpenCommand.Id)
                return unknownClass;
            var code = Give(new OpenCommandFactory(), in *id, out var factory);
            *result = factory;
            return code;
        }
        catch (Exception)
        {
            return unchecked((int)0x80004005);
        }
    }

    // .NET can't be unloaded. Windows closes the process that holds this library when it's no longer used.
    [UnmanagedCallersOnly(EntryPoint = "DllCanUnloadNow")]
    private static int CanUnloadNow() => 1;

    private static string OwnPath()
    {
        const int byAddress = 4, leaveCount = 2;
        delegate* unmanaged<int> here = &CanUnloadNow;
        var text = stackalloc char[1024];
        if (!GetModuleHandleEx(byAddress | leaveCount, (nint)here, out var module))
            throw new InvalidOperationException();
        return new string(text, 0, GetModuleFileName(module, text, 1024));
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleExW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetModuleHandleEx(int flags, nint address, out nint module);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleFileNameW")]
    private static partial int GetModuleFileName(nint module, char* path, int size);
}
