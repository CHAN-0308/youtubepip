using System.IO;
using System.Text;
using System.Windows.Forms;

namespace YoutubePIP.Services;

public static class CrashLogger
{
    private static readonly object Sync = new();
    public static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "YoutubePIP", "error.log");

    public static void Record(Exception ex, string where)
    {
        try
        {
            lock (Sync)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                DiagnosticLog.RotateIfNeeded(LogPath, 1024 * 1024);
                File.AppendAllText(LogPath,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}",
                    Encoding.UTF8);
            }
        }
        catch { /* Never crash while logging an error. */ }
    }

    public static void Report(Exception ex, string where)
    {
        Record(ex, where);
        try
        {
            MessageBox.Show($"YoutubePIP에서 오류가 발생했습니다.\n\n{ex.Message}\n\n오류 기록: {LogPath}",
                "YoutubePIP 오류", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        catch { }
    }
}
