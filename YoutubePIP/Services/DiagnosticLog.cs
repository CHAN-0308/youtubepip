using System.Collections.Concurrent;
using System.IO;

namespace YoutubePIP.Services;

// Detailed input traces are opt-in. Never block the window or mouse hook on disk I/O.
internal sealed class DiagnosticLog
{
    internal static readonly bool Enabled = Environment.GetEnvironmentVariable("YOUTUBEPIP_DIAGNOSTICS") == "1";
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "YoutubePIP", "Logs");
    internal static readonly DiagnosticLog Wheel = new(Path.Combine(Folder, "shorts-wheel-trace.log"));
    internal static readonly DiagnosticLog Context = new(Path.Combine(Folder, "right-click-trace.log"));
    private readonly ConcurrentQueue<string> _lines = new();
    private readonly string _path;
    private int _scheduled;

    internal DiagnosticLog(string path) => _path = path;

    internal void Write(string message)
    {
        if (_lines.Count >= 128) return;
        _lines.Enqueue($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} | {message}");
        Schedule();
    }

    private void Schedule()
    {
        if (Interlocked.CompareExchange(ref _scheduled, 1, 0) == 0) _ = Task.Run(Flush);
    }

    internal static void RotateIfNeeded(string path, long threshold)
    {
        if (File.Exists(path) && new FileInfo(path).Length >= threshold)
            File.Move(path, path + ".old", true);
    }

    private void Flush()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            RotateIfNeeded(_path, 256 * 1024);
            using var writer = File.AppendText(_path);
            for (int i = 0; i < 128 && _lines.TryDequeue(out var line); i++) writer.WriteLine(line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _lines.Clear(); }
        finally
        {
            Interlocked.Exchange(ref _scheduled, 0);
            if (!_lines.IsEmpty) Schedule();
        }
    }
}
