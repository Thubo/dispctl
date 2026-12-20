using System.Text.Json;
using DispCtl.Core.Models;
using DispCtl.Core.Services;
using Xunit;

namespace DispCtl.Tests;

public sealed class DiagnosticServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"dispctl-diag-{Guid.NewGuid():N}");

    public DiagnosticServiceTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void SanitizePaths_ReplacesUserDirectoriesLongestFirstAndPreservesHardwarePaths()
    {
        const string userProfile = @"C:\Users\ExampleUser";
        const string appData = @"C:\Users\ExampleUser\AppData\Roaming";
        const string localAppData = @"C:\Users\ExampleUser\AppData\Local";
        const string input = @"cfg=C:\Users\ExampleUser\AppData\Roaming\dispctl\profiles.json log=c:\users\exampleuser\appdata\local\dispctl\last_run.log home=C:\Users\ExampleUser\Desktop hw=\\?\DISPLAY#AAA1001#0&00000000&0&UID101#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}";

        string sanitized = DiagnosticService.SanitizePaths(input, localAppData, appData, userProfile);

        Assert.Contains(@"cfg=<APPDATA>\dispctl\profiles.json", sanitized);
        Assert.Contains(@"log=<LOCALAPPDATA>\dispctl\last_run.log", sanitized);
        Assert.Contains(@"home=<USERPROFILE>\Desktop", sanitized);
        Assert.Contains(@"\\?\DISPLAY#AAA1001#", sanitized);
        Assert.DoesNotContain("ExampleUser", sanitized, StringComparison.OrdinalIgnoreCase);

        string forwardInput = "path=C:/Users/ExampleUser/AppData/Local/dispctl/debug.log";
        string forwardSanitized = DiagnosticService.SanitizePaths(forwardInput, localAppData, appData, userProfile);
        Assert.Equal("path=<LOCALAPPDATA>/dispctl/debug.log", forwardSanitized);
    }

    [Fact]
    public void BuildReport_ValidMissingAndCorruptConfigs_AreHandledWithoutThrowing()
    {
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor(hz: 144) with { HdrSupported = true, HdrEnabled = false, ScalePercent = 125 }]);

        // Missing config
        string missingPath = Path.Combine(_tempDir, "missing.json");
        var missingReport = DiagnosticService.BuildReport(backend, missingPath);
        Assert.False(missingReport.Config.Exists);
        Assert.Null(missingReport.Config.LoadError);
        Assert.NotNull(missingReport.Backend);

        // Corrupt config
        string corruptPath = Path.Combine(_tempDir, "corrupt.json");
        File.WriteAllText(corruptPath, "{ not valid json");
        var corruptReport = DiagnosticService.BuildReport(backend, corruptPath);
        Assert.True(corruptReport.Config.Exists);
        Assert.NotNull(corruptReport.Config.LoadError);
        Assert.Null(corruptReport.Config.LoadedConfig);

        // Valid config with active matching profile
        string validPath = Path.Combine(_tempDir, "profiles.json");
        ProfileStore.SaveSnapshot(validPath, "my_config", backend.Displays);
        string logPath = Path.Combine(_tempDir, "last_run.log");
        File.WriteAllText(logPath, "line1\nline2\n");

        var validReport = DiagnosticService.BuildReport(backend, validPath, logPath);
        Assert.True(validReport.Config.Exists);
        Assert.Null(validReport.Config.LoadError);
        Assert.Equal("my_config", validReport.Config.ActiveMatchingProfile);
        Assert.Equal(1, validReport.Config.ProfileCount);
        Assert.Contains("line2", validReport.RecentLogTail);
    }

    [Fact]
    public void FormatText_IncludesAllSectionsWithAsciiAndInvariantFormatting()
    {
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor(hz: 144) with { HdrSupported = true, HdrEnabled = false, ScalePercent = 125 }]);
        string cfg = Path.Combine(_tempDir, "profiles.json");
        ProfileStore.SaveSnapshot(cfg, "my_config", backend.Displays);
        string log = Path.Combine(_tempDir, "last_run.log");
        File.WriteAllText(log, "sample log line");

        var report = DiagnosticService.BuildReport(backend, cfg, log);
        string text = DiagnosticService.FormatText(report);

        Assert.Contains("=== dispctl Diagnostic Report ===", text);
        Assert.Contains("[Environment]", text);
        Assert.Contains("[Displays]", text);
        Assert.Contains("[Config]", text);
        Assert.Contains("[Backend Probes]", text);
        Assert.Contains("[DXGI Outputs]", text);
        Assert.Contains("DXGI: modes=24 hr=0x00000000", text);
        Assert.Contains("[Raw CCD Paths]", text);
        Assert.Contains("[Raw CCD Modes]", text);
        Assert.Contains("[Recent Log]", text);
        Assert.Contains("143.98 Hz", text);
        Assert.Contains("rot=0deg", text);
        Assert.DoesNotContain("°", text);
    }

    [Fact]
    public void FormatText_FlagsGdiDxgiMismatchWarning_WhenActiveOutputHasZeroDxgiModes()
    {
        var report = new DiagnosticReport
        {
            ToolVersion = CommandRunner.Version,
            GeneratedAtUtc = "2026-12-20T00:00:00.000Z",
            Environment = new EnvironmentDiagnostics
            {
                OsDescription = "Windows 11",
                OsVersion = "10.0.26300.0",
                OsArchitecture = "X64",
                ProcessArchitecture = "X64",
                FrameworkDescription = ".NET 8",
                ProcessName = "dispctl.exe"
            },
            Displays = [MockDisplayBackend.PrimaryMonitor()],
            Config = new ConfigDiagnostics { ResolvedPath = "<APPDATA>\\dispctl\\profiles.json", Exists = false },
            Backend = new BackendDiagnostics
            {
                TotalRawPaths = 0,
                TotalRawModes = 0,
                RawPaths = [],
                RawModes = [],
                DxgiOutputs =
                [
                    new DxgiOutputDiagnostic
                    {
                        AdapterDescription = "Test GPU",
                        DeviceName = @"\\.\DISPLAY1",
                        AttachedToDesktop = true,
                        Width = 2560,
                        Height = 1440,
                        ModeCountRgba = 0,
                        QueryHr = 0
                    }
                ],
                Probes =
                [
                    new DisplayProbeInfo
                    {
                        TargetId = 101,
                        SourceId = 0,
                        DisplayLabel = "ACME-27Q",
                        GdiDeviceName = @"\\.\DISPLAY1",
                        IsActive = true,
                        DxgiModeCount = 0,
                        DxgiQueryHr = 0,
                        SupportedGdiModes = ["2560x1440 @ 60, 144 Hz"]
                    }
                ]
            }
        };

        string text = DiagnosticService.FormatText(report);
        Assert.Contains("[WARNING: GDI/DXGI mismatch - 0 DXGI modes]", text);
        Assert.Contains("modesRgba=0", text);
    }

    [Fact]
    public void FormatJson_ProducesValidSourceGeneratedJson()
    {
        var backend = new MockDisplayBackend([MockDisplayBackend.PrimaryMonitor()]);
        string cfg = Path.Combine(_tempDir, "missing.json");
        var report = DiagnosticService.BuildReport(backend, cfg);

        string json = DiagnosticService.FormatJson(report);
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
        Assert.Equal(CommandRunner.Version, doc.RootElement.GetProperty("toolVersion").GetString());
        Assert.Equal(1, doc.RootElement.GetProperty("displays").GetArrayLength());
        Assert.True(doc.RootElement.TryGetProperty("backend", out _));
        Assert.True(doc.RootElement.TryGetProperty("config", out _));
    }

    [Fact]
    public void DebugLogWriter_ReadTail_CapsLinesAndBytesAndHandlesMissingFile()
    {
        Assert.Null(DebugLogWriter.ReadTail(Path.Combine(_tempDir, "does-not-exist.log")));

        string logFile = Path.Combine(_tempDir, "big.log");
        var lines = Enumerable.Range(1, 200).Select(i => $"entry-{i:D4}-payload-text-for-tail-check");
        File.WriteAllLines(logFile, lines);

        string? lineCapped = DebugLogWriter.ReadTail(logFile, maxLines: 5, maxBytes: 8192);
        Assert.NotNull(lineCapped);
        var split = lineCapped.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, split.Length);
        Assert.Equal("entry-0196-payload-text-for-tail-check", split[0]);
        Assert.Equal("entry-0200-payload-text-for-tail-check", split[^1]);

        string? byteCapped = DebugLogWriter.ReadTail(logFile, maxLines: 100, maxBytes: 120);
        Assert.NotNull(byteCapped);
        Assert.Contains("entry-0200-payload-text-for-tail-check", byteCapped);
        Assert.DoesNotContain("entry-0001-payload-text-for-tail-check", byteCapped);

        string emptyFile = Path.Combine(_tempDir, "empty.log");
        File.WriteAllText(emptyFile, string.Empty);
        Assert.Equal(string.Empty, DebugLogWriter.ReadTail(emptyFile));
    }

    [Fact]
    public void DebugLogWriter_WriteLastRunAppendAndAtomicText_WorkAndRejectControlChars()
    {
        string lastRun = Path.Combine(_tempDir, "last_run.log");
        string sessionLog = Path.Combine(_tempDir, "session.log");
        string atomicFile = Path.Combine(_tempDir, "atomic.txt");
        var result = new CommandResult { ExitCode = 0, Output = "ok", Error = string.Empty, DebugLog = "[+1ms] trace" };

        DebugLogWriter.WriteLastRun(lastRun, ["list"], result, 12);
        string lastText = File.ReadAllText(lastRun);
        Assert.Contains("exit=0 elapsed=12ms", lastText);
        Assert.Contains("[+1ms] trace", lastText);

        DebugLogWriter.AppendSessionLog(sessionLog, "test", ["list"], result, 12);
        DebugLogWriter.AppendSessionLog(sessionLog, "test", ["diag"], result, 5);
        string sessionText = File.ReadAllText(sessionLog);
        Assert.Equal(2, sessionText.Split("source=test", StringSplitOptions.None).Length - 1);

        DebugLogWriter.WriteAtomicText(atomicFile, "hello");
        Assert.Equal("hello", File.ReadAllText(atomicFile));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        Assert.Throws<ArgumentException>(() => DebugLogWriter.ValidatePath("bad\r\npath", "path"));
        Assert.Throws<ArgumentException>(() => DebugLogWriter.ValidateNoControlChars("bad\0val", "val"));
        Assert.Throws<ArgumentException>(() => DebugLogWriter.WriteAtomicText("bad\nfile.txt", "x"));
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
