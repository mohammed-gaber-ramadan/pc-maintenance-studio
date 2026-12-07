using System.Text;
using System.Text.RegularExpressions;

namespace PcMaintenanceStudio.Core.Apps;

/// <summary>Strict name rules used to tie folders and registry keys to one app. Only exact normalised matches count.</summary>
public static partial class NameMatching
{
    private static readonly HashSet<string> Generic = new(StringComparer.Ordinal)
    {
        "microsoft", "windows", "commonfiles", "common", "shared", "system", "system32", "programs", "program", "programfiles",
        "app", "apps", "application", "applications", "data", "cache", "caches", "temp", "tmp", "logs", "log", "config", "settings",
        "setup", "install", "installer", "installers", "update", "updates", "updater", "uninstall", "uninstaller", "tools", "tool",
        "classes", "policies", "wow6432node", "clients", "registeredapplications", "odbc", "drivers", "driver", "packages", "package",
        "runtime", "runtimes", "redistributable", "framework", "sdk", "plugins", "plugin", "users", "user", "default", "local",
        "roaming", "google", "mozilla", "apple", "adobe", "intel", "nvidia", "amd", "realtek", "oracle", "java", "python", "node",
        "nodejs", "dotnet", "net", "vc", "vcredist", "vs", "visualstudio", "office", "edge", "chrome", "help", "documentation",
        "software", "games", "game", "client", "service", "services", "helper", "launcher", "desktop", "startmenu", "fonts",
    };

    private static readonly string[] PublisherSuffixes =
    {
        "incorporated", "inc", "llc", "ltd", "limited", "corp", "corporation", "co", "company", "gmbh", "ag", "sa", "sas", "srl",
        "bv", "nv", "plc", "pty", "oy", "ab", "as", "kg", "spa", "sl", "kk",
    };

    [GeneratedRegex(@"\([^)]*\)")]
    private static partial Regex Qualifiers();

    [GeneratedRegex(@"(?<![a-z])v?\d+(?:\.\d+)+[a-z]?\b", RegexOptions.IgnoreCase)]
    private static partial Regex Versions();

    [GeneratedRegex(@"\b(?:x64|x86|amd64|arm64|64[- ]bit|32[- ]bit)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Arch();

    public static string Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        s = s.ToLowerInvariant();
        s = Qualifiers().Replace(s, " ");
        s = Versions().Replace(s, " ");
        s = Arch().Replace(s, " ");
        var sb = new StringBuilder(s.Length);
        foreach (var c in s) sb.Append(char.IsLetterOrDigit(c) || c == '+' || c == '#' ? c : ' ');
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    public static string Compact(string? s) => Normalize(s).Replace(" ", "");

    public static string NormalizePublisher(string? publisher)
    {
        var words = Normalize(publisher).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && PublisherSuffixes.Contains(words[^1])) words.RemoveAt(words.Count - 1);
        return string.Join(' ', words);
    }

    public static bool IsGeneric(string compact) => compact.Length < 3 || Generic.Contains(compact);

    /// <summary>Compact name forms a folder or key may use for this app: the full name and the name without the publisher prefix.</summary>
    public static IReadOnlyCollection<string> AppNameVariants(string displayName, string publisher)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        var norm = Normalize(displayName);
        if (norm.Length > 0) set.Add(norm.Replace(" ", ""));
        var pub = NormalizePublisher(publisher);
        if (pub.Length > 0 && norm.StartsWith(pub + " ", StringComparison.Ordinal))
            set.Add(norm[(pub.Length + 1)..].Replace(" ", ""));
        set.RemoveWhere(IsGeneric);
        return set;
    }

    public static string PublisherCompact(string publisher)
    {
        var c = NormalizePublisher(publisher).Replace(" ", "");
        return IsGeneric(c) && c != "microsoft" ? "" : c;
    }

    public static bool Matches(string candidateName, IReadOnlyCollection<string> variants)
    {
        var c = Compact(candidateName);
        return c.Length > 0 && !IsGeneric(c) && variants.Contains(c);
    }
}
