using System.Runtime.InteropServices;
using DispCtl.Tray;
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
}
