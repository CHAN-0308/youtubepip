using System.Drawing;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

internal static class WebtoonNavigation
{
    internal static bool Click(ShortsWheelContext context, Point pipPoint, out string error)
    {
        error = "조작할 원본 창을 복원하거나 다시 선택하세요.";
        if (!SourceInputTarget.IsCurrent(context) ||
            !ShortsWheelController.TryMapPoint(context, pipPoint, out var point) ||
            !NativeMethods.GetWindowRect(context.Source, out var bounds)) return false;
        point.Offset(bounds.Left, bounds.Top);
        bool browser = ShortsWheelController.TryGetBrowserProcess(context.Source, out _);
        // Browser background actions go through BrowserPageClick. A raw
        // WM_LBUTTONDOWN can raise a covered browser even with no activation.
        if (browser && NativeMethods.GetForegroundWindow() != context.Source)
        {
            error = "백그라운드에서 이 위치를 클릭할 수 없습니다.";
            return false;
        }
        var target = SourceInputTarget.Find(context, point, browser);
        var client = point;
        if (SourceInputTarget.BelongsToSource(context, target) && ScreenToClient(target, ref client) &&
            client.X is >= 0 and <= short.MaxValue && client.Y is >= 0 and <= short.MaxValue)
        {
            var position = new IntPtr(client.X | (client.Y << 16));
            var foreground = NativeMethods.GetForegroundWindow();
            // Never redirect through desktop input or retry a partial click.
            if (!browser && SourceInputTarget.IsButton(target))
            {
                bool posted = PostMessage(target, 0x00F5, IntPtr.Zero, IntPtr.Zero); // BM_CLICK
                ShortsWheelTrace.Write($"SOURCE_BUTTON posted={posted}");
                error = posted ? "" : "버튼에 클릭을 전달하지 못했습니다.";
                return posted;
            }
            bool down = PostMessage(target, 0x0201, new IntPtr(1), position);
            bool up = down && PostMessage(target, 0x0202, IntPtr.Zero, position);
            ShortsWheelTrace.Write($"WEBTOON_CLICK posted outcome=unverified down={down} up={up} before=0x{foreground.ToInt64():X} after=0x{NativeMethods.GetForegroundWindow().ToInt64():X} browser=0x{context.Source.ToInt64():X} renderer=0x{target.ToInt64():X}");
            if (down && up) { error = ""; return true; }
            // Never retry after a partial click: it could activate the link twice.
            if (down) { error = "클릭 완료 여부를 확인하지 못했습니다."; return false; }
        }
        ShortsWheelTrace.Write("WEBTOON_CLICK rejected=renderer_or_post");
        error = "이 위치에서는 클릭을 전달할 수 없습니다.";
        return false;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr window, ref Point point);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    internal static string Scroll(ShortsWheelContext context, Point point, int delta,
        CancellationToken cancel, Func<int>? takeMore = null, Action<bool>? requestPreview = null)
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (!SourceInputTarget.IsCurrent(context))
            return "원본 창을 복원하거나 다시 선택하세요.";
        if (!ShortsWheelController.TryMapPoint(context, point, out var mapped) ||
            !NativeMethods.GetWindowRect(context.Source, out var bounds)) return "원본 영역 좌표를 확인하지 못했습니다.";
        mapped.Offset(bounds.Left, bounds.Top);
        bool browser = ShortsWheelController.TryGetBrowserProcess(context.Source, out _);
        var renderer = SourceInputTarget.Find(context, mapped, browser);
        bool Current() => !cancel.IsCancellationRequested && NativeMethods.GetForegroundWindow() == foreground &&
            SourceInputTarget.IsCurrent(context) &&
            NativeMethods.GetWindowRect(context.Source, out var now) && now.Equals(bounds) &&
            (renderer == IntPtr.Zero || SourceInputTarget.BelongsToSource(context, renderer));

        // Chromium can keep its HWND alive after suspending rendering.
        // Wake a covered document even if discovery still sees that HWND.
        if (browser && renderer != IntPtr.Zero && requestPreview != null && foreground != context.Source &&
            NativeMethods.GetAncestor(NativeMethods.WindowFromPoint(mapped), 2) != context.Source && Current())
            requestPreview(false);

        if (browser && renderer == IntPtr.Zero && !SourceInputTarget.IsWpf(context.Source))
        {
            // Chromium can detach all renderer HWNDs from a covered window.
            // Never use a hidden handle, or wake a visible tab for browser UI.
            if (requestPreview == null || !NeedsPreview(context, mapped, foreground))
                return "브라우저 본문 위에서 스크롤하세요.";
            if (!Current()) return "";
            requestPreview(false);
            long until = Environment.TickCount64 + 250;
            do
            {
                if (cancel.WaitHandle.WaitOne(12) || !Current()) return "";
                renderer = ShortsWheelController.FindRenderer(context.Source, mapped);
            } while (renderer == IntPtr.Zero && Environment.TickCount64 < until);
            if (renderer == IntPtr.Zero) return "브라우저 본문을 확인할 수 없습니다.";
        }

