using System.Diagnostics;

namespace PcMaintenanceStudio.Tests;

/// <summary>A disposable folder under the user's Temp folder, removed afterwards (junctions are unlinked, never followed).</summary>
public sealed class TempFixture : IDisposable
{
    public TempFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "pcms-tests", Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(Root);
        Root = Core.PathSafety.TryCanonicalize(Root, out var c, out _) ? c : Root;
    }

    public string Root { get; }

    public string Dir(params string[] parts)
    {
        var p = Path.Combine(new[] { Root }.Concat(parts).ToArray());
        Directory.CreateDirectory(p);
        return p;
    }

    public string File(string relative, int bytes = 100, DateTime? lastWriteUtc = null)
    {
        var p = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllBytes(p, new byte[bytes]);
        System.IO.File.SetLastWriteTimeUtc(p, lastWriteUtc ?? DateTime.UtcNow.AddDays(-3));
        return p;
    }

    /// <summary>Creates a directory junction (no admin rights needed).</summary>
    public static void Junction(string link, string target)
    {
        var psi = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add("mklink");
        psi.ArgumentList.Add("/J");
        psi.ArgumentList.Add(link);
        psi.ArgumentList.Add(target);
        using var p = Process.Start(psi)!;
        p.WaitForExit(10000);
        if (!Directory.Exists(link)) throw new InvalidOperationException("Could not create junction: " + p.StandardError.ReadToEnd());
    }

    public void Dispose()
    {
        try { DeleteNoFollow(Root); } catch { }
    }

    private static void DeleteNoFollow(string dir)
    {
        if (!Directory.Exists(dir)) return;
        foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos())
        {
            if ((e.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                if (e is DirectoryInfo) Directory.Delete(e.FullName, false); else System.IO.File.Delete(e.FullName);
                continue;
            }
            if (e is DirectoryInfo d) DeleteNoFollow(d.FullName);
            else { e.Attributes = FileAttributes.Normal; e.Delete(); }
        }
        Directory.Delete(dir, false);
    }
}
