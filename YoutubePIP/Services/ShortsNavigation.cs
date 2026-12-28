using System.Drawing;
using System.Windows.Automation;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

// All discovery runs on the input worker. Never poll a tab or retain its URL.
internal static class ShortsNavigation
{
    internal static bool IsNavigationName(string name, int delta)
    {
        string[] names = delta < 0 ? new[] { "다음 동영상", "Next video" } : new[] { "이전 동영상", "Previous video" };
        string value = name.Trim();
        return names.Any(label => value.Equals(label, StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith(label + " (", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith(label + "(", StringComparison.OrdinalIgnoreCase));
    }

    // Only inspect the document. Invoking a button through UIA can activate Chromium
    // even if the client has disabled AutoSetFocus.
    private static Point? FindNavigationButton(IntPtr source, Point point, int delta, CancellationToken cancel, long deadline,
        bool wheel, out Rectangle playerArea)
    {
        playerArea = Rectangle.Empty;
        var root = AutomationElement.FromHandle(source);
        var documents = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document);
        var buttons = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
        var cache = new CacheRequest();
        cache.Add(AutomationElement.NameProperty);
        cache.Add(AutomationElement.IsEnabledProperty);
        cache.Add(AutomationElement.IsOffscreenProperty);
        cache.Add(AutomationElement.RuntimeIdProperty);
        cache.Add(AutomationElement.BoundingRectangleProperty);
        string? matchedId = null;
        Point? center = null;
        // Chromium may expose its document shortly after the first accessibility query.
        long warmup = Math.Min(deadline, Environment.TickCount64 + (wheel ? 190 : 1000));
        while (true)
        {
            CheckRequest();
            var pages = root.FindAll(TreeScope.Descendants, documents);
            if (pages.Count == 0 && Environment.TickCount64 < warmup)
            {
                cancel.WaitHandle.WaitOne(wheel ? 40 : 100);
                continue;
            }
            foreach (AutomationElement page in pages)
            {
                CheckRequest();
                var document = page.Current.BoundingRectangle;
                if (page.Current.IsOffscreen || !document.Contains(point.X, point.Y)) continue;
                if (wheel)
                {
                    // Never turn an ordinary page scroll, a comment or a toolbar
                    // gesture into a button press, even at the end of its range.
                    if (!IsFeedDocument(page.GetCurrentPropertyValue(ValuePattern.ValueProperty, true) as string)) continue;
                    var playerId = new PropertyCondition(AutomationElement.AutomationIdProperty, "shorts-player");
                    var player = page.FindFirst(TreeScope.Descendants, playerId);
                    if (player == null || player.Current.IsOffscreen) continue;
                    var rect = player.Current.BoundingRectangle;
                    if (!rect.Contains(point.X, point.Y)) continue;
                    playerArea = Rectangle.FromLTRB((int)rect.Left, (int)rect.Top, (int)rect.Right, (int)rect.Bottom);
                }
                // Fetch button properties in one provider call instead of round trips per property.
                using var scope = cache.Activate();
                foreach (AutomationElement button in page.FindAll(TreeScope.Descendants, buttons))
                {
                    CheckRequest();
                    var info = button.Cached;
                    if (info.IsOffscreen || !info.IsEnabled || !IsNavigationName(info.Name, delta)) continue;
                    var id = (int[])button.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty);
                    string key = string.Join(",", id);
                    if (matchedId != null && matchedId != key) return null;
                    var box = info.BoundingRectangle;
                    if (box.IsEmpty || box.Width < 2 || box.Height < 2 || !document.Contains(box)) return null;
                    center = new Point((int)Math.Floor(box.X + box.Width / 2), (int)Math.Floor(box.Y + box.Height / 2));
                    matchedId = key;
                }
            }
            return center;
        }

        void CheckRequest()
        {
            cancel.ThrowIfCancellationRequested();
            if (Environment.TickCount64 > deadline) throw new TimeoutException();
        }
    }

