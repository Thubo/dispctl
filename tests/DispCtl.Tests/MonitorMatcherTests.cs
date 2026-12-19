using DispCtl.Core.Models;
using DispCtl.Core.Services;
using Xunit;

namespace DispCtl.Tests;

public sealed class MonitorMatcherTests
{
    [Fact]
    public void DevicePath_TakesPriority_OverEdidAndName()
    {
        var mon1 = MockDisplayBackend.PrimaryMonitor() with { TargetId = 1, DevicePath = @"\\?\DISPLAY#SAME#PORT1", Edid = "AAA1:1001" };
        var mon2 = MockDisplayBackend.PrimaryMonitor() with { TargetId = 2, DevicePath = @"\\?\DISPLAY#SAME#PORT2", Edid = "AAA1:1001" };

        var alias = new MonitorAlias
        {
            Name = "ACME-27Q",
            Edid = "AAA1:1001",
            DevicePath = @"\\?\DISPLAY#SAME#PORT2"
        };

        var result = MonitorMatcher.MatchByAlias(alias, [mon1, mon2]);
        Assert.NotNull(result.Display);
        Assert.Equal(2u, result.Display.TargetId);
        Assert.Equal("devicePath", result.Tier);
    }

    [Fact]
    public void Matches_DetachedMonitor_ByEdid()
    {
        var detachedSecondary = MockDisplayBackend.SecondaryMonitor(active: false, primary: false);
        var alias = new MonitorAlias { Edid = "bbb2:2002" };

        var result = MonitorMatcher.MatchByAlias(alias, [MockDisplayBackend.PrimaryMonitor(), detachedSecondary]);
        Assert.NotNull(result.Display);
        Assert.Equal(detachedSecondary.TargetKey, result.Display.TargetKey);
        Assert.Equal("edid", result.Tier);
    }

    [Fact]
    public void Edid_UsesConnectorInstance_ToDisambiguateIdenticalModels()
    {
        var port0 = MockDisplayBackend.SecondaryMonitor() with { TargetId = 1, ConnectorInstance = 0, DevicePath = @"\\?\P0" };
        var port1 = MockDisplayBackend.SecondaryMonitor() with { TargetId = 2, ConnectorInstance = 1, DevicePath = @"\\?\P1" };

        var match = MonitorMatcher.MatchByAlias(new MonitorAlias { Edid = "BBB2:2002", ConnectorInstance = 1 }, [port0, port1]);
        Assert.Equal(2u, match.Display?.TargetId);
        Assert.Equal("edid", match.Tier);

        var fallback = MonitorMatcher.MatchByAlias(new MonitorAlias { Edid = "BBB2:2002", ConnectorInstance = 99 }, [port0, port1]);
        Assert.Equal(1u, fallback.Display?.TargetId);
        Assert.Equal("edid", fallback.Tier);
    }

    [Fact]
    public void Matches_FriendlyName_WithWildcardAndSubstring()
    {
        var primary = MockDisplayBackend.PrimaryMonitor();
        var secondary = MockDisplayBackend.SecondaryMonitor();

        var wildcard = MonitorMatcher.Match("*ACME-27*", null, [primary, secondary], new HashSet<DisplayTargetKey>());
        Assert.Equal(primary.TargetKey, wildcard.Display?.TargetKey);
        Assert.Equal("name", wildcard.Tier);

        var question = MonitorMatcher.Match("BETA-24?", null, [primary, secondary], new HashSet<DisplayTargetKey>());
        Assert.Equal(secondary.TargetKey, question.Display?.TargetKey);
        Assert.Equal("name", question.Tier);

        var sub = MonitorMatcher.Match("beta-24", null, [primary, secondary], new HashSet<DisplayTargetKey>());
        Assert.Equal(secondary.TargetKey, sub.Display?.TargetKey);
        Assert.Equal("name", sub.Tier);
    }

    [Fact]
    public void MatchesNamePattern_PrefersExactThenActive_AndIsReDoSSafe()
    {
        var detachedSub = MockDisplayBackend.PrimaryMonitor(active: false) with { TargetId = 1, FriendlyName = "ACME U27 Extra" };
        var activeSub = MockDisplayBackend.PrimaryMonitor(active: true) with { TargetId = 2, FriendlyName = "ACME U27 Extra" };
        var exact = MockDisplayBackend.PrimaryMonitor(active: false) with { TargetId = 3, FriendlyName = "ACME U27" };

        var exactMatch = MonitorMatcher.MatchByAlias(new MonitorAlias { Name = "acme u27" }, [detachedSub, activeSub, exact]);
        Assert.Equal(3u, exactMatch.Display?.TargetId);

        var activeMatch = MonitorMatcher.MatchByAlias(new MonitorAlias { Name = "U27 Extra" }, [detachedSub, activeSub]);
        Assert.Equal(2u, activeMatch.Display?.TargetId);

        // Classic ReDoS pattern completes instantaneously with iterative matcher.
        string adversarialValue = new('a', 60);
        string adversarialPattern = string.Concat(Enumerable.Repeat("*a", 25)) + "b";
        Assert.False(MonitorMatcher.MatchesNamePattern(adversarialValue, adversarialPattern));
    }

