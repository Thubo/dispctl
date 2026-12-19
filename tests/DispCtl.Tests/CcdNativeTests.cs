using System.Runtime.InteropServices;
using DispCtl.Core.Interop;
using Xunit;

namespace DispCtl.Tests;

public sealed class CcdNativeTests
{
    [Fact]
    public void CcdStructSizes_MatchWindowsX64Abi()
    {
        Assert.Equal(72, Marshal.SizeOf<CcdNative.DISPLAYCONFIG_PATH_INFO>());
        Assert.Equal(64, Marshal.SizeOf<CcdNative.DISPLAYCONFIG_MODE_INFO>());
        Assert.Equal(420, Marshal.SizeOf<CcdNative.DISPLAYCONFIG_TARGET_DEVICE_NAME>());
        Assert.Equal(32, Marshal.SizeOf<CcdNative.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO>());
        Assert.Equal(24, Marshal.SizeOf<CcdNative.DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE>());
        Assert.Equal(32, Marshal.SizeOf<CcdNative.DISPLAYCONFIG_SOURCE_DPI_SCALE_GET>());
        Assert.Equal(24, Marshal.SizeOf<CcdNative.DISPLAYCONFIG_SOURCE_DPI_SCALE_SET>());
        Assert.Equal(84, Marshal.SizeOf<CcdNative.DISPLAYCONFIG_SOURCE_DEVICE_NAME>());
        Assert.Equal(276, Marshal.SizeOf<CcdNative.DISPLAYCONFIG_ADAPTER_NAME>());
        Assert.Equal(220, Marshal.SizeOf<CcdNative.DEVMODE>());
    }

    [Theory]
    [InlineData(100, true)]
    [InlineData(125, true)]
    [InlineData(150, true)]
    [InlineData(200, true)]
    [InlineData(500, true)]
    [InlineData(0, false)]
    [InlineData(110, false)]
    [InlineData(130, false)]
    [InlineData(600, false)]
    public void IsValidDpiScale_ValidatesStandardWindowsValues(int percent, bool expected)
    {
        Assert.Equal(expected, CcdNative.IsValidDpiScale(percent));
    }

    [Fact]
    public void ResolveAndComputeRelativeDpi_RespectsRecommendedAndBounds()
    {
        // min=-1, max=3 means recommended=125%, range=100%..225%
        Assert.Equal(100, CcdNative.ResolveDpiPercent(-1, -1));
        Assert.Equal(125, CcdNative.ResolveDpiPercent(-1, 0));
        Assert.Equal(150, CcdNative.ResolveDpiPercent(-1, 1));
        Assert.Null(CcdNative.ResolveDpiPercent(0, 99));

        Assert.True(CcdNative.TryComputeRelativeDpi(100, -1, 3, out int relLow, out _));
        Assert.Equal(-1, relLow);

        Assert.True(CcdNative.TryComputeRelativeDpi(150, -1, 3, out int relHigh, out _));
        Assert.Equal(1, relHigh);

        Assert.False(CcdNative.TryComputeRelativeDpi(400, -1, 3, out _, out string outOfRangeErr));
        Assert.Contains("outside this display's supported range", outOfRangeErr);

        Assert.False(CcdNative.TryComputeRelativeDpi(111, -1, 3, out _, out string invalidScaleErr));
        Assert.Contains("Unsupported DPI scale 111%", invalidScaleErr);
    }

    [Theory]
    [InlineData(0, CcdNative.DISPLAYCONFIG_ROTATION_IDENTITY, 0)]
    [InlineData(90, CcdNative.DISPLAYCONFIG_ROTATION_ROTATE90, 90)]
    [InlineData(180, CcdNative.DISPLAYCONFIG_ROTATION_ROTATE180, 180)]
    [InlineData(270, CcdNative.DISPLAYCONFIG_ROTATION_ROTATE270, 270)]
    [InlineData(360, CcdNative.DISPLAYCONFIG_ROTATION_IDENTITY, 0)]
    [InlineData(-90, CcdNative.DISPLAYCONFIG_ROTATION_ROTATE270, 270)]
    public void RotationConversion_RoundTripsNormalizedAngles(int inputDeg, uint expectedCcd, int expectedDeg)
    {
        uint ccd = CcdNative.DegreesToCcdRotation(inputDeg);
        Assert.Equal(expectedCcd, ccd);
        Assert.Equal(expectedDeg, CcdNative.CcdRotationToDegrees(ccd));
    }

    [Theory]
    [InlineData(0, "Success (0)")]
    [InlineData(5, "Access denied")]
    [InlineData(31, "Display driver failed")]
    [InlineData(50, "not supported")]
    [InlineData(87, "Invalid display configuration parameter")]
    [InlineData(122, "insufficient buffer")]
    [InlineData(1610, "database")]
    [InlineData(9999, "Win32 error 9999")]
    public void FormatWin32Error_ReturnsAsciiReadableMessages(int code, string expectedSubstring)
    {
        string msg = CcdNative.FormatWin32Error(code);
        Assert.Contains(expectedSubstring, msg);
        Assert.All(msg, ch => Assert.True(ch < 128, $"Expected ASCII-only output, found U+{(int)ch:X4}"));
    }
}
