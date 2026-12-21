using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using DispCtl.Core.Backend;
using DispCtl.Core.Interop;
using DispCtl.Core.Models;
using DispCtl.Core.Services;

namespace DispCtl.Tray;

internal static unsafe class Program
{
    private const string WindowClassName = "DispCtlTrayWindowClass";
    private const string WindowTitle = "dispctl-tray";
    private const string ShowMenuMessageName = "DispCtlTrayShowMenu";
    private const string SingleInstanceMutexName = @"Local\dispctl-tray-single-instance";
    private const uint TrayIconId = 1;
    private const nuint PromoteTimerId = 1;
    private const uint PromoteRetryIntervalMs = 500;
    private const int MaxPromoteRetries = 6;

    internal const int MaxTrayProfiles = 500;
    internal const uint MenuIdProfileBase = 1000;
    internal const uint MenuIdUpdateBase = 2000;
    internal const uint MenuIdDeleteBase = 3000;
    internal const uint MenuIdShortcutBase = 4000;
    internal const uint MenuIdEditBase = 4500;

    internal const uint MenuIdSaveCurrent = 5001;
    internal const uint MenuIdToggleConfirm = 5002;
    internal const uint MenuIdOpenConfig = 5003;
    internal const uint MenuIdOpenLog = 5004;
    internal const uint MenuIdSaveDiag = 5005;
    internal const uint MenuIdToggleDebugLog = 5006;
    internal const uint MenuIdToggleStartup = 5007;
    internal const uint MenuIdToggleStartMenu = 5008;
    internal const uint MenuIdExit = 5009;
    internal const uint MenuIdEditCurrent = 5010;

    private static string? s_explicitConfigPath;
    private static string s_debugLogPath = DebugLogWriter.DefaultPersistentDebugLogPath;
    private static bool s_debugLogMode;
    private static uint s_taskbarCreatedMsg;
    private static uint s_showMenuMsg;
    private static int s_promoteRetriesRemaining;
    private static IntPtr s_hWnd;
    private static IntPtr s_hIcon;
    private static bool s_iconOwned;
    private static bool s_confirmMode;
    private static bool s_menuOpen;

    [STAThread]
    private static int Main(string[] args)
    {
        if (!TryParseArgs(args, out s_explicitConfigPath, out bool selfTest, out bool verbose, out string? logPath, out string? parseError))
        {
            ShowError(parseError ?? "Invalid arguments.");
            return 2;
        }

        if (verbose || logPath is not null)
        {
            s_debugLogMode = true;
            s_debugLogPath = logPath is not null ? Path.GetFullPath(logPath) : DebugLogWriter.DefaultPersistentDebugLogPath;
        }

        s_showMenuMsg = TrayNative.RegisterWindowMessageW(ShowMenuMessageName);

        Mutex? mutex = null;
        if (!selfTest)
        {
            mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                SignalExistingInstanceToShowMenu(s_showMenuMsg);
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
                WindowTitle,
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

            EnsureTrayIconPromoted(s_hWnd);

            if (s_debugLogMode)
            {
                DebugLogWriter.AppendTraceLine(s_debugLogPath, $"dispctl-tray v{CommandRunner.Version} started (config='{s_explicitConfigPath ?? "default"}')");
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
        try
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
                EnsureTrayIconPromoted(hWnd);
                if (s_debugLogMode)
                {
                    DebugLogWriter.AppendTraceLine(s_debugLogPath, "TaskbarCreated received; re-added tray icon.");
                }
                return 0;
            }

            if (s_showMenuMsg != 0 && msg == s_showMenuMsg)
            {
                if (s_debugLogMode)
                {
                    DebugLogWriter.AppendTraceLine(s_debugLogPath, "Second-instance signal received; opening menu.");
                }
                ShowContextMenu(hWnd);
                return 0;
            }

            if (msg == TrayNative.WM_TIMER && wParam == PromoteTimerId)
            {
                HandlePromoteTimerTick(hWnd);
                return 0;
            }

            if (msg == TrayNative.WM_CLOSE)
            {
                TrayNative.DestroyWindow(hWnd);
                return 0;
            }

            if (msg == TrayNative.WM_DESTROY)
            {
                RemoveTrayIcon(hWnd);
                s_hWnd = IntPtr.Zero;
                TrayNative.PostQuitMessage(0);
                return 0;
            }

            return TrayNative.DefWindowProcW(hWnd, msg, wParam, lParam);
        }
        catch (Exception ex)
        {
            if (s_debugLogMode)
            {
                DebugLogWriter.AppendTraceLine(s_debugLogPath, $"Unhandled WndProc exception: {ex}");
            }
            return 0;
        }
    }

