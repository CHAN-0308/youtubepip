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
    internal bool TryHandle(ref Message message, Func<Point, bool> accepts, Action<Point, IntPtr> deliver)
    {
        if (message.Msg == 0x0215) // WM_CAPTURECHANGED: another window took capture
        {
            _down = null;
            return false;
        }
        if (message.Msg is not (0x0201 or 0x0202 or 0x0203)) return false;
        long packed = message.LParam.ToInt64();
        var point = new Point((short)(packed & 0xffff), (short)((packed >> 16) & 0xffff));
        ClientToScreen(message.HWnd, ref point);
        if (_down is null && !accepts(point)) return false;
        if (message.Msg is 0x0201 or 0x0203) // DOWN / DBLCLK represent a new press
        {
            _foreground = NativeMethods.GetForegroundWindow();
            _down = point;
            SetCapture(message.HWnd); // captures release outside the video without activating
            ShortsWheelTrace.Write($"WEBTOON_CLICK down foreground=0x{_foreground.ToInt64():X} pip=0x{message.HWnd.ToInt64():X}");
        }
        else
        {
            var down = _down;
            _down = null;
            if (GetCapture() == message.HWnd) ReleaseCapture();
            var after = NativeMethods.GetForegroundWindow();
            ShortsWheelTrace.Write($"WEBTOON_CLICK up before=0x{_foreground.ToInt64():X} after=0x{after.ToInt64():X}");
            var tolerance = SystemInformation.DragSize;
            if (down is Point start && accepts(point) &&
                Math.Abs(start.X - point.X) <= tolerance.Width &&
                Math.Abs(start.Y - point.Y) <= tolerance.Height)
                deliver(point, _foreground);
        }
        message.Result = IntPtr.Zero;
        return true;
    }
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr window);
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
}
