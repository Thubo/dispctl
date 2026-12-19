using System.Globalization;
using System.Text;
using DispCtl.Core.Backend;
using DispCtl.Core.Interop;
using DispCtl.Core.Services;

UTF8Encoding utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
string logDir = Path.Combine(
    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
    "dispctl");
string logPath = Path.Combine(logDir, "last_run.log");

try
{
    var runner = new CommandRunner(new Win32CcdBackend(), new MessageBoxConfirmationPrompt());
    var result = runner.Execute(args);

    WriteLog(logPath, utf8NoBom, args, result.ExitCode, result.Output, result.Error);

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
    WriteLog(logPath, utf8NoBom, args, 1, string.Empty, ex.ToString());
    ShowError(ex.Message, logPath);
    return 1;
}

static void ShowError(string message, string logPath) =>
    CcdNative.MessageBoxW(
        IntPtr.Zero,
        $"{message}\n\nLog: {logPath}",
        "dispctl",
        CcdNative.MB_OK | CcdNative.MB_ICONERROR);

static void WriteLog(string path, Encoding encoding, string[] args, int exitCode, string output, string error)
{
    try
    {
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
        string text =
            $"[{timestamp}] args={string.Join(' ', args)} exit={exitCode}{Environment.NewLine}" +
            (string.IsNullOrEmpty(output) ? string.Empty : $"{output}{Environment.NewLine}") +
            (string.IsNullOrEmpty(error) ? string.Empty : $"ERROR: {error}{Environment.NewLine}");

        File.WriteAllText(path, text, encoding);
    }
    catch
    {
        // Logging must never crash the shortcut launcher.
    }
}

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
