using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DispCtl.Tray;

/// <summary>
/// Pure Win32 NativeAOT-safe modal input dialog for entering a display profile name.
/// </summary>
internal static unsafe class ProfileNameDialog
{
    private const string DialogClassName = "DispCtlProfileNameDialogClass";
    private const int ControlIdEdit = 101;
    internal const int MaxProfileNameLength = 128;

    private static bool s_classRegistered;
    private static bool s_done;
    private static IntPtr s_hEdit;
    private static string? s_result;

    internal static bool TryNormalizeProfileName(string? raw, out string normalized, out string? error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "Profile name cannot be empty.";
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Length > MaxProfileNameLength)
        {
            error = $"Profile name cannot exceed {MaxProfileNameLength} characters.";
            return false;
        }

        if (trimmed.Contains('\0') || trimmed.Contains('\r') || trimmed.Contains('\n'))
        {
            error = "Profile name cannot contain control characters.";
            return false;
        }

        normalized = trimmed;
        error = null;
        return true;
    }

    public static string? Show(IntPtr ownerHwnd, IntPtr hIcon, string title, string prompt)
    {
        IntPtr hInstance = TrayNative.GetModuleHandleW(null);
        if (!EnsureClassRegistered(hInstance, hIcon))
        {
            return null;
        }

        uint dpi = 96;
        try
        {
            uint detected = TrayNative.GetDpiForSystem();
            if (detected >= 72 && detected <= 480)
            {
                dpi = detected;
            }
        }
        catch
        {
            // Fall back to 96 DPI on older systems.
        }

        int S(int px) => (int)Math.Round(px * (dpi / 96.0));

        int width = S(360);
        int height = S(155);
        int screenW = TrayNative.GetSystemMetrics(TrayNative.SM_CXSCREEN);
        int screenH = TrayNative.GetSystemMetrics(TrayNative.SM_CYSCREEN);
        int posX = Math.Max(0, (screenW - width) / 2);
        int posY = Math.Max(0, (screenH - height) / 2);

        s_done = false;
        s_hEdit = IntPtr.Zero;
        s_result = null;

        IntPtr hDlg = TrayNative.CreateWindowExW(
            TrayNative.WS_EX_DLGMODALFRAME | TrayNative.WS_EX_TOPMOST,
            DialogClassName,
            title,
            TrayNative.WS_OVERLAPPED | TrayNative.WS_CAPTION | TrayNative.WS_SYSMENU | TrayNative.WS_VISIBLE,
            posX,
            posY,
            width,
            height,
            ownerHwnd,
            IntPtr.Zero,
            hInstance,
            IntPtr.Zero);

        if (hDlg == IntPtr.Zero)
        {
            return null;
        }

        int fontHeight = -(int)Math.Round(9.0 * dpi / 72.0);
        IntPtr hFont = TrayNative.CreateFontW(
            fontHeight, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 0, 0, "Segoe UI");
        bool ownsFont = hFont != IntPtr.Zero;
        if (!ownsFont)
        {
            hFont = TrayNative.GetStockObject(TrayNative.DEFAULT_GUI_FONT);
        }

        try
        {
            int margin = S(14);
            int innerW = width - margin * 2 - S(16);

            IntPtr hLabel = TrayNative.CreateWindowExW(
                0,
                "STATIC",
                prompt,
                TrayNative.WS_CHILD | TrayNative.WS_VISIBLE,
                margin,
                S(12),
                innerW,
                S(22),
                hDlg,
                IntPtr.Zero,
                hInstance,
                IntPtr.Zero);

            s_hEdit = TrayNative.CreateWindowExW(
                TrayNative.WS_EX_CLIENTEDGE,
                "EDIT",
                string.Empty,
                TrayNative.WS_CHILD | TrayNative.WS_VISIBLE | TrayNative.WS_TABSTOP | TrayNative.WS_BORDER | TrayNative.ES_AUTOHSCROLL,
                margin,
                S(38),
                innerW,
                S(26),
                hDlg,
                (IntPtr)ControlIdEdit,
                hInstance,
                IntPtr.Zero);

            int btnW = S(84);
            int btnH = S(28);
            int btnY = S(76);

            IntPtr hCancel = TrayNative.CreateWindowExW(
                0,
                "BUTTON",
                "Cancel",
                TrayNative.WS_CHILD | TrayNative.WS_VISIBLE | TrayNative.WS_TABSTOP | TrayNative.BS_PUSHBUTTON,
                margin + innerW - btnW,
                btnY,
                btnW,
                btnH,
                hDlg,
                (IntPtr)TrayNative.IDCANCEL,
                hInstance,
                IntPtr.Zero);

            IntPtr hSave = TrayNative.CreateWindowExW(
                0,
                "BUTTON",
                "Save",
                TrayNative.WS_CHILD | TrayNative.WS_VISIBLE | TrayNative.WS_TABSTOP | TrayNative.BS_DEFPUSHBUTTON,
                margin + innerW - (btnW * 2) - S(8),
                btnY,
                btnW,
                btnH,
                hDlg,
                (IntPtr)TrayNative.IDOK,
                hInstance,
                IntPtr.Zero);

            if (hFont != IntPtr.Zero)
            {
                TrayNative.SendMessageW(hLabel, TrayNative.WM_SETFONT, (nuint)hFont, 1);
                TrayNative.SendMessageW(s_hEdit, TrayNative.WM_SETFONT, (nuint)hFont, 1);
                TrayNative.SendMessageW(hSave, TrayNative.WM_SETFONT, (nuint)hFont, 1);
                TrayNative.SendMessageW(hCancel, TrayNative.WM_SETFONT, (nuint)hFont, 1);
            }

            TrayNative.SendMessageW(s_hEdit, TrayNative.EM_SETLIMITTEXT, MaxProfileNameLength, 0);
            TrayNative.SetForegroundWindow(hDlg);
            TrayNative.SetFocus(s_hEdit);

            while (!s_done)
            {
                int gm = TrayNative.GetMessageW(out var msg, IntPtr.Zero, 0, 0);
                if (gm == 0)
                {
                    // Re-post WM_QUIT so the main tray message loop exits cleanly.
                    TrayNative.PostQuitMessage((int)msg.wParam);
                    s_result = null;
                    break;
                }
                if (gm < 0)
                {
                    s_result = null;
                    break;
                }

                if (!TrayNative.IsDialogMessageW(hDlg, ref msg))
                {
                    TrayNative.TranslateMessage(ref msg);
                    TrayNative.DispatchMessageW(ref msg);
                }
            }

            return s_result;
        }
        finally
        {
            s_hEdit = IntPtr.Zero;
            if (ownsFont && hFont != IntPtr.Zero)
            {
                TrayNative.DeleteObject(hFont);
            }
        }
    }

    private static bool EnsureClassRegistered(IntPtr hInstance, IntPtr hIcon)
    {
        if (s_classRegistered)
        {
            return true;
        }

        fixed (char* classNamePtr = DialogClassName)
        {
            var wc = new TrayNative.WNDCLASSEXW
            {
                cbSize = (uint)sizeof(TrayNative.WNDCLASSEXW),
                lpfnWndProc = &DialogWndProc,
                hInstance = hInstance,
                hIcon = hIcon,
                hIconSm = hIcon,
                hCursor = TrayNative.LoadCursorW(IntPtr.Zero, TrayNative.IDC_ARROW),
                hbrBackground = (IntPtr)(TrayNative.COLOR_BTNFACE + 1),
                lpszClassName = classNamePtr
            };

            if (TrayNative.RegisterClassExW(ref wc) == 0)
            {
                return false;
            }
        }

        s_classRegistered = true;
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint DialogWndProc(IntPtr hDlg, uint msg, nuint wParam, nint lParam)
    {
        try
        {
            if (msg == TrayNative.WM_COMMAND)
            {
                uint id = (uint)(wParam & 0xFFFF);
                if (id == TrayNative.IDOK)
                {
                    string raw = ReadEditText();
                    if (TryNormalizeProfileName(raw, out string normalized, out _))
                    {
                        s_result = normalized;
                        TrayNative.DestroyWindow(hDlg);
                    }
                    else
                    {
                        TrayNative.MessageBeep(0);
                        if (s_hEdit != IntPtr.Zero)
                        {
                            TrayNative.SetFocus(s_hEdit);
                        }
                    }
                    return 0;
                }

                if (id == TrayNative.IDCANCEL)
                {
                    s_result = null;
                    TrayNative.DestroyWindow(hDlg);
                    return 0;
                }
            }
            else if (msg == TrayNative.WM_CLOSE)
            {
                s_result = null;
                TrayNative.DestroyWindow(hDlg);
                return 0;
            }
            else if (msg == TrayNative.WM_DESTROY)
            {
                s_done = true;
                return 0;
            }

            return TrayNative.DefWindowProcW(hDlg, msg, wParam, lParam);
        }
        catch
        {
            s_result = null;
            s_done = true;
            return 0;
        }
    }

    private static string ReadEditText()
    {
        if (s_hEdit == IntPtr.Zero)
        {
            return string.Empty;
        }

        Span<char> buffer = stackalloc char[MaxProfileNameLength + 4];
        fixed (char* pBuf = buffer)
        {
            int len = TrayNative.GetWindowTextW(s_hEdit, pBuf, buffer.Length);
            return len > 0 ? new string(pBuf, 0, len) : string.Empty;
        }
    }
}
