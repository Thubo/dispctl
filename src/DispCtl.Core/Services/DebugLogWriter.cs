using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using DispCtl.Core.Models;

namespace DispCtl.Core.Services;

/// <summary>
/// Shared UTF-8 no-BOM logging and atomic diagnostic-file writer for dispctl executables.
/// </summary>
public static class DebugLogWriter
{
    private static readonly char[] ForbiddenControlChars = ['\0', '\r', '\n'];
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string DefaultLogDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "dispctl");

    public static string DefaultLastRunLogPath => Path.Combine(DefaultLogDirectory, "last_run.log");

    public static string DefaultPersistentDebugLogPath => Path.Combine(DefaultLogDirectory, "debug.log");

    public static void ValidateNoControlChars(string value, string paramName)
    {
        ArgumentNullException.ThrowIfNull(value, paramName);
        if (value.IndexOfAny(ForbiddenControlChars) >= 0)
        {
            throw new ArgumentException($"Value for '{paramName}' cannot contain control characters (CR, LF, or NUL).", paramName);
        }
    }

    public static void ValidatePath(string path, string paramName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path, paramName);
        ValidateNoControlChars(path, paramName);
    }

    /// <summary>
    /// Overwrites last_run.log with the latest execution summary (best-effort; never throws).
    /// </summary>
    public static void WriteLastRun(string path, string[] args, CommandResult result, long elapsedMs)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(result);

        try
        {
            EnsureParentDirectory(path);

            string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            var sb = new StringBuilder();
            sb.AppendLine(
                CultureInfo.InvariantCulture,
                $"[{timestamp}] dispctl {CommandRunner.Version} args={string.Join(' ', args)} exit={result.ExitCode} elapsed={elapsedMs}ms");

            if (!string.IsNullOrEmpty(result.DebugLog))
            {
                sb.AppendLine("DEBUG:");
                sb.AppendLine(result.DebugLog.TrimEnd());
            }

            if (!string.IsNullOrEmpty(result.Output))
            {
                sb.AppendLine(result.Output.TrimEnd());
            }

            if (!string.IsNullOrEmpty(result.Error))
            {
                sb.Append("ERROR: ");
                sb.AppendLine(result.Error.TrimEnd());
            }

            File.WriteAllText(path, sb.ToString(), Utf8NoBom);
        }
        catch
        {
            // Logging must never crash shortcut launchers or the tray app.
        }
    }

    /// <summary>
    /// Appends a delimited session log block with timestamp, version, OS, args, exit code, elapsed time,
    /// debug trace, output, and error details.
    /// </summary>
    public static void AppendSessionLog(
        string path,
        string source,
        string[] args,
        CommandResult result,
        long elapsedMs,
        bool throwOnError = true)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(result);

        try
        {
            ValidatePath(path, nameof(path));
            string fullPath = Path.GetFullPath(path);
            EnsureParentDirectory(fullPath);

            string timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            var sb = new StringBuilder();
            sb.AppendLine(
                CultureInfo.InvariantCulture,
                $"--- [{timestamp}] source={source} v{CommandRunner.Version} os=\"{RuntimeInformation.OSDescription}\" args={string.Join(' ', args)} exit={result.ExitCode} elapsed={elapsedMs}ms ---");

            if (!string.IsNullOrEmpty(result.DebugLog))
            {
                sb.AppendLine("DEBUG:");
                sb.AppendLine(result.DebugLog.TrimEnd());
            }

            if (!string.IsNullOrEmpty(result.Output))
            {
                sb.AppendLine("OUTPUT:");
                sb.AppendLine(result.Output.TrimEnd());
            }

            if (!string.IsNullOrEmpty(result.Error))
            {
                sb.AppendLine("ERROR:");
                sb.AppendLine(result.Error.TrimEnd());
            }

            sb.AppendLine();
            File.AppendAllText(fullPath, sb.ToString(), Utf8NoBom);
        }
        catch when (!throwOnError)
        {
            // Background tray logging must remain best-effort.
        }
    }

    /// <summary>
    /// Appends a single timestamped trace line (best-effort; never throws).
    /// </summary>
    public static void AppendTraceLine(string path, string message)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || path.IndexOfAny(ForbiddenControlChars) >= 0)
            {
                return;
            }

            string fullPath = Path.GetFullPath(path);
            EnsureParentDirectory(fullPath);
            string timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            File.AppendAllText(fullPath, $"[{timestamp}] {message}{Environment.NewLine}", Utf8NoBom);
        }
        catch
        {
            // Best-effort tracing only.
        }
    }

    /// <summary>
    /// Reads up to the last <paramref name="maxLines"/> lines from the final <paramref name="maxBytes"/> bytes of a file.
    /// Returns null if the file does not exist or cannot be read.
    /// </summary>
    public static string? ReadTail(string path, int maxLines = 60, int maxBytes = 8192)
    {
        if (string.IsNullOrWhiteSpace(path) || maxLines <= 0 || maxBytes <= 0)
        {
            return null;
        }

        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            long length = stream.Length;
            if (length == 0)
            {
                return string.Empty;
            }

            int bytesToRead = (int)Math.Min(length, maxBytes);
            long startOffset = length - bytesToRead;
            stream.Seek(startOffset, SeekOrigin.Begin);

            byte[] buffer = new byte[bytesToRead];
            int totalRead = 0;
            while (totalRead < bytesToRead)
            {
                int read = stream.Read(buffer, totalRead, bytesToRead - totalRead);
                if (read == 0)
                {
                    break;
                }
                totalRead += read;
            }

            string text = Utf8NoBom.GetString(buffer, 0, totalRead);
            if (startOffset > 0)
            {
                int firstNewline = text.IndexOf('\n');
                if (firstNewline >= 0 && firstNewline + 1 < text.Length)
                {
                    text = text[(firstNewline + 1)..];
                }
            }

            string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal)
                .Replace('\r', '\n')
                .Split('\n');

            int end = lines.Length;
            while (end > 0 && lines[end - 1].Length == 0)
            {
                end--;
            }

            int start = Math.Max(0, end - maxLines);
            return string.Join(Environment.NewLine, lines[start..end]);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Writes text to disk atomically using a temporary file and overwrite move.
    /// </summary>
    public static void WriteAtomicText(string path, string content)
    {
        ValidatePath(path, nameof(path));
        ArgumentNullException.ThrowIfNull(content);

        string fullPath = Path.GetFullPath(path);
        EnsureParentDirectory(fullPath);

        string tempPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(tempPath, content, Utf8NoBom);
            File.Move(tempPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort cleanup of temp file.
                }
            }
        }
    }

    private static void EnsureParentDirectory(string path)
    {
        string? dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }
    }
}
