using System.Text.Json;
using DispCtl.Core.Models;
using DispCtl.Core.Services;
using Xunit;

namespace DispCtl.Tests;

public sealed class CommandRunnerTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"dispctl-cli-{Guid.NewGuid():N}");

    public CommandRunnerTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    [Theory]
    [InlineData]
    [InlineData("--help")]
    [InlineData("-h")]
    public void HelpAndNoArgs_ReturnUsageWithExit0(params string[] args)
    {
        var runner = new CommandRunner(new MockDisplayBackend([]));
        var res = runner.Execute(args);
        Assert.Equal(0, res.ExitCode);
        Assert.Contains("Usage:", res.Output);
    }

    [Theory]
    [InlineData("--version")]
    [InlineData("-v")]
    public void VersionFlag_MatchesAssemblyVersion(string flag)
    {
        var runner = new CommandRunner(new MockDisplayBackend([]));
        var res = runner.Execute([flag]);
        Assert.Equal(0, res.ExitCode);
        Assert.Equal($"dispctl {CommandRunner.Version}", res.Output);
        Assert.NotEmpty(CommandRunner.Version);
    }

    [Fact]
    public void ListPlainText_UsesInvariantDecimalAndAsciiRotation()
    {
        var primary = MockDisplayBackend.PrimaryMonitor() with { ScalePercent = 125, HdrSupported = true, HdrEnabled = false };
        var secondary = MockDisplayBackend.SecondaryMonitor() with { ScalePercent = 100, HdrSupported = false, HdrEnabled = null };
        var backend = new MockDisplayBackend([primary, secondary]);
        var runner = new CommandRunner(backend);

        var res = runner.Execute(["list"]);
        Assert.Equal(0, res.ExitCode);
        Assert.Contains("143.98 Hz", res.Output);
        Assert.Contains("59.94 Hz", res.Output);
        Assert.Contains("rot=0deg", res.Output);
        Assert.Contains("scale=125%", res.Output);
        Assert.Contains("hdr=off", res.Output);
        Assert.DoesNotContain("°", res.Output);
    }

    [Fact]
    public void ListEmpty_ReturnsFriendlyMessage()
    {
        var runner = new CommandRunner(new MockDisplayBackend([]));
        var res = runner.Execute(["list"]);
        Assert.Equal(0, res.ExitCode);
        Assert.Contains("No displays detected.", res.Output);
    }

    [Fact]
    public void ListJson_ReturnsValidJsonArrayWithAllDisplays()
    {
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor(), MockDisplayBackend.SecondaryMonitor(), MockDisplayBackend.VirtualDisplay()]);
        var runner = new CommandRunner(backend);

        var res = runner.Execute(["list", "--json"]);
        Assert.Equal(0, res.ExitCode);

        using var doc = JsonDocument.Parse(res.Output);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(3, doc.RootElement.GetArrayLength());
    }

    [Fact]
    public void SaveAndApplyDryRun_CallsBackendWithDryRunTrue()
    {
        string cfg = Path.Combine(_tempDir, "profiles.json");
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor(), MockDisplayBackend.SecondaryMonitor()]);
        var runner = new CommandRunner(backend);

        var saveRes = runner.Execute(["save", "work", "--config", cfg]);
        Assert.Equal(0, saveRes.ExitCode);

        var profilesRes = runner.Execute(["profiles", "--config", cfg]);
        Assert.Equal(0, profilesRes.ExitCode);
        Assert.Contains("work", profilesRes.Output);

        var dryRes = runner.Execute(["apply", "work", "--dry-run", "--config", cfg]);
        Assert.Equal(0, dryRes.ExitCode);
        Assert.Single(backend.Calls);
        Assert.True(backend.Calls[0].DryRun);
    }

    [Fact]
    public void Set_SupportsEqualsSyntaxAndAllOptions()
    {
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor(primary: true, x: 0, y: 0), MockDisplayBackend.SecondaryMonitor(primary: false, x: 2560, y: 0)]);
        var runner = new CommandRunner(backend);

        var res = runner.Execute([
            "set",
            "--monitor=ACME",
            "--res=2560x1440",
            "--refresh=120",
            "--pos=-2560,0",
            "--rotation=90",
            "--primary",
            "--dry-run",
            "--config", Path.Combine(_tempDir, "none.json")
        ]);

        Assert.Equal(0, res.ExitCode);
        Assert.Single(backend.Calls);
        Assert.True(backend.Calls[0].DryRun);
        var main = backend.Calls[0].Active.Single(d => d.Display.FriendlyName.Contains("ACME"));
        Assert.Equal(90, main.Rotation);
        Assert.Equal(120, main.RefreshHz);
        Assert.True(main.Primary);
    }

    [Theory]
    [InlineData("bogus")]
    [InlineData("list", "--bogus")]
    [InlineData("apply", "work", "--dryrun")]
    [InlineData("apply", "work", "--config")]
    [InlineData("apply", "work", "extra")]
    [InlineData("save")]
    [InlineData("save", "bad\nname")]
    [InlineData("shortcut")]
    [InlineData("set")]
    [InlineData("set", "--monitor", "ACME", "--enable", "--disable")]
    [InlineData("set", "--monitor", "ACME", "--res", "abc")]
    [InlineData("set", "--monitor", "ACME", "--res", "0x1080")]
    [InlineData("set", "--monitor", "ACME", "--refresh", "0")]
    [InlineData("set", "--monitor", "ACME", "--refresh", "-60")]
    [InlineData("set", "--monitor", "ACME", "--refresh", "NaN")]
    [InlineData("set", "--monitor", "ACME", "--refresh", "Infinity")]
    [InlineData("set", "--monitor", "ACME", "--pos", "100")]
    [InlineData("set", "--monitor", "ACME", "--rotation", "45")]
    [InlineData("set", "--monitor", "ACME", "--hdr", "maybe")]
    [InlineData("set", "--monitor", "ACME", "--scale", "110")]
    public void InvalidArguments_ReturnExitCode2(params string[] args)
    {
        var runner = new CommandRunner(new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]));
        var res = runner.Execute(args);
        Assert.Equal(2, res.ExitCode);
        Assert.NotEmpty(res.Error);
    }

    [Fact]
    public void UnknownProfile_AndMissingShortcutProfile_ReturnExitCode2()
    {
        string cfg = Path.Combine(_tempDir, "profiles.json");
        ProfileStore.Save(cfg, new ProfileConfig());

        var runner = new CommandRunner(new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]));
        Assert.Equal(2, runner.Execute(["apply", "nope", "--config", cfg]).ExitCode);
        Assert.Equal(2, runner.Execute(["shortcut", "nope", "--config", cfg, "--out", _tempDir]).ExitCode);
    }

    [Fact]
    public void BackendFailure_ReturnsExitCode1()
    {
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor(primary: true, y: 0)])
        {
            NextResult = new BackendResult
            {
                Success = false,
                Win32Error = 31,
                Message = "Driver rejected mode."
            }
        };

        var runner = new CommandRunner(backend);
        var res = runner.Execute(["set", "--monitor", "ACME", "--refresh", "120", "--config", Path.Combine(_tempDir, "none.json")]);
        Assert.Equal(1, res.ExitCode);
        Assert.Contains("Driver rejected mode.", res.Error);
    }

    [Fact]
    public void BackendException_ReturnsExitCode1()
    {
        var runner = new CommandRunner(new ThrowingBackend());
        var res = runner.Execute(["list"]);
        Assert.Equal(1, res.ExitCode);
        Assert.Contains("boom", res.Error);
    }

    [Fact]
    public void ApplyConfirm_WhenConfirmed_ReturnsExit0AndAppliesOnce()
    {
        string cfg = Path.Combine(_tempDir, "profiles.json");
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor(), MockDisplayBackend.SecondaryMonitor()]);
        var prompt = new StubConfirmationPrompt(true);
        var runner = new CommandRunner(backend, prompt);

        Assert.Equal(0, runner.Execute(["save", "work", "--config", cfg]).ExitCode);
        var res = runner.Execute(["apply", "work", "--confirm", "--config", cfg]);

        Assert.Equal(0, res.ExitCode);
        Assert.Single(backend.Calls);
        Assert.Equal([CommandRunner.DefaultConfirmSeconds], prompt.Timeouts);
        Assert.Contains("Changes kept.", res.Output);
    }

    [Fact]
    public void ApplyConfirm_WhenDeclined_RevertsToPreviousAndReturnsExit3()
    {
        string cfg = Path.Combine(_tempDir, "profiles.json");
        var primary = MockDisplayBackend.PrimaryMonitor(active: true, primary: true, hz: 144, x: 0, y: 0);
        var secondary = MockDisplayBackend.SecondaryMonitor(active: true, primary: false, hz: 60, x: 2560, y: 0);
        var backend = new MockDisplayBackend([primary, secondary]);
        var prompt = new StubConfirmationPrompt(false);
        var runner = new CommandRunner(backend, prompt);

        Assert.Equal(0, runner.Execute(["save", "dual", "--config", cfg]).ExitCode);

        // Apply a single-monitor profile with --confirm 10 and decline.
        var res = runner.Execute(["set", "--monitor", "BETA-24F", "--disable", "--confirm", "10", "--config", cfg]);

        Assert.Equal(CommandRunner.RevertedExitCode, res.ExitCode);
        Assert.Equal(2, backend.Calls.Count);
        Assert.Single(backend.Calls[0].Active);
        Assert.Equal(2, backend.Calls[1].Active.Count);
        Assert.Equal([10], prompt.Timeouts);
        Assert.Contains("reverted", res.Output);
    }

    [Fact]
    public void ApplyConfirmBeforePositional_WorksCleanly()
    {
        string cfg = Path.Combine(_tempDir, "profiles.json");
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]);
        var prompt = new StubConfirmationPrompt(true);
        var runner = new CommandRunner(backend, prompt);

        Assert.Equal(0, runner.Execute(["save", "work", "--config", cfg]).ExitCode);
        var res = runner.Execute(["apply", "--confirm", "work", "--config", cfg]);

        Assert.Equal(0, res.ExitCode);
        Assert.Equal([CommandRunner.DefaultConfirmSeconds], prompt.Timeouts);
    }

    [Fact]
    public void ApplyConfirmDryRun_DoesNotPrompt()
    {
        string cfg = Path.Combine(_tempDir, "profiles.json");
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]);
        var prompt = new StubConfirmationPrompt(false);
        var runner = new CommandRunner(backend, prompt);

        Assert.Equal(0, runner.Execute(["save", "work", "--config", cfg]).ExitCode);
        var res = runner.Execute(["apply", "work", "--confirm=20", "--dry-run", "--config", cfg]);

        Assert.Equal(0, res.ExitCode);
        Assert.Empty(prompt.Timeouts);
        Assert.Contains("20s auto-revert", res.Output);
    }

    [Theory]
    [InlineData("--confirm=0")]
    [InlineData("--confirm=-5")]
    [InlineData("--confirm=999")]
    [InlineData("--confirm=abc")]
    public void ApplyConfirm_InvalidTimeout_ReturnsExitCode2(string arg)
    {
        string cfg = Path.Combine(_tempDir, "profiles.json");
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]);
        var runner = new CommandRunner(backend, new StubConfirmationPrompt(true));

        Assert.Equal(0, runner.Execute(["save", "work", "--config", cfg]).ExitCode);
        var res = runner.Execute(["apply", "work", arg, "--config", cfg]);
        Assert.Equal(2, res.ExitCode);
    }

    [Fact]
    public void ApplyConfirm_RollbackFailure_ReturnsExitCode1()
    {
        string cfg = Path.Combine(_tempDir, "profiles.json");
        var backend = new FailOnSecondApplyBackend([MockDisplayBackend.PrimaryMonitor()]);
        var runner = new CommandRunner(backend, new StubConfirmationPrompt(false));

        Assert.Equal(0, runner.Execute(["save", "work", "--config", cfg]).ExitCode);
        var res = runner.Execute(["apply", "work", "--confirm", "5", "--config", cfg]);

        Assert.Equal(1, res.ExitCode);
        Assert.Contains("Failed to revert", res.Error);
    }

    [Fact]
    public void Set_WithHdrAndScale_PassesValuesToBackend()
    {
        var primary = MockDisplayBackend.PrimaryMonitor() with { HdrSupported = true, HdrEnabled = false, ScalePercent = 100 };
        var backend = new MockDisplayBackend([primary]);
        var runner = new CommandRunner(backend);

        var res = runner.Execute(["set", "--monitor", "ACME", "--hdr", "on", "--scale", "125%", "--dry-run", "--config", Path.Combine(_tempDir, "none.json")]);
        Assert.Equal(0, res.ExitCode);
        Assert.Contains("hdr=on", res.Output);
        Assert.Contains("scale=125%", res.Output);
        Assert.True(backend.Calls[0].Active[0].Hdr);
        Assert.Equal(125, backend.Calls[0].Active[0].ScalePercent);
    }

    [Fact]
    public void ShortcutWithIcon_SucceedsAndCreatesFile()
    {
        string cfg = Path.Combine(_tempDir, "profiles.json");
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]);
        var runner = new CommandRunner(backend);

        Assert.Equal(0, runner.Execute(["save", "work", "--config", cfg]).ExitCode);
        var res = runner.Execute(["shortcut", "work", "--out", _tempDir, "--name", "WorkIcon", "--icon", "shell32.dll,15", "--config", cfg]);

        Assert.Equal(0, res.ExitCode);
        Assert.True(File.Exists(Path.Combine(_tempDir, "WorkIcon.lnk")));
    }

    [Fact]
    public void Diag_TextJsonAndOutFile_WorkCorrectly()
    {
        string cfg = Path.Combine(_tempDir, "profiles.json");
        string outFile = Path.Combine(_tempDir, "report.txt");
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]);
        var runner = new CommandRunner(backend);

        Assert.Equal(0, runner.Execute(["save", "my_config", "--config", cfg]).ExitCode);

        var textRes = runner.Execute(["diag", "--config", cfg], localAppDataDir: _tempDir);
        Assert.Equal(0, textRes.ExitCode);
        Assert.Contains("=== dispctl Diagnostic Report ===", textRes.Output);
        Assert.Contains("[Backend Probes]", textRes.Output);

        var jsonRes = runner.Execute(["diag", "--json", "--config", cfg], localAppDataDir: _tempDir);
        Assert.Equal(0, jsonRes.ExitCode);
        using var doc = JsonDocument.Parse(jsonRes.Output);
        Assert.Equal(CommandRunner.Version, doc.RootElement.GetProperty("toolVersion").GetString());

        var outRes = runner.Execute(["diag", "--out", outFile, "--config", cfg], localAppDataDir: _tempDir);
        Assert.Equal(0, outRes.ExitCode);
        Assert.True(File.Exists(outFile));
        Assert.Contains("=== dispctl Diagnostic Report ===", File.ReadAllText(outFile));
    }

    [Theory]
    [InlineData("diag", "unexpected")]
    [InlineData("diag", "--bogus")]
    [InlineData("diag", "--out")]
    [InlineData("diag", "--out", "bad\npath.txt")]
    public void Diag_InvalidArgsOrOutPath_ReturnExit2(params string[] args)
    {
        var runner = new CommandRunner(new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]));
        var res = runner.Execute(args, localAppDataDir: _tempDir);
        Assert.Equal(2, res.ExitCode);
        Assert.NotEmpty(res.Error);
    }

    [Fact]
    public void GlobalVerbose_PopulatesDebugLogAndPreservesCleanJsonOutput()
    {
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]);
        var runner = new CommandRunner(backend);

        var plainRes = runner.Execute(["--verbose", "list"]);
        Assert.Equal(0, plainRes.ExitCode);
        Assert.Contains("MockQueryDisplays", plainRes.DebugLog);

        var jsonRes = runner.Execute(["list", "--json", "--verbose"]);
        Assert.Equal(0, jsonRes.ExitCode);
        Assert.Contains("MockQueryDisplays", jsonRes.DebugLog);
        using var doc = JsonDocument.Parse(jsonRes.Output);
        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
    }

    [Fact]
    public void GlobalLog_AppendsTimestampedSessionLog()
    {
        string logPath = Path.Combine(_tempDir, "debug.log");
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]);
        var runner = new CommandRunner(backend);

        var first = runner.Execute(["list", "--log", logPath]);
        var second = runner.Execute(["--log=" + logPath, "list", "--json"]);

        Assert.Equal(0, first.ExitCode);
        Assert.Equal(0, second.ExitCode);

        string contents = File.ReadAllText(logPath);
        Assert.Equal(2, contents.Split("source=dispctl", StringSplitOptions.None).Length - 1);
        Assert.Contains("MockQueryDisplays", contents);
        Assert.Contains("exit=0", contents);
    }

    [Theory]
    [InlineData("list", "--log")]
    [InlineData("list", "--log", "--json")]
    [InlineData("list", "--log=")]
    [InlineData("list", "--log", "bad\npath.log")]
    public void GlobalLog_MissingValueOrControlChars_ReturnsExit2(params string[] args)
    {
        var runner = new CommandRunner(new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]));
        var res = runner.Execute(args);
        Assert.Equal(2, res.ExitCode);
        Assert.NotEmpty(res.Error);
    }

    [Fact]
    public void VersionWithLog_WritesSessionLog()
    {
        string logPath = Path.Combine(_tempDir, "ver.log");
        var runner = new CommandRunner(new MockDisplayBackend([]));
        var res = runner.Execute(["--version", "--log", logPath]);

        Assert.Equal(0, res.ExitCode);
        Assert.Equal($"dispctl {CommandRunner.Version}", res.Output);
        string log = File.ReadAllText(logPath);
        Assert.Contains("source=dispctl", log);
        Assert.Contains($"dispctl {CommandRunner.Version}", log);
    }

    [Fact]
    public void DiagJsonVerbose_PreservesCleanJsonStdoutAndCapturesTrace()
    {
        string cfg = Path.Combine(_tempDir, "missing.json");
        var runner = new CommandRunner(new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]));
        var res = runner.Execute(["diag", "--json", "--verbose", "--config", cfg], localAppDataDir: _tempDir);

        Assert.Equal(0, res.ExitCode);
        Assert.Contains("command='diag'", res.DebugLog);
        using var doc = JsonDocument.Parse(res.Output);
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
    }

    [Fact]
    public void Set_HdrOffAndPlainScale_AndMissingMonitorUsage()
    {
        var primary = MockDisplayBackend.PrimaryMonitor() with { HdrSupported = true, HdrEnabled = true, ScalePercent = 125 };
        var backend = new MockDisplayBackend([primary]);
        var runner = new CommandRunner(backend);

        var missingRes = runner.Execute(["set"]);
        Assert.Equal(2, missingRes.ExitCode);
        Assert.Contains("--hdr", missingRes.Error);
        Assert.Contains("--scale", missingRes.Error);

        var setRes = runner.Execute(["set", "--monitor", "ACME", "--hdr", "off", "--scale", "100", "--dry-run", "--config", Path.Combine(_tempDir, "none.json")]);
        Assert.Equal(0, setRes.ExitCode);
        Assert.False(backend.Calls[0].Active[0].Hdr);
        Assert.Equal(100, backend.Calls[0].Active[0].ScalePercent);
    }

    [Fact]
    public void Delete_RemovesProfileAndMissingReturnsExit2()
    {
        string cfg = Path.Combine(_tempDir, "profiles.json");
        var runner = new CommandRunner(new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]));

        Assert.Equal(0, runner.Execute(["save", "my_config", "--config", cfg]).ExitCode);
        var delOk = runner.Execute(["delete", "my_config", "--config", cfg]);
        Assert.Equal(0, delOk.ExitCode);
        Assert.Contains("Deleted profile 'my_config'", delOk.Output);

        var delMiss = runner.Execute(["delete", "my_config", "--config", cfg]);
        Assert.Equal(2, delMiss.ExitCode);
        Assert.Contains("not found", delMiss.Error);

        Assert.Equal(2, runner.Execute(["delete"]).ExitCode);
    }

    private sealed class StubConfirmationPrompt(bool result) : IConfirmationPrompt
    {
        public List<int> Timeouts { get; } = [];

        public bool Confirm(int timeoutSeconds, string description)
        {
            Timeouts.Add(timeoutSeconds);
            return result;
        }
    }

    private sealed class FailOnSecondApplyBackend(IReadOnlyList<DisplayInfo> displays) : DispCtl.Core.Backend.IDisplayBackend
    {
        private int _calls;
        public IReadOnlyList<DisplayInfo> QueryDisplays() => displays;
        public BackendResult ApplyTopology(IReadOnlyList<PlannedDisplay> activeDisplays, bool dryRun)
        {
            _calls++;
            return _calls == 1
                ? new BackendResult { Success = true, Win32Error = 0, Message = "ok" }
                : new BackendResult { Success = false, Win32Error = 31, Message = "revert failed" };
        }
    }

    private sealed class ThrowingBackend : DispCtl.Core.Backend.IDisplayBackend
    {
        public IReadOnlyList<DisplayInfo> QueryDisplays() => throw new InvalidOperationException("boom");
        public BackendResult ApplyTopology(IReadOnlyList<PlannedDisplay> activeDisplays, bool dryRun) => throw new InvalidOperationException("boom");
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
