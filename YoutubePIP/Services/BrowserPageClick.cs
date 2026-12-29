using Accessibility;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Automation;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

internal static class BrowserPageClick
{
    // The first hit after restoring the thumbnail can still return the host
    // instead of the document. Only retry discovery, never the actual action.
    internal static bool Invoke(ShortsWheelContext context, IntPtr renderer, Point point,
        IntPtr original, CancellationToken token, Func<bool> confirm, Func<bool> hasPendingPress) =>
        InvokePage(context, renderer, point, original, token, confirm, hasPendingPress, IntPtr.Zero);

    internal static bool InvokePage(ShortsWheelContext context, IntPtr renderer, Point point,
        IntPtr original, CancellationToken token, Func<bool> confirm, Func<bool> hasPendingPress, IntPtr pip)
    {
        long start = Environment.TickCount64;
        long deadline = start + 900;
        bool HasForeground()
        {
            var active = NativeMethods.GetForegroundWindow();
            if (pip != IntPtr.Zero && active == pip) original = pip;
            return active == original;
        }
        bool Current() => !token.IsCancellationRequested && HasForeground() &&
            SourceInputTarget.IsCurrent(context) && SourceInputTarget.BelongsToSource(context, renderer) &&
            ShortsWheelController.FindRenderer(context.Source, point) == renderer;
        bool requestedDocument = false, refreshed = false;
        while (Current())
        {
            (IAccessible Element, int Child)? target = null;
            bool positioned = false;
            try
            {
                var hit = Resolve(renderer, point, null, token, deadline);
                if (hit is { } candidate) positioned = NeedsPosition(candidate, point);
                target = hit;
                if (target == null && !requestedDocument && Current())
                {
                    // A newly resumed Chromium process may expose just an empty host.
                    requestedDocument = true;
                    AutomationElement.FromHandle(context.Source).FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
                }
            }
            catch (COMException) { } // Chromium can replace the accessible tree on resume.
            catch (ElementNotAvailableException) { }
            if (target is { } action)
            {
                // A resumed document may briefly report the whole player instead
                // of the button under the pointer. Re-read once before choosing
                // the delivery method. Never repeat an issued action.
                if (positioned && !refreshed && Environment.TickCount64 - start < 100)
                {
                    refreshed = true;
                    if (token.WaitHandle.WaitOne((int)Math.Max(1, start + 100 - Environment.TickCount64))) return false;
                    continue;
                }
                if (!Current() || Environment.TickCount64 > deadline) return false;
                using var protection = BrowserScrollGuard.TryEnter(context.Source);
                if (protection == null || !Current()) return false;
                bool Commit() => Current() && Environment.TickCount64 <= deadline && confirm() && Current();
                if (positioned)
                    return ClickAt(renderer, point, token, Commit);
                if (!Commit()) return false;
                action.Element.accDoDefaultAction(action.Child);
                return true;
            }
            // A miss on blank space must not exhaust the next press's lifetime.
            if (Environment.TickCount64 - start >= 230 && hasPendingPress()) break;
            if (Environment.TickCount64 + 35 >= deadline || token.WaitHandle.WaitOne(35)) break;
        }
        return false;
    }

    // A slider's default action discards the requested position. Chromium
    // also exposes proxy groups whose action clicks the centre of a card or
    // player instead of the thumbnail/control the user pressed.
    private static bool NeedsPosition((IAccessible Element, int Child) target, Point point)
    {
        if (target.Element.get_accRole(target.Child) is not int role) throw new ElementNotAvailableException();
        if (role != (int)AccessibleRole.Grouping)
            return (AccessibleRole)role is AccessibleRole.Slider or AccessibleRole.Graphic;

        // Use the focus-free play/pause action only in the centre of a verified
        // video surface. The controls along its edges need the precise position.
        target.Element.accLocation(out int x, out int y, out int w, out int h, target.Child);
        if (w < 160 || h < 160 || !new Rectangle(x + w/4, y + h/4, w/2, h/2).Contains(point)) return true;
        IAccessible? group = target.Element;
        for (int i = 0; group != null && i < 4; i++)
        {
            if (group.get_accName(0) is "YouTube 동영상 플레이어" or "YouTube Video Player")
            {
                group.accLocation(out int left, out int top, out int width, out int height, 0);
                return left != x || top != y || width != w || height != h;
            }
            group = group.accParent as IAccessible;
        }
        return true;
    }

