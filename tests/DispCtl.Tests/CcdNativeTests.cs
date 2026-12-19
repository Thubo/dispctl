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