    [Fact]
    public void FallsBackToGdiDevice_WhenHardwareFieldsDoNotMatch()
    {
        var primary = MockDisplayBackend.PrimaryMonitor(gdi: @"\\.\DISPLAY3");
        var result = MonitorMatcher.MatchByAlias(new MonitorAlias { GdiDevice = @"\\.\DISPLAY3" }, [primary]);
        Assert.Equal(primary.TargetKey, result.Display?.TargetKey);
        Assert.Equal("gdiDevice", result.Tier);
    }

    [Fact]
    public void DirectSelector_MatchesByDevicePathEdidAndGdiDevice()
    {
        var primary = MockDisplayBackend.PrimaryMonitor(gdi: @"\\.\DISPLAY1");
        var empty = new HashSet<DisplayTargetKey>();

        Assert.Equal("devicePath", MonitorMatcher.Match(primary.DevicePath, null, [primary], empty).Tier);
        Assert.Equal("edid", MonitorMatcher.Match(primary.Edid, null, [primary], empty).Tier);
        Assert.Equal("gdiDevice", MonitorMatcher.Match(@"\\.\DISPLAY1", null, [primary], empty).Tier);
    }

    [Fact]
    public void AlreadyClaimed_PreventsDuplicateAssignment_ForIdenticalModels()
    {
        var left = MockDisplayBackend.SecondaryMonitor() with { TargetId = 1, DevicePath = @"\\?\PORT1", ConnectorInstance = 0 };
        var right = MockDisplayBackend.SecondaryMonitor() with { TargetId = 2, DevicePath = @"\\?\PORT2", ConnectorInstance = 1 };

        var claimed = new HashSet<DisplayTargetKey> { left.TargetKey };
        var result = MonitorMatcher.Match("BETA-24F", null, [left, right], claimed);

        Assert.NotNull(result.Display);
        Assert.Equal(2u, result.Display.TargetId);
    }

    [Fact]
    public void SwappedGdiIds_DoNotFoolHardwareMatch()
    {
        var secondary = MockDisplayBackend.SecondaryMonitor(gdi: @"\\.\DISPLAY1");
        var primary = MockDisplayBackend.PrimaryMonitor(gdi: @"\\.\DISPLAY2");

        var config = new ProfileConfig
        {
            Monitors = new Dictionary<string, MonitorAlias>(StringComparer.OrdinalIgnoreCase)
            {
                ["main"] = new() { Name = "ACME-27Q", Edid = "AAA1:1001", GdiDevice = @"\\.\DISPLAY1" },
                ["side"] = new() { Name = "BETA-24F", Edid = "BBB2:2002", GdiDevice = @"\\.\DISPLAY2" }
            }
        };

        var mainMatch = MonitorMatcher.Match("main", config, [secondary, primary], new HashSet<DisplayTargetKey>());
        Assert.Equal(primary.TargetKey, mainMatch.Display?.TargetKey);
        Assert.Equal("edid", mainMatch.Tier);
        Assert.Equal(@"\\.\DISPLAY2", mainMatch.Display?.GdiDeviceName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("UnknownMonitor")]
    public void UnmatchedOrEmptySelector_ReturnsUnmatched(string selector)
    {
        var result = MonitorMatcher.Match(selector, null, [MockDisplayBackend.PrimaryMonitor()], new HashSet<DisplayTargetKey>());
        Assert.Null(result.Display);
        Assert.Equal("unmatched", result.Tier);
    }

    [Fact]
    public void EmptyCandidates_ReturnsUnmatched()
    {
        var result = MonitorMatcher.Match("ACME", null, [], new HashSet<DisplayTargetKey>());
        Assert.Null(result.Display);
        Assert.Equal("unmatched", result.Tier);
    }

    [Theory]
    [InlineData("ACME-27Q", "*", true)]
    [InlineData("ACME-27Q", "***", true)]
    [InlineData("ACME-27Q", "ACME-27?", true)]
    [InlineData("ACME-27Q", "ACME-2?", false)]
    [InlineData("ACME-27Q", "ACME***", true)]
    [InlineData("ACME-27Q", "BETA*", false)]
    public void MatchesNamePattern_HandlesWildcardEdgeCases(string value, string pattern, bool expected)
    {
        Assert.Equal(expected, MonitorMatcher.MatchesNamePattern(value, pattern));
    }
}
