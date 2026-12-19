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
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor(), MockDisplayBackend.SecondaryMonitor()]);
        var runner = new CommandRunner(backend);

        var res = runner.Execute(["list"]);
        Assert.Equal(0, res.ExitCode);
        Assert.Contains("143.98 Hz", res.Output);
        Assert.Contains("59.94 Hz", res.Output);
        Assert.Contains("rot=0deg", res.Output);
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
