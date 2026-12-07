using System.Text.RegularExpressions;
using PcMaintenanceStudio.Core;

namespace PcMaintenanceStudio.Tests;

public class LocalizationTests
{
    private static void InArabic(Action test)
    {
        Loc.SetLanguage("ar");
        try { test(); }
        finally { Loc.SetLanguage("en"); }
    }

    [Fact]
    public void English_text_is_returned_unchanged()
    {
        Loc.SetLanguage("en");
        Assert.Equal("Disk Cleanup", Loc.T("Disk Cleanup"));
        Assert.Equal("Scanning Foo…", Loc.F("Scanning {0}…", "Foo"));
        Assert.Equal("1.0 KB", Format.Bytes(1024).Replace(",", "."));
    }

    [Fact]
    public void Arabic_exact_and_templated_messages_are_translated()
    {
        InArabic(() =>
        {
            Assert.Equal("تنظيف القرص", Loc.T("Disk Cleanup"));
            // A message built in English with a path inside is translated; the path is kept as is.
            var msg = Loc.T(@"Reached through a junction or symbolic link (C:\Temp\link); skipped for safety.");
            Assert.Contains(@"C:\Temp\link", msg);
            Assert.StartsWith("يتم الوصول", msg);
            Assert.Equal("نُقل إلى سلة المحذوفات", new ItemResult { Outcome = Outcome.Recycled }.OutcomeText);
            Assert.Contains("م.ب", Format.Bytes(5 * 1024 * 1024));
            Assert.Contains("عنصر", Format.Count(1, "item"));
            // Multi-line text is translated line by line.
            Assert.Equal("جاهز.\nتم الإذن", Loc.T("Ready.\nتم الإذن"));
            // Unknown text falls back to English.
            Assert.Equal("Some unknown text", Loc.T("Some unknown text"));
        });
    }

    [Fact]
    public void Every_translation_has_matching_placeholders_and_arabic_text()
    {
        var placeholder = new Regex(@"\{(\d)(?::[^}]*)?\}");
        foreach (var (en, ar) in Loc.ArabicTable)
        {
            Assert.False(string.IsNullOrWhiteSpace(ar), en);
            var enSlots = placeholder.Matches(en).Select(m => m.Groups[1].Value).Distinct().OrderBy(s => s).ToList();
            var arSlots = placeholder.Matches(ar).Select(m => m.Groups[1].Value).Distinct().OrderBy(s => s).ToList();
            Assert.True(enSlots.SequenceEqual(arSlots), $"Placeholders differ for: {en}");
            _ = string.Format(ar, Enumerable.Range(0, 5).Select(i => (object)i).ToArray()); // must not throw
        }
    }

    [Fact]
    public void Report_summary_is_translated()
    {
        InArabic(() =>
        {
            var r = new OperationReport();
            r.Add(new ItemResult { Location = "a", Outcome = Outcome.Deleted, Bytes = 2048 });
            r.Add(ItemResult.Skip("b", "In use by another program."));
            var s = r.Summarize();
            Assert.Contains("تم تحرير", s);
            Assert.Contains("تم تخطي", s);
            Assert.Equal("قيد الاستخدام من برنامج آخر.", r.Items[1].DetailText);
        });
    }
}
