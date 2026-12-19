using DispCtl.Core.Models;
using DispCtl.Core.Services;
using Xunit;

namespace DispCtl.Tests;

public sealed class ProfilePlannerTests
{
    private static ProfileConfig CreateSampleConfig() => new()
    {
        Monitors = new Dictionary<string, MonitorAlias>(StringComparer.OrdinalIgnoreCase)
        {
            ["main"] = new() { Name = "ACME-27Q", Edid = "AAA1:1001" },
            ["side"] = new() { Name = "BETA-24F", Edid = "BBB2:2002" }
        },
        Profiles = new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
        {
            ["my_config"] = new()
            {
                Unlisted = UnlistedBehaviors.Disable,
                Displays =
                [
                    new() { Monitor = "side", Width = 1920, Height = 1080, RefreshHz = 60, X = 0, Y = 0, Primary = true },
                    new() { Monitor = "main", Width = 2560, Height = 1440, RefreshHz = 120, X = 1920, Y = 0, Primary = false }
                ]
            },
            ["single_main"] = new()
            {
                Unlisted = UnlistedBehaviors.Disable,
                Displays =
                [
                    new() { Monitor = "main", Width = 2560, Height = 1440, RefreshHz = 120, X = 0, Y = 0, Primary = true }
                ]
            },
            ["keep-test"] = new()
            {
                Unlisted = UnlistedBehaviors.Keep,
                Displays =
                [
                    new() { Monitor = "main", Width = 2560, Height = 1440, RefreshHz = 120, X = 1920, Y = 0, Primary = false }
                ]
            }
        }
    };

    [Fact]
    public void SingleToDual_WakesDetachedSecondary_AndDisablesVirtual()
    {
        var displays = new[]
        {
            MockDisplayBackend.PrimaryMonitor(active: true, primary: true, hz: 60, x: 0, y: 0),
            MockDisplayBackend.SecondaryMonitor(active: false, primary: false),
            MockDisplayBackend.VirtualDisplay(active: true)
        };

        var plan = ProfilePlanner.BuildProfilePlan("my_config", CreateSampleConfig(), displays);

        Assert.False(plan.IsBlocked);
        Assert.Equal(2, plan.ActiveDisplays.Count);
        Assert.Equal("BETA-24F", plan.ActiveDisplays[0].Display.FriendlyName);
        Assert.True(plan.ActiveDisplays[0].Primary);
        Assert.Equal(0, plan.ActiveDisplays[0].X);
        Assert.Equal(60, plan.ActiveDisplays[0].RefreshHz);

        Assert.Equal("ACME-27Q", plan.ActiveDisplays[1].Display.FriendlyName);
        Assert.False(plan.ActiveDisplays[1].Primary);
        Assert.Equal(1920, plan.ActiveDisplays[1].X);
        Assert.Equal(120, plan.ActiveDisplays[1].RefreshHz);

        Assert.Single(plan.DisabledDisplays);
        Assert.True(plan.DisabledDisplays[0].IsVirtual);
    }

    [Fact]
    public void DualToSingle_DisablesSecondary_AndPromotesPrimaryToOrigin()
    {
        var displays = new[]
        {
            MockDisplayBackend.SecondaryMonitor(active: true, primary: true, x: 0, y: 0),
            MockDisplayBackend.PrimaryMonitor(active: true, primary: false, hz: 60, x: 1920, y: 0),
            MockDisplayBackend.VirtualDisplay(active: false)
        };

        var plan = ProfilePlanner.BuildProfilePlan("single_main", CreateSampleConfig(), displays);

        Assert.False(plan.IsBlocked);
        Assert.Single(plan.ActiveDisplays);
        Assert.Equal("ACME-27Q", plan.ActiveDisplays[0].Display.FriendlyName);
        Assert.True(plan.ActiveDisplays[0].Primary);
        Assert.Equal(0, plan.ActiveDisplays[0].X);
        Assert.Equal(0, plan.ActiveDisplays[0].Y);
        Assert.Equal(2, plan.DisabledDisplays.Count);
    }

    [Fact]
    public void UnlistedKeep_PreservesActiveUnlistedDisplay_AndNormalizesPrimaryOrigin()
    {
        var displays = new[]
        {
            MockDisplayBackend.SecondaryMonitor(active: true, primary: true, x: 0, y: 0),
            MockDisplayBackend.PrimaryMonitor(active: true, primary: false, x: 1920, y: 0)
        };

        var plan = ProfilePlanner.BuildProfilePlan("keep-test", CreateSampleConfig(), displays);

        Assert.False(plan.IsBlocked);
        Assert.Equal(2, plan.ActiveDisplays.Count);
        Assert.Empty(plan.DisabledDisplays);
        Assert.Contains(plan.ActiveDisplays, d => d.KeptImplicitly && d.Display.FriendlyName == "BETA-24F");
    }

