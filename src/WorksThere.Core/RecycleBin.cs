using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace WorksThere.Core;

public enum RecycleResult
{
    /// <summary>The file is in the Recycle Bin.</summary>
    Moved,

    /// <summary>There is no Recycle Bin for this file, as on many USB sticks and network drives. It's still where it was.</summary>
    NoBin,

    /// <summary>Something else went wrong, such as another program using the file. It's still where it was.</summary>
    Failed,
}

/// <summary>Moves files to the Recycle Bin, and never deletes one for good.</summary>
public static partial class RecycleBin
{
    /// <summary>What does the work. Tests use a folder of their own.</summary>
    public static Func<string, RecycleResult> Send { get; set; } = SendOnWindows;

    private const int Quiet = 0x4 | 0x10 | 0x200 | 0x400; // No windows of any kind.
    private const int OnlyThisFile = 0x2000; // Windows would take the folder "page_files" along with "page.html".
    private const int KeepsUndo = 0x40;
    private const int Recycle = 0x80000;
    private const int StopsAtProblems = 0x100000;
    private static readonly Guid FileOperation = new("3ad05575-8857-4850-9277-11b85bdb8e09");
    private static readonly Guid ShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");

    private static RecycleResult SendOnWindows(string path)
    {
        if (!OperatingSystem.IsWindows())
            return RecycleResult.NoBin;
        // Windows only does this on a thread of the older kind.
        var result = RecycleResult.Failed;
        var thread = new Thread(() =>
        {
            try
            {
                result = Move(path);
            }
            catch (Exception e) when (e is COMException or InvalidCastException or ArgumentException or IOException or UnauthorizedAccessException)
            {
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        // The new file still has to take its place, whatever Windows said.
        return File.Exists(path) ? result == RecycleResult.Moved ? RecycleResult.Failed : result : RecycleResult.Moved;
    }

    private static RecycleResult Move(string path)
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(FileOperation, 0, 1, typeof(IFileOperation).GUID, out var operation));
        try
        {
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(path, 0, ShellItem, out var item));
            try
            {
                var watcher = new Watcher();
                Marshal.ThrowExceptionForHR(operation.SetOperationFlags(Quiet | OnlyThisFile | KeepsUndo | Recycle | StopsAtProblems));
                Marshal.ThrowExceptionForHR(operation.DeleteItem(item, watcher));
                var code = operation.PerformOperations();
                return watcher.HasNoBin ? RecycleResult.NoBin : code >= 0 ? RecycleResult.Moved : RecycleResult.Failed;
            }
            finally
            {
                Marshal.Release(item);
            }
        }
        finally
        {
            ((ComObject)(object)operation).FinalRelease();
        }
    }

    /// <summary>Windows asks this before it deletes something. Without a Recycle Bin it would be gone for good, so then the answer is no.</summary>
    [GeneratedComClass]
    internal sealed partial class Watcher : IFileOperationProgressSink
    {
        private const int GoesToBin = 0x80;
        private const int Abort = unchecked((int)0x80004004);

        public bool HasNoBin { get; private set; }

        public int PreDeleteItem(int flags, nint item)
        {
            HasNoBin = (flags & GoesToBin) == 0;
            return HasNoBin ? Abort : 0;
        }

        public int StartOperations() => 0;
        public int FinishOperations(int result) => 0;
        public int PreRenameItem(int flags, nint item, nint name) => 0;
        public int PostRenameItem(int flags, nint item, nint name, int result, nint made) => 0;
        public int PreMoveItem(int flags, nint item, nint folder, nint name) => 0;
        public int PostMoveItem(int flags, nint item, nint folder, nint name, int result, nint made) => 0;
        public int PreCopyItem(int flags, nint item, nint folder, nint name) => 0;
        public int PostCopyItem(int flags, nint item, nint folder, nint name, int result, nint made) => 0;
        public int PostDeleteItem(int flags, nint item, int result, nint made) => 0;
        public int PreNewItem(int flags, nint folder, nint name) => 0;
        public int PostNewItem(int flags, nint folder, nint name, nint template, int attributes, int result, nint made) => 0;
        public int UpdateProgress(uint total, uint done) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(
        in Guid kind, nint outer, int context, in Guid id,
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IFileOperation>))] out IFileOperation operation);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint context, in Guid id, out nint item);
}

// As they are in Windows' own headers. The order of the methods matters, so the ones that aren't used are listed too.

[GeneratedComInterface]
[Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
internal partial interface IFileOperation
{
    [PreserveSig] int Advise(IFileOperationProgressSink watcher, out int cookie);
    [PreserveSig] int Unadvise(int cookie);
    [PreserveSig] int SetOperationFlags(int flags);
    [PreserveSig] int SetProgressMessage(nint message);
    [PreserveSig] int SetProgressDialog(nint dialog);
    [PreserveSig] int SetProperties(nint properties);
    [PreserveSig] int SetOwnerWindow(nint window);
    [PreserveSig] int ApplyPropertiesToItem(nint item);
    [PreserveSig] int ApplyPropertiesToItems(nint items);
    [PreserveSig] int RenameItem(nint item, nint name, IFileOperationProgressSink? watcher);
    [PreserveSig] int RenameItems(nint items, nint name);
    [PreserveSig] int MoveItem(nint item, nint folder, nint name, IFileOperationProgressSink? watcher);
    [PreserveSig] int MoveItems(nint items, nint folder);
    [PreserveSig] int CopyItem(nint item, nint folder, nint name, IFileOperationProgressSink? watcher);
    [PreserveSig] int CopyItems(nint items, nint folder);
    [PreserveSig] int DeleteItem(nint item, IFileOperationProgressSink? watcher);
    [PreserveSig] int DeleteItems(nint items);
    [PreserveSig] int NewItem(nint folder, int attributes, nint name, nint template, IFileOperationProgressSink? watcher);
    [PreserveSig] int PerformOperations();
    [PreserveSig] int GetAnyOperationsAborted(out int aborted);
}

[GeneratedComInterface]
[Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2")]
internal partial interface IFileOperationProgressSink
{
    [PreserveSig] int StartOperations();
    [PreserveSig] int FinishOperations(int result);
    [PreserveSig] int PreRenameItem(int flags, nint item, nint name);
    [PreserveSig] int PostRenameItem(int flags, nint item, nint name, int result, nint made);
    [PreserveSig] int PreMoveItem(int flags, nint item, nint folder, nint name);
    [PreserveSig] int PostMoveItem(int flags, nint item, nint folder, nint name, int result, nint made);
    [PreserveSig] int PreCopyItem(int flags, nint item, nint folder, nint name);
    [PreserveSig] int PostCopyItem(int flags, nint item, nint folder, nint name, int result, nint made);
    [PreserveSig] int PreDeleteItem(int flags, nint item);
    [PreserveSig] int PostDeleteItem(int flags, nint item, int result, nint made);
    [PreserveSig] int PreNewItem(int flags, nint folder, nint name);
    [PreserveSig] int PostNewItem(int flags, nint folder, nint name, nint template, int attributes, int result, nint made);
    [PreserveSig] int UpdateProgress(uint total, uint done);
    [PreserveSig] int ResetTimer();
    [PreserveSig] int PauseTimer();
    [PreserveSig] int ResumeTimer();
}
