using System.IO;
using System.Text;
using System.Text.Json;
using YoutubePIP.Models;

namespace YoutubePIP.Services;

// Each application or test owns its path and its last known good snapshot.
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Format = new() { WriteIndented = true };
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "YoutubePIP", "settings.json");
    public string FilePath { get; }
    private string BackupPath => FilePath + ".bak";
    private string? _original;
    private string? _lastSaved;
    private bool _canSave;
    internal bool PreserveDisconnectedView { get; set; }
    public string? LoadNotice { get; private set; }

    public SettingsStore(string filePath) => FilePath = Path.GetFullPath(filePath);

    public AppSettings Load()
    {
        _canSave = false;
        LoadNotice = null;
        try
        {
            _original = ReadIfPresent(FilePath);
            var settings = Parse(_original);
            string? backup = settings == null ? ReadIfPresent(BackupPath) : null;
            if (backup != null && Parse(backup) is { } recovered)
            {
                settings = recovered;
                // Do not rotate corrupt data over the good backup.
                string? damaged = _original == null ? null : FilePath + $".corrupt-{Guid.NewGuid():N}";
                try
                {
                    WriteAtomic(backup, damaged);
                    _original = backup;
                    LoadNotice = "백업에서 설정을 복구했습니다.";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    LoadNotice = "백업으로 실행 중입니다. 설정 파일을 확인하고 다시 시작하세요.";
                    return settings;
                }
            }
            else if (settings == null && (_original != null || backup != null))
            {
                LoadNotice = "설정 파일 손상으로 저장을 중지했습니다. 파일을 복구하고 다시 시작하세요.";
                return new AppSettings();
            }
            settings ??= new AppSettings();

            _lastSaved = JsonSerializer.Serialize(settings, Format);
            _canSave = true;
            return settings;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LoadNotice = "설정을 읽지 못해 저장을 중지했습니다. 파일을 확인하고 다시 시작하세요.";
            return new AppSettings();
        }
    }

    private static string? ReadIfPresent(string path)
    {
        try { return File.ReadAllText(path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
    }

    private static AppSettings? Parse(string? json)
    {
        if (json == null) return null;
        try { return JsonSerializer.Deserialize<AppSettings>(json); }
        catch (JsonException) { return null; }
    }

    public void Save(AppSettings settings)
    {
        if (!_canSave) throw new IOException(LoadNotice ?? "설정을 먼저 불러오세요.");
        if (PreserveDisconnectedView && settings.AutoReconnect &&
            !string.IsNullOrWhiteSpace(settings.LastSourceProcess) && !string.IsNullOrWhiteSpace(settings.LastSourceTitle) &&
            Parse(_lastSaved) is { } previous && previous.LastSourceProcess == settings.LastSourceProcess &&
            previous.LastSourceTitle == settings.LastSourceTitle)
            settings = settings.WithSavedView(previous);
        string json = JsonSerializer.Serialize(settings, Format);
        if (_original != null && json == _lastSaved) return;
        WriteAtomic(json, BackupPath);
        _original = _lastSaved = json;
    }

    private void WriteAtomic(string contents, string? backup)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temp = FilePath + $".{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(contents));
                stream.Flush(flushToDisk: true);
            }
            if (ReadIfPresent(FilePath) != _original)
                throw new IOException("다른 창에서 설정이 변경됐습니다. 다시 시작해 주세요.");
            if (_original != null) File.Replace(temp, FilePath, backup);
            else File.Move(temp, FilePath);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
