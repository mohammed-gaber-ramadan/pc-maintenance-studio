using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PcMaintenanceStudio.Core;

/// <summary>
/// English/Arabic text. English text is the key; the Arabic table gives its translation.
/// Keys with {0}, {1}… also translate messages built from them (paths, numbers, names stay as they are).
/// </summary>
public static partial class Loc
{
    private static readonly CultureInfo OriginalCulture = CultureInfo.CurrentCulture;
    private static readonly ConcurrentDictionary<string, string> Cache = new();
    private static readonly Lazy<List<(Regex Pattern, string Arabic)>> Templates = new(BuildTemplates);

    /// <summary>All Arabic tables combined (the original table plus one per later release), built on first use.</summary>
    private static readonly Lazy<Dictionary<string, string>> ArabicAll = new(() =>
    {
        var all = new Dictionary<string, string>(ArabicCore, StringComparer.Ordinal);
        foreach (var (en, ar) in ArabicRoadmap) all[en] = ar;
        return all;
    });

    private static Dictionary<string, string> Arabic => ArabicAll.Value;

    public static string Language { get; private set; } = "en";
    public static bool IsArabic => Language == "ar";

    /// <summary>Default language: Arabic when Windows is in Arabic, otherwise English.</summary>
    public static string SystemDefault => CultureInfo.InstalledUICulture.TwoLetterISOLanguageName == "ar" ? "ar" : "en";

    public static void SetLanguage(string language)
    {
        Language = language == "ar" ? "ar" : "en";
        Cache.Clear();
        var culture = IsArabic ? new CultureInfo("ar-EG") : OriginalCulture;
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    /// <summary>Translates English text (exact match, or a known message with variable parts).</summary>
    public static string T(string? english)
    {
        if (string.IsNullOrEmpty(english) || !IsArabic) return english ?? "";
        return Cache.GetOrAdd(english, Translate);
    }

    public static string F(string format, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, T(format), args);

    public static bool HasArabic(string english) => Arabic.ContainsKey(english);

    public static IReadOnlyDictionary<string, string> ArabicTable => Arabic;

    private static string Translate(string english)
    {
        if (Arabic.TryGetValue(english, out var exact)) return exact;
        // Multi-line messages: translate line by line.
        if (english.Contains('\n'))
            return string.Join("\n", english.Split('\n').Select(l => l.Length == 0 ? l : T(l.TrimEnd('\r'))));
        foreach (var (pattern, arabic) in Templates.Value)
        {
            var m = pattern.Match(english);
            if (!m.Success) continue;
            var args = m.Groups.Cast<Group>().Skip(1).Select(g => (object)(Arabic.TryGetValue(g.Value, out var a) ? a : g.Value)).ToArray();
            try { return string.Format(arabic, args); } catch (FormatException) { return english; }
        }
        return english;
    }

    private static List<(Regex, string)> BuildTemplates()
    {
        var list = new List<(Regex, string)>();
        foreach (var (key, value) in Arabic)
        {
            if (!key.Contains("{0")) continue;
            var escaped = Regex.Escape(key);
            var pattern = PlaceholderRegex().Replace(escaped, "(.+?)");
            list.Add((new Regex("^" + pattern + "$", RegexOptions.Singleline | RegexOptions.CultureInvariant), value));
        }
        // Longest (most specific) templates first.
        return list.OrderByDescending(t => t.Item1.ToString().Length).ToList();
    }

    [GeneratedRegex(@"\\\{\d(?::[^}]*)?}")]
    private static partial Regex PlaceholderRegex();
}
