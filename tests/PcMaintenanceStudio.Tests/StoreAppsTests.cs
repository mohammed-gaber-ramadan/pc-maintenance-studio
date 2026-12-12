using System.Diagnostics;
using PcMaintenanceStudio.Core.Apps;

namespace PcMaintenanceStudio.Tests;

public class StoreAppsTests
{
    [Theory]
    [InlineData("ms-resource:AppName", "Contoso.App", "ms-resource://Contoso.App/resources/AppName")]
    [InlineData("ms-resource:/Strings/Title", "Contoso.App", "ms-resource://Contoso.App/Strings/Title")]
    [InlineData("ms-resource://Other/resources/X", "Contoso.App", "ms-resource://Other/resources/X")]
    public void Manifest_resource_references_become_full_uris(string reference, string identity, string expected) =>
        Assert.Equal(expected, StorePackagesProvider.ResourceUri(reference, identity));

    [Fact]
    public void Manifest_is_read_for_identity_and_display_strings()
    {
        using var fx = new TempFixture();
        var file = Path.Combine(fx.Root, "AppxManifest.xml");
        File.WriteAllText(file, """
            <?xml version="1.0" encoding="utf-8"?>
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10">
              <Identity Name="Contoso.Notes" Publisher="CN=Contoso" Version="2.4.1.0" ProcessorArchitecture="x64" />
              <Properties>
                <DisplayName>Contoso Notes</DisplayName>
                <PublisherDisplayName>Contoso Ltd</PublisherDisplayName>
              </Properties>
            </Package>
            """);
        var m = StorePackagesProvider.ManifestInfo.TryRead(file)!;
        Assert.Equal("Contoso.Notes", m.IdentityName);
        Assert.Equal("2.4.1.0", m.Version);
        Assert.Equal("Contoso Notes", m.DisplayName);
        Assert.Equal("Contoso Ltd", m.PublisherDisplayName);
        Assert.Null(StorePackagesProvider.ManifestInfo.TryRead(Path.Combine(fx.Root, "missing.xml")));
    }

    [Fact]
    public void Plain_names_pass_through_and_unresolvable_references_are_empty()
    {
        Assert.Equal("Contoso Notes", StorePackagesProvider.Resolve(" Contoso Notes ", "x_1_x64__abc", "x"));
        Assert.Equal("", StorePackagesProvider.Resolve("@{Nope_1.0.0.0_x64__0000000000000?ms-resource://Nope/resources/X}", "Nope_1.0.0.0_x64__0000000000000", "Nope"));
    }

    [Theory]
    [InlineData(false, "Main")]
    [InlineData(true, "Main,Framework,Resource")]
    public void Inventory_matches_windows_for_the_current_user(bool includeFrameworksAndResources, string packageTypes)
    {
        var inventory = StorePackagesProvider.GetPackages(includeFrameworksAndResources);
        var mine = inventory.Select(p => p.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command",
                     $"$ErrorActionPreference = 'Stop'; Get-AppxPackage -PackageTypeFilter {packageTypes} | Where-Object {{ -not $_.IsBundle }} | ForEach-Object {{ $_.PackageFullName }}" })
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var windows = p.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
        Assert.NotEmpty(windows);
        Assert.Equal(inventory.Count, mine.Count);
        Assert.Empty(windows.Except(mine));
        Assert.Empty(mine.Except(windows));
        Assert.All(inventory, a => Assert.False(string.IsNullOrWhiteSpace(a.DisplayName)));
    }
}
