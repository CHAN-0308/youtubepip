using System.IO;
using System.Reflection;
using System.Text.Json;
using YoutubePIP.Models;

namespace YoutubePIP.Services;

internal static class SettingsTransfer
{
    // A portable backup contains preferences, never the browser title or live crop.
    private static readonly string[] Portable =
    {
        nameof(AppSettings.PipX), nameof(AppSettings.PipY), nameof(AppSettings.PipWidth), nameof(AppSettings.PipHeight),
        nameof(AppSettings.AlwaysOnTop), nameof(AppSettings.KeepAspectRatio), nameof(AppSettings.PositionLocked),
        nameof(AppSettings.ClickThrough), nameof(AppSettings.OpacityPercent), nameof(AppSettings.ClockUse12Hour),
        nameof(AppSettings.AutoReconnect), nameof(AppSettings.ClickThroughShortcut), nameof(AppSettings.HideWindowShortcut),
        nameof(AppSettings.SourceControlShortcut), nameof(AppSettings.ScrollSensitivity),
        nameof(AppSettings.RestorePipSize), nameof(AppSettings.RestoreLastCrop), nameof(AppSettings.RestoreSourceControl),
        nameof(AppSettings.KeepDiscordVideoActive), nameof(AppSettings.PauseOnHide),
        nameof(AppSettings.PlayPauseShortcut), nameof(AppSettings.SeekBackwardShortcut), nameof(AppSettings.SeekForwardShortcut),
        nameof(AppSettings.ShortcutsEnabled), nameof(AppSettings.VideoShortcutsInNormalMode),
        nameof(AppSettings.ShortsNextShortcut), nameof(AppSettings.ShortsPreviousShortcut)
    };
    private static readonly Dictionary<string, PropertyInfo> Fields =
        Portable.ToDictionary(name => name, name => typeof(AppSettings).GetProperty(name)!);

    internal static void Export(string path, AppSettings settings, string livePath)
    {
        string target = Path.GetFullPath(path);
        string folder = Path.GetDirectoryName(Path.GetFullPath(livePath))!;
        if (!target.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
            target.Equals(Path.GetFullPath(livePath), StringComparison.OrdinalIgnoreCase) ||
            target.Equals(Path.Combine(folder, "YT-settings.json"), StringComparison.OrdinalIgnoreCase) ||
            target.Equals(Path.Combine(folder, "timers.json"), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("현재 설정 파일과 다른 .json 파일을 선택하세요.");
        var data = Fields.ToDictionary(pair => pair.Key, pair => pair.Value.GetValue(settings));
        string temp = target + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, target, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static Dictionary<string, object> Import(string path, AppSettings current)
    {
        using var file = File.OpenRead(path);
        if (file.Length > 1024 * 1024) throw new InvalidDataException("설정 파일은 1MB 이하여야 합니다.");
        using var json = JsonDocument.Parse(file, new JsonDocumentOptions { MaxDepth = 16 });
        if (json.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("설정 파일 형식을 확인하세요.");
        var changes = new Dictionary<string, object>();
        var check = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(current))!;
        foreach (var entry in json.RootElement.EnumerateObject())
        {
            if (!Fields.TryGetValue(entry.Name, out var field)) continue;
            object value;
            if (field.PropertyType == typeof(bool) && entry.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                value = entry.Value.GetBoolean();
            else if (field.PropertyType == typeof(int) && entry.Value.ValueKind == JsonValueKind.Number && entry.Value.TryGetInt32(out int number))
                value = number;
            else throw new InvalidDataException($"설정값 형식 오류 · {entry.Name}");
            if (entry.Name == nameof(AppSettings.ScrollSensitivity) && (int)value is < 50 or > 200)
                throw new InvalidDataException("스크롤 감도는 50~200% 범위에서 설정하세요.");
            if (!changes.TryAdd(entry.Name, value)) throw new InvalidDataException($"중복 설정 · {entry.Name}");
            field.SetValue(check, value);
        }
        if (changes.Count == 0) throw new InvalidDataException("가져올 YoutubePIP 설정이 없습니다.");
        if (check.OpacityPercent is < 10 or > 100 || check.PipWidth is < 300 or > 32768 ||
            check.PipHeight is < 190 or > 32768 || Math.Abs((long)check.PipX) > 131072 || Math.Abs((long)check.PipY) > 131072)
            throw new InvalidDataException("불투명도 또는 창 위치와 크기가 허용 범위를 벗어났습니다.");
        if (ShortcutKeys.ValidateSettings(check).Values.FirstOrDefault() is string error)
            throw new InvalidDataException(error);
        return changes;
    }
}