    internal static bool ClickAt(IntPtr renderer, Point screen, CancellationToken token, Func<bool> commit)
    {
        if (!TryClientPosition(renderer, screen, out var position) || !commit()) return false;
        // Wake auto-hiding video controls without moving the desktop pointer.
        if (!PostMessage(renderer, 0x0200 /* WM_MOUSEMOVE */, IntPtr.Zero, position) ||
            token.WaitHandle.WaitOne(65) || !commit() ||
            !TryClientPosition(renderer, screen, out var latest) || latest != position) return false;
        if (!PostMessage(renderer, 0x0201 /* WM_LBUTTONDOWN */, new IntPtr(1), position)) return false;
        // Always finish a started press on the same HWND, even on cancellation.
        if (!PostMessage(renderer, 0x0202 /* WM_LBUTTONUP */, IntPtr.Zero, position))
            throw new InvalidOperationException("Browser release failed");
        // Keep NOACTIVATE in place while Chromium drains its input queue.
        Thread.Sleep(80);
        return true;
    }

    private static bool TryClientPosition(IntPtr renderer, Point point, out IntPtr position)
    {
        position = IntPtr.Zero;
        if (!ScreenToClient(renderer, ref point) || !GetClientRect(renderer, out var bounds) ||
            point.X is < 0 or > short.MaxValue || point.Y is < 0 or > short.MaxValue ||
            point.X >= bounds.Right || point.Y >= bounds.Bottom) return false;
        position = new IntPtr(point.X | (point.Y << 16));
        return true;
    }

    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out NativeMethods.RECT bounds);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int msg, IntPtr w, IntPtr l);

    internal static bool CanInvoke(ShortsWheelContext context, IntPtr renderer, Point point)
    {
        long deadline = Environment.TickCount64 + 450;
        if (Resolve(renderer, point, null, CancellationToken.None, deadline) != null) return true;
        // Cold Chromium windows initially expose just the accessibility host.
        if (!SourceInputTarget.IsCurrent(context)) return false;
        AutomationElement.FromHandle(context.Source).FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document));
        for (int i = 0; i < 3 && Environment.TickCount64 + 35 < deadline; ++i)
        {
            Thread.Sleep(35);
            if (ShortsWheelController.FindRenderer(context.Source, point) != renderer) break;
            if (Resolve(renderer, point, null, CancellationToken.None, deadline) != null) return true;
        }
        return false;
    }

    // Resolve only in the selected renderer. Shortcut callers require a named button.
    internal static (IAccessible Element, int Child)? Resolve(IntPtr renderer, Point point, int? videoDirection,
        CancellationToken cancel, long deadline)
    {
        const AccessibleStates blocked = AccessibleStates.Unavailable | AccessibleStates.Invisible | AccessibleStates.Offscreen;
        var iid = typeof(IAccessible).GUID;
        if (AccessibleObjectFromWindow(renderer, 0xfffffffc /* OBJID_CLIENT */, ref iid, out var item) < 0 ||
            item == null) return null;
        for (int depth = 0; depth < 24; depth++)
        {
            cancel.ThrowIfCancellationRequested();
            if (Environment.TickCount64 > deadline) throw new TimeoutException();
            var hit = item.accHitTest(point.X, point.Y);
            if (hit is IAccessible nested && !ReferenceEquals(item, nested))
            {
                item = nested;
                continue;
            }
            if (hit is not int child) return null;

            // The centre may be a text label or an icon inside the button.
            for (int parent = 0; parent < 8; parent++)
            {
                cancel.ThrowIfCancellationRequested();
                if (Environment.TickCount64 > deadline) throw new TimeoutException();
                if (item.get_accRole(child) is not int role ||
                    (AccessibleRole)role is AccessibleRole.Document or AccessibleRole.Window or AccessibleRole.Client
                        or AccessibleRole.Application or AccessibleRole.ToolBar or AccessibleRole.MenuBar) return null;
                bool button = role == (int)AccessibleRole.PushButton;
                bool pageAction = !button && videoDirection == null && (role == (int)AccessibleRole.Link || role == (int)AccessibleRole.Slider ||
                    !string.IsNullOrWhiteSpace(item.get_accDefaultAction(child)));
                if (button || pageAction)
                {
                    if ((videoDirection is int direction && !ShortsNavigation.IsNavigationName(item.get_accName(child) ?? "", direction)) ||
                        item.get_accState(child) is not int state || ((AccessibleStates)state & blocked) != 0) return null;
                    item.accLocation(out int left, out int top, out int width, out int height, child);
                    var bounds = new Rectangle(left, top, width, height);
                    if (!bounds.Contains(point)) return null;
                    if (videoDirection == null && (AccessibleRole)role is
                        AccessibleRole.StaticText or AccessibleRole.Graphic or AccessibleRole.Grouping)
                    {
                        // Chromium exposes a proxy action on the icon or label of
                        // the expanded YouTube sidebar. Invoke the link itself.
                        var ancestor = child == 0 ? item.accParent as IAccessible : item;
                        for (int i = 0; ancestor != null && i < 3; i++)
                        {
                            cancel.ThrowIfCancellationRequested();
                            if (Environment.TickCount64 > deadline) throw new TimeoutException();
                            if (ancestor.get_accRole(0) is not int kind) break;
                            if (kind == (int)AccessibleRole.Link || kind == (int)AccessibleRole.PushButton)
                            {
                                ancestor.accLocation(out int x, out int y, out int w, out int h, 0);
                                if (!new Rectangle(x, y, w, h).Contains(point) ||
                                    ancestor.get_accState(0) is not int flags || ((AccessibleStates)flags & blocked) != 0)
                                    return null;
                                return (ancestor, 0);
                            }
                            if (kind != (int)AccessibleRole.Grouping) break;
                            ancestor = ancestor.accParent as IAccessible;
                        }
                        if (child == 0 && role == (int)AccessibleRole.Grouping && width >= 40 && height > width &&
                            FindShortsTitle(item, bounds, point, cancel, deadline) is { } title)
                            return (title, 0);
                    }
                    return (item, child);
                }
                if (child == 0)
                {
                    if (item.accParent is not IAccessible container) return null;
                    item = container;
                }
                child = 0;
            }
            return null;
        }
        return null;
    }

    // A Shorts thumbnail can be the card itself, with its only real link in
    // the caption below. Never search neighbouring cards or the overflow menu.
    private static IAccessible? FindShortsTitle(IAccessible card, Rectangle bounds, Point point,
        CancellationToken cancel, long deadline)
    {
        if (card.accChildCount != 1 || card.get_accChild(1) is not IAccessible caption ||
            caption.get_accRole(0) is not (int)AccessibleRole.Grouping) return null;
        caption.accLocation(out int x, out int y, out int w, out int h, 0);
        if (point.Y >= y || !bounds.Contains(new Rectangle(x, y, w, h)) || w < bounds.Width * 0.75 ||
            caption.accChildCount is < 1 or > 3) return null;

        cancel.ThrowIfCancellationRequested();
        if (Environment.TickCount64 > deadline) throw new TimeoutException();
        if (caption.get_accChild(1) is not IAccessible label ||
            label.get_accRole(0) is not (int)AccessibleRole.Grouping || label.accChildCount != 1 ||
            label.get_accChild(1) is not IAccessible link || link.get_accRole(0) is not (int)AccessibleRole.Link ||
            !ShortsNavigation.IsFeedDocument(link.get_accValue(0)) ||
            link.get_accState(0) is not int state ||
            ((AccessibleStates)state & (AccessibleStates.Invisible | AccessibleStates.Unavailable | AccessibleStates.Offscreen)) != 0)
            return null;
        link.accLocation(out int left, out int top, out int width, out int height, 0);
        return width > 0 && height > 0 && new Rectangle(x, y, w, h).Contains(new Rectangle(left, top, width, height))
            ? link : null;
    }

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint objectId, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible? accessible);
}
