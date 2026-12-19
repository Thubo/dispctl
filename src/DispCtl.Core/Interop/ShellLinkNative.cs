using System.Runtime.InteropServices;

namespace DispCtl.Core.Interop;

/// <summary>
/// NativeAOT- and trim-safe COM vtable interop for creating Windows .lnk shortcuts
/// without [ComImport], WScript.Shell, or dynamic dispatch.
/// </summary>
public static unsafe class ShellLinkNative
{
    private const uint CLSCTX_INPROC_SERVER = 1;
    private const uint COINIT_APARTMENTTHREADED = 0x2;
    private const int RPC_E_CHANGED_MODE = unchecked((int)0x80010106);

    // IUnknown vtable slots
    private const int VtblQueryInterface = 0;
    private const int VtblRelease = 2;

    // IShellLinkW vtable slots
    private const int VtblSetDescription = 7;
    private const int VtblSetWorkingDirectory = 9;
    private const int VtblSetArguments = 11;
    private const int VtblSetShowCmd = 15;
    private const int VtblSetIconLocation = 17;
    private const int VtblSetPath = 20;

    // IPersistFile vtable slots
    private const int VtblPersistFileSave = 6;

    private static readonly Guid ClsidShellLink = new("00021401-0000-0000-C000-000000000046");
    private static readonly Guid IidIShellLinkW = new("000214F9-0000-0000-C000-000000000046");
    private static readonly Guid IidIPersistFile = new("0000010B-0000-0000-C000-000000000046");

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(
        Guid* rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        Guid* riid,
        IntPtr* ppv);

    public static void CreateShortcut(
        string shortcutPath,
        string targetPath,
        string arguments,
        string workingDirectory,
        string description,
        string? iconPath = null,
        int iconIndex = 0)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shortcutPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetPath);

        int initHr = CoInitializeEx(IntPtr.Zero, COINIT_APARTMENTTHREADED);
        bool shouldUninit = initHr >= 0;
        if (initHr < 0 && initHr != RPC_E_CHANGED_MODE)
        {
            Marshal.ThrowExceptionForHR(initHr);
        }

        IntPtr shellLink = IntPtr.Zero;
        IntPtr persistFile = IntPtr.Zero;
        try
        {
            Guid clsid = ClsidShellLink;
            Guid iidLink = IidIShellLinkW;
            ThrowIfFailed(CoCreateInstance(&clsid, IntPtr.Zero, CLSCTX_INPROC_SERVER, &iidLink, &shellLink));

            ThrowIfFailed(CallStringSetter(shellLink, VtblSetPath, targetPath));
            ThrowIfFailed(CallStringSetter(shellLink, VtblSetArguments, arguments));
            ThrowIfFailed(CallStringSetter(shellLink, VtblSetWorkingDirectory, workingDirectory));
            ThrowIfFailed(CallStringSetter(shellLink, VtblSetDescription, description));
            ThrowIfFailed(CallIntSetter(shellLink, VtblSetShowCmd, 1)); // SW_SHOWNORMAL (dispctlw.exe has no console)

            if (!string.IsNullOrWhiteSpace(iconPath))
            {
                ThrowIfFailed(CallSetIconLocation(shellLink, iconPath, iconIndex));
            }

            Guid iidPersist = IidIPersistFile;
            ThrowIfFailed(QueryInterface(shellLink, &iidPersist, &persistFile));

            string? dir = Path.GetDirectoryName(shortcutPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            fixed (char* pFile = shortcutPath)
            {
                var save = (delegate* unmanaged[Stdcall]<IntPtr, char*, int, int>)GetVtblEntry(persistFile, VtblPersistFileSave);
                ThrowIfFailed(save(persistFile, pFile, 1));
            }
        }
        finally
        {
            if (persistFile != IntPtr.Zero)
            {
                Release(persistFile);
            }

            if (shellLink != IntPtr.Zero)
            {
                Release(shellLink);
            }

            if (shouldUninit)
            {
                CoUninitialize();
            }
        }
    }

    private static IntPtr GetVtblEntry(IntPtr comObject, int slot)
    {
        IntPtr* vtbl = *(IntPtr**)comObject;
        return vtbl[slot];
    }

    private static int QueryInterface(IntPtr comObject, Guid* iid, IntPtr* ppv)
    {
        var qi = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)GetVtblEntry(comObject, VtblQueryInterface);
        return qi(comObject, iid, ppv);
    }

    private static void Release(IntPtr comObject)
    {
        var release = (delegate* unmanaged[Stdcall]<IntPtr, uint>)GetVtblEntry(comObject, VtblRelease);
        _ = release(comObject);
    }

    private static int CallStringSetter(IntPtr comObject, int slot, string value)
    {
        fixed (char* pValue = value)
        {
            var setter = (delegate* unmanaged[Stdcall]<IntPtr, char*, int>)GetVtblEntry(comObject, slot);
            return setter(comObject, pValue);
        }
    }

    private static int CallIntSetter(IntPtr comObject, int slot, int value)
    {
        var setter = (delegate* unmanaged[Stdcall]<IntPtr, int, int>)GetVtblEntry(comObject, slot);
        return setter(comObject, value);
    }

    private static int CallSetIconLocation(IntPtr comObject, string iconPath, int iconIndex)
    {
        fixed (char* pIcon = iconPath)
        {
            var setter = (delegate* unmanaged[Stdcall]<IntPtr, char*, int, int>)GetVtblEntry(comObject, VtblSetIconLocation);
            return setter(comObject, pIcon, iconIndex);
        }
    }

    private static void ThrowIfFailed(int hr)
    {
        if (hr < 0)
        {
            Marshal.ThrowExceptionForHR(hr);
        }
    }
}
