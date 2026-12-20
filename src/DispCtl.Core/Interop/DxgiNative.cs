using System.Runtime.InteropServices;

namespace DispCtl.Core.Interop;

public sealed record DxgiModeEntry(
    uint Width,
    uint Height,
    uint RefreshNumerator,
    uint RefreshDenominator,
    uint Scaling);

public sealed class DxgiOutputSnapshot
{
    public required string AdapterDescription { get; init; }
    public uint AdapterLowPart { get; init; }
    public int AdapterHighPart { get; init; }
    public required string DeviceName { get; init; }
    public bool AttachedToDesktop { get; init; }
    public int Left { get; init; }
    public int Top { get; init; }
    public int Right { get; init; }
    public int Bottom { get; init; }
    public int ModeCountRgba { get; init; }
    public int QueryHr { get; init; }
    public IReadOnlyList<DxgiModeEntry> Modes { get; init; } = [];
}

/// <summary>
/// NativeAOT- and trim-safe COM vtable interop for DXGI output enumeration and exact
/// rational display mode lookup (dxgi.dll).
/// </summary>
public static unsafe class DxgiNative
{
    private const uint DXGI_FORMAT_R8G8B8A8_UNORM = 28;
    private const int DXGI_ERROR_NOT_FOUND = unchecked((int)0x887A0002);

    // IUnknown vtable slots
    private const int VtblRelease = 2;

    // IDXGIFactory1 vtable slots
    private const int VtblEnumAdapters1 = 12;

    // IDXGIAdapter1 vtable slots
    private const int VtblEnumOutputs = 7;
    private const int VtblGetAdapterDesc1 = 10;

    // IDXGIOutput vtable slots
    private const int VtblGetOutputDesc = 7;
    private const int VtblGetDisplayModeList = 8;

