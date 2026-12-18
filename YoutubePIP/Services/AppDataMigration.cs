using System.IO;

namespace YoutubePIP.Services;

internal static class AppDataMigration
{
    private const string FileName = "settings.json";
    private static string Parent => Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    internal static string FilePath => Path.Combine(Parent, "YoutubePIP", FileName);

    internal static string ReadableSettings() =>
        ReadableSettings(Path.Combine(Parent, "YTHelp"), Path.Combine(Parent, "YoutubePIP"));

    internal static string ReadableSettings(string previous, string current)
    {
        string target = Path.Combine(current, FileName);
        string source = Path.Combine(previous, FileName);
        if (File.Exists(target) || File.Exists(target + ".bak") || !File.Exists(source)) return target;
        try
        {
            if ((File.GetAttributes(previous) & FileAttributes.ReparsePoint) != 0 ||
                (File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) return target;
            Directory.CreateDirectory(current);
            File.Copy(source, target, overwrite: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CrashLogger.Record(ex, "이전 설정 복사");
            if (!File.Exists(target)) return source;
        }
        return target;
    }
}
