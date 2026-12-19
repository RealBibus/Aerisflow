using System;
using System.IO;
using System.Text;

namespace Aerisflow.Logging;

/// <summary>Small shared logger used by the installer, launcher, and application.</summary>
public static class AppLog
{
    private static readonly object Sync = new();

    public static string LogFile => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Aerisflow", "logs", "Aerisflow.log");

    public static void Info(string message) => Write("INFO", message, null);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        try
        {
            var builder = new StringBuilder();
            builder.Append('[').Append(DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append("Z] ")
                .Append('[').Append(level).Append("] ").Append(message).AppendLine();
            if (exception != null) builder.AppendLine(exception.ToString());

            lock (Sync)
            {
                string? directory = Path.GetDirectoryName(LogFile);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.AppendAllText(LogFile, builder.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never prevent the application or installer from starting.
        }
    }
}