        bool TryVisibleWheel(Rectangle pane, List<Rectangle> panes, int amount)
        {
            if (!Current() || !NativeMethods.GetWindowRect(renderer, out var view)) return false;
            var area = Rectangle.Intersect(pane, Rectangle.FromLTRB(view.Left, view.Top, view.Right, view.Bottom));
            var crop = context.SourceRegion;
            crop.Offset(bounds.Left, bounds.Top);
            area.Intersect(crop);
            if (!area.Contains(mapped)) return false;

            bool Exposed(Point p) => area.Contains(p) &&
                p.X is >= short.MinValue and <= short.MaxValue && p.Y is >= short.MinValue and <= short.MaxValue &&
                NativeMethods.GetAncestor(NativeMethods.WindowFromPoint(p), 2) == context.Source &&
                !panes.Any(other => other != pane && other.Contains(p) && !other.Contains(mapped));
            Point? FindPoint()
            {
                if (Exposed(mapped)) return mapped;
                int marginX = Math.Min(24, area.Width / 5), marginY = Math.Min(24, area.Height / 5);
                foreach (int y in new[] { mapped.Y, area.Top + marginY, area.Bottom - marginY - 1 })
                foreach (int x in new[] { mapped.X, area.Left + marginX, area.Right - marginX - 1, area.Left + area.Width / 2 })
                {
                    var p = new Point(x, y);
                    if (Exposed(p)) return p;
                }
                return null;
            }
            if (FindPoint() is not Point point || !Current() ||
                ShortsWheelController.FindRenderer(context.Source, point) != renderer) return false;
            cancel.ThrowIfCancellationRequested();
            return ShortsWheelController.TryPostWheel(renderer, point, amount, out _);
        }

        string ForwardWheel()
        {
            if (!Current() || !SourceInputTarget.BelongsToSource(context, renderer) ||
                SourceInputTarget.Find(context, mapped, browser) != renderer ||
                mapped.X is < short.MinValue or > short.MaxValue || mapped.Y is < short.MinValue or > short.MaxValue)
                return "이 위치에서 스크롤을 지원하지 않습니다.";
            cancel.ThrowIfCancellationRequested();
            bool sent = ShortsWheelController.TryPostWheel(renderer, mapped, delta, out string error);
            ShortsWheelTrace.Write($"WEBTOON NATIVE posted={sent} movement=unverified focusUnchanged={foreground == NativeMethods.GetForegroundWindow()}");
            return sent ? "" : error;
        }

        bool invoked = false;
        try
        {
            cancel.ThrowIfCancellationRequested();
            // Do not arm click/shortcut focus restoration. Use only the selected
            // renderer or the non-focusing UIA client, and stop on a task switch.
            bool browserBody = browser && renderer != IntPtr.Zero;
            bool singleStep = browserBody && foreground != context.Source;
            bool covered = browserBody && NativeMethods.GetAncestor(NativeMethods.WindowFromPoint(mapped), 2) != context.Source;
            long deadline = Environment.TickCount64 + 5000;
            // Exposed Chromium content handles a real wheel, including custom
            // players whose position does not correspond to a scroll percentage.
            if (browserBody && !covered) return ForwardWheel();

            if (covered && Current())
            {
                // Resolve before scrolling. Never replay a wheel as an action.
                if (ShortsNavigation.TryNavigate(context, point, delta, cancel, deadline,
                    null, out var error, foreground, area => TryVisibleWheel(area, [], delta)))
                {
                    if (singleStep) requestPreview?.Invoke(true);
                    return "";
                }
                if (error.Length > 0) return error;
            }
            for (int attempt = 0; Current(); attempt++)
            {
                string? result = BackgroundAutomation.Scroll(context.Source, mapped, delta, cancel,
                    deadline, out invoked, takeMore, Current, singleStep ? TryVisibleWheel : null);
                if (result != null) return result;
                // A cold browser may expose its first document asynchronously.
                // Only retry discovery. Never repeat an issued scroll.
                if (!covered || invoked || attempt >= 3 || Environment.TickCount64 + 45 >= deadline) break;
                if (cancel.WaitHandle.WaitOne(45)) return "";
            }
        }
        catch (OperationCanceledException) { ShortsWheelTrace.Write("WEBTOON scroll cancelled"); return ""; }
        catch (TimeoutException) { return "원본 창 응답이 늦어 스크롤을 취소했습니다."; }
        catch (Exception ex)
        {
            BackgroundAutomation.ScrollDiagnostic?.Invoke(ex.ToString());
            ShortsWheelTrace.Write($"WEBTOON UIA failure={ex.GetType().Name} invoked={invoked}");
            if (invoked) return "스크롤 결과를 확인하지 못했습니다. 중복 전달은 생략했습니다.";
        }

        return Current() ? ForwardWheel() : "";
    }

    internal static bool NeedsPreview(ShortsWheelContext context, Point mapped, IntPtr foreground) =>
        foreground != context.Source && NativeMethods.GetAncestor(NativeMethods.WindowFromPoint(mapped), 2) != context.Source &&
        ShortsWheelController.FindRenderer(context.Source, null) == IntPtr.Zero;
}
