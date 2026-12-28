using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

internal enum BrowserAction { Address, Tab, NewTab, Back, Forward, Refresh, Home }

internal sealed record BrowserTarget(BrowserAction Action, Rectangle Bounds, int TabCount,
    string Address = "", string ActiveTab = "")
{
    internal string TabId { get; init; } = "";
}

// Inspect only the selected window. Global hit testing would find the app covering it.
// All UI Automation calls run off the PIP thread. Never use the desktop keyboard or clipboard.
internal static class BrowserControls
{
    private static readonly Dictionary<string, BrowserAction> Classes = new(StringComparer.Ordinal)
    {
        ["OmniboxViewViews"] = BrowserAction.Address,
        ["EdgeTab"] = BrowserAction.Tab, ["EdgeNewTabButton"] = BrowserAction.NewTab,
        ["BackForwardButton"] = BrowserAction.Back,
        ["WhaleTab"] = BrowserAction.Tab, ["Tab"] = BrowserAction.Tab, ["TabView"] = BrowserAction.Tab,
        ["WhaleNewTabButton"] = BrowserAction.NewTab, ["NewTabButton"] = BrowserAction.NewTab,
        ["BackButton"] = BrowserAction.Back, ["ForwardButton"] = BrowserAction.Forward,
        ["ReloadButton"] = BrowserAction.Refresh, ["HomeButton"] = BrowserAction.Home
    };

    internal static bool TryMap(ShortsWheelContext context, Point point, out Point screen) =>
        TryMapScreen(context, point, out screen) && ShortsWheelController.FindRenderer(context.Source, screen) == IntPtr.Zero;

    internal static bool TryMapScreen(ShortsWheelContext context, Point point, out Point screen)
    {
        screen = default;
        if (!SourceInputTarget.IsCurrent(context) ||
            !ShortsWheelController.TryGetBrowserProcess(context.Source, out var pid) || pid != context.ProcessId ||
            !ShortsWheelController.TryMapPoint(context, point, out screen) ||
            !NativeMethods.GetWindowRect(context.Source, out var window)) return false;
        screen.Offset(window.Left, window.Top);
        return true;
    }

