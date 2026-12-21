using DispCtl.Core.Services;
using Xunit;

namespace DispCtl.Tests;

public sealed class ProfileStoreTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), $"dispctl-tests-{Guid.NewGuid():N}");

    public ProfileStoreTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    [Fact]
    public void SaveSnapshot_CapturesOnlyActiveDisplays_AndRoundTripsJson()
    {
        string path = Path.Combine(_tempDir, "profiles.json");
        var displays = new[]
        {
            MockDisplayBackend.PrimaryMonitor(active: true, primary: true, hz: 144, x: 0, y: 0) with
            {
                HdrSupported = true,
                HdrEnabled = true,
                ScalePercent = 125
            },
            MockDisplayBackend.SecondaryMonitor(active: true, primary: false, hz: 60, x: 2560, y: 0) with
            {
                HdrSupported = false,
                HdrEnabled = null,
                ScalePercent = 100
            },
            MockDisplayBackend.VirtualDisplay(active: false)
        };

        ProfileStore.SaveSnapshot(path, "my_config", displays);
        var loaded = ProfileStore.Load(path);

        Assert.Equal(1, loaded.Version);
        Assert.Equal(2, loaded.Monitors.Count);
        Assert.True(loaded.Profiles.ContainsKey("my_config"));
        Assert.Empty(Directory.GetFiles(_tempDir, "*.tmp"));

        var profile = loaded.Profiles["my_config"];
        Assert.Equal("disable", profile.Unlisted);
        Assert.Equal(2, profile.Displays.Count);
        Assert.True(profile.Displays[0].Primary);
        Assert.Equal(144, profile.Displays[0].RefreshHz);
        Assert.True(profile.Displays[0].Hdr);
        Assert.Equal(125, profile.Displays[0].ScalePercent);
        Assert.Equal(60, profile.Displays[1].RefreshHz);
        Assert.Equal(2560, profile.Displays[1].X);
        Assert.Null(profile.Displays[1].Hdr);
        Assert.Equal(100, profile.Displays[1].ScalePercent);
    }

    [Fact]
    public void SaveSnapshot_DeduplicatesIdenticalModelSlugs_AndReusesExistingDevicePath()
    {
        string path = Path.Combine(_tempDir, "dupes.json");
        var first = MockDisplayBackend.SecondaryMonitor(active: true, primary: true, x: 0, y: 0) with { TargetId = 1, DevicePath = @"\\?\PORT1" };
        var second = MockDisplayBackend.SecondaryMonitor(active: true, primary: false, x: 1920, y: 0) with { TargetId = 2, DevicePath = @"\\?\PORT2" };

        ProfileStore.SaveSnapshot(path, "p1", [first, second]);
        var cfg1 = ProfileStore.Load(path);
        Assert.Contains("beta-24f", cfg1.Monitors.Keys);
        Assert.Contains("beta-24f-2", cfg1.Monitors.Keys);

        // Re-saving reuses the exact same alias keys.
        ProfileStore.SaveSnapshot(path, "p2", [first, second]);
        var cfg2 = ProfileStore.Load(path);
        Assert.Equal(2, cfg2.Monitors.Count);
    }

    [Fact]
    public void SaveSnapshot_ThrowsWhenNoActiveDisplays()
    {
        string path = Path.Combine(_tempDir, "empty.json");
        Assert.Throws<InvalidOperationException>(() =>
            ProfileStore.SaveSnapshot(path, "none", [MockDisplayBackend.VirtualDisplay(active: false)]));
    }

    [Fact]
    public void Load_UnhappyPaths_ThrowExpectedExceptions()
    {
        string missing = Path.Combine(_tempDir, "missing.json");
        Assert.Throws<FileNotFoundException>(() => ProfileStore.Load(missing));

        string corrupt = Path.Combine(_tempDir, "corrupt.json");
        File.WriteAllText(corrupt, "{ not valid json");
        Assert.Throws<InvalidDataException>(() => ProfileStore.Load(corrupt));

        string badVersion = Path.Combine(_tempDir, "badver.json");
        File.WriteAllText(badVersion, """{ "version": 99 }""");
        Assert.Throws<InvalidDataException>(() => ProfileStore.Load(badVersion));

        string oversized = Path.Combine(_tempDir, "big.json");
        File.WriteAllText(oversized, new string(' ', (int)ProfileStore.MaxConfigBytes + 10));
        Assert.Throws<InvalidDataException>(() => ProfileStore.Load(oversized));
    }

    [Fact]
    public void Load_HandlesNullCollectionsGracefully()
    {
        string path = Path.Combine(_tempDir, "nulls.json");
        File.WriteAllText(path, """
            {
              "version": 1,
              "monitors": null,
              "profiles": {
                "p": { "unlisted": null, "displays": null }
              }
            }
            """);

        var cfg = ProfileStore.Load(path);
        Assert.NotNull(cfg.Monitors);
        Assert.Equal("disable", cfg.Profiles["p"].Unlisted);
        Assert.NotNull(cfg.Profiles["p"].Displays);
    }

    [Fact]
    public void ResolveConfigPath_PrefersExplicit_ThenPortable_ThenAppData()
    {
        string exeDir = Path.Combine(_tempDir, "exe");
        string appData = Path.Combine(_tempDir, "appdata");
        Directory.CreateDirectory(exeDir);

        string explicitPath = Path.Combine(_tempDir, "custom.json");
        Assert.Equal(explicitPath, ProfileStore.ResolveConfigPath(explicitPath, exeDir, appData));

        string appDataFallback = ProfileStore.ResolveConfigPath(null, exeDir, appData);
        Assert.Equal(Path.Combine(appData, "dispctl", "profiles.json"), appDataFallback);

        string portable = Path.Combine(exeDir, "profiles.json");
        File.WriteAllText(portable, "{}");
        Assert.Equal(portable, ProfileStore.ResolveConfigPath(null, exeDir, appData));
    }

    [Theory]
    [InlineData("""{ "version": 1, "monitors": { "m": null } }""")]
    [InlineData("""{ "version": 1, "profiles": { "p": null } }""")]
    [InlineData("""{ "version": 1, "profiles": { "p": { "displays": [null] } } }""")]
    public void Load_NullEntriesInJson_ThrowInvalidDataException(string json)
    {
        string path = Path.Combine(_tempDir, $"null-entry-{Guid.NewGuid():N}.json");
        File.WriteAllText(path, json);
        Assert.Throws<InvalidDataException>(() => ProfileStore.Load(path));
    }

    [Fact]
    public void Save_RejectsControlCharsInPath()
    {
        Assert.Throws<ArgumentException>(() =>
            ProfileStore.Save("bad\npath.json", new DispCtl.Core.Models.ProfileConfig()));
    }

    [Fact]
    public void DeleteProfile_RemovesTargetAndPreservesAliasesAndOthers()
    {
        string path = Path.Combine(_tempDir, "delete.json");
        var displays = new[] { MockDisplayBackend.PrimaryMonitor(), MockDisplayBackend.SecondaryMonitor() };
        ProfileStore.SaveSnapshot(path, "my_config", displays);
        ProfileStore.SaveSnapshot(path, "single_monitor", [displays[0]]);

        Assert.True(ProfileStore.DeleteProfile(path, "my_config"));
        var loaded = ProfileStore.Load(path);
        Assert.False(loaded.Profiles.ContainsKey("my_config"));
        Assert.True(loaded.Profiles.ContainsKey("single_monitor"));
        Assert.Equal(2, loaded.Monitors.Count);
    }

    [Fact]
    public void DeleteProfile_MissingProfileReturnsFalse()
    {
        string path = Path.Combine(_tempDir, "delete-miss.json");
        ProfileStore.SaveSnapshot(path, "my_config", [MockDisplayBackend.PrimaryMonitor()]);

        Assert.False(ProfileStore.DeleteProfile(path, "nonexistent"));
        Assert.Throws<ArgumentException>(() => ProfileStore.DeleteProfile(path, "bad\nname"));
    }

    [Fact]
    public void SerializeAndParseProfile_RoundTripsValidProfile()
    {
        var original = new DispCtl.Core.Models.DisplayProfile
        {
            Unlisted = DispCtl.Core.Models.UnlistedBehaviors.Keep,
            Displays =
            [
                new DispCtl.Core.Models.DisplayTargetConfig
                {
                    Monitor = "main",
                    Width = 2560,
                    Height = 1440,
                    RefreshHz = 120,
                    X = 0,
                    Y = 0,
                    Primary = true,
                    Rotation = 90,
                    Hdr = true,
                    ScalePercent = 125
                }
            ]
        };

        string json = ProfileStore.SerializeProfile(original);
        Assert.Contains("\"scale\": 125", json);
        Assert.True(ProfileStore.TryParseAndValidateProfile("my_config", json, out var parsed, out string? error));
        Assert.Null(error);
        Assert.NotNull(parsed);
        Assert.Equal("keep", parsed.Unlisted);
        Assert.Single(parsed.Displays);
        Assert.Equal(125, parsed.Displays[0].ScalePercent);
        Assert.True(parsed.Displays[0].Hdr);
        Assert.Equal(90, parsed.Displays[0].Rotation);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ not valid json")]
    [InlineData("""{ "unlisted": "disable", "displays": [] }""")]
    [InlineData("""{ "unlisted": "disable", "displays": [null] }""")]
    [InlineData("""{ "unlisted": "explode", "displays": [{ "monitor": "main" }] }""")]
    [InlineData("""{ "unlisted": "disable", "displays": [{ "monitor": "main", "rotation": 45 }] }""")]
    [InlineData("""{ "unlisted": "disable", "displays": [{ "monitor": "main", "scale": 111 }] }""")]
    [InlineData("""{ "unlisted": "disable", "displays": [{ "monitor": "main", "refreshHz": -60 }] }""")]
    [InlineData("""{ "unlisted": "disable", "displays": [{ "monitor": "" }] }""")]
    public void TryParseAndValidateProfile_RejectsInvalidJsonAndInvalidValues(string json)
    {
        Assert.False(ProfileStore.TryParseAndValidateProfile("my_config", json, out var parsed, out string? error));
        Assert.Null(parsed);
        Assert.NotEmpty(error!);
    }

    [Fact]
    public void SaveProfile_UpdatesSingleProfileWithoutAffectingOthers()
    {
        string path = Path.Combine(_tempDir, "save-profile.json");
        var displays = new[] { MockDisplayBackend.PrimaryMonitor(), MockDisplayBackend.SecondaryMonitor() };
        ProfileStore.SaveSnapshot(path, "my_config", displays);
        ProfileStore.SaveSnapshot(path, "single_monitor", [displays[0]]);

        var updated = new DispCtl.Core.Models.DisplayProfile
        {
            Unlisted = DispCtl.Core.Models.UnlistedBehaviors.Keep,
            Displays = [new DispCtl.Core.Models.DisplayTargetConfig { Monitor = "acme-27q", RefreshHz = 60, Primary = true }]
        };
        ProfileStore.SaveProfile(path, "single_monitor", updated);

        var loaded = ProfileStore.Load(path);
        Assert.True(loaded.Profiles.ContainsKey("my_config"));
        Assert.Equal("keep", loaded.Profiles["single_monitor"].Unlisted);
        Assert.Equal(60, loaded.Profiles["single_monitor"].Displays[0].RefreshHz);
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
