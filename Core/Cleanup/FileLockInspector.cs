using System.Runtime.InteropServices;
using System.Text;

namespace PcMaintenanceStudio.Core.Cleanup;

public sealed record FileLockOwner(string Name, uint ProcessId, string ServiceName, bool IsCritical);
public sealed record FileLockReport(IReadOnlyList<FileLockOwner> Owners, string? Error = null);

/// <summary>Read-only Restart Manager query. Never shuts down, restarts or terminates anything.</summary>
public static class FileLockInspector
{
    public static FileLockReport Inspect(string path)
    {
        if (!PathSafety.TryCanonicalize(path, out var canonical, out _))
            return new(Array.Empty<FileLockOwner>(), "This location is not a local file.");
        uint session = 0;
        bool started = false;
        try
        {
            int code = RmStartSession(out session, 0, new StringBuilder(33));
            if (code != 0) return Error(code);
            started = true;
            code = RmRegisterResources(session, 1, new[] { canonical }, 0, IntPtr.Zero, 0, IntPtr.Zero);
            if (code != 0) return Error(code);
            uint count = 0, reasons = 0;
            code = RmGetList(session, out uint needed, ref count, null, ref reasons);
            // The list can change while programs start/exit. Bound both retries and allocation.
            for (int attempt = 0; code == 234 && attempt < 4; attempt++)
            {
                if (needed == 0 || needed > 4096) return Error(code);
                var info = new ProcessInfo[needed];
                count = needed;
                code = RmGetList(session, out needed, ref count, info, ref reasons);
                if (code == 0)
                    return new(info.Take((int)count).Select(p => new FileLockOwner(
                        p.AppName ?? "", p.Process.Id, p.ServiceName ?? "", p.ApplicationType == 1000)).ToList());
            }
            return code == 0 ? new(Array.Empty<FileLockOwner>()) : Error(code);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ExternalException)
        {
            return new(Array.Empty<FileLockOwner>(), "Windows could not identify the programs using this file.");
        }
        finally { if (started) RmEndSession(session); }
    }

    private static FileLockReport Error(int code) => new(Array.Empty<FileLockOwner>(),
        $"Windows could not identify the programs using this file (code {code}).");

    [StructLayout(LayoutKind.Sequential)]
    private struct UniqueProcess
    {
        public uint Id;
        public System.Runtime.InteropServices.ComTypes.FILETIME StartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessInfo
    {
        public UniqueProcess Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceName;
        public int ApplicationType;
        public uint AppStatus;
        public uint SessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint session, uint flags, StringBuilder key);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint fileCount,
        [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr)] string[] files,
        uint appCount, IntPtr apps, uint serviceCount, IntPtr services);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmGetList(uint session, out uint needed, ref uint count,
        [In, Out] ProcessInfo[]? info, ref uint rebootReasons);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint session);
}
