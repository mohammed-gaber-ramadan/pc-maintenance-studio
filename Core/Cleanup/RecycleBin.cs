using System.Runtime.InteropServices;

namespace PcMaintenanceStudio.Core.Cleanup;

public static class RecycleBin
{
    public static (long Bytes, long Count) Query()
    {
        var info = new NativeMethods.SHQUERYRBINFO { cbSize = Marshal.SizeOf<NativeMethods.SHQUERYRBINFO>() };
        int hr = NativeMethods.SHQueryRecycleBin(null, ref info);
        return hr == 0 ? (info.i64Size, info.i64NumItems) : (0, 0);
    }

    /// <summary>Permanently empties the Recycle Bin on all drives. Returns the HRESULT.</summary>
    public static int Empty() => NativeMethods.SHEmptyRecycleBin(IntPtr.Zero, null,
        NativeMethods.SHERB_NOCONFIRMATION | NativeMethods.SHERB_NOPROGRESSUI | NativeMethods.SHERB_NOSOUND);

    /// <summary>
    /// Moves files or folders to the Recycle Bin without dialogs. If Windows would have to delete
    /// something permanently (too big for the bin), it asks the user first instead of doing it silently.
    /// Returns the SHFileOperation result code (0 = success).
    /// </summary>
    public static int Send(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        if (list.Count == 0) return 0;
        var op = new NativeMethods.SHFILEOPSTRUCT
        {
            hwnd = IntPtr.Zero,
            wFunc = NativeMethods.FO_DELETE,
            pFrom = string.Join("\0", list) + "\0\0",
            fFlags = (ushort)(NativeMethods.FOF_ALLOWUNDO | NativeMethods.FOF_NOCONFIRMATION | NativeMethods.FOF_SILENT
                              | NativeMethods.FOF_NOERRORUI | NativeMethods.FOF_WANTNUKEWARNING),
        };
        return NativeMethods.SHFileOperation(ref op);
    }
}

/// <summary>Runs work on a single-threaded-apartment thread (needed for some shell calls).</summary>
public static class StaTask
{
    public static Task<T> Run<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        }) { IsBackground = true, Name = "PCMS worker" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }
}