    [Fact]
    public void PrimaryShift_TranslatesCoordinatesSoPrimaryIsAtOrigin()
    {
        var config = new ProfileConfig
        {
            Profiles = new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["shifted"] = new()
                {
                    Displays =
                    [
                        new() { Monitor = "ACME-27Q", Width = 2560, Height = 1440, RefreshHz = 120, X = 0, Y = 1080, Primary = true },
                        new() { Monitor = "BETA-24F", Width = 1920, Height = 1080, RefreshHz = 60, X = 0, Y = 0, Primary = false }
                    ]
                }
            }
        };

        var plan = ProfilePlanner.BuildProfilePlan("shifted", config, [MockDisplayBackend.PrimaryMonitor(), MockDisplayBackend.SecondaryMonitor()]);

        Assert.False(plan.IsBlocked);
        var main = plan.ActiveDisplays.Single(d => d.Display.FriendlyName == "ACME-27Q");
        var side = plan.ActiveDisplays.Single(d => d.Display.FriendlyName == "BETA-24F");

        Assert.True(main.Primary);
        Assert.Equal(0, main.Y);
        Assert.Equal(-1080, side.Y);
    }

    [Fact]
    public void MultiplePrimaries_WarnsAndKeepsFirst()
    {
        var config = new ProfileConfig
        {
            Profiles = new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["multi-primary"] = new()
                {
                    Displays =
                    [
                        new() { Monitor = "BETA-24F", Primary = true, X = 0, Y = 0 },
                        new() { Monitor = "ACME-27Q", Primary = true, X = 1920, Y = 0 }
                    ]
                }
            }
        };

        var plan = ProfilePlanner.BuildProfilePlan("multi-primary", config, [MockDisplayBackend.SecondaryMonitor(), MockDisplayBackend.PrimaryMonitor()]);
        Assert.False(plan.IsBlocked);
        Assert.Single(plan.ActiveDisplays, d => d.Primary);
        Assert.Contains(plan.Warnings, w => w.Contains("Multiple displays marked as primary"));
    }

    [Fact]
    public void NoPrimarySpecified_PromotesDisplayAtOriginOrFirst()
    {
        var config = new ProfileConfig
        {
            Profiles = new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["none-primary"] = new()
                {
                    Displays =
                    [
                        new() { Monitor = "ACME-27Q", X = 1920, Y = 0 },
                        new() { Monitor = "BETA-24F", X = 0, Y = 0 }
                    ]
                }
            }
        };

        var plan = ProfilePlanner.BuildProfilePlan("none-primary", config, [MockDisplayBackend.PrimaryMonitor(), MockDisplayBackend.SecondaryMonitor()]);
        Assert.False(plan.IsBlocked);
        Assert.Equal("BETA-24F", plan.ActiveDisplays.Single(d => d.Primary).Display.FriendlyName);
    }

    [Fact]
    public void PartialMatchAndEmptyEntry_EmitWarningsAndStillPlanFoundMonitor()
    {
        var config = new ProfileConfig
        {
            Profiles = new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["partial"] = new()
                {
                    Displays =
                    [
                        new() { Monitor = "" },
                        new() { Monitor = "GhostDisplay" },
                        new() { Monitor = "ACME-27Q", RefreshHz = 120 }
                    ]
                }
            }
        };

        var plan = ProfilePlanner.BuildProfilePlan("partial", config, [MockDisplayBackend.PrimaryMonitor()]);
        Assert.False(plan.IsBlocked);
        Assert.Single(plan.ActiveDisplays);
        Assert.Equal(2, plan.Warnings.Count);
    }

    [Fact]
    public void InvalidProfileMetadata_BlocksPlan()
    {
        var emptyConfig = new ProfileConfig
        {
            Profiles = new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["empty"] = new() { Displays = [] },
                ["bad-unlisted"] = new() { Unlisted = "explode", Displays = [new() { Monitor = "ACME" }] }
            }
        };

        Assert.True(ProfilePlanner.BuildProfilePlan("missing", emptyConfig, [MockDisplayBackend.PrimaryMonitor()]).IsBlocked);
        Assert.True(ProfilePlanner.BuildProfilePlan("empty", emptyConfig, [MockDisplayBackend.PrimaryMonitor()]).IsBlocked);
        Assert.True(ProfilePlanner.BuildProfilePlan("bad-unlisted", emptyConfig, [MockDisplayBackend.PrimaryMonitor()]).IsBlocked);
    }

    [Theory]
    [InlineData(0u, null, null, null)]
    [InlineData(null, 0u, null, null)]
    [InlineData(null, null, -60.0, null)]
    [InlineData(null, null, double.NaN, null)]
    [InlineData(null, null, double.PositiveInfinity, null)]
    [InlineData(null, null, 2000.0, null)]
    [InlineData(null, null, null, 45)]
    public void InvalidModeValuesInProfile_BlockPlan(uint? width, uint? height, double? refreshHz, int? rotation)
    {
        var config = new ProfileConfig
        {
            Profiles = new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["bad"] = new()
                {
                    Displays = [new() { Monitor = "ACME", Width = width, Height = height, RefreshHz = refreshHz, Rotation = rotation }]
                }
            }
        };

        var plan = ProfilePlanner.BuildProfilePlan("bad", config, [MockDisplayBackend.PrimaryMonitor()]);
        Assert.True(plan.IsBlocked);
    }

    [Fact]
    public void ZeroActiveGuard_BlocksWhenNothingMatches_UnlessForced()
    {
        var config = new ProfileConfig
        {
            Profiles = new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["missing"] = new() { Displays = [new() { Monitor = "NonExistentMonitor" }] }
            }
        };

        var blocked = ProfilePlanner.BuildProfilePlan("missing", config, [MockDisplayBackend.PrimaryMonitor()], force: false);
        Assert.True(blocked.IsBlocked);

        var forced = ProfilePlanner.BuildProfilePlan("missing", config, [MockDisplayBackend.PrimaryMonitor()], force: true);
        Assert.False(forced.IsBlocked);
        Assert.Empty(forced.ActiveDisplays);
    }

    [Fact]
    public void AdHocSet_RefreshDisableEnableAndPrimaryShift_WorkProperly()
    {
        var displays = new[]
        {
            MockDisplayBackend.PrimaryMonitor(active: true, primary: true, hz: 60, x: 0, y: 0),
            MockDisplayBackend.SecondaryMonitor(active: true, primary: false, hz: 60, x: 0, y: -1080)
        };

        var refreshPlan = ProfilePlanner.BuildAdHocPlan(
            new AdHocSetOptions { MonitorSelector = "ACME-27Q", RefreshHz = 120 },
            null,
            displays);
        Assert.False(refreshPlan.IsBlocked);
        Assert.Equal(120, refreshPlan.ActiveDisplays.Single(d => d.Display.FriendlyName.Contains("ACME")).RefreshHz);

        var disablePlan = ProfilePlanner.BuildAdHocPlan(
            new AdHocSetOptions { MonitorSelector = "BETA-24F", Enabled = false },
            null,
            displays);
        Assert.False(disablePlan.IsBlocked);
        Assert.Single(disablePlan.ActiveDisplays);
        Assert.Single(disablePlan.DisabledDisplays);

        var promotePlan = ProfilePlanner.BuildAdHocPlan(
            new AdHocSetOptions { MonitorSelector = "BETA-24F", Primary = true },
            null,
            displays);
        Assert.False(promotePlan.IsBlocked);
        Assert.Equal("BETA-24F", promotePlan.ActiveDisplays.Single(d => d.Primary).Display.FriendlyName);
        Assert.Equal(0, promotePlan.ActiveDisplays.Single(d => d.Primary).Y);
        Assert.Equal(1080, promotePlan.ActiveDisplays.Single(d => !d.Primary).Y);
    }

    [Fact]
    public void AdHocSet_UnhappyPaths_AreHandledCleanly()
    {
        var single = new[] { MockDisplayBackend.PrimaryMonitor(active: true, primary: true, x: 0, y: 0) };

        Assert.True(ProfilePlanner.BuildAdHocPlan(new AdHocSetOptions { MonitorSelector = "Missing" }, null, single).IsBlocked);
        Assert.True(ProfilePlanner.BuildAdHocPlan(new AdHocSetOptions { MonitorSelector = "ACME", Enabled = false }, null, single).IsBlocked);
        Assert.True(ProfilePlanner.BuildAdHocPlan(new AdHocSetOptions { MonitorSelector = "ACME", Rotation = 123 }, null, single).IsBlocked);

        var forcedDisable = ProfilePlanner.BuildAdHocPlan(new AdHocSetOptions { MonitorSelector = "ACME", Enabled = false, Force = true }, null, single);
        Assert.False(forcedDisable.IsBlocked);
        Assert.Empty(forcedDisable.ActiveDisplays);
    }

    [Fact]
    public void AdHocSet_EnablesDetachedDisplay()
    {
        var displays = new[]
        {
            MockDisplayBackend.PrimaryMonitor(active: true, primary: true, hz: 120, x: 0, y: 0),
            MockDisplayBackend.SecondaryMonitor(active: false, primary: false)
        };

        var plan = ProfilePlanner.BuildAdHocPlan(
            new AdHocSetOptions { MonitorSelector = "BETA-24F", Enabled = true, Width = 1920, Height = 1080, RefreshHz = 60, X = 2560, Y = 0 },
            null,
            displays);

        Assert.False(plan.IsBlocked);
        Assert.Equal(2, plan.ActiveDisplays.Count);
        Assert.Empty(plan.DisabledDisplays);
    }

    [Fact]
    public void InvalidScaleInProfile_BlocksPlan()
    {
        var config = new ProfileConfig
        {
            Profiles = new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["bad-scale"] = new() { Displays = [new() { Monitor = "ACME", ScalePercent = 111 }] }
            }
        };

        Assert.True(ProfilePlanner.BuildProfilePlan("bad-scale", config, [MockDisplayBackend.PrimaryMonitor()]).IsBlocked);
    }

    [Fact]
    public void HdrEnableOnSdrMonitor_EmitsWarning()
    {
        var sdr = MockDisplayBackend.PrimaryMonitor() with { HdrSupported = false, HdrEnabled = null };
        var plan = ProfilePlanner.BuildAdHocPlan(
            new AdHocSetOptions { MonitorSelector = "ACME", Hdr = true },
            null,
            [sdr]);

        Assert.False(plan.IsBlocked);
        Assert.Contains(plan.Warnings, w => w.Contains("does not report HDR support"));
    }

    [Fact]
    public void CaptureRollbackDisplays_PreservesHdrAndScale()
    {
        var hdrMonitor = MockDisplayBackend.PrimaryMonitor() with
        {
            HdrSupported = true,
            HdrEnabled = false,
            ScalePercent = 125
        };
        var sdrMonitor = MockDisplayBackend.SecondaryMonitor() with
        {
            HdrSupported = false,
            HdrEnabled = null,
            ScalePercent = 100
        };

        var rollback = ProfilePlanner.CaptureRollbackDisplays([hdrMonitor, sdrMonitor]);
        Assert.Equal(2, rollback.Count);

        var rHdr = rollback.Single(d => d.Display.FriendlyName == "ACME-27Q");
        Assert.False(rHdr.Hdr);
        Assert.Equal(125, rHdr.ScalePercent);

        var rSdr = rollback.Single(d => d.Display.FriendlyName == "BETA-24F");
        Assert.Null(rSdr.Hdr);
        Assert.Equal(100, rSdr.ScalePercent);
    }

    [Fact]
    public void FindMatchingProfileName_MatchesExactActiveLayout()
    {
        var config = CreateSampleConfig();

        var dualDisplays = new[]
        {
            MockDisplayBackend.SecondaryMonitor(active: true, primary: true, x: 0, y: 0) with { RefreshNumerator = 59940, RefreshDenominator = 1000 },
            MockDisplayBackend.PrimaryMonitor(active: true, primary: false, x: 1920, y: 0) with { RefreshNumerator = 119980, RefreshDenominator = 1000 },
            MockDisplayBackend.VirtualDisplay(active: false)
        };
        Assert.Equal("my_config", ProfilePlanner.FindMatchingProfileName(config, dualDisplays));

        var singleDisplays = new[]
        {
            MockDisplayBackend.PrimaryMonitor(active: true, primary: true, hz: 120, x: 0, y: 0),
            MockDisplayBackend.SecondaryMonitor(active: false, primary: false)
        };
        Assert.Equal("single_main", ProfilePlanner.FindMatchingProfileName(config, singleDisplays));
    }

    [Fact]
    public void FindMatchingProfileName_ReturnsNullOnRefreshMismatch()
    {
        var config = CreateSampleConfig();

        var displays = new[]
        {
            MockDisplayBackend.PrimaryMonitor(active: true, primary: true, hz: 60, x: 0, y: 0),
            MockDisplayBackend.SecondaryMonitor(active: false, primary: false)
        };

        Assert.Null(ProfilePlanner.FindMatchingProfileName(config, displays));
    }

    [Fact]
    public void FindMatchingProfileName_ReturnsNullOnHdrOrScaleMismatch()
    {
        var config = new ProfileConfig
        {
            Monitors = new Dictionary<string, MonitorAlias>(StringComparer.OrdinalIgnoreCase)
            {
                ["main"] = new() { Name = "ACME-27Q", Edid = "AAA1:1001" }
            },
            Profiles = new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["hdr_125"] = new()
                {
                    Displays =
                    [
                        new() { Monitor = "main", Width = 2560, Height = 1440, RefreshHz = 120, Primary = true, Hdr = true, ScalePercent = 125 }
                    ]
                }
            }
        };

        var matching = new[]
        {
            MockDisplayBackend.PrimaryMonitor(active: true, primary: true, hz: 120) with
            {
                HdrSupported = true,
                HdrEnabled = true,
                ScalePercent = 125
            }
        };
        Assert.Equal("hdr_125", ProfilePlanner.FindMatchingProfileName(config, matching));

        var hdrMismatch = new[]
        {
            matching[0] with { HdrEnabled = false }
        };
        Assert.Null(ProfilePlanner.FindMatchingProfileName(config, hdrMismatch));

        var scaleMismatch = new[]
        {
            matching[0] with { ScalePercent = 100 }
        };
        Assert.Null(ProfilePlanner.FindMatchingProfileName(config, scaleMismatch));
    }

    [Fact]
    public void FindMatchingProfileName_ReturnsNullWhenExtraActiveDisplayOrNoneActive()
    {
        var config = CreateSampleConfig();

        var withExtra = new[]
        {
            MockDisplayBackend.PrimaryMonitor(active: true, primary: true, hz: 120, x: 0, y: 0),
            MockDisplayBackend.VirtualDisplay(active: true)
        };
        Assert.Null(ProfilePlanner.FindMatchingProfileName(config, withExtra));

        var noneActive = new[]
        {
            MockDisplayBackend.PrimaryMonitor(active: false, primary: false)
        };
        Assert.Null(ProfilePlanner.FindMatchingProfileName(config, noneActive));
    }

    [Fact]
    public void FindMatchingProfileName_DistinguishesStackedVsSideBySide_AndNormalizesPrimaryShift()
    {
        var config = new ProfileConfig
        {
            Monitors = new Dictionary<string, MonitorAlias>(StringComparer.OrdinalIgnoreCase)
            {
                ["main"] = new() { Name = "ACME-27Q", Edid = "AAA1:1001" },
                ["side"] = new() { Name = "BETA-24F", Edid = "BBB2:2002" }
            },
            Profiles = new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["side_by_side"] = new()
                {
                    Displays =
                    [
                        new() { Monitor = "main", Width = 2560, Height = 1440, RefreshHz = 120, X = 1920, Y = 0, Primary = true },
                        new() { Monitor = "side", Width = 1920, Height = 1080, RefreshHz = 60, X = 0, Y = 0, Primary = false }
                    ]
                },
                ["stacked"] = new()
                {
                    Displays =
                    [
                        new() { Monitor = "main", Width = 2560, Height = 1440, RefreshHz = 120, X = 0, Y = 1080, Primary = true },
                        new() { Monitor = "side", Width = 1920, Height = 1080, RefreshHz = 60, X = 0, Y = 0, Primary = false }
                    ]
                }
            }
        };

        var sideBySideLive = new[]
        {
            MockDisplayBackend.PrimaryMonitor(active: true, primary: true, hz: 120, x: 0, y: 0),
            MockDisplayBackend.SecondaryMonitor(active: true, primary: false, hz: 60, x: -1920, y: 0)
        };
        Assert.Equal("side_by_side", ProfilePlanner.FindMatchingProfileName(config, sideBySideLive));

        var stackedLive = new[]
        {
            MockDisplayBackend.PrimaryMonitor(active: true, primary: true, hz: 120, x: 0, y: 0),
            MockDisplayBackend.SecondaryMonitor(active: true, primary: false, hz: 60, x: 0, y: -1080)
        };
        Assert.Equal("stacked", ProfilePlanner.FindMatchingProfileName(config, stackedLive));
    }

    [Fact]
    public void FindMatchingProfileName_IgnoresOmittedOptionalFields()
    {
        var config = new ProfileConfig
        {
            Profiles = new Dictionary<string, DisplayProfile>(StringComparer.OrdinalIgnoreCase)
            {
                ["minimal"] = new()
                {
                    Displays = [new() { Monitor = "ACME-27Q" }]
                }
            }
        };

        var displays = new[]
        {
            MockDisplayBackend.PrimaryMonitor(active: true, primary: true, hz: 120, x: 0, y: 0)
        };
        Assert.Equal("minimal", ProfilePlanner.FindMatchingProfileName(config, displays));
    }
}
