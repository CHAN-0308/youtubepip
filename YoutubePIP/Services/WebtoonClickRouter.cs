using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

// Consume video clicks before WinForms WmMouseDown/DefWndProc can call SetFocus.
// Footer controls, resize borders, right-click menus and crop selection keep their normal path.
internal sealed class WebtoonClickRouter
{
    private Point? _down;
    private IntPtr _foreground;
    private object? _context;
    private bool _dragged;
    internal bool TryHandle(ref Message message, Func<Point, bool> accepts, Action<Point, IntPtr> deliver, Func<object?>? context = null, bool middle = false)
    {
        if (message.Msg == 0x0215) // WM_CAPTURECHANGED: another window took capture
        {
            if (_down != null) ShortsWheelTrace.Write("WEBTOON_CLICK cancelled=capture_lost");
            _down = null;
            _context = null;
            return false;
        }
        int downMessage = middle ? 0x0207 : 0x0201;
        if ((message.Msg < downMessage || message.Msg > downMessage + 2) &&
            (message.Msg != 0x0200 || _down == null)) return false;
        // A focus/capture change can enqueue hover movement before the new
        // press. Only motion with the matching button held belongs to a drag.
        // The release position is still checked even without any move events.
        if (message.Msg == 0x0200 && (message.WParam.ToInt64() & (middle ? 0x10 : 0x01)) == 0)
            return false;
        long packed = message.LParam.ToInt64();
        var point = new Point((short)(packed & 0xffff), (short)((packed >> 16) & 0xffff));
        ClientToScreen(message.HWnd, ref point);
        if (_down is null && !accepts(point)) return false;
        int threshold = Math.Max(SystemInformation.DragSize.Width, (int)Math.Ceiling(8 * GetDpiForWindow(message.HWnd) / 96.0));
        if (_down is Point origin && (Math.Abs(origin.X - point.X) > threshold || Math.Abs(origin.Y - point.Y) > threshold))
            _dragged = true;
        if (message.Msg == 0x0200) return false;
        if (message.Msg == downMessage || message.Msg == downMessage + 2) // DOWN / DBLCLK represent a new press
        {
            _foreground = NativeMethods.GetForegroundWindow();
            _down = point;
            _dragged = false;
            _context = context?.Invoke();
            SetCapture(message.HWnd); // captures release outside the video without activating
            ShortsWheelTrace.Write($"WEBTOON_CLICK down foreground=0x{_foreground.ToInt64():X} pip=0x{message.HWnd.ToInt64():X}");
        }
        else
        {
            var down = _down;
            bool sameContext = context == null || (_context != null && Equals(_context, context()));
            _down = null;
            _context = null;
            if (GetCapture() == message.HWnd) ReleaseCapture();
            string? reason = down == null ? "unpaired" : _dragged ? "drag" : !sameContext ? "source_changed" :
                !accepts(point) || !accepts(down.Value) ? "outside_video" : null;
            if (reason != null) ShortsWheelTrace.Write($"WEBTOON_CLICK cancelled={reason}");
            else
            {
                // Windows may finish activating the PIP between DOWN and UP.
                // Only the actual PIP can replace the press-time foreground.
                var current = NativeMethods.GetForegroundWindow();
                var foreground = !middle && current == message.HWnd ? current : _foreground;
                deliver(down!.Value, foreground);
            }
        }
        message.Result = IntPtr.Zero;
        return true;
    }
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
}