    private static void ShowContextMenu(IntPtr hWnd)
    {
        if (s_menuOpen)
        {
            return;
        }

        s_menuOpen = true;
        IntPtr hMenu = IntPtr.Zero;
        IntPtr hUpdateMenu = IntPtr.Zero;
        IntPtr hEditMenu = IntPtr.Zero;
        IntPtr hDeleteMenu = IntPtr.Zero;
        IntPtr hShortcutMenu = IntPtr.Zero;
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
            int menuCount = Math.Min(profileNames.Count, MaxTrayProfiles);
            string? activeProfile = null;
            if (menuCount > 0)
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

                for (int i = 0; i < menuCount; i++)
                {
                    string name = profileNames[i];
                    uint flags = TrayNative.MF_STRING;
                    if (string.Equals(name, activeProfile, StringComparison.OrdinalIgnoreCase))
                    {
                        flags |= TrayNative.MF_CHECKED;
                    }

                    TrayNative.AppendMenuW(hMenu, flags, MenuIdProfileBase + (uint)i, EscapeMenuText(name));
                }
            }
            else
            {
                string emptyLabel = configError is null ? "(No saved profiles)" : "(Invalid profiles.json)";
                TrayNative.AppendMenuW(hMenu, TrayNative.MF_STRING | TrayNative.MF_GRAYED | TrayNative.MF_DISABLED, 0, emptyLabel);
            }

            TrayNative.AppendMenuW(hMenu, TrayNative.MF_SEPARATOR, 0, null);
            TrayNative.AppendMenuW(hMenu, TrayNative.MF_STRING, MenuIdSaveCurrent, "Save Current Layout...");

            if (activeProfile is not null)
            {
                TrayNative.AppendMenuW(
                    hMenu,
                    TrayNative.MF_STRING,
                    MenuIdEditCurrent,
                    $"Inspect / Edit Current Profile ({EscapeMenuText(activeProfile)})...");
            }
            else
            {
                TrayNative.AppendMenuW(
                    hMenu,
                    TrayNative.MF_STRING | TrayNative.MF_GRAYED | TrayNative.MF_DISABLED,
                    0,
                    "Inspect / Edit Current Profile (none active)");
            }

            hEditMenu = BuildProfileSubmenu(hMenu, "Edit Profile", profileNames, menuCount, MenuIdEditBase);
            hUpdateMenu = BuildProfileSubmenu(hMenu, "Update Profile", profileNames, menuCount, MenuIdUpdateBase);
            hDeleteMenu = BuildProfileSubmenu(hMenu, "Delete Profile", profileNames, menuCount, MenuIdDeleteBase);
            hShortcutMenu = BuildProfileSubmenu(hMenu, "Create Desktop Shortcut", profileNames, menuCount, MenuIdShortcutBase);

            TrayNative.AppendMenuW(hMenu, TrayNative.MF_SEPARATOR, 0, null);

            uint confirmFlags = TrayNative.MF_STRING | (s_confirmMode ? TrayNative.MF_CHECKED : 0);
            TrayNative.AppendMenuW(
                hMenu,
                confirmFlags,
                MenuIdToggleConfirm,
                $"Confirm Mode ({CommandRunner.DefaultConfirmSeconds}s auto-revert)");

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

            uint startMenuFlags = TrayNative.MF_STRING | (StartMenuManager.IsEnabled() ? TrayNative.MF_CHECKED : 0);
            TrayNative.AppendMenuW(hMenu, startMenuFlags, MenuIdToggleStartMenu, "Start Menu Shortcut");

