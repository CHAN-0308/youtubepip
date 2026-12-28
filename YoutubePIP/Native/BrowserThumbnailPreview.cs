using System.Runtime.InteropServices;

namespace YoutubePIP.Native;

// Chromium pauses rendering when another window covers the entire source, even
// while DWM is displaying our thumbnail. Its Windows occlusion tracker honours
// the show/hide lifetime of TaskListThumbnailWnd. Use a process-local class on
// a zero-sized child of the PIP, never a top-level window or the browser HWND.
// This hint can briefly resume other Chromium thumbnails too. Limit it to
// verified occlusion. Discord uses a separate instance while the PIP is visible.
internal sealed class BrowserThumbnailPreview : IDisposable
{
    private const string ClassName = "TaskListThumbnailWnd";
    private static readonly Lazy<ushort> WindowClass = new(RegisterPreviewClass);
    private readonly System.Windows.Forms.Timer _idle = new() { Interval = 400 };
    private readonly IntPtr _child;

    internal BrowserThumbnailPreview(IntPtr host)
    {
        if (WindowClass.Value == 0) return;
        _child = CreateWindowExW(0x08000020 /* NOACTIVATE | TRANSPARENT */, ClassName, "YoutubePIP",
            0x40000000 /* CHILD */, 0, 0, 0, 0, host, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
        _idle.Tick += (_, _) => Stop();
    }

    internal void Start(bool videoTransition = false)
    {
        if (_child == IntPtr.Zero) return;
        // A covered tab may pause halfway through a video transition.
        // Keep this hint alive until the animation and URL change can finish.
        int duration = videoTransition ? 1300 : 400;
        if (_idle.Enabled) duration = Math.Max(duration, _idle.Interval);
        if (!_idle.Enabled) ShowWindow(_child, 4 /* SW_SHOWNOACTIVATE */);
        _idle.Stop();
        _idle.Interval = duration;
        _idle.Start();
    }

    internal void ExtendIfActive(bool videoTransition = false)
    {
        if (_idle.Enabled) Start(videoTransition);
    }

    // A dedicated, untimed instance for a covered Discord source.
    private bool _held;
    internal void Hold()
    {
        if (_child == IntPtr.Zero || _held) return;
        _held = true;
        ShowWindow(_child, 4 /* SW_SHOWNOACTIVATE */);
    }

    internal void Stop()
    {
        if (!_idle.Enabled && !_held) return;
        _held = false;
        _idle.Stop();
        ShowWindow(_child, 0 /* SW_HIDE */);
    }

    public void Dispose()
    {
        Stop();
        _idle.Dispose();
        if (_child != IntPtr.Zero) DestroyWindow(_child);
    }

    private static ushort RegisterPreviewClass()
    {
        var user32 = GetModuleHandleW("user32.dll");
        if (user32 == IntPtr.Zero || !NativeLibrary.TryGetExport(user32, "DefWindowProcW", out var proc)) return 0;
        var wc = new WndClass { Module = GetModuleHandleW(null), Procedure = proc, Name = ClassName };
        return RegisterClassW(ref wc);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClass
    {
        public uint Style;
        public IntPtr Procedure;
        public int ClassExtra, WindowExtra;
        public IntPtr Module, Icon, Cursor, Background;
        public string? Menu, Name;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern ushort RegisterClassW(ref WndClass windowClass);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CreateWindowExW(
        int extended, string name, string title, int style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr module, IntPtr data);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
}
