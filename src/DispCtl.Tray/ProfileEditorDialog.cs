using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DispCtl.Core.Interop;
using DispCtl.Core.Models;
using DispCtl.Core.Services;

namespace DispCtl.Tray;

internal enum ProfileEditorAction
{
    Cancel,
    Save,
    SaveAndApply
}

internal sealed record ProfileEditorResult(ProfileEditorAction Action, DisplayProfile? Profile);

/// <summary>
/// Pure Win32 NativeAOT-safe modal JSON editor dialog for inspecting and editing a saved display profile.
/// </summary>
internal static unsafe class ProfileEditorDialog
{
    private const string DialogClassName = "DispCtlProfileEditorDialogClass";
    private const int ControlIdEdit = 101;
    private const int ControlIdSaveAndApply = 102;
    private const int MaxEditorChars = 262144;

    private static bool s_classRegistered;
    private static bool s_done;
    private static IntPtr s_hEdit;
    private static string s_profileName = string.Empty;
    private static ProfileEditorResult s_result = new(ProfileEditorAction.Cancel, null);

    internal static string ToWin32EditText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        return text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace("\n", "\r\n", StringComparison.Ordinal);
    }

    public static ProfileEditorResult Show(
        IntPtr ownerHwnd,
        IntPtr hIcon,
        string profileName,
        DisplayProfile currentProfile,
        bool isActive)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileName);
        ArgumentNullException.ThrowIfNull(currentProfile);

        IntPtr hInstance = TrayNative.GetModuleHandleW(null);
        if (!EnsureClassRegistered(hInstance, hIcon))
        {
            return new ProfileEditorResult(ProfileEditorAction.Cancel, null);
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

        int width = S(580);
        int height = S(430);
        int screenW = TrayNative.GetSystemMetrics(TrayNative.SM_CXSCREEN);
        int screenH = TrayNative.GetSystemMetrics(TrayNative.SM_CYSCREEN);
        int posX = Math.Max(0, (screenW - width) / 2);
        int posY = Math.Max(0, (screenH - height) / 2);

        s_done = false;
        s_hEdit = IntPtr.Zero;
        s_profileName = profileName;
        s_result = new ProfileEditorResult(ProfileEditorAction.Cancel, null);

        string title = isActive
            ? $"dispctl - Profile '{profileName}' (active)"
            : $"dispctl - Profile '{profileName}'";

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
            return new ProfileEditorResult(ProfileEditorAction.Cancel, null);
        }

        int uiFontHeight = -(int)Math.Round(9.0 * dpi / 72.0);
        IntPtr hUiFont = TrayNative.CreateFontW(
            uiFontHeight, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 0, 0, "Segoe UI");
        bool ownsUiFont = hUiFont != IntPtr.Zero;
        if (!ownsUiFont)
        {
            hUiFont = TrayNative.GetStockObject(TrayNative.DEFAULT_GUI_FONT);
        }

        int monoFontHeight = -(int)Math.Round(10.0 * dpi / 72.0);
        IntPtr hMonoFont = TrayNative.CreateFontW(
            monoFontHeight, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 0, 0, "Consolas");
        bool ownsMonoFont = hMonoFont != IntPtr.Zero;
        if (!ownsMonoFont)
        {
            hMonoFont = hUiFont;
        }

        try
        {
            int margin = S(14);
            int innerW = width - margin * 2 - S(16);
            int labelH = S(32);
            int editY = S(12) + labelH + S(4);
            int btnH = S(30);
            int btnY = height - S(46) - btnH;
            int editH = Math.Max(S(120), btnY - editY - S(12));

            IntPtr hLabel = TrayNative.CreateWindowExW(
                0,
                "STATIC",
                "Edit profile JSON (unlisted: disable|keep; rotation: 0|90|180|270; hdr: true|false; scale: 100..500):",
                TrayNative.WS_CHILD | TrayNative.WS_VISIBLE,
                margin,
                S(12),
                innerW,
                labelH,
                hDlg,
                IntPtr.Zero,
                hInstance,
                IntPtr.Zero);

            string initialText = ToWin32EditText(ProfileStore.SerializeProfile(currentProfile));
            s_hEdit = TrayNative.CreateWindowExW(
                TrayNative.WS_EX_CLIENTEDGE,
                "EDIT",
                initialText,
                TrayNative.WS_CHILD |
                TrayNative.WS_VISIBLE |
                TrayNative.WS_TABSTOP |
                TrayNative.WS_BORDER |
                TrayNative.WS_VSCROLL |
                TrayNative.WS_HSCROLL |
                TrayNative.ES_MULTILINE |
                TrayNative.ES_WANTRETURN |
                TrayNative.ES_AUTOVSCROLL |
                TrayNative.ES_AUTOHSCROLL,
                margin,
                editY,
                innerW,
                editH,
                hDlg,
                (IntPtr)ControlIdEdit,
                hInstance,
                IntPtr.Zero);

            int cancelW = S(86);
            int saveApplyW = S(112);
            int saveW = S(86);
            int gap = S(8);

            IntPtr hCancel = TrayNative.CreateWindowExW(
                0,
                "BUTTON",
                "Cancel",
                TrayNative.WS_CHILD | TrayNative.WS_VISIBLE | TrayNative.WS_TABSTOP | TrayNative.BS_PUSHBUTTON,
                margin + innerW - cancelW,
                btnY,
                cancelW,
                btnH,
                hDlg,
                (IntPtr)TrayNative.IDCANCEL,
                hInstance,
                IntPtr.Zero);

            IntPtr hSaveApply = TrayNative.CreateWindowExW(
                0,
                "BUTTON",
                "Save & Apply",
                TrayNative.WS_CHILD | TrayNative.WS_VISIBLE | TrayNative.WS_TABSTOP | TrayNative.BS_PUSHBUTTON,
                margin + innerW - cancelW - gap - saveApplyW,
                btnY,
                saveApplyW,
                btnH,
                hDlg,
                (IntPtr)ControlIdSaveAndApply,
                hInstance,
                IntPtr.Zero);

            IntPtr hSave = TrayNative.CreateWindowExW(
                0,
                "BUTTON",
                "Save",
                TrayNative.WS_CHILD | TrayNative.WS_VISIBLE | TrayNative.WS_TABSTOP | TrayNative.BS_DEFPUSHBUTTON,
                margin + innerW - cancelW - gap - saveApplyW - gap - saveW,
                btnY,
                saveW,
                btnH,
                hDlg,
                (IntPtr)TrayNative.IDOK,
                hInstance,
                IntPtr.Zero);

            if (hUiFont != IntPtr.Zero)
            {
                TrayNative.SendMessageW(hLabel, TrayNative.WM_SETFONT, (nuint)hUiFont, 1);
                TrayNative.SendMessageW(hSave, TrayNative.WM_SETFONT, (nuint)hUiFont, 1);
                TrayNative.SendMessageW(hSaveApply, TrayNative.WM_SETFONT, (nuint)hUiFont, 1);
                TrayNative.SendMessageW(hCancel, TrayNative.WM_SETFONT, (nuint)hUiFont, 1);
            }

            if (hMonoFont != IntPtr.Zero)
            {
                TrayNative.SendMessageW(s_hEdit, TrayNative.WM_SETFONT, (nuint)hMonoFont, 1);
            }

            TrayNative.SendMessageW(s_hEdit, TrayNative.EM_SETLIMITTEXT, MaxEditorChars, 0);
            TrayNative.SetForegroundWindow(hDlg);
            TrayNative.SetFocus(s_hEdit);

            while (!s_done)
            {
                int gm = TrayNative.GetMessageW(out var msg, IntPtr.Zero, 0, 0);
                if (gm == 0)
                {
                    TrayNative.PostQuitMessage((int)msg.wParam);
                    s_result = new ProfileEditorResult(ProfileEditorAction.Cancel, null);
                    break;
                }
                if (gm < 0)
                {
                    s_result = new ProfileEditorResult(ProfileEditorAction.Cancel, null);
                    break;
                }

                // Enable Ctrl+A select-all inside the Win32 multiline EDIT control.
                if (msg.message == TrayNative.WM_KEYDOWN &&
                    msg.hwnd == s_hEdit &&
                    msg.wParam == 'A' &&
                    (TrayNative.GetKeyState(TrayNative.VK_CONTROL) & 0x8000) != 0)
                {
                    TrayNative.SendMessageW(s_hEdit, TrayNative.EM_SETSEL, 0, -1);
                    continue;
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
            if (ownsMonoFont && hMonoFont != IntPtr.Zero)
            {
                TrayNative.DeleteObject(hMonoFont);
            }
            if (ownsUiFont && hUiFont != IntPtr.Zero)
            {
                TrayNative.DeleteObject(hUiFont);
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
                lpfnWndProc = &EditorWndProc,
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
    private static nint EditorWndProc(IntPtr hDlg, uint msg, nuint wParam, nint lParam)
    {
        try
        {
            if (msg == TrayNative.WM_COMMAND)
            {
                uint id = (uint)(wParam & 0xFFFF);
                if (id is TrayNative.IDOK or ControlIdSaveAndApply)
                {
                    string raw = ReadEditText();
                    if (ProfileStore.TryParseAndValidateProfile(s_profileName, raw, out var parsed, out string? error))
                    {
                        var action = id == ControlIdSaveAndApply
                            ? ProfileEditorAction.SaveAndApply
                            : ProfileEditorAction.Save;
                        s_result = new ProfileEditorResult(action, parsed);
                        TrayNative.DestroyWindow(hDlg);
                    }
                    else
                    {
                        CcdNative.MessageBoxW(
                            hDlg,
                            error ?? "Invalid profile JSON.",
                            "dispctl - Invalid Profile",
                            CcdNative.MB_OK | CcdNative.MB_ICONERROR);
                        if (s_hEdit != IntPtr.Zero)
                        {
                            TrayNative.SetFocus(s_hEdit);
                        }
                    }
                    return 0;
                }

                if (id == TrayNative.IDCANCEL)
                {
                    s_result = new ProfileEditorResult(ProfileEditorAction.Cancel, null);
                    TrayNative.DestroyWindow(hDlg);
                    return 0;
                }
            }
            else if (msg == TrayNative.WM_CLOSE)
            {
                s_result = new ProfileEditorResult(ProfileEditorAction.Cancel, null);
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
        catch (Exception ex)
        {
            try
            {
                CcdNative.MessageBoxW(hDlg, ex.Message, "dispctl - Editor Error", CcdNative.MB_OK | CcdNative.MB_ICONERROR);
            }
            catch
            {
            }
            s_result = new ProfileEditorResult(ProfileEditorAction.Cancel, null);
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

        int length = TrayNative.GetWindowTextLengthW(s_hEdit);
        if (length <= 0)
        {
            return string.Empty;
        }

        char[] buffer = new char[Math.Min(length + 1, MaxEditorChars + 1)];
        fixed (char* pBuf = buffer)
        {
            int copied = TrayNative.GetWindowTextW(s_hEdit, pBuf, buffer.Length);
            return copied > 0 ? new string(pBuf, 0, copied) : string.Empty;
        }
    }
}