    private static readonly Guid IidIDXGIFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_ADAPTER_DESC1
    {
        public fixed char Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint AdapterLuidLow;
        public int AdapterLuidHigh;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_OUTPUT_DESC
    {
        public fixed char DeviceName[32];
        public DXGI_RECT DesktopCoordinates;
        public int AttachedToDesktop;
        public uint Rotation;
        public IntPtr Monitor;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DXGI_MODE_DESC
    {
        public uint Width;
        public uint Height;
        public uint RefreshNumerator;
        public uint RefreshDenominator;
        public uint Format;
        public uint ScanlineOrdering;
        public uint Scaling;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(Guid* riid, IntPtr* ppFactory);

    public static IReadOnlyList<DxgiOutputSnapshot> QueryOutputs()
    {
        var results = new List<DxgiOutputSnapshot>();
        Guid iid = IidIDXGIFactory1;
        IntPtr factory = IntPtr.Zero;

        int createHr = CreateDXGIFactory1(&iid, &factory);
        if (createHr < 0 || factory == IntPtr.Zero)
        {
            return results;
        }

        try
        {
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)GetVtblEntry(factory, VtblEnumAdapters1);
            for (uint a = 0; ; a++)
            {
                IntPtr adapter = IntPtr.Zero;
                int aHr = enumAdapters1(factory, a, &adapter);
                if (aHr == DXGI_ERROR_NOT_FOUND || aHr < 0 || adapter == IntPtr.Zero)
                {
                    break;
                }

                try
                {
                    DXGI_ADAPTER_DESC1 adapterDesc = default;
                    var getAdapterDesc1 = (delegate* unmanaged[Stdcall]<IntPtr, DXGI_ADAPTER_DESC1*, int>)GetVtblEntry(adapter, VtblGetAdapterDesc1);
                    if (getAdapterDesc1(adapter, &adapterDesc) < 0)
                    {
                        continue;
                    }

                    string adapterName = ReadFixedString(adapterDesc.Description, 128);
                    var enumOutputs = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)GetVtblEntry(adapter, VtblEnumOutputs);

                    for (uint o = 0; ; o++)
                    {
                        IntPtr output = IntPtr.Zero;
                        int oHr = enumOutputs(adapter, o, &output);
                        if (oHr == DXGI_ERROR_NOT_FOUND || oHr < 0 || output == IntPtr.Zero)
                        {
                            break;
                        }

                        try
                        {
                            DXGI_OUTPUT_DESC outDesc = default;
                            var getOutputDesc = (delegate* unmanaged[Stdcall]<IntPtr, DXGI_OUTPUT_DESC*, int>)GetVtblEntry(output, VtblGetOutputDesc);
                            if (getOutputDesc(output, &outDesc) < 0)
                            {
                                continue;
                            }

                            var getModeList = (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, uint*, DXGI_MODE_DESC*, int>)GetVtblEntry(output, VtblGetDisplayModeList);
                            uint count = 0;
                            int modeHr = getModeList(output, DXGI_FORMAT_R8G8B8A8_UNORM, 0, &count, null);
                            var entries = new List<DxgiModeEntry>();

                            if (modeHr >= 0 && count > 0)
                            {
                                var rawModes = new DXGI_MODE_DESC[count];
                                fixed (DXGI_MODE_DESC* pModes = rawModes)
                                {
                                    uint fetchCount = count;
                                    int fetchHr = getModeList(output, DXGI_FORMAT_R8G8B8A8_UNORM, 0, &fetchCount, pModes);
                                    if (fetchHr >= 0)
                                    {
                                        uint actualCount = Math.Min(fetchCount, count);
                                        entries.Capacity = (int)actualCount;
                                        for (uint m = 0; m < actualCount; m++)
                                        {
                                            entries.Add(new DxgiModeEntry(
                                                rawModes[m].Width,
                                                rawModes[m].Height,
                                                rawModes[m].RefreshNumerator,
                                                rawModes[m].RefreshDenominator,
                                                rawModes[m].Scaling));
                                        }
                                    }
                                    else
                                    {
                                        modeHr = fetchHr;
                                    }
                                }
                            }

                            results.Add(new DxgiOutputSnapshot
                            {
                                AdapterDescription = adapterName,
                                AdapterLowPart = adapterDesc.AdapterLuidLow,
                                AdapterHighPart = adapterDesc.AdapterLuidHigh,
                                DeviceName = ReadFixedString(outDesc.DeviceName, 32),
                                AttachedToDesktop = outDesc.AttachedToDesktop != 0,
                                Left = outDesc.DesktopCoordinates.Left,
                                Top = outDesc.DesktopCoordinates.Top,
                                Right = outDesc.DesktopCoordinates.Right,
                                Bottom = outDesc.DesktopCoordinates.Bottom,
                                ModeCountRgba = modeHr >= 0 ? (int)count : 0,
                                QueryHr = modeHr,
                                Modes = entries
                            });
                        }
                        finally
                        {
                            Release(output);
                        }
                    }
                }
                finally
                {
                    Release(adapter);
                }
            }
        }
        finally
        {
            Release(factory);
        }

        return results;
    }

    /// <summary>
    /// Looks up the exact fractional refresh rate reported by DXGI for the given GDI output,
    /// resolution, and target Hz (within +/-1.5 Hz), preferring unspecified/native scaling (0) on ties.
    /// </summary>
    public static bool TryFindExactRefreshRate(
        IReadOnlyList<DxgiOutputSnapshot> outputs,
        string gdiDeviceName,
        uint width,
        uint height,
        double targetHz,
        out uint numerator,
        out uint denominator)
    {
        ArgumentNullException.ThrowIfNull(outputs);

        numerator = 0;
        denominator = 0;
        if (string.IsNullOrWhiteSpace(gdiDeviceName) || width == 0 || height == 0 || targetHz <= 0)
        {
            return false;
        }

        var output = outputs.FirstOrDefault(o =>
            string.Equals(o.DeviceName, gdiDeviceName, StringComparison.OrdinalIgnoreCase));
        if (output is null || output.Modes.Count == 0)
        {
            return false;
        }

        double bestDiff = double.MaxValue;
        uint bestScaling = uint.MaxValue;
        bool found = false;

        foreach (var mode in output.Modes)
        {
            if (mode.Width != width || mode.Height != height || mode.RefreshDenominator == 0)
            {
                continue;
            }

            double hz = (double)mode.RefreshNumerator / mode.RefreshDenominator;
            double diff = Math.Abs(hz - targetHz);
            if (diff > 1.5)
            {
                continue;
            }

            bool isBetter = !found ||
                            diff < bestDiff - 1e-6 ||
                            (Math.Abs(diff - bestDiff) <= 1e-6 &&
                             (mode.Scaling == 0 && bestScaling != 0));

            if (isBetter)
            {
                found = true;
                bestDiff = diff;
                bestScaling = mode.Scaling;
                numerator = mode.RefreshNumerator;
                denominator = mode.RefreshDenominator;
            }
        }

        return found;
    }

    private static IntPtr GetVtblEntry(IntPtr comObject, int slot)
    {
        IntPtr* vtbl = *(IntPtr**)comObject;
        return vtbl[slot];
    }

    private static void Release(IntPtr comObject)
    {
        var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)GetVtblEntry(comObject, VtblRelease);
        _ = release(comObject);
    }

    private static string ReadFixedString(char* buffer, int maxLength)
    {
        int len = 0;
        while (len < maxLength && buffer[len] != '\0')
        {
            len++;
        }

        return new string(buffer, 0, len);
    }
}
