using System.Diagnostics;
using System.Globalization;
using DispCtl.Core.Interop;

namespace DispCtl.Core.Services;

/// <summary>
/// Prompts the user to confirm newly applied display settings before auto-reverting.
/// </summary>
public interface IConfirmationPrompt
{
    bool Confirm(int timeoutSeconds, string description);
}

/// <summary>
/// Console-based confirmation prompt supporting both interactive key presses and redirected stdin.
/// </summary>
public sealed class ConsoleConfirmationPrompt : IConfirmationPrompt
{
    public bool Confirm(int timeoutSeconds, string description)
    {
        Console.WriteLine($"Keep these display settings? ({description})");
        Console.Write(string.Create(
            CultureInfo.InvariantCulture,
            $"Press [Y] to keep, [N] to revert now (auto-reverting in {timeoutSeconds}s): "));

        var timeout = TimeSpan.FromSeconds(timeoutSeconds);
        var sw = Stopwatch.StartNew();

        if (!Console.IsInputRedirected)
        {
            while (sw.Elapsed < timeout)
            {
                if (Console.KeyAvailable)
                {
                    var key = Console.ReadKey(intercept: true).Key;
                    if (key is ConsoleKey.Y or ConsoleKey.Enter)
                    {
                        Console.WriteLine("kept");
                        return true;
                    }

                    if (key is ConsoleKey.N or ConsoleKey.Escape)
                    {
                        Console.WriteLine("reverted");
                        return false;
                    }
                }

                Thread.Sleep(50);
            }

            Console.WriteLine("timed out");
            return false;
        }

        try
        {
            var readTask = Task.Run(() => Console.ReadLine());
            if (!readTask.Wait(timeout))
            {
                Console.WriteLine("timed out");
                return false;
            }

            string? line = readTask.Result?.Trim();
            bool keep = string.Equals(line, "y", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(line, "yes", StringComparison.OrdinalIgnoreCase);
            Console.WriteLine(keep ? "kept" : "reverted");
            return keep;
        }
        catch
        {
            Console.WriteLine("timed out");
            return false;
        }
    }
}

/// <summary>
/// Native timed topmost Windows message box prompt shared by dispctlw.exe and dispctl-tray.exe.
/// </summary>
public sealed class MessageBoxConfirmationPrompt : IConfirmationPrompt
{
    public bool Confirm(int timeoutSeconds, string description)
    {
        uint flags =
            CcdNative.MB_YESNO |
            CcdNative.MB_ICONQUESTION |
            CcdNative.MB_DEFBUTTON2 |
            CcdNative.MB_SETFOREGROUND |
            CcdNative.MB_TOPMOST;

        string message = string.Create(
            CultureInfo.InvariantCulture,
            $"Keep these display settings?\n\n{description}\n\nReverting automatically in {timeoutSeconds} seconds.");

        int response = CcdNative.MessageBoxTimeoutW(
            IntPtr.Zero,
            message,
            "dispctl - Confirm Display Settings",
            flags,
            0,
            checked((uint)timeoutSeconds * 1000u));

        return response == CcdNative.IDYES;
    }
}
