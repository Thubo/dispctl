using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using DispCtl.Core.Backend;
using DispCtl.Core.Interop;
using DispCtl.Core.Models;
using DispCtl.Core.Services;

namespace DispCtl.Tray;

internal static unsafe class Program
{
    private const string WindowClassName = "DispCtlTrayWindowClass";
    private const string SingleInstanceMutexName = @"Local\dispctl-tray-single-instance";
    private const uint TrayIconId = 1;

    private const uint MenuIdProfileBase = 1000;
    private const uint MenuIdToggleConfirm = 2001;
    private const uint MenuIdOpenConfig = 2002;
    private const uint MenuIdOpenLog = 2003;
    private const uint MenuIdToggleStartup = 2004;
    private const uint MenuIdExit = 2005;

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "dispctl",
        "last_run.log");

    private static string? s_explicitConfigPath;
    private static uint s_taskbarCreatedMsg;
    private static IntPtr s_hWnd;
    private static IntPtr s_hIcon;
    private static bool s_iconOwned;
    private static bool s_confirmMode;
    private static bool s_menuOpen;

    [STAThread]
    private static int Main(string[] args)
    {
        if (!TryParseArgs(args, out s_explicitConfigPath, out bool selfTest, out string? parseError))
        {
            ShowError(parseError ?? "Invalid arguments.");
            return 2;
        }

        Mutex? mutex = null;
        if (!selfTest)
        {
            mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                mutex.Dispose();
                return 0;
            }
        }

        try
        {
            s_taskbarCreatedMsg = TrayNative.RegisterWindowMessageW("TaskbarCreated");
            IntPtr hInstance = TrayNative.GetModuleHandleW(null);
            s_hIcon = LoadTrayIcon(out s_iconOwned);

            fixed (char* classNamePtr = WindowClassName)
            {
                var wc = new TrayNative.WNDCLASSEXW
                {
                    cbSize = (uint)sizeof(TrayNative.WNDCLASSEXW),
                    lpfnWndProc = &WndProc,
                    hInstance = hInstance,
                    hIcon = s_hIcon,
                    hIconSm = s_hIcon,
                    lpszClassName = classNamePtr
                };

                if (TrayNative.RegisterClassExW(ref wc) == 0)
                {
                    ShowErrorIfInteractive(selfTest, $"RegisterClassExW failed (error {Marshal.GetLastWin32Error()}).");
                    return 1;
                }
            }

            // Use a hidden top-level window (not HWND_MESSAGE) so TaskbarCreated broadcasts are received.
            s_hWnd = TrayNative.CreateWindowExW(
                0,
                WindowClassName,
                "dispctl-tray",
                0,
                0,
                0,
                0,
                0,
                IntPtr.Zero,
                IntPtr.Zero,
                hInstance,
                IntPtr.Zero);

            if (s_hWnd == IntPtr.Zero)
            {
                ShowErrorIfInteractive(selfTest, $"CreateWindowExW failed (error {Marshal.GetLastWin32Error()}).");
                return 1;
            }

            if (!AddTrayIcon(s_hWnd))
            {
                ShowErrorIfInteractive(selfTest, "Shell_NotifyIconW(NIM_ADD) failed.");
                return 1;
            }

            if (selfTest)
            {
                RemoveTrayIcon(s_hWnd);
                return 0;
            }

            while (TrayNative.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TrayNative.TranslateMessage(ref msg);
                TrayNative.DispatchMessageW(ref msg);
            }

            return 0;
        }
        catch (Exception ex)
        {
            ShowErrorIfInteractive(selfTest, ex.Message);
            return 1;
        }
        finally
        {
            if (s_hWnd != IntPtr.Zero)
            {
                RemoveTrayIcon(s_hWnd);
                TrayNative.DestroyWindow(s_hWnd);
                s_hWnd = IntPtr.Zero;
            }

            if (s_hIcon != IntPtr.Zero && s_iconOwned)
            {
                TrayNative.DestroyIcon(s_hIcon);
                s_hIcon = IntPtr.Zero;
            }

            mutex?.Dispose();
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(IntPtr hWnd, uint msg, nuint wParam, nint lParam)
    {
        if (msg == TrayNative.WM_TRAYICON)
        {
            uint mouseMsg = (uint)(lParam & 0xFFFF);
            if (mouseMsg is TrayNative.WM_LBUTTONUP or TrayNative.WM_RBUTTONUP)
            {
                ShowContextMenu(hWnd);
            }
            return 0;
        }

        if (s_taskbarCreatedMsg != 0 && msg == s_taskbarCreatedMsg)
        {
            AddTrayIcon(hWnd);
            return 0;
        }

        if (msg == TrayNative.WM_DESTROY)
        {
            RemoveTrayIcon(hWnd);
            TrayNative.PostQuitMessage(0);
            return 0;
        }

        return TrayNative.DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private static void ShowContextMenu(IntPtr hWnd)
    {
        if (s_menuOpen)
        {
            return;
        }

        s_menuOpen = true;
        IntPtr hMenu = IntPtr.Zero;
        try
        {
            hMenu = TrayNative.CreatePopupMenu();
            if (hMenu == IntPtr.Zero)
            {
                return;
            }

            string configPath = ProfileStore.ResolveConfigPath(s_explicitConfigPath);
            ProfileConfig config = new();
            string? configError = null;
            try
            {
                config = ProfileStore.LoadIfExists(configPath);
            }
            catch (Exception ex)
            {
                configError = ex.Message;
            }

            var profileNames = config.Profiles.Keys.ToList();
            string? activeProfile = null;
            if (profileNames.Count > 0)
            {
                try
                {
                    var displays = new Win32CcdBackend().QueryDisplays();
                    activeProfile = ProfilePlanner.FindMatchingProfileName(config, displays);
                }
                catch
                {
                    // Menu should still open even if querying displays fails transiently.
                }

                for (int i = 0; i < profileNames.Count; i++)
                {
                    string name = profileNames[i];
                    uint flags = TrayNative.MF_STRING;
                    if (string.Equals(name, activeProfile, StringComparison.OrdinalIgnoreCase))
                    {
                        flags |= TrayNative.MF_CHECKED;
                    }

                    TrayNative.AppendMenuW(hMenu, flags, MenuIdProfileBase + (uint)i, name);
                }
            }
            else
            {
                string emptyLabel = configError is null ? "(No saved profiles)" : "(Invalid profiles.json)";
                TrayNative.AppendMenuW(hMenu, TrayNative.MF_STRING | TrayNative.MF_GRAYED | TrayNative.MF_DISABLED, 0, emptyLabel);
            }

            TrayNative.AppendMenuW(hMenu, TrayNative.MF_SEPARATOR, 0, null);

            uint confirmFlags = TrayNative.MF_STRING | (s_confirmMode ? TrayNative.MF_CHECKED : 0);
            TrayNative.AppendMenuW(
                hMenu,
                confirmFlags,
                MenuIdToggleConfirm,
                $"Confirm Mode ({CommandRunner.DefaultConfirmSeconds}s auto-revert)");

            TrayNative.AppendMenuW(hMenu, TrayNative.MF_STRING, MenuIdOpenConfig, "Open profiles.json");

            uint logFlags = TrayNative.MF_STRING | (File.Exists(LogPath) ? 0 : TrayNative.MF_GRAYED | TrayNative.MF_DISABLED);
            TrayNative.AppendMenuW(hMenu, logFlags, MenuIdOpenLog, "Open last_run.log");

            uint startupFlags = TrayNative.MF_STRING;
            try
            {
                if (StartupManager.IsEnabled())
                {
                    startupFlags |= TrayNative.MF_CHECKED;
                }
            }
            catch
            {
                // Keep menu usable if registry read fails.
            }

            TrayNative.AppendMenuW(hMenu, startupFlags, MenuIdToggleStartup, "Start with Windows");
            TrayNative.AppendMenuW(hMenu, TrayNative.MF_SEPARATOR, 0, null);
            TrayNative.AppendMenuW(hMenu, TrayNative.MF_STRING, MenuIdExit, "Exit");

            TrayNative.GetCursorPos(out var pt);
            TrayNative.SetForegroundWindow(hWnd);

            uint cmd = TrayNative.TrackPopupMenuEx(
                hMenu,
                TrayNative.TPM_RETURNCMD | TrayNative.TPM_RIGHTBUTTON | TrayNative.TPM_NONOTIFY | TrayNative.TPM_LEFTALIGN | TrayNative.TPM_BOTTOMALIGN,
                pt.x,
                pt.y,
                hWnd,
                IntPtr.Zero);

            TrayNative.PostMessageW(hWnd, TrayNative.WM_NULL, 0, 0);

            if (cmd == 0)
            {
                return;
            }

            HandleMenuCommand(hWnd, cmd, profileNames, configPath);
        }
        finally
        {
            if (hMenu != IntPtr.Zero)
            {
                TrayNative.DestroyMenu(hMenu);
            }

            s_menuOpen = false;
        }
    }

    private static void HandleMenuCommand(IntPtr hWnd, uint cmd, List<string> profileNames, string configPath)
    {
        if (cmd >= MenuIdProfileBase && cmd < MenuIdProfileBase + (uint)profileNames.Count)
        {
            string profileName = profileNames[(int)(cmd - MenuIdProfileBase)];
            ApplyProfile(profileName);
            return;
        }

        switch (cmd)
        {
            case MenuIdToggleConfirm:
                s_confirmMode = !s_confirmMode;
                break;

            case MenuIdOpenConfig:
                OpenProfilesConfig(hWnd, configPath);
                break;

            case MenuIdOpenLog:
                if (File.Exists(LogPath))
                {
                    TrayNative.ShellExecuteW(hWnd, "open", LogPath, null, null, TrayNative.SW_SHOWNORMAL);
                }
                break;

            case MenuIdToggleStartup:
                try
                {
                    StartupManager.SetEnabled(!StartupManager.IsEnabled(), s_explicitConfigPath);
                }
                catch (Exception ex)
                {
                    ShowError($"Failed to update startup setting: {ex.Message}");
                }
                break;

            case MenuIdExit:
                TrayNative.DestroyWindow(hWnd);
                break;
        }
    }

    private static void ApplyProfile(string profileName)
    {
        var args = new List<string> { "apply", profileName };
        if (s_confirmMode)
        {
            args.Add("--confirm");
            args.Add(CommandRunner.DefaultConfirmSeconds.ToString(CultureInfo.InvariantCulture));
        }
        if (!string.IsNullOrWhiteSpace(s_explicitConfigPath))
        {
            args.Add("--config");
            args.Add(Path.GetFullPath(s_explicitConfigPath));
        }

        string[] argArray = [.. args];
        try
        {
            var runner = new CommandRunner(new Win32CcdBackend(), new MessageBoxConfirmationPrompt());
            var result = runner.Execute(argArray);
            WriteLog(argArray, result.ExitCode, result.Output, result.Error);

            if (result.ExitCode != 0 && result.ExitCode != CommandRunner.RevertedExitCode)
            {
                string body = string.IsNullOrWhiteSpace(result.Error)
                    ? $"dispctl exited with code {result.ExitCode}."
                    : result.Error;
                ShowError($"{body}\n\nLog: {LogPath}");
            }
        }
        catch (Exception ex)
        {
            WriteLog(argArray, 1, string.Empty, ex.ToString());
            ShowError($"{ex.Message}\n\nLog: {LogPath}");
        }
    }

    private static void OpenProfilesConfig(IntPtr hWnd, string configPath)
    {
        try
        {
            if (!File.Exists(configPath))
            {
                ProfileStore.Save(configPath, new ProfileConfig());
            }

            TrayNative.ShellExecuteW(hWnd, "open", configPath, null, null, TrayNative.SW_SHOWNORMAL);
        }
        catch (Exception ex)
        {
            ShowError($"Failed to open '{configPath}': {ex.Message}");
        }
    }

    private static bool AddTrayIcon(IntPtr hWnd)
    {
        var nid = new TrayNative.NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(TrayNative.NOTIFYICONDATAW),
            hWnd = hWnd,
            uID = TrayIconId,
            uFlags = TrayNative.NIF_MESSAGE | TrayNative.NIF_ICON | TrayNative.NIF_TIP,
            uCallbackMessage = TrayNative.WM_TRAYICON,
            hIcon = s_hIcon
        };

        const string tip = "dispctl - Display Profiles";
        for (int i = 0; i < tip.Length; i++)
        {
            nid.szTip[i] = tip[i];
        }
        nid.szTip[tip.Length] = '\0';

        return TrayNative.Shell_NotifyIconW(TrayNative.NIM_ADD, ref nid);
    }

    private static void RemoveTrayIcon(IntPtr hWnd)
    {
        var nid = new TrayNative.NOTIFYICONDATAW
        {
            cbSize = (uint)sizeof(TrayNative.NOTIFYICONDATAW),
            hWnd = hWnd,
            uID = TrayIconId
        };

        TrayNative.Shell_NotifyIconW(TrayNative.NIM_DELETE, ref nid);
    }

    private static IntPtr LoadTrayIcon(out bool owned)
    {
        string imageresPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "imageres.dll");
        if (File.Exists(imageresPath))
        {
            IntPtr hSmall = IntPtr.Zero;
            uint extracted = TrayNative.ExtractIconExW(imageresPath, 109, null, &hSmall, 1);
            if (extracted > 0 && hSmall != IntPtr.Zero)
            {
                owned = true;
                return hSmall;
            }
        }

        owned = false;
        return TrayNative.LoadIconW(IntPtr.Zero, TrayNative.IDI_APPLICATION);
    }

    private static bool TryParseArgs(string[] args, out string? configPath, out bool selfTest, out string? error)
    {
        configPath = null;
        selfTest = false;
        error = null;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (string.Equals(arg, "--self-test", StringComparison.OrdinalIgnoreCase))
            {
                selfTest = true;
                continue;
            }

            if (string.Equals(arg, "--config", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]))
                {
                    error = "Option '--config' requires a file path.";
                    return false;
                }

                configPath = args[++i];
                continue;
            }

            if (arg.StartsWith("--config=", StringComparison.OrdinalIgnoreCase))
            {
                string val = arg[9..];
                if (string.IsNullOrWhiteSpace(val))
                {
                    error = "Option '--config' requires a file path.";
                    return false;
                }

                configPath = val;
                continue;
            }

            error = $"Unknown option '{arg}'. Supported options: --config <path>, --self-test";
            return false;
        }

        return true;
    }

    private static void ShowErrorIfInteractive(bool selfTest, string message)
    {
        if (!selfTest)
        {
            ShowError(message);
        }
    }

    private static void ShowError(string message) =>
        CcdNative.MessageBoxW(
            IntPtr.Zero,
            message,
            "dispctl-tray",
            CcdNative.MB_OK | CcdNative.MB_ICONERROR);

    private static void WriteLog(string[] args, int exitCode, string output, string error)
    {
        try
        {
            string? dir = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            string text =
                $"[{timestamp}] args={string.Join(' ', args)} exit={exitCode}{Environment.NewLine}" +
                (string.IsNullOrEmpty(output) ? string.Empty : $"{output}{Environment.NewLine}") +
                (string.IsNullOrEmpty(error) ? string.Empty : $"ERROR: {error}{Environment.NewLine}");

            File.WriteAllText(LogPath, text, Utf8NoBom);
        }
        catch
        {
            // Logging must never crash the tray app.
        }
    }

    private sealed class MessageBoxConfirmationPrompt : IConfirmationPrompt
    {
        public bool Confirm(int timeoutSeconds, string description)
        {
            uint flags =
                CcdNative.MB_YESNO |
                CcdNative.MB_ICONQUESTION |
                CcdNative.MB_DEFBUTTON2 |
                CcdNative.MB_SETFOREGROUND |
                CcdNative.MB_TOPMOST;

            int response = CcdNative.MessageBoxTimeoutW(
                IntPtr.Zero,
                $"Keep these display settings?\n\n{description}\n\nReverting automatically in {timeoutSeconds} seconds.",
                "dispctl - Confirm Display Settings",
                flags,
                0,
                checked((uint)timeoutSeconds * 1000u));

            return response == CcdNative.IDYES;
        }
    }
}