    internal static bool IsFeedDocument(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host is "www.youtube.com" or "youtube.com" or "m.youtube.com" &&
        uri.AbsolutePath.StartsWith("/shorts/", StringComparison.Ordinal) && uri.AbsolutePath.Length > 8;

    internal static bool TryNavigate(ShortsWheelContext context, Point point, int delta,
        CancellationToken cancel, long deadline, Action<ShortsWheelContext, IntPtr>? protectForeground, out string error,
        IntPtr expectedForeground, Func<Rectangle, bool>? tryPlayerWheel = null)
    {
        error = "";
        bool wheel = tryPlayerWheel != null;
        var playerArea = Rectangle.Empty;
        try
        {
            cancel.ThrowIfCancellationRequested();
            var foreground = NativeMethods.GetForegroundWindow();
            if (foreground != expectedForeground || delta == 0 || !SourceInputTarget.IsCurrent(context) ||
                !ShortsWheelController.TryGetBrowserProcess(context.Source, out var pid) || pid != context.ProcessId ||
                !ShortsWheelController.TryMapPoint(context, point, out var mapped) ||
                !NativeMethods.GetWindowRect(context.Source, out var window)) return false;
            mapped.Offset(window.Left, window.Top);
            string title = WindowCatalog.ReadTitle(context.Source);
            var initialRenderer = ShortsWheelController.FindRenderer(context.Source, mapped);
            var target = FindNavigationButton(context.Source, mapped, delta, cancel, deadline, wheel, out playerArea);
            if (wheel && playerArea.IsEmpty) return false;
            if (target is not Point button)
            {
                // A narrow layout can omit the navigation buttons. Use only a
                // visible part of this same player and never retry a posted wheel.
                if (!playerArea.IsEmpty && Environment.TickCount64 <= deadline &&
                    WindowCatalog.ReadTitle(context.Source) == title && tryPlayerWheel?.Invoke(playerArea) == true)
                    return true;
                error = delta < 0 ? "다음 영상 버튼이 없습니다. 원본 창을 넓혀 보세요." : "이전 영상 버튼이 없습니다. 첫 영상이거나 창이 좁을 수 있습니다.";
                return false;
            }
            error = "영상 이동 버튼을 확인하지 못했습니다.";

            // UIA can take time. Never deliver queued input to a replacement tab or window.
            cancel.ThrowIfCancellationRequested();
            if (Environment.TickCount64 > deadline) throw new TimeoutException();
            var renderer = ShortsWheelController.FindRenderer(context.Source, mapped);
            if (renderer == IntPtr.Zero || ShortsWheelController.FindRenderer(context.Source, button) != renderer) return false;
            if (BrowserPageClick.Resolve(renderer, button, delta, cancel, deadline) is not { } action) return false;
            cancel.ThrowIfCancellationRequested();
            if (Environment.TickCount64 > deadline) throw new TimeoutException();
            NativeMethods.GetWindowThreadProcessId(renderer, out uint rendererPid);
            if (rendererPid != pid || !SourceInputTarget.IsCurrent(context) ||
                ShortsWheelController.FindRenderer(context.Source, button) != renderer ||
                !NativeMethods.GetWindowRect(context.Source, out var current) || !current.Equals(window) ||
                (initialRenderer != IntPtr.Zero && initialRenderer != renderer) ||
                WindowCatalog.ReadTitle(context.Source) != title)
            {
                error = "브라우저 창이 변경되어 영상 이동을 취소했습니다.";
                return false;
            }
            cancel.ThrowIfCancellationRequested();
            if (foreground != IntPtr.Zero && foreground != context.Source && NativeMethods.GetForegroundWindow() == foreground)
                protectForeground?.Invoke(context, foreground);
            cancel.ThrowIfCancellationRequested();
            using var protection = foreground != context.Source ? BrowserScrollGuard.TryEnter(context.Source) : null;
            if (foreground == IntPtr.Zero || NativeMethods.GetForegroundWindow() != foreground ||
                (foreground != context.Source && protection == null) || cancel.IsCancellationRequested) return false;
            action.Element.accDoDefaultAction(action.Child);
            ShortsWheelTrace.Write($"VIDEO_NAVIGATION wheel={wheel} direction={Math.Sign(delta)}");
            error = "";
            return true;
        }
        catch (OperationCanceledException) { error = ""; return false; }
        catch (TimeoutException)
        {
            ShortsWheelTrace.Write("UIA_TIMEOUT input=cancelled");
            error = "브라우저 응답이 늦어 이번 영상 이동을 취소했습니다. 다시 시도해 주세요.";
            return false;
        }
        catch (Exception ex)
        {
            ShortsWheelTrace.Write($"UIA_ERROR type={ex.GetType().Name} hresult={ex.HResult:X}");
            if (wheel && playerArea.IsEmpty) return false;
            error = "브라우저의 영상 이동 버튼을 읽지 못했습니다. 창을 복원하고 다시 시도해 주세요.";
            return false;
        }
    }
}

internal static class ShortsWheelTrace
{
    internal static void Write(string message)
    {
        if (DiagnosticLog.Enabled) DiagnosticLog.Wheel.Write(message);
    }
}