            TrayNative.AppendMenuW(hMenu, TrayNative.MF_SEPARATOR, 0, null);

            TrayNative.AppendMenuW(hMenu, TrayNative.MF_STRING, MenuIdOpenConfig, "Open profiles.json");

            uint logFlags = TrayNative.MF_STRING | (File.Exists(DebugLogWriter.DefaultLastRunLogPath) ? 0 : TrayNative.MF_GRAYED | TrayNative.MF_DISABLED);
            TrayNative.AppendMenuW(hMenu, logFlags, MenuIdOpenLog, "Open last_run.log");

            TrayNative.AppendMenuW(hMenu, TrayNative.MF_STRING, MenuIdSaveDiag, "Save Debug Dump");

            uint debugFlags = TrayNative.MF_STRING | (s_debugLogMode ? TrayNative.MF_CHECKED : 0);
            TrayNative.AppendMenuW(hMenu, debugFlags, MenuIdToggleDebugLog, "Debug Log Mode");

            if (s_debugLogMode)
            {
                DebugLogWriter.AppendTraceLine(
                    s_debugLogPath,
                    $"Menu opened: profiles={profileNames.Count}, active='{activeProfile ?? "-"}'");
            }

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

            HandleMenuCommand(hWnd, cmd, profileNames, configPath, activeProfile);
        }
        finally
        {
            if (hMenu != IntPtr.Zero)
            {
                // Destroying the parent popup menu automatically destroys attached submenus.
                TrayNative.DestroyMenu(hMenu);
            }
            else
            {
                if (hEditMenu != IntPtr.Zero) TrayNative.DestroyMenu(hEditMenu);
                if (hUpdateMenu != IntPtr.Zero) TrayNative.DestroyMenu(hUpdateMenu);
                if (hDeleteMenu != IntPtr.Zero) TrayNative.DestroyMenu(hDeleteMenu);
                if (hShortcutMenu != IntPtr.Zero) TrayNative.DestroyMenu(hShortcutMenu);
            }

            s_menuOpen = false;
        }
    }

    private static IntPtr BuildProfileSubmenu(
        IntPtr parentMenu,
        string label,
        List<string> profileNames,
        int menuCount,
        uint baseId)
    {
        if (menuCount == 0)
        {
            TrayNative.AppendMenuW(parentMenu, TrayNative.MF_STRING | TrayNative.MF_GRAYED | TrayNative.MF_DISABLED, 0, label);
            return IntPtr.Zero;
        }

        IntPtr sub = TrayNative.CreatePopupMenu();
        if (sub == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        for (int i = 0; i < menuCount; i++)
        {
            TrayNative.AppendMenuW(sub, TrayNative.MF_STRING, baseId + (uint)i, EscapeMenuText(profileNames[i]));
        }

        TrayNative.AppendMenuW(parentMenu, TrayNative.MF_POPUP, (nuint)sub, label);
        return sub;
    }

    private static void HandleMenuCommand(IntPtr hWnd, uint cmd, List<string> profileNames, string configPath, string? activeProfile)
    {
        int maxProfileCount = Math.Min(profileNames.Count, MaxTrayProfiles);
        if (cmd >= MenuIdProfileBase && cmd < MenuIdProfileBase + (uint)maxProfileCount)
        {
            ApplyProfile(profileNames[(int)(cmd - MenuIdProfileBase)]);
            return;
        }

        if (cmd >= MenuIdUpdateBase && cmd < MenuIdUpdateBase + (uint)maxProfileCount)
        {
            UpdateExistingProfile(configPath, profileNames[(int)(cmd - MenuIdUpdateBase)]);
            return;
        }

        if (cmd >= MenuIdDeleteBase && cmd < MenuIdDeleteBase + (uint)maxProfileCount)
        {
            DeleteExistingProfile(configPath, profileNames[(int)(cmd - MenuIdDeleteBase)]);
            return;
        }

        if (cmd >= MenuIdShortcutBase && cmd < MenuIdShortcutBase + (uint)maxProfileCount)
        {
            CreateDesktopShortcutForProfile(profileNames[(int)(cmd - MenuIdShortcutBase)]);
            return;
        }

        if (cmd >= MenuIdEditBase && cmd < MenuIdEditBase + (uint)maxProfileCount)
        {
            string target = profileNames[(int)(cmd - MenuIdEditBase)];
            bool isActive = string.Equals(target, activeProfile, StringComparison.OrdinalIgnoreCase);
            EditProfile(hWnd, configPath, target, isActive);
            return;
        }

        switch (cmd)
        {
            case MenuIdSaveCurrent:
                SaveCurrentLayout(hWnd, configPath);
                break;

            case MenuIdEditCurrent:
                if (activeProfile is not null)
                {
                    EditProfile(hWnd, configPath, activeProfile, isActive: true);
                }
                break;

            case MenuIdToggleConfirm:
                s_confirmMode = !s_confirmMode;
                break;

            case MenuIdOpenConfig:
                OpenProfilesConfig(hWnd, configPath);
                break;

            case MenuIdOpenLog:
                if (File.Exists(DebugLogWriter.DefaultLastRunLogPath))
                {
                    OpenFileSafely(hWnd, DebugLogWriter.DefaultLastRunLogPath);
                }
                break;

            case MenuIdSaveDiag:
                SaveAndOpenDiagnosticDump(hWnd, configPath);
                break;

            case MenuIdToggleDebugLog:
                s_debugLogMode = !s_debugLogMode;
                if (s_debugLogMode)
                {
                    DebugLogWriter.AppendTraceLine(s_debugLogPath, $"Debug Log Mode enabled (v{CommandRunner.Version}).");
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

            case MenuIdToggleStartMenu:
                ToggleStartMenuShortcut();
                break;

            case MenuIdExit:
                TrayNative.DestroyWindow(hWnd);
                break;
        }
    }

    private static void SaveCurrentLayout(IntPtr hWnd, string configPath)
    {
        string? name = ProfileNameDialog.Show(
            hWnd,
            s_hIcon,
            "dispctl - Save Current Layout",
            "Enter a name for the current display layout:");
        if (string.IsNullOrWhiteSpace(name))
        {
            return;
        }

        try
        {
            var existing = ProfileStore.LoadIfExists(configPath);
            if (existing.Profiles.ContainsKey(name))
            {
                int confirm = CcdNative.MessageBoxW(
                    IntPtr.Zero,
                    $"Profile '{name}' already exists.\n\nOverwrite it with your current display layout?",
                    "dispctl-tray",
                    CcdNative.MB_YESNO | CcdNative.MB_ICONQUESTION | CcdNative.MB_DEFBUTTON2);
                if (confirm != CcdNative.IDYES)
                {
                    return;
                }
            }

            var displays = new Win32CcdBackend().QueryDisplays();
            var updated = ProfileStore.SaveSnapshot(configPath, name, displays);
            int count = updated.Profiles[name].Displays.Count;
            if (s_debugLogMode)
            {
                DebugLogWriter.AppendTraceLine(s_debugLogPath, $"Saved profile '{name}' ({count} active display(s)).");
            }
            ShowInfo($"Saved profile '{name}' ({count} active display(s)).");
        }
        catch (Exception ex)
        {
            ShowError($"Failed to save profile '{name}': {ex.Message}");
        }
    }

    private static void EditProfile(IntPtr hWnd, string configPath, string profileName, bool isActive)
    {
        try
        {
            var config = ProfileStore.Load(configPath);
            if (!config.Profiles.TryGetValue(profileName, out var profile))
            {
                ShowError($"Profile '{profileName}' was not found.");
                return;
            }

            var result = ProfileEditorDialog.Show(hWnd, s_hIcon, profileName, profile, isActive);
            if (result.Action == ProfileEditorAction.Cancel || result.Profile is null)
            {
                return;
            }

            ProfileStore.SaveProfile(configPath, profileName, result.Profile);
            if (s_debugLogMode)
            {
                DebugLogWriter.AppendTraceLine(s_debugLogPath, $"Edited profile '{profileName}' (action={result.Action}).");
            }

            if (result.Action == ProfileEditorAction.SaveAndApply)
            {
                ApplyProfile(profileName);
            }
            else
            {
                ShowInfo($"Saved changes to profile '{profileName}'.");
            }
        }
        catch (Exception ex)
        {
            ShowError($"Failed to edit profile '{profileName}': {ex.Message}");
        }
    }

    private static void UpdateExistingProfile(string configPath, string profileName)
    {
        try
        {
            var displays = new Win32CcdBackend().QueryDisplays();
            var updated = ProfileStore.SaveSnapshot(configPath, profileName, displays);
            int count = updated.Profiles[profileName].Displays.Count;
            if (s_debugLogMode)
            {
                DebugLogWriter.AppendTraceLine(s_debugLogPath, $"Updated profile '{profileName}' ({count} active display(s)).");
            }
            ShowInfo($"Updated profile '{profileName}' with your current layout ({count} active display(s)).");
        }
        catch (Exception ex)
        {
            ShowError($"Failed to update profile '{profileName}': {ex.Message}");
        }
    }

    private static void DeleteExistingProfile(string configPath, string profileName)
    {
        int confirm = CcdNative.MessageBoxW(
            IntPtr.Zero,
            $"Delete profile '{profileName}'?\n\nThis cannot be undone.",
            "dispctl-tray",
            CcdNative.MB_YESNO | CcdNative.MB_ICONWARNING | CcdNative.MB_DEFBUTTON2);
        if (confirm != CcdNative.IDYES)
        {
            return;
        }

        try
        {
            if (ProfileStore.DeleteProfile(configPath, profileName))
            {
                if (s_debugLogMode)
                {
                    DebugLogWriter.AppendTraceLine(s_debugLogPath, $"Deleted profile '{profileName}'.");
                }
            }
            else
            {
                ShowError($"Profile '{profileName}' was not found.");
            }
        }
        catch (Exception ex)
        {
            ShowError($"Failed to delete profile '{profileName}': {ex.Message}");
        }
    }

    private static void CreateDesktopShortcutForProfile(string profileName)
    {
        try
        {
            string iconSpec = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "imageres.dll") + ",109";
            string shortcutPath = ShortcutCreator.CreateProfileShortcut(
                profileName,
                explicitConfigPath: s_explicitConfigPath,
                iconSpec: iconSpec);
            if (s_debugLogMode)
            {
                DebugLogWriter.AppendTraceLine(s_debugLogPath, $"Created desktop shortcut '{shortcutPath}'.");
            }
            ShowInfo($"Created desktop shortcut:\n{shortcutPath}");
        }
        catch (Exception ex)
        {
            ShowError($"Failed to create desktop shortcut for '{profileName}': {ex.Message}");
        }
    }

    private static void ToggleStartMenuShortcut()
    {
        try
        {
            bool enable = !StartMenuManager.IsEnabled();
            StartMenuManager.SetEnabled(enable, s_explicitConfigPath);
            if (s_debugLogMode)
            {
                DebugLogWriter.AppendTraceLine(s_debugLogPath, $"Start Menu shortcut {(enable ? "created" : "removed")}.");
            }
        }
        catch (Exception ex)
        {
            ShowError($"Failed to update Start Menu shortcut: {ex.Message}");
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
        if (s_debugLogMode)
        {
            DebugLogWriter.AppendTraceLine(s_debugLogPath, $"Profile selected: '{profileName}' (confirm={s_confirmMode})");
        }

        var sw = Stopwatch.StartNew();
        try
        {
            var runner = new CommandRunner(new Win32CcdBackend(), new MessageBoxConfirmationPrompt());
            var result = runner.Execute(argArray, captureDebug: true);
            sw.Stop();
            DebugLogWriter.WriteLastRun(DebugLogWriter.DefaultLastRunLogPath, argArray, result, sw.ElapsedMilliseconds);
            if (s_debugLogMode)
            {
                DebugLogWriter.AppendSessionLog(s_debugLogPath, "dispctl-tray", argArray, result, sw.ElapsedMilliseconds, throwOnError: false);
            }

            if (result.ExitCode != 0 && result.ExitCode != CommandRunner.RevertedExitCode)
            {
                string body = string.IsNullOrWhiteSpace(result.Error)
                    ? $"dispctl exited with code {result.ExitCode}."
                    : result.Error;
                ShowError($"{body}\n\nLog: {DebugLogWriter.DefaultLastRunLogPath}");
            }
        }
        catch (Exception ex)
        {
            sw.Stop();
            var errorResult = new CommandResult { ExitCode = 1, Output = string.Empty, Error = ex.ToString() };
            DebugLogWriter.WriteLastRun(DebugLogWriter.DefaultLastRunLogPath, argArray, errorResult, sw.ElapsedMilliseconds);
            if (s_debugLogMode)
            {
                DebugLogWriter.AppendSessionLog(s_debugLogPath, "dispctl-tray", argArray, errorResult, sw.ElapsedMilliseconds, throwOnError: false);
            }
            ShowError($"{ex.Message}\n\nLog: {DebugLogWriter.DefaultLastRunLogPath}");
        }
    }

    private static void SaveAndOpenDiagnosticDump(IntPtr hWnd, string configPath)
    {
        try
        {
            var report = DiagnosticService.BuildReport(
                new Win32CcdBackend(),
                configPath,
                DebugLogWriter.DefaultLastRunLogPath);
            string timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string dumpPath = Path.Combine(DebugLogWriter.DefaultLogDirectory, $"dispctl-diag-{timestamp}.txt");
            DebugLogWriter.WriteAtomicText(dumpPath, DiagnosticService.FormatText(report) + Environment.NewLine);
            if (s_debugLogMode)
            {
                DebugLogWriter.AppendTraceLine(s_debugLogPath, $"Saved debug dump to '{dumpPath}'.");
            }
            OpenFileSafely(hWnd, dumpPath);
        }
        catch (Exception ex)
        {
            ShowError($"Failed to save debug dump: {ex.Message}");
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

            OpenFileSafely(hWnd, configPath);
        }
        catch (Exception ex)
        {
            ShowError($"Failed to open '{configPath}': {ex.Message}");
        }
    }

    internal static string EscapeMenuText(string text) =>
        text.Replace("&", "&&", StringComparison.Ordinal);

    internal static bool IsSafeDirectShellOpenExtension(string path)
    {
        string ext = Path.GetExtension(path);
        return string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".txt", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(ext, ".log", StringComparison.OrdinalIgnoreCase);
    }

    private static void OpenFileSafely(IntPtr hWnd, string path)
    {
        string fullPath = Path.GetFullPath(path);
        if (IsSafeDirectShellOpenExtension(fullPath))
        {
            TrayNative.ShellExecuteW(hWnd, "open", fullPath, null, null, TrayNative.SW_SHOWNORMAL);
        }
        else
        {
            TrayNative.ShellExecuteW(
                hWnd,
                "open",
                "notepad.exe",
                ShortcutCreator.QuoteWin32Argument(fullPath),
                null,
                TrayNative.SW_SHOWNORMAL);
        }
    }

    private static void SignalExistingInstanceToShowMenu(uint showMenuMsg)
    {
        if (showMenuMsg == 0)
        {
            return;
        }

        IntPtr existingHwnd = TrayNative.FindWindowW(WindowClassName, WindowTitle);
        if (existingHwnd == IntPtr.Zero)
        {
            return;
        }

        _ = TrayNative.GetWindowThreadProcessId(existingHwnd, out uint existingPid);
        if (existingPid != 0)
        {
            TrayNative.AllowSetForegroundWindow(existingPid);
        }

        TrayNative.PostMessageW(existingHwnd, showMenuMsg, 0, 0);
    }

    private static void EnsureTrayIconPromoted(IntPtr hWnd)
    {
        try
        {
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "dispctl-tray.exe");
            var result = NotifyIconPromoter.TryPromoteIfUnset(exePath, TrayIconId);
            if (result == NotifyIconPromoteResult.Promoted)
            {
                if (s_debugLogMode)
                {
                    DebugLogWriter.AppendTraceLine(s_debugLogPath, "Promoted tray icon visibility (IsPromoted=1).");
                }
                return;
            }

            if (result == NotifyIconPromoteResult.NotFound)
            {
                s_promoteRetriesRemaining = MaxPromoteRetries;
                TrayNative.SetTimer(hWnd, PromoteTimerId, PromoteRetryIntervalMs, IntPtr.Zero);
            }
        }
        catch (Exception ex)
        {
            if (s_debugLogMode)
            {
                DebugLogWriter.AppendTraceLine(s_debugLogPath, $"Tray icon promotion failed: {ex.Message}");
            }
        }
    }

    private static void HandlePromoteTimerTick(IntPtr hWnd)
    {
        try
        {
            string exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "dispctl-tray.exe");
            var result = NotifyIconPromoter.TryPromoteIfUnset(exePath, TrayIconId);
            s_promoteRetriesRemaining--;

            if (result == NotifyIconPromoteResult.Promoted && s_debugLogMode)
            {
                DebugLogWriter.AppendTraceLine(s_debugLogPath, "Promoted tray icon visibility on retry (IsPromoted=1).");
            }

            if (result != NotifyIconPromoteResult.NotFound || s_promoteRetriesRemaining <= 0)
            {
                TrayNative.KillTimer(hWnd, PromoteTimerId);
            }
        }
        catch (Exception ex)
        {
            TrayNative.KillTimer(hWnd, PromoteTimerId);
            if (s_debugLogMode)
            {
                DebugLogWriter.AppendTraceLine(s_debugLogPath, $"Tray icon promotion retry failed: {ex.Message}");
            }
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
        int len = Math.Min(tip.Length, 63);
        for (int i = 0; i < len; i++)
        {
            nid.szTip[i] = tip[i];
        }
        nid.szTip[len] = '\0';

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

    internal static bool TryParseArgs(
        string[] args,
        out string? configPath,
        out bool selfTest,
        out bool verbose,
        out string? logPath,
        out string? error)
    {
        configPath = null;
        selfTest = false;
        verbose = false;
        logPath = null;
        error = null;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (string.Equals(arg, "--self-test", StringComparison.OrdinalIgnoreCase))
            {
                selfTest = true;
                continue;
            }

            if (string.Equals(arg, "--verbose", StringComparison.OrdinalIgnoreCase))
            {
                verbose = true;
                continue;
            }

            if (string.Equals(arg, "--log", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    error = "Option '--log' requires a file path.";
                    return false;
                }

                string val = args[++i];
                if (!TryValidatePathArg(val, "log", out error))
                {
                    return false;
                }

                logPath = val;
                continue;
            }

            if (arg.StartsWith("--log=", StringComparison.OrdinalIgnoreCase))
            {
                string val = arg[6..];
                if (!TryValidatePathArg(val, "log", out error))
                {
                    return false;
                }

                logPath = val;
                continue;
            }

            if (string.Equals(arg, "--config", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    error = "Option '--config' requires a file path.";
                    return false;
                }

                string val = args[++i];
                if (!TryValidatePathArg(val, "config", out error))
                {
                    return false;
                }

                configPath = val;
                continue;
            }

            if (arg.StartsWith("--config=", StringComparison.OrdinalIgnoreCase))
            {
                string val = arg[9..];
                if (!TryValidatePathArg(val, "config", out error))
                {
                    return false;
                }

                configPath = val;
                continue;
            }

            error = $"Unknown option '{arg}'. Supported options: --config <path>, --verbose, --log <path>, --self-test";
            return false;
        }

        return true;
    }

    private static bool TryValidatePathArg(string value, string name, out string? error)
    {
        try
        {
            DebugLogWriter.ValidatePath(value, name);
            error = null;
            return true;
        }
        catch (ArgumentException)
        {
            error = $"Option '--{name}' must be a non-empty path without control characters.";
            return false;
        }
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

    private static void ShowInfo(string message) =>
        CcdNative.MessageBoxW(
            IntPtr.Zero,
            message,
            "dispctl-tray",
            CcdNative.MB_OK | CcdNative.MB_ICONINFORMATION);
}
