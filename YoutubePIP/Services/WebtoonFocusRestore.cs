using System.Runtime.InteropServices;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

// Watch briefly for the asynchronous browser click, then bring the original window forward once.
internal sealed class WebtoonFocusRestore : IDisposable
{
    private int _generation;
    private bool _disposed;
    private readonly Func<IntPtr> _foreground;
    private readonly Func<IntPtr, bool> _valid;
    private readonly Func<IntPtr, bool> _activate;
    private readonly Func<int, Task> _wait;

    internal WebtoonFocusRestore(Func<IntPtr>? foreground = null, Func<IntPtr, bool>? valid = null,
        Func<IntPtr, bool>? activate = null, Func<int, Task>? wait = null)
    {
        _foreground = foreground ?? NativeMethods.GetForegroundWindow;
        _valid = valid ?? (window => NativeMethods.IsWindow(window));
        _activate = activate ?? ShowOriginalWindow;
        _wait = wait ?? (milliseconds => Task.Delay(milliseconds));
    }

    internal async Task RestoreAsync(IntPtr original, IntPtr pip, IntPtr browser, Func<bool> stillCurrent)
    {
        int generation = ++_generation;
        ShortsWheelTrace.Write($"WEBTOON_RESTORE armed original=0x{original.ToInt64():X} pip=0x{pip.ToInt64():X} browser=0x{browser.ToInt64():X}");
        // Posted browser clicks may activate later than the first 10..30ms tick.
        // Observe a bounded window; never keep fighting subsequent user navigation.
        for (int observation = 0; observation < 12; observation++)
        {
            int delay = Random.Shared.Next(10, 31);
            await _wait(delay);
            if (_disposed || generation != _generation || !stillCurrent() || original == IntPtr.Zero || !_valid(original))
            {
                ShortsWheelTrace.Write("WEBTOON_RESTORE cancelled=stale_or_invalid");
                return;
            }
            var current = _foreground();
            if (current == original) continue;
            // GetForegroundWindow can be zero during activation. That is not evidence
            // that the original window still has focus; explicitly show the saved window.
            if (current != IntPtr.Zero && current != pip && current != browser)
            {
                ShortsWheelTrace.Write($"WEBTOON_RESTORE skipped=unrelated_foreground hwnd=0x{current.ToInt64():X}");
                return;
            }
            bool requested = _activate(original);
            await _wait(30); // allow the original window's thread to process activation
            var observed = _foreground();
            ShortsWheelTrace.Write($"WEBTOON_RESTORE popup delayMs={delay} original=0x{original.ToInt64():X} before=0x{current.ToInt64():X} requested={requested} observed=0x{observed.ToInt64():X} restored={observed == original}");
            return; // one popup attempt, no synthetic keys or repeated foreground forcing
        }
        ShortsWheelTrace.Write("WEBTOON_RESTORE complete=no_focus_change_observed");
    }

    private static bool ShowOriginalWindow(IntPtr window)
    {
        if (!NativeMethods.IsWindow(window)) return false;
        // Restore only minimized windows; preserve maximized/fullscreen placement otherwise.
        if (NativeMethods.IsIconic(window)) ShowWindowAsync(window, 9); // SW_RESTORE
        else if (!IsWindowVisible(window)) ShowWindowAsync(window, 5); // SW_SHOW
        bool raised = BringWindowToTop(window);
        bool activated = NativeMethods.SetForegroundWindow(window);
        ShortsWheelTrace.Write($"WEBTOON_RESTORE popup_request raised={raised} activated={activated}");
        return activated;
    }

    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);

    public void Dispose() { _disposed = true; _generation++; }
}
