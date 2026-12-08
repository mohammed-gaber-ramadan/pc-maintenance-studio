using System.Diagnostics;

namespace PcMaintenanceStudio.Core;

/// <summary>Creates directory junctions for self-tests and fixtures (no administrator rights needed).</summary>
public static class FileLinks
{
    public static bool TryCreateJunction(string link, string target, out string error)
    {
        error = "";
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            foreach (var a in new[] { "/c", "mklink", "/J", link, target }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var err = p.StandardError.ReadToEndAsync();
            p.StandardOutput.ReadToEnd();
            p.WaitForExit(10_000);
            if (Directory.Exists(link)) return true;
            error = err.Result.Trim();
            return false;
        }
        catch (Exception ex) { error = ex.Message; return false; }
    }
}
