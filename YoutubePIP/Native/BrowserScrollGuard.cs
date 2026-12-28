using System.Runtime.InteropServices;

namespace YoutubePIP.Native;

// Scope activation protection to one browser operation. Never disable or move
// any window. Preserve an existing WS_EX_NOACTIVATE and unrelated style bits.
internal sealed class BrowserScrollGuard : IDisposable
{
    private const long NoActivate = 0x08000000;
    private readonly IntPtr _window;
    private readonly uint _pid, _thread;
    private readonly object _restoreLock = new();
    private bool _added;

    private BrowserScrollGuard(IntPtr window)
    {
        _window = window;
        _thread = NativeMethods.GetWindowThreadProcessId(window, out _pid);
    }

    private long Style => GetWindowLongPtrW(_window, NativeMethods.GWL_EXSTYLE).ToInt64();
    private bool SameWindow() => _thread != 0 &&
        NativeMethods.GetWindowThreadProcessId(_window, out var owner) == _thread && owner == _pid;

    internal static BrowserScrollGuard? TryEnter(IntPtr window)
    {
        var guard = new BrowserScrollGuard(window);
        var style = guard.Style;
        if ((style == 0 && Marshal.GetLastPInvokeError() != 0) ||
            !guard.SameWindow() || NativeMethods.GetForegroundWindow() == window) return null;
        if ((style & NoActivate) != 0) return guard;
        long old = SetWindowLongPtrW(window, NativeMethods.GWL_EXSTYLE, new IntPtr(style | NoActivate)).ToInt64();
        if (old == 0 && Marshal.GetLastPInvokeError() != 0) return null;
        guard._added = (old & NoActivate) == 0;
        // A background COM request may still be running when the UI exits.
        if (guard._added) AppDomain.CurrentDomain.ProcessExit += guard.OnExit;
        if (guard.SameWindow() && (guard.Style & NoActivate) != 0) return guard;
        guard.Dispose();
        return null;
    }

    private void OnExit(object? sender, EventArgs args) => Restore();

    public void Dispose()
    {
        try
        {
            if (!Restore()) throw new InvalidOperationException("원본 창 활성화 설정을 복원하지 못했습니다.");
        }
        finally { AppDomain.CurrentDomain.ProcessExit -= OnExit; }
    }

    private bool Restore()
    {
        lock (_restoreLock)
        {
            if (!_added) return true;
            for (int attempt = 0; attempt < 2 && SameWindow(); attempt++)
            {
                var current = Style;
                if ((current & NoActivate) == 0) break;
                SetWindowLongPtrW(_window, NativeMethods.GWL_EXSTYLE, new IntPtr(current & ~NoActivate));
            }
            _added = SameWindow() && (Style & NoActivate) != 0;
            return !_added;
        }
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr GetWindowLongPtrW(IntPtr hwnd, int index);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowLongPtrW(IntPtr hwnd, int index, IntPtr value);
}
