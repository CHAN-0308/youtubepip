using System.ComponentModel;
using System.Runtime.InteropServices;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

// Remember the external app before mouse activation can replace it with the PIP.
internal sealed class WebtoonForegroundHistory : IDisposable
{
    private readonly Func<IntPtr, bool> _eligible;
    private readonly WinEventProc _callback;
    private IntPtr _hook, _lastExternal;
    internal event Action<IntPtr>? ForegroundChanged;

    internal WebtoonForegroundHistory(Func<IntPtr, bool> eligible)
    {
        _eligible = eligible;
        _callback = (_, _, window, _, _, _, _) => Observe(window);
    }
    internal void Start()
    {
        if (_hook != IntPtr.Zero) return;
        _hook = SetWinEventHook(3, 3, IntPtr.Zero, _callback, 0, 0, 0); // EVENT_SYSTEM_FOREGROUND, out-of-context
        if (_hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        Observe(NativeMethods.GetForegroundWindow());
    }
    internal void Observe(IntPtr window)
    {
        ForegroundChanged?.Invoke(window);
        if (window != IntPtr.Zero && _eligible(window))
        {
            _lastExternal = window;
            ShortsWheelTrace.Write($"WEBTOON_HISTORY external=0x{window.ToInt64():X}");
        }
    }
    internal IntPtr Resolve(IntPtr current)
    {
        if (current != IntPtr.Zero && _eligible(current)) Observe(current);
        var target = _lastExternal != IntPtr.Zero && _eligible(_lastExternal) ? _lastExternal : IntPtr.Zero;
        ShortsWheelTrace.Write($"WEBTOON_HISTORY resolve current=0x{current.ToInt64():X} target=0x{target.ToInt64():X}");
        return target;
    }
    internal void Stop()
    {
        if (_hook != IntPtr.Zero) { UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
    }
    public void Dispose() => Stop();
    private delegate void WinEventProc(IntPtr hook, uint evt, IntPtr window, int objectId, int childId, uint thread, uint time);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEventProc callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
}
