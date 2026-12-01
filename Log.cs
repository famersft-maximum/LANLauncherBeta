using System.IO;
using System.Text;

namespace LANLauncher;

/// <summary>
/// Простой журнал ошибок: %LocalAppData%\LANLauncher\launcher.log.
/// Если что-то сломалось (например, не открылся Big Picture) — причина будет здесь.
/// </summary>
internal static class Log
{
    private static readonly object Gate = new();

    public static string FilePath => Path.Combine(LauncherSettings.DataDir, "launcher.log");

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(LauncherSettings.DataDir);

                // Журнал не должен расти бесконечно
                var info = new FileInfo(FilePath);
                if (info.Exists && info.Length > 512 * 1024) File.Delete(FilePath);

                File.AppendAllText(FilePath, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}", Encoding.UTF8);
            }
        }
        catch
        {
            // журнал не должен ронять программу
        }
    }

    public static void Error(string context, Exception ex) => Write($"{context}: {ex}");
}
