using System.Runtime.InteropServices;
using System.Windows.Forms;
using YoutubePIP.Models;

namespace YoutubePIP.Services;

internal sealed record ShortcutOptions(bool Enabled, int Next, int Previous)
{
    internal int PlayPause { get; init; }
    internal int SeekBackward { get; init; }
    internal int SeekForward { get; init; }

    internal static ShortcutOptions FromSettings(AppSettings settings, bool navigation) =>
        new(navigation, settings.ShortsNextShortcut, settings.ShortsPreviousShortcut)
        {
            PlayPause = settings.PlayPauseShortcut,
            SeekBackward = settings.SeekBackwardShortcut,
            SeekForward = settings.SeekForwardShortcut
        };
}

internal static class ShortcutKeys
{
    internal static Dictionary<string, string> ValidateSettings(AppSettings settings)
    {
        var errors = new Dictionary<string, string>();
        var bindings = new[]
        {
            (Name: nameof(settings.ShortsNextShortcut), Title: "다음 영상", Value: settings.ShortsNextShortcut, Enabled: settings.ShortcutsEnabled),
            (Name: nameof(settings.ShortsPreviousShortcut), Title: "이전 영상", Value: settings.ShortsPreviousShortcut, Enabled: settings.ShortcutsEnabled),
            (Name: nameof(settings.PlayPauseShortcut), Title: "재생 / 일시정지", Value: settings.PlayPauseShortcut, Enabled: true),
            (Name: nameof(settings.SeekBackwardShortcut), Title: "5초 뒤로", Value: settings.SeekBackwardShortcut, Enabled: true),
            (Name: nameof(settings.SeekForwardShortcut), Title: "5초 앞으로", Value: settings.SeekForwardShortcut, Enabled: true),
            (Name: nameof(settings.ClickThroughShortcut), Title: "클릭스루", Value: settings.ClickThroughShortcut, Enabled: true),
            (Name: nameof(settings.SourceControlShortcut), Title: "조작 모드", Value: settings.SourceControlShortcut, Enabled: true),
            (Name: nameof(settings.HideWindowShortcut), Title: "화면 숨기기", Value: settings.HideWindowShortcut, Enabled: true)
        };
        void Error(string property, string message) => errors[property] = errors.TryGetValue(property, out var old) ? old + "\n" + message : message;
        foreach (var binding in bindings)
        {
            string? invalid = Validate(new ShortcutOptions(false, binding.Value, 0));
            if (invalid is not null) Error(binding.Name, invalid);
        }
        for (int i = 0; i < bindings.Length; i++)
        for (int j = i + 1; j < bindings.Length; j++)
        {
            var a = bindings[i]; var b = bindings[j];
            if (!a.Enabled || !b.Enabled || a.Value == 0 || a.Value != b.Value) continue;
            Error(a.Name, $"{Format(a.Value)} · {b.Title}와 중복됩니다.");
            Error(b.Name, $"{Format(b.Value)} · {a.Title}와 중복됩니다.");
        }
        return errors;
    }
    internal static string Format(int value) => value == 0 ? "지정 안 함" : new KeysConverter().ConvertToString((Keys)value) ?? "지정 안 함";
    internal static string? Validate(ShortcutOptions options)
    {
        foreach (int value in new[] { options.Next, options.Previous, options.PlayPause, options.SeekBackward, options.SeekForward })
        {
            if (value == 0) continue;
            var keys = (Keys)value;
            var key = keys & Keys.KeyCode;
            if ((keys & ~(Keys.KeyCode | Keys.Control | Keys.Alt | Keys.Shift)) != 0 ||
                (keys & (Keys.Control | Keys.Alt)) == 0 ||
                key < Keys.Back || key > Keys.OemClear ||
                key is Keys.ShiftKey or Keys.ControlKey or Keys.Menu or Keys.LWin or Keys.RWin or Keys.F12 or
                    Keys.LShiftKey or Keys.RShiftKey or Keys.LControlKey or Keys.RControlKey or Keys.LMenu or Keys.RMenu ||
                keys == (Keys.Alt | Keys.F4) || keys == (Keys.Control | Keys.Alt | Keys.Delete))
                return "Ctrl 또는 Alt와 다른 키를 함께 눌러 주세요. Windows 키와 F12는 사용할 수 없습니다.";
        }
        var active = new[] { options.Enabled ? options.Next : 0, options.Enabled ? options.Previous : 0,
            options.PlayPause, options.SeekBackward, options.SeekForward };
        if (active.Where(v => v != 0).GroupBy(v => v).Any(g => g.Count() > 1))
            return "기능마다 서로 다른 단축키를 지정해 주세요.";
        return null;
    }
}

