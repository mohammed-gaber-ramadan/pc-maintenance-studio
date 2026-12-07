using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PcMaintenanceStudio.Core.Apps;

public enum UninstallStatus { Uninstalled, UninstalledRestartRequired, Cancelled, NotRemoved, Failed, CouldNotStart, StoppedWaiting }

public sealed record UninstallOutcome(UninstallStatus Status, int? ExitCode, string Message)
{
    public bool Succeeded => Status is UninstallStatus.Uninstalled or UninstallStatus.UninstalledRestartRequired;

    public string Title => Status switch
    {
        UninstallStatus.Uninstalled => "Uninstalled",
        UninstallStatus.UninstalledRestartRequired => "Uninstalled – restart required",
        UninstallStatus.Cancelled => "Cancelled",
        UninstallStatus.NotRemoved => "App is still installed",
        UninstallStatus.Failed => "Uninstall failed",
        UninstallStatus.CouldNotStart => "Uninstaller could not start",
        _ => "Stopped waiting",
    };
}

/// <summary>
/// Starts the app's own uninstaller and waits for it and any programs it starts (many uninstallers
/// copy themselves to a temporary folder and relaunch). The outcome is decided from the exit code and
/// whether the app's uninstall registration is gone afterwards.
/// </summary>
public static class UninstallRunner
{
    private const int ErrorCancelled = 1223;          // user declined the UAC prompt
    private const int ErrorElevationRequired = 740;
    private const int MsiUserExit = 1602;
    private const int RestartRequired = 3010;
    private const int RestartInitiated = 1641;

    public static async Task<UninstallOutcome> RunAsync(InstalledApp app, UninstallCommand command, IProgress<string>? status, CancellationToken stopWaiting)
    {
        Process? process;
        try
        {
            process = Start(command, elevate: false);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorElevationRequired)
        {
            try { process = Start(command, elevate: true); }
            catch (Win32Exception ex2) when (ex2.NativeErrorCode == ErrorCancelled)
            { return new UninstallOutcome(UninstallStatus.Cancelled, null, "Administrator permission was declined, so nothing was changed."); }
            catch (Exception ex2) { return new UninstallOutcome(UninstallStatus.CouldNotStart, null, ex2.Message); }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        { return new UninstallOutcome(UninstallStatus.Cancelled, null, "Administrator permission was declined, so nothing was changed."); }
        catch (Exception ex)
        { return new UninstallOutcome(UninstallStatus.CouldNotStart, null, ex.Message); }

        if (process == null) return new UninstallOutcome(UninstallStatus.CouldNotStart, null, "Windows did not start the uninstaller.");

        status?.Report($"Waiting for the {app.DisplayName} uninstaller. Follow its steps in its own window.");
        int? exitCode = null;
        using (process)
        {
            var everTracked = new HashSet<uint> { (uint)process.Id };
            var alive = new HashSet<uint> { (uint)process.Id };
            bool mainExited = false;
            while (true)
            {
                if (stopWaiting.IsCancellationRequested)
                    return new UninstallOutcome(UninstallStatus.StoppedWaiting, null,
                        "Stopped waiting. The uninstaller may still be open; check its window, then refresh the app list.");

                var parents = SnapshotParents();
                bool added;
                do
                {
                    added = false;
                    foreach (var (pid, ppid) in parents)
                        if (!everTracked.Contains(pid) && everTracked.Contains(ppid)) { everTracked.Add(pid); alive.Add(pid); added = true; }
                } while (added);
                alive.RemoveWhere(p => !parents.ContainsKey(p));

                if (!mainExited)
                {
                    try
                    {
                        if (process.HasExited) { mainExited = true; exitCode = process.ExitCode; }
                    }
                    catch { mainExited = !parents.ContainsKey((uint)process.Id); }
                }
                if (mainExited && alive.Count == 0) break;
                try { await Task.Delay(500, stopWaiting); } catch (OperationCanceledException) { }
            }
        }

        // Give Windows a moment to finish removing the registration.
        bool registered = app.IsStillRegistered();
        for (int i = 0; i < 6 && registered; i++)
        {
            await Task.Delay(500);
            registered = app.IsStillRegistered();
        }
        return Decide(exitCode, registered);
    }

    /// <summary>Maps exit code + registration state to an outcome (pure; unit tested).</summary>
    public static UninstallOutcome Decide(int? exitCode, bool stillRegistered)
    {
        if (exitCode is RestartRequired or RestartInitiated)
            return new UninstallOutcome(UninstallStatus.UninstalledRestartRequired, exitCode,
                stillRegistered
                    ? "The uninstaller asked for a restart to finish. Restart Windows, then refresh the app list."
                    : "Removed. Restart Windows to finish removing files that were in use.");
        if (exitCode is MsiUserExit or ErrorCancelled)
            return new UninstallOutcome(UninstallStatus.Cancelled, exitCode, "The uninstall was cancelled. The app is still installed.");
        if (!stillRegistered)
            return new UninstallOutcome(UninstallStatus.Uninstalled, exitCode,
                exitCode is 0 or null ? "The app's uninstaller finished and the app is no longer registered."
                                      : $"The app is no longer registered (uninstaller exit code {exitCode}).");
        if (exitCode is 0 or null)
            return new UninstallOutcome(UninstallStatus.NotRemoved, exitCode,
                "The uninstaller closed, but the app is still registered. It may have been cancelled, or it may finish after a restart.");
        return new UninstallOutcome(UninstallStatus.Failed, exitCode, $"The uninstaller reported an error (exit code {exitCode}). The app is still installed.");
    }

    private static Process? Start(UninstallCommand command, bool elevate)
    {
        var psi = new ProcessStartInfo(command.FileName)
        {
            Arguments = command.Arguments,
            UseShellExecute = true,
            WorkingDirectory = Path.GetDirectoryName(command.FileName) ?? Environment.SystemDirectory,
        };
        if (elevate) psi.Verb = "runas";
        return Process.Start(psi);
    }

    private static Dictionary<uint, uint> SnapshotParents()
    {
        var map = new Dictionary<uint, uint>();
        var snap = NativeMethods.CreateToolhelp32Snapshot(NativeMethods.TH32CS_SNAPPROCESS, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return map;
        try
        {
            var e = new NativeMethods.PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<NativeMethods.PROCESSENTRY32W>() };
            if (NativeMethods.Process32FirstW(snap, ref e))
            {
                do { map[e.th32ProcessID] = e.th32ParentProcessID; }
                while (NativeMethods.Process32NextW(snap, ref e));
            }
        }
        finally { NativeMethods.CloseHandle(snap); }
        return map;
    }
}
