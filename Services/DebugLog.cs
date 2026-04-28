using System;
using System.IO;

namespace Clicky.Services;

internal static class DebugLog
{
    private static readonly string LogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Clicky", "debug.log");

    private static readonly object Lock = new();

    static DebugLog()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
    }

    public static void Write(string tag, string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{tag}] {message}";
        System.Diagnostics.Debug.WriteLine(line);

        lock (Lock)
        {
            try
            {
                File.AppendAllText(LogPath, line + Environment.NewLine);
            }
            catch
            {
            }
        }
    }
}
