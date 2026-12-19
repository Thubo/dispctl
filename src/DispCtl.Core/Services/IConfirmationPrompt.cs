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
        Console.Write($"Press [Y] to keep, [N] to revert now (auto-reverting in {timeoutSeconds}s): ");

        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);

        if (!Console.IsInputRedirected)
        {
            while (DateTime.UtcNow < deadline)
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

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds));
        try
        {
            var readTask = Task.Run(() => Console.ReadLine(), cts.Token);
            if (!readTask.Wait(TimeSpan.FromSeconds(timeoutSeconds)))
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
