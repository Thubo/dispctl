using DispCtl.Core.Services;
using Xunit;

namespace DispCtl.Tests;

public sealed class ShortcutCreatorTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"dispctl-sc-{Guid.NewGuid():N}");

    public ShortcutCreatorTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    [Theory]
    [InlineData("my_config", "my_config")]
    [InlineData("", "\"\"")]
    [InlineData("My Profile", "\"My Profile\"")]
    [InlineData("has \"quote\"", "\"has \\\"quote\\\"\"")]
    [InlineData(@"C:\My Folder\", "\"C:\\My Folder\\\\\"")]
    public void QuoteWin32Argument_FollowsWindowsRules(string input, string expected)
    {
        Assert.Equal(expected, ShortcutCreator.QuoteWin32Argument(input));
    }

    [Theory]
    [InlineData("bad\rname")]
    [InlineData("bad\nname")]
    [InlineData("bad\0name")]
    public void QuoteWin32Argument_RejectsControlChars(string input)
    {
        Assert.Throws<ArgumentException>(() => ShortcutCreator.QuoteWin32Argument(input));
    }

    [Theory]
    [InlineData(@"..\escape")]
    [InlineData(@"sub\nested")]
    [InlineData("sub/nested")]
    [InlineData(@"C:\evil\link")]
    [InlineData("bad:name")]
    [InlineData("bad\nname")]
    public void CreateProfileShortcut_RejectsPathTraversalAndInvalidTitles(string title)
    {
        Assert.Throws<ArgumentException>(() =>
            ShortcutCreator.CreateProfileShortcut("my_config", _tempDir, title, exeDir: _tempDir));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("evil\r\n")]
    [InlineData("evil\0")]
    public void CreateProfileShortcut_RejectsInvalidProfileNames(string profileName)
    {
        Assert.Throws<ArgumentException>(() =>
            ShortcutCreator.CreateProfileShortcut(profileName, _tempDir, "valid", exeDir: _tempDir));
    }

    [Fact]
    public void CreateProfileShortcut_CreatesValidLnkFileInOutputDir()
    {
        File.WriteAllText(Path.Combine(_tempDir, "dispctlw.exe"), string.Empty);
        string created = ShortcutCreator.CreateProfileShortcut("my_config", _tempDir, "My Config", exeDir: _tempDir);

        Assert.True(File.Exists(created));
        Assert.Equal(".lnk", Path.GetExtension(created));
        Assert.Equal(_tempDir, Path.GetDirectoryName(created));
    }

    [Fact]
    public void ResolveTargetExecutable_PrefersLauncher_ThenCliFallback()
    {
        string expectedCli = Path.Combine(_tempDir, "dispctl.exe");
        string expectedLauncher = Path.Combine(_tempDir, "dispctlw.exe");

        Assert.Equal(expectedCli, ShortcutCreator.ResolveTargetExecutable(_tempDir));

        File.WriteAllText(expectedLauncher, string.Empty);
        Assert.Equal(expectedLauncher, ShortcutCreator.ResolveTargetExecutable(_tempDir));
    }

    [Fact]
    public void ResolveTargetExecutable_UsesStableWingetLinksSymlink_WhenInsideWingetPackages()
    {
        string pkgDir = Path.Combine(_tempDir, "Microsoft", "WinGet", "Packages", "Example.dispctl");
        string linksDir = Path.Combine(_tempDir, "Microsoft", "WinGet", "Links");
        Directory.CreateDirectory(pkgDir);
        Directory.CreateDirectory(linksDir);

        File.WriteAllText(Path.Combine(pkgDir, "dispctlw.exe"), string.Empty);
        string linkedLauncher = Path.Combine(linksDir, "dispctlw.exe");
        File.WriteAllText(linkedLauncher, string.Empty);

        Assert.Equal(linkedLauncher, ShortcutCreator.ResolveTargetExecutable(pkgDir, linksDir));
    }

    [Fact]
    public void ResolveTargetExecutable_FallsBackToWingetLinkedCli_WhenOnlyCliLinked()
    {
        string pkgDir = Path.Combine(_tempDir, "Microsoft", "WinGet", "Packages", "Example.dispctl");
        string linksDir = Path.Combine(_tempDir, "Microsoft", "WinGet", "Links");
        Directory.CreateDirectory(pkgDir);
        Directory.CreateDirectory(linksDir);

        File.WriteAllText(Path.Combine(pkgDir, "dispctl.exe"), string.Empty);
        string linkedCli = Path.Combine(linksDir, "dispctl.exe");
        File.WriteAllText(linkedCli, string.Empty);

        Assert.Equal(linkedCli, ShortcutCreator.ResolveTargetExecutable(pkgDir, linksDir));
    }

    [Theory]
    [InlineData("shell32.dll,15", "shell32.dll", 15)]
    [InlineData("shell32.dll,-16", "shell32.dll", -16)]
    public void ParseIconSpec_HandlesDllAndIndices(string input, string expectedPath, int expectedIndex)
    {
        var (path, index) = ShortcutCreator.ParseIconSpec(input);
        Assert.Equal(expectedPath, path);
        Assert.Equal(expectedIndex, index);
    }

    [Fact]
    public void ParseIconSpec_ExpandsEnvVarsAndResolvesPaths()
    {
        string icoPath = Path.Combine(_tempDir, "custom.ico");
        File.WriteAllText(icoPath, string.Empty);

        var (plainPath, plainIdx) = ShortcutCreator.ParseIconSpec(icoPath);
        Assert.Equal(Path.GetFullPath(icoPath), plainPath);
        Assert.Equal(0, plainIdx);

        var (envPath, envIdx) = ShortcutCreator.ParseIconSpec(@"%SystemRoot%\System32\imageres.dll,109");
        Assert.Equal(Path.GetFullPath(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\imageres.dll")), envPath);
        Assert.Equal(109, envIdx);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(",15")]
    [InlineData("shell32.dll,abc")]
    [InlineData("bad\npath.ico")]
    [InlineData("bad\0path.ico")]
    public void ParseIconSpec_RejectsInvalidSpecs(string input)
    {
        Assert.Throws<ArgumentException>(() => ShortcutCreator.ParseIconSpec(input));
    }

    [Fact]
    public void CreateProfileShortcut_WithCustomIcon_CreatesValidLnkFile()
    {
        File.WriteAllText(Path.Combine(_tempDir, "dispctlw.exe"), string.Empty);
        string created = ShortcutCreator.CreateProfileShortcut(
            "my_config",
            _tempDir,
            "My Config Icon",
            exeDir: _tempDir,
            iconSpec: "shell32.dll,15");

        Assert.True(File.Exists(created));
        Assert.Equal(".lnk", Path.GetExtension(created));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch
        {
        }
    }
}