// Register only explicit shortcuts, with no keyboard hook or simulated input.
internal sealed class GlobalShortcuts : IDisposable
{
    internal const int Message = 0x0312;
    internal const int NextId = 0x5941, PreviousId = 0x5942;
    internal const int VisibilityId = 0x5943, ClickThroughId = 0x5944;
    internal const int SourceControlId = 0x5946;
    internal const int PlayPauseId = 0x5947, SeekBackwardId = 0x5948, SeekForwardId = 0x5949;
    private readonly IntPtr _window;
    private readonly Dictionary<int, int> _registered = new();
    internal GlobalShortcuts(IntPtr window) => _window = window;

    internal bool TryApply(ShortcutOptions options, out string error)
    {
        error = ShortcutKeys.Validate(options) ?? "";
        if (error.Length > 0) return false;
        var previous = _registered.ToArray();
        Clear();
        foreach (var (id, value) in new[] {
            (NextId, options.Enabled ? options.Next : 0), (PreviousId, options.Enabled ? options.Previous : 0),
            (PlayPauseId, options.PlayPause), (SeekBackwardId, options.SeekBackward), (SeekForwardId, options.SeekForward) })
        {
            if (value == 0) continue;
            if (Register(id, value)) continue;
            int code = Marshal.GetLastWin32Error();
            Clear();
            foreach (var old in previous) Register(old.Key, old.Value);
            error = code == 1409 ? $"{ShortcutKeys.Format(value)} 조합은 이미 사용 중입니다. 다른 키를 지정해 주세요." : $"단축키를 등록하지 못했습니다. ({code})";
            return false;
        }
        return true;
    }
    private bool Register(int id, int value)
    {
        uint modifiers = Modifiers(value) | 0x4000; // MOD_NOREPEAT
        if (!RegisterHotKey(_window, id, modifiers, (uint)(value & (int)Keys.KeyCode))) return false;
        _registered[id] = value;
        return true;
    }
    internal bool TryApplyVisibility(int value, out string error) => TryApplySingle(VisibilityId, value, out error);
    internal bool TryApplyClickThrough(int value, out string error) => TryApplySingle(ClickThroughId, value, out error);
    internal bool TryApplySourceControl(int value, out string error) => TryApplySingle(SourceControlId, value, out error);

    private bool TryApplySingle(int id, int value, out string error)
    {
        error = ShortcutKeys.Validate(new ShortcutOptions(false, value, 0)) ?? "";
        if (error.Length > 0) return false;
        var previous = _registered.ToArray();
        Clear();
        if (value == 0 || Register(id, value)) return true;
        int code = Marshal.GetLastWin32Error();
        foreach (var old in previous) Register(old.Key, old.Value);
        error = code == 1409 ? $"{ShortcutKeys.Format(value)} 조합은 이미 사용 중입니다. 다른 키를 지정해 주세요." : $"{ShortcutKeys.Format(value)} 단축키를 등록하지 못했습니다. ({code})";
        return false;
    }
    private static uint Modifiers(int value) =>
        ((value & (int)Keys.Alt) != 0 ? 1u : 0) | ((value & (int)Keys.Control) != 0 ? 2u : 0) | ((value & (int)Keys.Shift) != 0 ? 4u : 0);
    internal bool TryGetDirection(int id, IntPtr data, out int delta)
    {
        delta = 0;
        if (id != NextId && id != PreviousId || !Matches(id, data)) return false;
        delta = id == NextId ? -120 : 120;
        return true;
    }
    internal bool Matches(int id, IntPtr data)
    {
        if (!_registered.TryGetValue(id, out int value)) return false;
        long packed = data.ToInt64();
        return ((packed >> 16) & 0xffff) == (value & (int)Keys.KeyCode) && (packed & 0x000f) == Modifiers(value);
    }
    internal void Clear()
    {
        foreach (int id in _registered.Keys) UnregisterHotKey(_window, id);
        _registered.Clear();
    }
    public void Dispose() => Clear();
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
