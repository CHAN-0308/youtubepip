using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

// Work in the selected window's coordinate system. WindowFromPoint would
// return the PIP itself (or an unrelated foreground app covering the source).
internal static class SourceInputTarget
{
    internal static bool IsCurrent(ShortsWheelContext context)
    {
        if (context.ProcessId == 0 || !NativeMethods.IsWindowVisible(context.Source) ||
            NativeMethods.IsIconic(context.Source) || !IsWindowEnabled(context.Source)) return false;
        NativeMethods.GetWindowThreadProcessId(context.Source, out var owner);
        return owner == context.ProcessId;
    }

    internal static bool BelongsToSource(ShortsWheelContext context, IntPtr target)
    {
        if (target == IntPtr.Zero || NativeMethods.GetAncestor(target, 2) != context.Source ||
            !NativeMethods.IsWindowVisible(target) || !IsWindowEnabled(target)) return false;
        NativeMethods.GetWindowThreadProcessId(target, out var owner);
        return owner == context.ProcessId;
    }

    private static string ClassName(IntPtr target)
    {
        var buffer = new StringBuilder(256);
        GetClassName(target, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    internal static bool IsWpf(IntPtr target) => ClassName(target).StartsWith("HwndWrapper[", StringComparison.Ordinal);
    internal static bool IsButton(IntPtr target)
    {
        string name = ClassName(target);
        return name == "Button" || name.StartsWith("WindowsForms10.BUTTON.", StringComparison.OrdinalIgnoreCase);
    }

    internal static IntPtr Find(ShortsWheelContext context, Point screen, bool browser)
    {
        if (browser) return ShortsWheelController.FindRenderer(context.Source, screen);
        var target = context.Source;
        for (int depth = 0; depth < 24; depth++)
        {
            var point = screen;
            if (!ScreenToClient(target, ref point) || !GetClientRect(target, out var bounds) ||
                point.X < 0 || point.Y < 0 || point.X >= bounds.Right || point.Y >= bounds.Bottom)
                return IntPtr.Zero;
            var next = ChildWindowFromPointEx(target, point, 1 | 4); // skip hidden/transparent, never pass through disabled controls
            if (next == IntPtr.Zero || !BelongsToSource(context, next)) return IntPtr.Zero;
            if (next == target) break;
            target = next;
        }

        string name = ClassName(target);
        // Do not forward raw clicks to arbitrary game surfaces or window chrome.
        return name is "Button" or "Edit" or "ListBox" or "SysListView32" or "SysTreeView32" or "ScrollBar" or "ComboBox" ||
            name.StartsWith("RichEdit", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("WindowsForms10.", StringComparison.Ordinal) ||
            name.StartsWith("HwndWrapper[", StringComparison.Ordinal) ? target : IntPtr.Zero;
    }

    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out NativeMethods.RECT rect);
    [DllImport("user32.dll")] private static extern IntPtr ChildWindowFromPointEx(IntPtr parent, Point point, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);
}
