using System.Runtime.InteropServices;
using DispCtl.Core.Interop;
using Xunit;

namespace DispCtl.Tests;

public sealed class DxgiNativeTests
{
    [Fact]
    public void DxgiStructSizes_MatchWindowsX64Abi()
    {
        Assert.Equal(312, Marshal.SizeOf<DxgiNative.DXGI_ADAPTER_DESC1>());
        Assert.Equal(96, Marshal.SizeOf<DxgiNative.DXGI_OUTPUT_DESC>());
        Assert.Equal(28, Marshal.SizeOf<DxgiNative.DXGI_MODE_DESC>());
    }

    [Fact]
    public void TryFindExactRefreshRate_MatchesFractionalRatesAndPrefersNativeScaling()
    {
        var outputs = new[]
        {
            new DxgiOutputSnapshot
            {
                AdapterDescription = "Test GPU",
                DeviceName = @"\\.\DISPLAY2",
                AttachedToDesktop = true,
                ModeCountRgba = 4,
                QueryHr = 0,
                Modes =
                [
                    new DxgiModeEntry(3440, 1440, 59973, 1000, Scaling: 0),
                    new DxgiModeEntry(3440, 1440, 119991, 1000, Scaling: 1),
                    new DxgiModeEntry(3440, 1440, 119991, 1000, Scaling: 0),
                    new DxgiModeEntry(2560, 1440, 143980, 1000, Scaling: 0)
                ]
            }
        };

        Assert.True(DxgiNative.TryFindExactRefreshRate(outputs, @"\\.\display2", 3440, 1440, 120.0, out uint num120, out uint den120));
        Assert.Equal(119991u, num120);
        Assert.Equal(1000u, den120);

        Assert.True(DxgiNative.TryFindExactRefreshRate(outputs, @"\\.\DISPLAY2", 3440, 1440, 60.0, out uint num60, out uint den60));
        Assert.Equal(59973u, num60);
        Assert.Equal(1000u, den60);

        // Out of tolerance / wrong resolution / wrong device
        Assert.False(DxgiNative.TryFindExactRefreshRate(outputs, @"\\.\DISPLAY2", 3440, 1440, 144.0, out _, out _));
        Assert.False(DxgiNative.TryFindExactRefreshRate(outputs, @"\\.\DISPLAY2", 1920, 1080, 60.0, out _, out _));
        Assert.False(DxgiNative.TryFindExactRefreshRate(outputs, @"\\.\DISPLAY9", 3440, 1440, 60.0, out _, out _));
    }

    [Fact]
    public void TryFindExactRefreshRate_PrefersScalingZeroOnExactTie()
    {
        var outputs = new[]
        {
            new DxgiOutputSnapshot
            {
                AdapterDescription = "Test GPU",
                DeviceName = @"\\.\DISPLAY1",
                AttachedToDesktop = true,
                ModeCountRgba = 2,
                QueryHr = 0,
                Modes =
                [
                    new DxgiModeEntry(1920, 1080, 60000, 1000, Scaling: 2),
                    new DxgiModeEntry(1920, 1080, 60000, 1000, Scaling: 0)
                ]
            }
        };

        Assert.True(DxgiNative.TryFindExactRefreshRate(outputs, @"\\.\DISPLAY1", 1920, 1080, 60.0, out uint num, out uint den));
        Assert.Equal(60000u, num);
        Assert.Equal(1000u, den);
    }
}
