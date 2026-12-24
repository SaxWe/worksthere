# Uses the entry in the main right-click menu of Windows 11 the way File Explorer does: it asks Windows for the
# command that the installed package registered, reads its name and icon, and runs it on a file.
param([Parameter(Mandatory)][string]$File)

$ErrorActionPreference = 'Stop'
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class MainMenuCheck
{
    [ComImport, Guid("a08ce4d0-fa25-44ab-b57c-c7b1c323e0b9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IExplorerCommand
    {
        void GetTitle(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] out string title);
        void GetIcon(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] out string icon);
        [PreserveSig] int GetToolTip(IntPtr items, out IntPtr tip);
        void GetCanonicalName(out Guid name);
        void GetState(IntPtr items, bool canBeSlow, out int state);
        void Invoke(IntPtr items, IntPtr context);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, out IntPtr item);

    [DllImport("shell32.dll", PreserveSig = false)]
    static extern void SHCreateShellItemArrayFromShellItem(IntPtr item, ref Guid id, out IntPtr items);

    public static string Run(string path)
    {
        var itemId = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        var arrayId = new Guid("b63ea76d-1f85-456f-a19c-48159efa858b");
        IntPtr item, items;
        SHCreateItemFromParsingName(path, IntPtr.Zero, ref itemId, out item);
        SHCreateShellItemArrayFromShellItem(item, ref arrayId, out items);
        var command = (IExplorerCommand)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("6f0c4a0e-1f7b-4e53-9f0a-3c1a3f0f7d52"), true));
        string title, icon;
        int state;
        command.GetTitle(items, out title);
        command.GetIcon(items, out icon);
        command.GetState(items, true, out state);
        if (state != 0) throw new Exception("The entry is hidden or off: " + state);
        command.Invoke(items, IntPtr.Zero);
        return title + "|" + icon;
    }
}
'@
$title, $icon = [MainMenuCheck]::Run($File) -split '\|'
if ($title -ne 'Open in WorksThere') { throw "The entry is called '$title'." }
if (-not (Test-Path $icon)) { throw "The icon is missing: $icon" }
Write-Host "'$title' ran, with the icon from $icon"
