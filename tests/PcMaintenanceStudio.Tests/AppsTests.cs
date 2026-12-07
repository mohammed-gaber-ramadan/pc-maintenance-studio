using Microsoft.Win32;
using PcMaintenanceStudio.Core;
using PcMaintenanceStudio.Core.Apps;

namespace PcMaintenanceStudio.Tests;

public class UninstallCommandTests
{
    private static readonly string Reg = Path.Combine(Environment.SystemDirectory, "reg.exe");

    [Fact]
    public void Quoted_path_with_arguments()
    {
        Assert.True(UninstallCommandParser.TryParse($"\"{Reg}\" query HKCU", out var cmd, out _));
        Assert.Equal(Reg, cmd!.FileName, ignoreCase: true);
        Assert.Equal("query HKCU", cmd.Arguments);
        Assert.False(cmd.IsMsi);
    }

    [Fact]
    public void Unquoted_path_with_spaces_finds_the_real_program()
    {
        using var fx = new TempFixture();
        var exe = Path.Combine(fx.Dir("My Sample App"), "uninst.exe");
        File.Copy(Reg, exe);
        Assert.True(UninstallCommandParser.TryParse($"{exe} /S /quiet", out var cmd, out var err), err);
        Assert.Equal(exe, cmd!.FileName, ignoreCase: true);
        Assert.Equal("/S /quiet", cmd.Arguments);
    }

    [Theory]
    [InlineData("MsiExec.exe /I{12345678-1234-1234-1234-1234567890AB}")]
    [InlineData("MsiExec.exe /X{12345678-1234-1234-1234-1234567890ab} /qn")]
    [InlineData("\"C:\\Windows\\System32\\msiexec.exe\" /x {12345678-1234-1234-1234-1234567890AB}")]
    public void Windows_installer_commands_become_a_clean_uninstall(string raw)
    {
        Assert.True(UninstallCommandParser.TryParse(raw, out var cmd, out _));
        Assert.True(cmd!.IsMsi);
        Assert.Equal(Path.Combine(Environment.SystemDirectory, "msiexec.exe"), cmd.FileName, ignoreCase: true);
        Assert.Equal("/x {12345678-1234-1234-1234-1234567890AB}", cmd.Arguments);
    }

    [Theory]
    [InlineData("MsiExec.exe /I{not-a-guid}")]
    [InlineData("cmd.exe /c del C:\\x")]
    [InlineData("C:\\Windows\\System32\\cmd.exe /c rd /s /q C:\\")]
    [InlineData("powershell.exe -Command Remove-Item")]
    [InlineData("\"C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe\" -File x.ps1")]
    [InlineData("uninst.exe /S")]
    [InlineData("\"C:\\Does Not Exist\\uninst.exe\"")]
    [InlineData("\"C:\\Program Files\\App\\uninst.exe")]
    [InlineData("\"\\\\server\\share\\uninst.exe\"")]
    [InlineData("")]
    public void Unsafe_or_unverifiable_commands_are_refused(string raw)
    {
        Assert.False(UninstallCommandParser.TryParse(raw, out var cmd, out var error));
        Assert.Null(cmd);
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Theory]
    [InlineData(0, false, UninstallStatus.Uninstalled)]
    [InlineData(null, false, UninstallStatus.Uninstalled)]
    [InlineData(5, false, UninstallStatus.Uninstalled)]
    [InlineData(0, true, UninstallStatus.NotRemoved)]
    [InlineData(1602, true, UninstallStatus.Cancelled)]
    [InlineData(1223, true, UninstallStatus.Cancelled)]
    [InlineData(3010, false, UninstallStatus.UninstalledRestartRequired)]
    [InlineData(1641, true, UninstallStatus.UninstalledRestartRequired)]
    [InlineData(1603, true, UninstallStatus.Failed)]
    public void Outcome_is_decided_from_exit_code_and_registration(int? exit, bool stillRegistered, UninstallStatus expected)
    {
        var o = UninstallRunner.Decide(exit, stillRegistered);
        Assert.Equal(expected, o.Status);
        Assert.False(string.IsNullOrEmpty(o.Message));
    }
}

public class InstallerCodeTests
{
    [Fact]
    public void Packed_product_codes_unpack_to_guids()
    {
        Assert.Equal("{8215FC84-553B-4CD6-AF54-68C9EA70D1C6}", InstalledAppsProvider.UnpackGuid("48CF5128B3556DC4FA45869CAE071D6C"));
        Assert.Null(InstalledAppsProvider.UnpackGuid("not-packed"));
    }
}

public class NameMatchingTests
{
    [Theory]
    [InlineData("7-Zip 23.01 (x64)", "7-Zip")]
    [InlineData("Notepad++ (64-bit x64)", "Notepad++")]
    [InlineData("Mozilla Firefox (x64 en-US)", "Mozilla Firefox")]
    [InlineData("VLC media player", "VLC Media Player")]
    public void Names_match_their_folders(string app, string folder) =>
        Assert.Equal(NameMatching.Compact(folder), NameMatching.Compact(app));

    [Fact]
    public void Publisher_prefix_variant_is_offered()
    {
        var v = NameMatching.AppNameVariants("Mozilla Firefox (x64 en-US)", "Mozilla");
        Assert.Contains("firefox", v);
        var v2 = NameMatching.AppNameVariants("Contoso Widget Studio 2.4", "Contoso, Inc.");
        Assert.Contains("contosowidgetstudio", v2);
        Assert.Contains("widgetstudio", v2);
    }

    [Theory]
    [InlineData("Update")]
    [InlineData("Microsoft")]
    [InlineData("Common Files")]
    [InlineData("AB")]
    [InlineData("Setup 1.2")]
    public void Generic_names_never_match(string name)
    {
        Assert.Empty(NameMatching.AppNameVariants(name, ""));
        Assert.False(NameMatching.Matches(name, NameMatching.AppNameVariants(name, "")));
    }

    [Fact]
    public void Matching_is_exact_not_substring()
    {
        var v = NameMatching.AppNameVariants("Paint", "");
        Assert.True(NameMatching.Matches("paint", v));
        Assert.False(NameMatching.Matches("Paint.NET", v));
        Assert.False(NameMatching.Matches("PaintShop", v));
    }

    [Fact]
    public void Publisher_suffixes_are_ignored()
    {
        Assert.Equal("contoso", NameMatching.PublisherCompact("Contoso, Inc."));
        Assert.Equal("fabrikam", NameMatching.PublisherCompact("Fabrikam Corporation"));
        Assert.Equal("", NameMatching.PublisherCompact(""));
    }
}

public class RegistryRulesTests
{
    [Theory]
    [InlineData("Software\\Contoso Widget", true)]
    [InlineData("Software\\Contoso\\Widget", true)]
    [InlineData("Software", false)]
    [InlineData("Software\\Microsoft\\Office", false)]
    [InlineData("Software\\Classes\\.txt", false)]
    [InlineData("Software\\Policies\\X", false)]
    [InlineData("Software\\WOW6432Node\\X", false)]
    [InlineData("Software\\A\\B\\C", false)]
    [InlineData("System\\CurrentControlSet\\Services\\X", false)]
    [InlineData("Software\\..\\System", false)]
    [InlineData("Software\\\\X", false)]
    public void Only_app_keys_under_software_are_removable(string key, bool expected) =>
        Assert.Equal(expected, RegistryBackup.ValidateRemovableKey(RegistryHive.CurrentUser, key, out _));

    [Fact]
    public void Other_hives_are_refused() =>
        Assert.False(RegistryBackup.ValidateRemovableKey(RegistryHive.Users, "Software\\X", out _));
}
