using System.Runtime.InteropServices;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

// Watch briefly for the asynchronous browser click, then bring the original window forward once.
internal sealed class WebtoonFocusRestore : IDisposable
{
    private int _generation;
    private bool _disposed;
    private Action<IntPtr>? _onChange;

    internal void OnForegroundChanged(IntPtr window) => _onChange?.Invoke(window);
    internal void Cancel() { ++_generation; _onChange = null; }
    private readonly bool _native;
    private readonly Func<IntPtr> _foreground;
    private readonly Func<IntPtr, bool> _valid;
    private readonly Func<IntPtr, bool> _activate;
    private readonly Func<int, Task> _wait;

    internal WebtoonFocusRestore(Func<IntPtr>? foreground = null, Func<IntPtr, bool>? valid = null,
        Func<IntPtr, bool>? activate = null, Func<int, Task>? wait = null)
    {
        _native = foreground == null && activate == null;
        _foreground = foreground ?? NativeMethods.GetForegroundWindow;
        _valid = valid ?? (window => NativeMethods.IsWindow(window));
        _activate = activate ?? ShowOriginalWindow;
        _wait = wait ?? (milliseconds => Task.Delay(milliseconds));
    }

    internal Task RestoreAsync(IntPtr original, IntPtr pip, IntPtr browser, Func<bool> stillCurrent) =>
        WatchAsync(original, pip, browser, stillCurrent, null);

    internal async Task WatchPageAsync(IntPtr original, IntPtr pip, IntPtr browser, Func<bool> stillCurrent)
    {
        try { await WatchAsync(original, pip, browser, stillCurrent, null, watchStack: true); }
        catch (Exception ex) { ShortsWheelTrace.Write($"PAGE_RESTORE failed={ex.GetType().Name}"); }
    }

    // A Chromium address edit and its commit can each request focus. Restore
    // stacking immediately, but do not interrupt a verified edit before Enter.
    internal async Task WatchAsync(IntPtr original, IntPtr pip, IntPtr browser, Func<bool> stillCurrent, Task? editing, bool watchStack = false)
    {
        Cancel();
        int generation = _generation;
        if (_disposed || original == IntPtr.Zero || original == browser) return;

        var previous = _native ? PreviousVisibleWindow(browser) : IntPtr.Zero;
        // React to the foreground event before the next paint when possible.
        // Poll briefly as a fallback on desktops where no event hook is available.
        bool handled = false;
        int attempts = 0;
        long lastAttempt = 0;
        void RestoreStack()
        {
            if (previous != IntPtr.Zero && NativeMethods.IsWindow(previous) && IsWindowVisible(previous) &&
                !NativeMethods.IsIconic(previous) && NativeMethods.IsWindow(browser) && !NativeMethods.IsIconic(browser) &&
                !Topmost(browser) && !Topmost(previous) && IsAbove(browser, previous))
            {
                SetWindowPos(browser, previous, 0, 0, 0, 0, 0x0013 | 0x0200 | 0x4000);
            }
        }
        void Observe(IntPtr current)
        {
            if (_disposed || generation != _generation) return;
            if (current == IntPtr.Zero || (editing != null && current == pip)) return;
            if (current == original)
            {
                // Chromium may raise the source without taking keyboard focus.
                if (watchStack && previous != IntPtr.Zero && _foreground() == original && stillCurrent())
                    RestoreStack();
                return;
            }
            if ((current != pip && current != browser) || !stillCurrent() || !_valid(original))
            {
                Cancel();
                return;
            }
            if (handled || _foreground() != current) return;
            // A source can change Z-order even if Windows denies activation of the
            // original app. Restore only the selected source to its previous layer.
            if (current == browser) RestoreStack();
            if (editing is { IsCompleted: false } || (attempts > 0 && Environment.TickCount64 - lastAttempt < 30)) return;
            lastAttempt = Environment.TickCount64;
            handled = editing == null || ++attempts >= 2;
            bool restored = _activate(original);
            ShortsWheelTrace.Write($"SOURCE_FOCUS requested={restored} original=0x{original.ToInt64():X}");
        }

        _onChange = Observe;
        try
        {
            int remaining = 15;
            while (generation == _generation && (editing is { IsCompleted: false } || remaining-- > 0))
            {
                await _wait(12);
                if (generation != _generation) break;
                if (!handled) Observe(_foreground());
                if (handled)
                {
                    // Some browser activations finish after the initial WinEvent.
                    // Verify once after the transition, never fight a later task switch.
                    if (_native && editing == null)
                    {
                        await _wait(30);
                        if (generation == _generation && stillCurrent() && _valid(original))
                        {
                            var active = _foreground();
                            if (watchStack && (active == original || active == browser)) RestoreStack();
                            if (active == browser) _activate(original);
                        }
                    }
                    break;
                }
            }
        }
        finally { if (generation == _generation) _onChange = null; }
    }

    private static bool ShowOriginalWindow(IntPtr window)
    {
        // Never unminimize, show, or raise a window from the foreground history.
        if (!NativeMethods.IsWindow(window) || !IsWindowVisible(window) || NativeMethods.IsIconic(window)) return false;
        if (NativeMethods.SetForegroundWindow(window)) return true;
        // Windows may deny foreground permission to a background worker.
        // Request the same visible window once without changing its placement.
        return BringWindowToTop(window);
    }

    // Chromium owns hidden helper windows and can reorder them together with
    // the main window. Use the nearest visible, independent window as an anchor.
    private static IntPtr PreviousVisibleWindow(IntPtr browser)
    {
        var window = browser;
        for (int i = 0; i < 128; i++)
        {
            window = GetWindow(window, 3 /* GW_HWNDPREV */);
            if (window == IntPtr.Zero || Topmost(window)) break;
            if (IsWindowVisible(window) && !NativeMethods.IsIconic(window) &&
                NativeMethods.GetAncestor(window, 3 /* GA_ROOTOWNER */) != browser)
                return window;
        }
        return IntPtr.Zero;
    }

    private static bool IsAbove(IntPtr window, IntPtr other)
    {
        if (GetWindow(window, 3 /* GW_HWNDPREV */) == other) return false;
        for (int i = 0; i < 128 && window != IntPtr.Zero; ++i)
        {
            window = GetWindow(window, 2 /* GW_HWNDNEXT */);
            if (window == other) return true;
        }
        return false;
    }

    private static bool Topmost(IntPtr window) => (GetWindowLongPtrW(window, -20).ToInt64() & 8) != 0;
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtrW(IntPtr window, int index);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window, int command);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);

    public void Dispose() { _disposed = true; Cancel(); }
}
