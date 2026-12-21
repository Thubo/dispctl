using System.Runtime.InteropServices;
using DispCtl.Tray;
using Microsoft.Win32;
using Xunit;

namespace DispCtl.Tests;

public sealed class TrayTests
{
    [Fact]
    public void TrayStructSizes_MatchWindowsX64Abi()
    {
        // NOTIFYICONDATAW_V1_SIZE on x64 is 168 bytes; WNDCLASSEXW on x64 is 80 bytes.
        Assert.Equal(168, Marshal.SizeOf<TrayNative.NOTIFYICONDATAW>());
        Assert.Equal(80, Marshal.SizeOf<TrayNative.WNDCLASSEXW>());
    }

    [Fact]
    public void TryParseArgs_ParsesValidFlagsAndValues()
    {
        bool ok = DispCtl.Tray.Program.TryParseArgs(
            ["--config", @"C:\cfg\profiles.json", "--verbose", @"--log=C:\logs\tray.log", "--self-test"],
            out string? configPath,
            out bool selfTest,
            out bool verbose,
            out string? logPath,
            out string? error);

        Assert.True(ok);
        Assert.Null(error);
        Assert.Equal(@"C:\cfg\profiles.json", configPath);
        Assert.True(selfTest);
        Assert.True(verbose);
        Assert.Equal(@"C:\logs\tray.log", logPath);
    }

    [Theory]
    [InlineData("--bogus")]
    [InlineData("--config")]
    [InlineData("--config", "--verbose")]
    [InlineData("--config=")]
    [InlineData("--config", "bad\npath.json")]
    [InlineData("--config", "bad\0path.json")]
    [InlineData("--log")]
    [InlineData("--log", "--verbose")]
    [InlineData("--log=")]
    [InlineData("--log", "bad\npath.log")]
    [InlineData("--log", "bad\0path.log")]
    public void TryParseArgs_RejectsUnknownFlagsMissingValuesAndControlChars(params string[] args)
    {
        bool ok = DispCtl.Tray.Program.TryParseArgs(
            args,
            out _,
            out _,
            out _,
            out _,
            out string? error);

        Assert.False(ok);
        Assert.NotEmpty(error!);
    }

    [Theory]
    [InlineData("work", "work")]
    [InlineData("Work & Play", "Work && Play")]
    [InlineData("A&B&C", "A&&B&&C")]
    public void EscapeMenuText_DoublesAmpersands(string input, string expected)
    {
        Assert.Equal(expected, DispCtl.Tray.Program.EscapeMenuText(input));
    }

    [Theory]
    [InlineData(@"C:\dir\profiles.json", true)]
    [InlineData(@"C:\dir\report.TXT", true)]
    [InlineData(@"C:\dir\last_run.log", true)]
    [InlineData(@"C:\dir\evil.exe", false)]
    [InlineData(@"C:\dir\evil.bat", false)]
    [InlineData(@"C:\dir\evil.cmd", false)]
    [InlineData(@"C:\dir\evil.ps1", false)]
    [InlineData(@"C:\dir\evil.vbs", false)]
    [InlineData(@"C:\dir\evil.lnk", false)]
    [InlineData(@"C:\dir\noext", false)]
    public void IsSafeDirectShellOpenExtension_AllowsTextFormatsAndBlocksExecutables(string path, bool expected)
    {
        Assert.Equal(expected, DispCtl.Tray.Program.IsSafeDirectShellOpenExtension(path));
    }