    internal static bool AcceptsInput(string text)
    {
        text = text.Trim();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 8192 || text.Any(char.IsControl) ||
            text.StartsWith('\\') || text.StartsWith('/')) return false;
        // Allow the browser's own search provider, ordinary host names and HTTP(S).
        int colon = text.IndexOf(':');
        if (colon < 0) return true;
        string prefix = text[..colon].Trim();
        if (prefix.Equals("https", StringComparison.OrdinalIgnoreCase) ||
            prefix.Equals("http", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Host.Length != 0;
        if (prefix.Any(char.IsWhiteSpace)) return !Uri.CheckSchemeName(prefix.Replace(" ", ""));
        if (prefix.Contains('.') || prefix.Equals("localhost", StringComparison.OrdinalIgnoreCase) || prefix.StartsWith('['))
            return Uri.TryCreate("https://" + text, UriKind.Absolute, out _);
        return false;
    }

    private static bool InBrowserFrame(AutomationElement element, AutomationElement root)
    {
        var parent = TreeWalker.RawViewWalker.GetParent(element);
        for (int i = 0; parent != null && i < 24; i++, parent = TreeWalker.RawViewWalker.GetParent(parent))
        {
            if (Automation.Compare(parent, root)) return true;
            if (parent.Current.ControlType == ControlType.Document) return false;
        }
        return false;
    }

    // A page may contain its own edit fields, buttons and ARIA tabs. Both the native
    // class and type must match, and the element must be outside any web document.
    internal static BrowserTarget? Inspect(ShortsWheelContext context, Point screen, out AutomationElement? edit)
    {
        edit = null;
        var root = AutomationElement.FromHandle(context.Source);
        var condition = new OrCondition(Classes.Keys.Select(name =>
            (Condition)new PropertyCondition(AutomationElement.ClassNameProperty, name)).ToArray());
        var cache = new CacheRequest();
        cache.Add(AutomationElement.ClassNameProperty);
        cache.Add(AutomationElement.AutomationIdProperty);
        cache.Add(AutomationElement.ControlTypeProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.IsEnabledProperty);
        cache.Add(SelectionItemPattern.IsSelectedProperty);
        cache.Add(AutomationElement.RuntimeIdProperty);
        AutomationElementCollection matches;
        using (cache.Activate()) matches = root.FindAll(TreeScope.Descendants, condition);

        int tabs = 0;
        string active = "";
        BrowserTarget? hit = null;
        foreach (AutomationElement element in matches)
        {
            var info = element.Cached;
            if (!Classes.TryGetValue(info.ClassName, out var action)) continue;
            if (info.ClassName == "BackForwardButton")
            {
                // Edge uses one class for both arrows. Do not infer the
                // direction from the position or the language of the label.
                if (info.AutomationId == "view_1002") action = BrowserAction.Forward;
                else if (info.AutomationId != "view_1001") continue;
            }
            var expected = action == BrowserAction.Tab ? ControlType.TabItem :
                action == BrowserAction.Address ? ControlType.Edit : ControlType.Button;
            if (info.ControlType != expected || info.IsOffscreen || !info.IsEnabled) continue;
            var r = info.BoundingRectangle;
            if (r.IsEmpty || r.Width < 2 || r.Height < 2) continue;
            var bounds = Rectangle.Round(new RectangleF((float)r.X, (float)r.Y, (float)r.Width, (float)r.Height));
            bool contains = bounds.Contains(screen);
            if (!contains && action != BrowserAction.Tab) continue;
            if (!InBrowserFrame(element, root)) continue;
            string id = "";
            if (action == BrowserAction.Tab)
            {
                if (element.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty, true) is not int[] runtime || runtime.Length == 0)
                    continue;
                id = string.Join(".", runtime);
                if (element.GetCachedPropertyValue(SelectionItemPattern.IsSelectedProperty, true) is true)
                    active = id;
                tabs++;
            }
            if (!contains) continue;
            // Tabs overlap slightly at their edges. Never guess between two targets.
            if (hit != null) return null;
            hit = new(action, bounds, 0) { TabId = id };
            if (action == BrowserAction.Address) edit = element;
        }
        if (hit == null) return null;
        if (edit == null) return hit with { TabCount = tabs, ActiveTab = active };
        if (!edit.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) ||
            pattern is not ValuePattern value || value.Current.IsReadOnly) return null;
        if (active.Length == 0) active = WindowCatalog.ReadTitle(context.Source);
        return hit with { Address = value.Current.Value, ActiveTab = active, TabCount = tabs };
    }

    internal static bool CanClose(BrowserTarget target) => target.Action == BrowserAction.Tab && target.TabCount > 1;

    internal static bool SameTarget(BrowserTarget first, BrowserTarget? next, bool middle) =>
        first == next && (!middle || CanClose(first)) &&
        (first.Action != BrowserAction.Tab || first.TabId.Length != 0);

    internal static bool Post(ShortsWheelContext context, BrowserTarget target, bool middle)
    {
        if (!SourceInputTarget.IsCurrent(context) || (middle && !CanClose(target))) return false;
        var hwnd = context.Source;
        int command = target.Action switch
        {
            BrowserAction.Back => 1, BrowserAction.Forward => 2, BrowserAction.Refresh => 3,
            BrowserAction.Home => 7, _ => 0
        };
        if (command != 0) return PostMessage(hwnd, 0x0319, hwnd, command << 16); // WM_APPCOMMAND
        if (target.Action is not (BrowserAction.Tab or BrowserAction.NewTab)) return false;

        // Select through the middle of the verified tab, away from its close button.
        var r = target.Bounds;
        var p = new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
        if (ShortsWheelController.FindRenderer(hwnd, p) != IntPtr.Zero || !ScreenToClient(hwnd, ref p) ||
            p.X is < 0 or > short.MaxValue || p.Y is < 0 or > short.MaxValue) return false;
        nint pos = p.X | (p.Y << 16);
        int down = middle ? 0x0207 : 0x0201;
        return PostMessage(hwnd, 0x0200, 0, pos) &&
            PostMessage(hwnd, down, middle ? 16 : 1, pos) && PostMessage(hwnd, down + 1, 0, pos);
    }

    internal static bool Navigate(ShortsWheelContext context, Point screen, BrowserTarget initial, string text,
        Func<bool> beginSend, CancellationToken cancel)
    {
        if (!AcceptsInput(text) || cancel.IsCancellationRequested) return false;
        var current = Inspect(context, screen, out var edit);
        if (edit == null || current != initial || initial.Action != BrowserAction.Address ||
            !edit.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern) ||
            pattern is not ValuePattern value || value.Current.IsReadOnly || cancel.IsCancellationRequested) return false;
        var identity = edit.GetRuntimeId();
        var editor = NativeMethods.GetForegroundWindow();
        bool Current() => !cancel.IsCancellationRequested && editor != IntPtr.Zero &&
            NativeMethods.GetForegroundWindow() == editor && SourceInputTarget.IsCurrent(context);
        if (!beginSend() || !Current()) return false;

        // Select only the verified omnibox within the browser. The PIP editor
        // keeps desktop focus. Never retry with desktop keystrokes or a paste.
        var center = new Point(initial.Bounds.Left + initial.Bounds.Width / 2,
            initial.Bounds.Top + initial.Bounds.Height / 2);
        var location = center;
        if (!initial.Bounds.Contains(screen) || ShortsWheelController.FindRenderer(context.Source, location) != IntPtr.Zero ||
            !ScreenToClient(context.Source, ref location) || location.X is < 0 or > short.MaxValue ||
            location.Y is < 0 or > short.MaxValue) return false;
        using var protection = BrowserScrollGuard.TryEnter(context.Source);
        if (protection == null || !Current()) return false;
        nint pos = location.X | (location.Y << 16);
        if (!PostMessage(context.Source, 0x0201, 1, pos) || !PostMessage(context.Source, 0x0202, 0, pos)) return false;
        long until = Environment.TickCount64 + 300;
        do
        {
            if (cancel.WaitHandle.WaitOne(20) || !Current()) return false;
            if (edit.Current.HasKeyboardFocus) break;
        } while (Environment.TickCount64 < until);

        // Whale changes the width when the address field gains focus. The
        // verified center must still belong to the exact same edit and tab.
        var focused = Inspect(context, center, out var field);
        if (focused == null || field == null || focused.Action != BrowserAction.Address ||
            focused.ActiveTab != initial.ActiveTab || !focused.Bounds.Contains(center) ||
            !identity.SequenceEqual(field.GetRuntimeId()) || !edit.Current.HasKeyboardFocus || !Current()) return false;
        if (!BackgroundAutomation.SetAddress(context.Source, identity, text,
            () => Current() && edit.Current.HasKeyboardFocus)) return false;
        if (!Current() || value.Current.Value != text || !edit.Current.HasKeyboardFocus || !Current()) return false;
        bool posted = PostMessage(context.Source, 0x0100, 13, 0x001c0001) &&
            PostMessage(context.Source, 0x0101, 13, unchecked((int)0xc01c0001));
        // Keep the guard through processing of the asynchronous Enter pair.
        if (posted) Thread.Sleep(130);
        return posted;
    }

    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}
