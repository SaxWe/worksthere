using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace WorksThere.Menu;

// The parts of Windows that a File Explorer command talks to, as they are in Windows' own headers.
// The order of the methods matters, so the ones that aren't used are listed too.

[GeneratedComInterface]
[Guid("00000001-0000-0000-C000-000000000046")]
internal partial interface IClassFactory
{
    [PreserveSig] int CreateInstance(nint outer, in Guid id, out nint instance);
    [PreserveSig] int LockServer([MarshalAs(UnmanagedType.Bool)] bool locked);
}

[GeneratedComInterface]
[Guid("a08ce4d0-fa25-44ab-b57c-c7b1c323e0b9")]
internal partial interface IExplorerCommand
{
    [PreserveSig] int GetTitle(IShellItemArray? items, out nint title);
    [PreserveSig] int GetIcon(IShellItemArray? items, out nint icon);
    [PreserveSig] int GetToolTip(IShellItemArray? items, out nint tip);
    [PreserveSig] int GetCanonicalName(out Guid name);
    [PreserveSig] int GetState(IShellItemArray? items, [MarshalAs(UnmanagedType.Bool)] bool canBeSlow, out int state);
    [PreserveSig] int Invoke(IShellItemArray? items, nint context);
    [PreserveSig] int GetFlags(out int flags);
    [PreserveSig] int EnumSubCommands(out nint commands);
}

[GeneratedComInterface]
[Guid("b63ea76d-1f85-456f-a19c-48159efa858b")]
internal partial interface IShellItemArray
{
    [PreserveSig] int BindToHandler(nint context, in Guid handler, in Guid id, out nint result);
    [PreserveSig] int GetPropertyStore(int flags, in Guid id, out nint store);
    [PreserveSig] int GetPropertyDescriptionList(nint key, in Guid id, out nint list);
    [PreserveSig] int GetAttributes(int flags, int mask, out int attributes);
    [PreserveSig] int GetCount(out int count);
    [PreserveSig] int GetItemAt(int index, out IShellItem? item);
    [PreserveSig] int EnumItems(out nint items);
}

[GeneratedComInterface]
[Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
internal partial interface IShellItem
{
    [PreserveSig] int BindToHandler(nint context, in Guid handler, in Guid id, out nint result);
    [PreserveSig] int GetParent(out IShellItem? parent);
    [PreserveSig] int GetDisplayName(uint kind, out nint name);
    [PreserveSig] int GetAttributes(int mask, out int attributes);
    [PreserveSig] int Compare(IShellItem? other, int hint, out int order);
}
