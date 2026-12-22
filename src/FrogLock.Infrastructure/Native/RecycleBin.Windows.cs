using System.ComponentModel;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace FrogLock.Infrastructure.Native;

[SupportedOSPlatform("windows")]
internal static partial class RecycleBin
{
    private const int Ok = 0;
    private const int Abort = unchecked((int)0x80004004);
    private const uint InProcessServer = 1;

    private const uint NoWindows = 0x0004 | 0x0010 | 0x0200 | 0x0400;

    private const uint AllowUndo = 0x0040;
    private const uint RecycleOnDelete = 0x0008_0000;
    private const uint EarlyFailure = 0x0010_0000;

    private const uint WillRecycle = 0x80;

    private const uint FileSystemPath = 0x8005_8000;

    private static readonly Guid _fileOperation = new("3ad05575-8857-4850-9277-11b85bdb8e09");

    public static string? Send(string path)
    {
        string? recycled = null;
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                recycled = SendHere(Plain(path));
            }
#pragma warning disable CA1031
            catch (Exception exception)
#pragma warning restore CA1031
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
        })
        { IsBackground = true, Name = "FrogLock: Papelera" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
        return recycled;
    }

    private static string Plain(string path) =>
        path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase) ? @"\\" + path[8..] : path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;

    private static string? SendHere(string path)
    {
        Check(CoCreateInstance(_fileOperation, 0, InProcessServer, typeof(IFileOperation).GUID, out var operation), path);
        IShellItem? item = null;
        try
        {
            Check(SHCreateItemFromParsingName(path, 0, typeof(IShellItem).GUID, out item), path);
            var sink = new Sink();
            Check(operation.SetOperationFlags(NoWindows | AllowUndo | RecycleOnDelete | EarlyFailure), path);
            Check(operation.DeleteItem(item, sink), path);
            var result = operation.PerformOperations();
            if (sink.Refused)
            {
                return null;
            }

            Check(result, path);
            Check(sink.Result, path);
            return sink.Recycled ?? throw new IOException($"Windows no dijo dónde quedó «{path}».");
        }
        finally
        {
            Release(item);
            Release(operation);
        }
    }

    private static void Release(object? com) => (com as ComObject)?.FinalRelease();

    private static void Check(int result, string path)
    {
        if (result < 0)
        {
            throw new IOException($"Windows no pudo mandar «{path}» a la Papelera: {new Win32Exception(result).Message} (0x{result:X8})");
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid type, nint outer, uint context, in Guid contract, out IFileOperation operation);

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHCreateItemFromParsingName(string path, nint context, in Guid contract, out IShellItem item);

    [GeneratedComClass]
    internal sealed partial class Sink : IFileOperationProgressSink
    {
        public bool Refused { get; private set; }

        public int Result { get; private set; }

        public string? Recycled { get; private set; }

        public int StartOperations() => Ok;

        public int FinishOperations(int result) => Ok;

        public int PreRenameItem(uint flags, nint item, nint newName) => Ok;

        public int PostRenameItem(uint flags, nint item, nint newName, int result, nint created) => Ok;

        public int PreMoveItem(uint flags, nint item, nint destination, nint newName) => Ok;

        public int PostMoveItem(uint flags, nint item, nint destination, nint newName, int result, nint created) => Ok;

        public int PreCopyItem(uint flags, nint item, nint destination, nint newName) => Ok;

        public int PostCopyItem(uint flags, nint item, nint destination, nint newName, int result, nint created) => Ok;

        public int PreDeleteItem(uint flags, nint item)
        {
            Refused = (flags & WillRecycle) == 0;
            return Refused ? Abort : Ok;
        }

        public int PostDeleteItem(uint flags, nint item, int result, IShellItem? created)
        {
            Result = result;
            if (created is not null && created.GetDisplayName(FileSystemPath, out var name) >= 0)
            {
                Recycled = Marshal.PtrToStringUni(name);
                Marshal.FreeCoTaskMem(name);
            }

            return Ok;
        }

        public int PreNewItem(uint flags, nint destination, nint newName) => Ok;

        public int PostNewItem(uint flags, nint destination, nint newName, nint template, uint attributes, int result, nint created) => Ok;

        public int UpdateProgress(uint total, uint soFar) => Ok;

        public int ResetTimer() => Ok;

        public int PauseTimer() => Ok;

        public int ResumeTimer() => Ok;
    }

    [GeneratedComInterface]
    [Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
    internal partial interface IFileOperation
    {
        [PreserveSig]
        int Advise(IFileOperationProgressSink sink, out uint cookie);

        [PreserveSig]
        int Unadvise(uint cookie);

        [PreserveSig]
        int SetOperationFlags(uint flags);

        [PreserveSig]
        int SetProgressMessage(nint message);

        [PreserveSig]
        int SetProgressDialog(nint dialog);

        [PreserveSig]
        int SetProperties(nint properties);

        [PreserveSig]
        int SetOwnerWindow(nint window);

        [PreserveSig]
        int ApplyPropertiesToItem(nint item);

        [PreserveSig]
        int ApplyPropertiesToItems(nint items);

        [PreserveSig]
        int RenameItem(nint item, nint newName, nint sink);

        [PreserveSig]
        int RenameItems(nint items, nint newName);

        [PreserveSig]
        int MoveItem(nint item, nint destination, nint newName, nint sink);

        [PreserveSig]
        int MoveItems(nint items, nint destination);

        [PreserveSig]
        int CopyItem(nint item, nint destination, nint copyName, nint sink);

        [PreserveSig]
        int CopyItems(nint items, nint destination);

        [PreserveSig]
        int DeleteItem(IShellItem item, IFileOperationProgressSink? sink);

        [PreserveSig]
        int DeleteItems(nint items);

        [PreserveSig]
        int NewItem(nint destination, uint attributes, nint name, nint template, nint sink);

        [PreserveSig]
        int PerformOperations();

        [PreserveSig]
        int GetAnyOperationsAborted(out int aborted);
    }

    [GeneratedComInterface]
    [Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2")]
    internal partial interface IFileOperationProgressSink
    {
        [PreserveSig]
        int StartOperations();

        [PreserveSig]
        int FinishOperations(int result);

        [PreserveSig]
        int PreRenameItem(uint flags, nint item, nint newName);

        [PreserveSig]
        int PostRenameItem(uint flags, nint item, nint newName, int result, nint created);

        [PreserveSig]
        int PreMoveItem(uint flags, nint item, nint destination, nint newName);

        [PreserveSig]
        int PostMoveItem(uint flags, nint item, nint destination, nint newName, int result, nint created);

        [PreserveSig]
        int PreCopyItem(uint flags, nint item, nint destination, nint newName);

        [PreserveSig]
        int PostCopyItem(uint flags, nint item, nint destination, nint newName, int result, nint created);

        [PreserveSig]
        int PreDeleteItem(uint flags, nint item);

        [PreserveSig]
        int PostDeleteItem(uint flags, nint item, int result, IShellItem? created);

        [PreserveSig]
        int PreNewItem(uint flags, nint destination, nint newName);

        [PreserveSig]
        int PostNewItem(uint flags, nint destination, nint newName, nint template, uint attributes, int result, nint created);

        [PreserveSig]
        int UpdateProgress(uint total, uint soFar);

        [PreserveSig]
        int ResetTimer();

        [PreserveSig]
        int PauseTimer();

        [PreserveSig]
        int ResumeTimer();
    }

    [GeneratedComInterface]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    internal partial interface IShellItem
    {
        [PreserveSig]
        int BindToHandler(nint context, in Guid handler, in Guid contract, out nint result);

        [PreserveSig]
        int GetParent(out nint parent);

        [PreserveSig]
        int GetDisplayName(uint form, out nint name);

        [PreserveSig]
        int GetAttributes(uint mask, out uint attributes);

        [PreserveSig]
        int Compare(nint other, uint hint, out int order);
    }
}
