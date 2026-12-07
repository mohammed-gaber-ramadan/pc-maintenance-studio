using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Cleanup;
using Xunit.Abstractions;

namespace PcMaintenanceStudio.Tests;

public class PathSafetyTests
{
    private readonly ITestOutputHelper _out;
    public PathSafetyTests(ITestOutputHelper output) => _out = output;

    [Theory]
    [InlineData("")]
    [InlineData("relative\\path")]
    [InlineData("\\\\server\\share\\file.txt")]
    [InlineData("\\\\?\\C:\\Windows\\Temp\\x")]
    [InlineData("\\\\.\\C:\\x")]
    [InlineData("C:\\Temp\\..\\Windows\\System32")]
    [InlineData("C:\\Temp\\.\\x")]
    [InlineData("C:\\Temp\\.. \\x")]
    [InlineData("C:\\Temp\\file.txt:secret")]
    [InlineData("C:\\Temp\\*.tmp")]
    [InlineData("C:\\Temp\\NUL")]
    [InlineData("C:\\Temp\\com1.txt")]
    [InlineData("C:relative")]
    public void Rejects_unsafe_paths(string path)
    {
        Assert.False(PathSafety.TryCanonicalize(path, out _, out var reason));
        Assert.False(string.IsNullOrEmpty(reason));
    }

    [Fact]
    public void Canonicalizes_separators_and_trailing_slash()
    {
        Assert.True(PathSafety.TryCanonicalize("C:/Some/Folder/", out var c, out _));
        Assert.Equal("C:\\Some\\Folder", c);
        Assert.True(PathSafety.TryCanonicalize("C:\\", out var root, out _));
        Assert.Equal("C:\\", root);
    }

    [Fact]
    public void Containment_is_by_whole_segments()
    {
        Assert.True(PathSafety.IsWithin("C:\\Temp\\a.txt", "C:\\Temp"));
        Assert.True(PathSafety.IsWithin("c:\\temp", "C:\\Temp"));
        Assert.False(PathSafety.IsWithin("C:\\Temp2\\a.txt", "C:\\Temp"));
        Assert.False(PathSafety.IsStrictlyWithin("C:\\Temp", "C:\\Temp"));
        Assert.True(PathSafety.IsWithin("C:\\x", "C:\\"));
    }

    [Fact]
    public void Target_must_be_strictly_inside_an_allowed_root()
    {
        using var fx = new TempFixture();
        var inside = fx.File("a.txt");
        var other = new TempFixture();
        try
        {
            var outside = other.File("b.txt");
            Assert.True(PathSafety.ValidateTarget(inside, new[] { fx.Root }).IsOk);
            Assert.Equal(PathCheck.OutsideAllowedRoots, PathSafety.ValidateTarget(outside, new[] { fx.Root }).Check);
            Assert.Equal(PathCheck.OutsideAllowedRoots, PathSafety.ValidateTarget(fx.Root, new[] { fx.Root }).Check);
            Assert.Equal(PathCheck.NotFound, PathSafety.ValidateTarget(Path.Combine(fx.Root, "missing.txt"), new[] { fx.Root }).Check);
        }
        finally { other.Dispose(); }
    }

    [Fact]
    public void Protected_windows_locations_are_refused_even_inside_a_root()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var kernel = Path.Combine(windows, "System32", "kernel32.dll");
        var v = PathSafety.ValidateTarget(kernel, new[] { windows });
        Assert.Equal(PathCheck.Protected, v.Check);
        Assert.True(ProtectedLocations.IsProtected(PathSafety.TryCanonicalize(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), out var pf, out _) ? pf : ""));
        Assert.True(ProtectedLocations.IsProtected(PathSafety.TryCanonicalize(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), out var up, out _) ? up : ""));
    }

    [Fact]
    public void Junction_inside_root_is_detected_and_never_followed()
    {
        using var fx = new TempFixture();
        using var outsideFx = new TempFixture();
        var secret = outsideFx.File("secret.txt");
        fx.File("real\\keep.txt");
        var link = Path.Combine(fx.Root, "link");
        TempFixture.Junction(link, outsideFx.Root);

        var through = Path.Combine(link, "secret.txt");
        var v = PathSafety.ValidateTarget(through, new[] { fx.Root });
        Assert.Equal(PathCheck.ThroughLink, v.Check);

        var category = TestCategory(fx.Root);
        var scan = CleanupScanner.Scan(category, CancellationToken.None);
        Assert.DoesNotContain(scan.Files, f => f.Path.Contains("secret.txt"));
        Assert.Single(scan.Files);
        Assert.Equal(1, scan.LinksSkipped);
        Assert.True(File.Exists(secret));
    }

    [Fact]
    public void Root_that_is_a_junction_is_not_scanned()
    {
        using var fx = new TempFixture();
        using var target = new TempFixture();
        target.File("x.txt");
        var link = Path.Combine(fx.Root, "rootlink");
        TempFixture.Junction(link, target.Root);
        var scan = CleanupScanner.Scan(TestCategory(link), CancellationToken.None);
        Assert.Empty(scan.Files);
        Assert.Equal(1, scan.LinksSkipped);
    }

    [Fact]
    public void Symbolic_link_file_is_skipped_when_links_can_be_created()
    {
        using var fx = new TempFixture();
        using var outsideFx = new TempFixture();
        var secret = outsideFx.File("secret.txt");
        var linkPath = Path.Combine(fx.Root, "sym.txt");
        try { File.CreateSymbolicLink(linkPath, secret); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _out.WriteLine("SKIPPED: this account cannot create symbolic links (needs Developer Mode or admin): " + ex.Message);
            return;
        }
        Assert.Equal(PathCheck.ThroughLink, PathSafety.ValidateTarget(linkPath, new[] { fx.Root }).Check);
        var scan = CleanupScanner.Scan(TestCategory(fx.Root), CancellationToken.None);
        Assert.Empty(scan.Files);
        Assert.Equal(1, scan.LinksSkipped);
        _out.WriteLine("Symbolic link test ran.");
    }

    [Fact]
    public void Short_names_are_expanded_when_available()
    {
        using var fx = new TempFixture();
        var longDir = fx.Dir("A Rather Long Folder Name");
        var shortName = ShortName(longDir);
        if (shortName == null || shortName.Equals(longDir, StringComparison.OrdinalIgnoreCase))
        {
            _out.WriteLine("SKIPPED: 8.3 short names are disabled on this volume.");
            return;
        }
        Assert.True(PathSafety.TryCanonicalize(shortName, out var c, out _));
        Assert.Equal(longDir, c, ignoreCase: true);
    }

    internal static CleanupCategory TestCategory(string root, TimeSpan? minAge = null) => new()
    {
        Id = "test", Name = "Test", Group = "Test", Description = "Test", Roots = new[] { root }, MinimumAge = minAge ?? TimeSpan.Zero,
    };

    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern uint GetShortPathNameW(string longPath, char[] buffer, uint size);

    private static string? ShortName(string path)
    {
        var buf = new char[1024];
        var n = GetShortPathNameW(path, buf, (uint)buf.Length);
        return n == 0 ? null : new string(buf, 0, (int)n);
    }
}
