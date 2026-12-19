using System.Diagnostics;
using DispCtl.Core.Backend;
using DispCtl.Core.Interop;
using DispCtl.Core.Models;
using DispCtl.Core.Services;

string logPath = DebugLogWriter.DefaultLastRunLogPath;
var sw = Stopwatch.StartNew();

try
{
    var runner = new CommandRunner(new Win32CcdBackend(), new MessageBoxConfirmationPrompt());
    var result = runner.Execute(args, captureDebug: true);
    sw.Stop();

    DebugLogWriter.WriteLastRun(logPath, args, result, sw.ElapsedMilliseconds);

    if (result.ExitCode != 0 && result.ExitCode != CommandRunner.RevertedExitCode)
    {
        string body = string.IsNullOrWhiteSpace(result.Error)
            ? $"dispctl exited with code {result.ExitCode}."
            : result.Error;
        ShowError(body, logPath);
    }

    return result.ExitCode;
}
catch (Exception ex)
{
    sw.Stop();
    var errorResult = new CommandResult { ExitCode = 1, Output = string.Empty, Error = ex.ToString() };
    DebugLogWriter.WriteLastRun(logPath, args, errorResult, sw.ElapsedMilliseconds);
    ShowError(ex.Message, logPath);
    return 1;
}

static void ShowError(string message, string logPath) =>
    CcdNative.MessageBoxW(
        IntPtr.Zero,
        $"{message}\n\nLog: {logPath}",
        "dispctl",
        CcdNative.MB_OK | CcdNative.MB_ICONERROR);

file sealed class MessageBoxConfirmationPrompt : IConfirmationPrompt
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
