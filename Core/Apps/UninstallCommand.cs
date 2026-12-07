using System.Text.RegularExpressions;

namespace PcMaintenanceStudio.Core.Apps;

/// <summary>A validated way to start an app's own registered uninstaller.</summary>
public sealed record UninstallCommand(string FileName, string Arguments, bool IsMsi)
{
    public string Display => string.IsNullOrEmpty(Arguments) ? $"\"{FileName}\"" : $"\"{FileName}\" {Arguments}";
}

public static partial class UninstallCommandParser
{
    private static readonly HashSet<string> ScriptHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd.exe", "powershell.exe", "pwsh.exe", "wscript.exe", "cscript.exe", "mshta.exe", "bash.exe", "wsl.exe", "conhost.exe",
    };

    [GeneratedRegex(@"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}")]
    private static partial Regex ProductCodeRegex();

    public static bool TryParse(string? raw, out UninstallCommand? command, out string error)
    {
        command = null;
        error = "";
        if (string.IsNullOrWhiteSpace(raw)) { error = "This app has no registered uninstaller."; return false; }
        var text = Environment.ExpandEnvironmentVariables(raw.Trim());
        if (text.Length > 4096 || text.IndexOfAny(new[] { '\0', '\r', '\n' }) >= 0)
        { error = "The registered uninstall command is malformed."; return false; }

        string exe, args;
        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            if (end < 0) { error = "The registered uninstall command has an unmatched quote."; return false; }
            exe = text[1..end];
            args = text[(end + 1)..].Trim();
        }
        else if (!SplitUnquoted(text, out exe, out args))
        {
            error = "The uninstaller program named in the registration could not be found.";
            return false;
        }

        var fileName = Path.GetFileName(exe);
        if (fileName.Equals("msiexec.exe", StringComparison.OrdinalIgnoreCase) || fileName.Equals("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            var m = ProductCodeRegex().Match(args);
            if (!m.Success) { error = "The Windows Installer command has no valid product code."; return false; }
            command = new UninstallCommand(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), $"/x {m.Value.ToUpperInvariant()}", true);
            return true;
        }

        if (!Path.IsPathRooted(exe))
        {
            if (fileName.Equals("rundll32.exe", StringComparison.OrdinalIgnoreCase) || fileName.Equals("rundll32", StringComparison.OrdinalIgnoreCase))
                exe = Path.Combine(Environment.SystemDirectory, "rundll32.exe");
            else { error = "The uninstaller path is not a full path, so it can't be verified."; return false; }
        }

        if (ScriptHosts.Contains(Path.GetFileName(exe)))
        { error = "This uninstall command runs a script host, which this app does not start for safety. Use Windows Settings > Apps instead."; return false; }

        if (!PathSafety.TryCanonicalize(exe, out var canonical, out var reason)) { error = "Uninstaller path rejected: " + reason; return false; }
        if (!canonical.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { error = "The registered uninstaller is not a program (.exe)."; return false; }
        if (!File.Exists(canonical)) { error = $"The registered uninstaller is missing: {canonical}"; return false; }

        command = new UninstallCommand(canonical, args, false);
        return true;
    }

    /// <summary>Unquoted commands like C:\Program Files\App\uninst.exe /S: take the shortest prefix that is an existing .exe.</summary>
    private static bool SplitUnquoted(string text, out string exe, out string args)
    {
        exe = args = "";
        int idx = 0;
        while (true)
        {
            int space = text.IndexOf(' ', idx);
            var candidate = space < 0 ? text : text[..space];
            var withExe = candidate.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? candidate : null;
            if (withExe != null && (File.Exists(withExe) || !Path.IsPathRooted(withExe)))
            {
                exe = withExe;
                args = space < 0 ? "" : text[(space + 1)..].Trim();
                return true;
            }
            if (space < 0) break;
            idx = space + 1;
        }
        // Commands like "MsiExec.exe /X{...}" or "rundll32 x.dll,Fn" without extension.
        var first = text.Split(' ', 2);
        if (!Path.IsPathRooted(first[0]))
        {
            exe = first[0];
            args = first.Length > 1 ? first[1].Trim() : "";
            return true;
        }
        return false;
    }
}