    [Fact]
    public void MenuIdRanges_DoNotOverlap()
    {
        uint max = (uint)DispCtl.Tray.Program.MaxTrayProfiles;
        Assert.True(DispCtl.Tray.Program.MenuIdProfileBase + max <= DispCtl.Tray.Program.MenuIdUpdateBase);
        Assert.True(DispCtl.Tray.Program.MenuIdUpdateBase + max <= DispCtl.Tray.Program.MenuIdDeleteBase);
        Assert.True(DispCtl.Tray.Program.MenuIdDeleteBase + max <= DispCtl.Tray.Program.MenuIdShortcutBase);
        Assert.True(DispCtl.Tray.Program.MenuIdShortcutBase + max <= DispCtl.Tray.Program.MenuIdEditBase);
        Assert.True(DispCtl.Tray.Program.MenuIdEditBase + max < DispCtl.Tray.Program.MenuIdSaveCurrent);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("a\nb\nc", "a\r\nb\r\nc")]
    [InlineData("a\r\nb\rc", "a\r\nb\r\nc")]
    public void ToWin32EditText_NormalizesLineEndingsToCrLf(string input, string expected)
    {
        Assert.Equal(expected, ProfileEditorDialog.ToWin32EditText(input));
    }

    [Theory]
    [InlineData("my_config", true, "my_config")]
    [InlineData("  Work Mode  ", true, "Work Mode")]
    [InlineData("", false, "")]
    [InlineData("   ", false, "")]
    [InlineData("bad\nname", false, "")]
    [InlineData("bad\0name", false, "")]
    public void TryNormalizeProfileName_ValidatesAndTrims(string raw, bool expectedOk, string expectedNormalized)
    {
        bool ok = ProfileNameDialog.TryNormalizeProfileName(raw, out string normalized, out string? error);
        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedNormalized, normalized);
        if (expectedOk)
        {
            Assert.Null(error);
        }
        else
        {
            Assert.NotEmpty(error!);
        }
    }

    [Fact]
    public void TryNormalizeProfileName_RejectsTooLongNames()
    {
        string tooLong = new('a', ProfileNameDialog.MaxProfileNameLength + 1);
        Assert.False(ProfileNameDialog.TryNormalizeProfileName(tooLong, out _, out string? error));
        Assert.NotEmpty(error!);
    }

    [Fact]
    public void StartMenuManager_CreatesDetectsAndRemovesShortcutInTempFolder()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"dispctl-sm-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string fakeExe = Path.Combine(tempDir, "dispctl-tray.exe");
            File.WriteAllText(fakeExe, string.Empty);

            Assert.False(StartMenuManager.IsEnabled(tempDir));
            StartMenuManager.SetEnabled(true, null, tempDir, fakeExe);
            Assert.True(StartMenuManager.IsEnabled(tempDir));
            Assert.True(File.Exists(StartMenuManager.GetShortcutPath(tempDir)));

            StartMenuManager.SetEnabled(false, null, tempDir, fakeExe);
            Assert.False(StartMenuManager.IsEnabled(tempDir));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void ExpandKnownFolderPrefix_ExpandsKnownGuidsAndPreservesRegularPaths()
    {
        const string fakeGuid = "{6D809377-6AF0-444B-8957-A3773F02200E}";
        string expanded = NotifyIconPromoter.ExpandKnownFolderPrefix(
            $@"{fakeGuid}\dispctl\dispctl-tray.exe",
            guid => string.Equals(guid, fakeGuid, StringComparison.OrdinalIgnoreCase) ? @"C:\Program Files" : null);
        Assert.Equal(@"C:\Program Files\dispctl\dispctl-tray.exe", expanded);

        string unknownExpanded = NotifyIconPromoter.ExpandKnownFolderPrefix(
            @"{00000000-0000-0000-0000-000000000000}\dispctl\dispctl-tray.exe",
            _ => null);
        Assert.Equal(@"{00000000-0000-0000-0000-000000000000}\dispctl\dispctl-tray.exe", unknownExpanded);

        const string regular = @"C:\Apps\dispctl\dispctl-tray.exe";
        Assert.Equal(regular, NotifyIconPromoter.ExpandKnownFolderPrefix(regular));
    }

    [Theory]
    [InlineData(@"C:\Apps\dispctl\dispctl-tray.exe", @"c:\apps\dispctl\dispctl-tray.exe", true)]
    [InlineData(@"{6D809377-6AF0-444B-8957-A3773F02200E}\dispctl\dispctl-tray.exe", @"C:\Program Files\dispctl\dispctl-tray.exe", true)]
    [InlineData(@"C:\Apps\dispctl\other.exe", @"C:\Apps\dispctl\dispctl-tray.exe", false)]
    [InlineData(null, @"C:\Apps\dispctl\dispctl-tray.exe", false)]
    [InlineData("   ", @"C:\Apps\dispctl\dispctl-tray.exe", false)]
    [InlineData("bad\0path", @"C:\Apps\dispctl\dispctl-tray.exe", false)]
    public void PathsMatch_MatchesCaseInsensitiveAndKnownFolderPaths(
        string? storedPath,
        string targetPath,
        bool expected)
    {
        bool actual = NotifyIconPromoter.PathsMatch(
            storedPath,
            targetPath,
            guid => string.Equals(guid, "{6D809377-6AF0-444B-8957-A3773F02200E}", StringComparison.OrdinalIgnoreCase)
                ? @"C:\Program Files"
                : null);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TryPromoteIfUnset_PromotesUnsetMatchingEntryAndRespectsExplicitZero()
    {
        string testRoot = $@"Software\dispctl-tests\{Guid.NewGuid():N}";
        const string targetExe = @"C:\Apps\dispctl\dispctl-tray.exe";
        const string otherExe = @"C:\Apps\other\other.exe";

        try
        {
            using (var root = Registry.CurrentUser.CreateSubKey(testRoot, writable: true))
            {
                using (var otherPathKey = root.CreateSubKey("other-path", writable: true))
                {
                    otherPathKey.SetValue("ExecutablePath", otherExe, RegistryValueKind.String);
                    otherPathKey.SetValue("UID", 1, RegistryValueKind.DWord);
                }

                using (var otherUidKey = root.CreateSubKey("other-uid", writable: true))
                {
                    otherUidKey.SetValue("ExecutablePath", targetExe, RegistryValueKind.String);
                    otherUidKey.SetValue("UID", 99, RegistryValueKind.DWord);
                }
            }

            Assert.Equal(NotifyIconPromoteResult.NotFound, NotifyIconPromoter.TryPromoteIfUnset(targetExe, 1, testRoot));

            using (var root = Registry.CurrentUser.OpenSubKey(testRoot, writable: true)!)
            using (var matchKey = root.CreateSubKey("match-unset", writable: true))
            {
                matchKey.SetValue("ExecutablePath", targetExe, RegistryValueKind.String);
                matchKey.SetValue("UID", 1, RegistryValueKind.DWord);
            }

            Assert.Equal(NotifyIconPromoteResult.Promoted, NotifyIconPromoter.TryPromoteIfUnset(targetExe, 1, testRoot));
            using (var matchKey = Registry.CurrentUser.OpenSubKey($@"{testRoot}\match-unset", writable: false)!)
            {
                Assert.Equal(1, matchKey.GetValue("IsPromoted"));
            }

            Assert.Equal(NotifyIconPromoteResult.AlreadyConfigured, NotifyIconPromoter.TryPromoteIfUnset(targetExe, 1, testRoot));

            using (var matchKey = Registry.CurrentUser.OpenSubKey($@"{testRoot}\match-unset", writable: true)!)
            {
                matchKey.SetValue("IsPromoted", 0, RegistryValueKind.DWord);
            }

            Assert.Equal(NotifyIconPromoteResult.AlreadyConfigured, NotifyIconPromoter.TryPromoteIfUnset(targetExe, 1, testRoot));
            using (var matchKey = Registry.CurrentUser.OpenSubKey($@"{testRoot}\match-unset", writable: false)!)
            {
                Assert.Equal(0, matchKey.GetValue("IsPromoted"));
            }

            using (var otherPathKey = Registry.CurrentUser.OpenSubKey($@"{testRoot}\other-path", writable: false)!)
            {
                Assert.Null(otherPathKey.GetValue("IsPromoted"));
            }

            using (var otherUidKey = Registry.CurrentUser.OpenSubKey($@"{testRoot}\other-uid", writable: false)!)
            {
                Assert.Null(otherUidKey.GetValue("IsPromoted"));
            }
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(testRoot, throwOnMissingSubKey: false);
        }
    }
}
