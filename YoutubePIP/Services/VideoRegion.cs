using System.Drawing;
using System.Windows.Automation;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

// Query only the selected window. UIA bounds are physical desktop pixels.
internal static class VideoRegion
{
    private static Condition Any(AutomationProperty property, params string[] values) =>
        new OrCondition(values.Select(value => (Condition)new PropertyCondition(property, value,
            PropertyConditionFlags.IgnoreCase)).ToArray());

    internal static Rectangle VisibleFrame(IntPtr source)
    {
        if (NativeMethods.DwmGetWindowAttribute(source, 9, out var frame,
            System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.RECT>()) == 0)
            return Rectangle.FromLTRB(frame.Left, frame.Top, frame.Right, frame.Bottom);
        return Rectangle.Empty;
    }

    internal static Rectangle Find(IntPtr source, Size full)
    {
        if (!NativeMethods.GetWindowRect(source, out var rect) || NativeMethods.IsIconic(source)) return Rectangle.Empty;
        var window = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        var visible = VisibleFrame(source);
        var root = AutomationElement.FromHandle(source);
        var players = new OrCondition(
            Any(AutomationElement.AutomationIdProperty, "movie_player", "shorts-player", "player-container-id"),
            Any(AutomationElement.NameProperty, "YouTube Video Player", "YouTube 동영상 플레이어", "YouTube 동영상 재생기"),
            Any(AutomationElement.ClassNameProperty, "html5-video-player", "video-stream html5-main-video"));
        var regions = new List<Rectangle>();
        foreach (AutomationElement player in root.FindAll(TreeScope.Descendants, players))
        {
            var bounds = VisibleBounds(player, window);
            if (bounds.IsEmpty) continue;
            // Prefer the player frame to its video child when their edges differ only by rounding.
            if (player.Current.AutomationId == "movie_player") regions.Insert(0, bounds);
            else regions.Add(bounds);
        }
        // Some providers expose the seek slider but omit the player name and HTML id.
        if (regions.Count == 0)
        {
            var sliders = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider);
            foreach (AutomationElement slider in root.FindAll(TreeScope.Descendants, sliders))
            {
                var seek = VisibleBounds(slider, window);
                if (seek.Width < 140) continue;
                bool seekLabel = slider.Current.Name.Trim().ToLowerInvariant() is
                    "seek slider" or "재생 탐색 슬라이더" or "탐색 슬라이더" or "동영상 탐색 슬라이더";
                var parent = slider;
                for (int i = 0; i < 6; i++)
                {
                    parent = TreeWalker.RawViewWalker.GetParent(parent);
                    if (parent == null || parent.Current.ControlType == ControlType.Document || Automation.Compare(parent, root)) break;
                    var box = VisibleBounds(parent, window);
                    // Whale can localize the seek label or omit it entirely.
                    var info = parent.Current;
                    bool playerFrame = info.AutomationId == "movie_player" ||
                        info.ClassName.Split(' ').Contains("html5-video-player");
                    if ((playerFrame || seekLabel) && box.Height >= 100 && box.Width >= seek.Width && box.Width <= seek.Width * 1.25 &&
                        seek.Top > box.Top + box.Height / 2 && box.Bottom - seek.Bottom is >= 0 and < 160)
                    {
                        regions.Add(box);
                        break;
                    }
                }
            }
        }
        return Map(regions, window, full, visible);
    }

    private static Rectangle VisibleBounds(AutomationElement element, Rectangle window)
    {
        if (element.Current.IsOffscreen) return Rectangle.Empty;
        var b = element.Current.BoundingRectangle;
        if (b.IsEmpty || !double.IsFinite(b.Width) || !double.IsFinite(b.Height)) return Rectangle.Empty;
        var area = Rectangle.FromLTRB((int)Math.Round(b.Left), (int)Math.Round(b.Top),
            (int)Math.Round(b.Right), (int)Math.Round(b.Bottom));
        // A partially scrolled player should not capture the browser toolbar.
        return window.Contains(area) ? area : Rectangle.Empty;
    }

    private static bool SameFrame(Rectangle a, Rectangle b)
    {
        // Chromium rounds the player and the nested video independently at fractional DPI.
        const int tolerance = 2;
        return Math.Abs(a.Left - b.Left) <= tolerance && Math.Abs(a.Top - b.Top) <= tolerance &&
               Math.Abs(a.Right - b.Right) <= tolerance && Math.Abs(a.Bottom - b.Bottom) <= tolerance;
    }

    internal static Rectangle Map(IEnumerable<Rectangle> candidates, Rectangle window, Size full, Rectangle visible)
    {
        if (window.Width <= 0 || window.Height <= 0 || full.Width <= 0 || full.Height <= 0) return Rectangle.Empty;
        // DwmQueryThumbnailSourceSize can report only the visible frame, but rcSource
        // still starts at GetWindowRect, including the invisible resize borders.
        bool visibleSize = full == visible.Size && window.Contains(visible);
        var viewport = visibleSize ? visible : window;
        var valid = candidates.Where(r => r.Width >= 120 && r.Height >= 90 && viewport.Contains(r))
            .Distinct().ToArray();
        if (valid.Length == 0) return Rectangle.Empty;
        var largest = valid.MaxBy(r => (long)r.Width * r.Height);
        var best = valid.First(r => SameFrame(r, largest));
        if (valid.Any(other => !best.Contains(other) && !SameFrame(best, other))) return Rectangle.Empty;
        if (visibleSize || full == window.Size)
        {
            best.Offset(-window.Left, -window.Top);
            return best;
        }
        int X(int x) => (int)Math.Round((x - window.Left) * (double)full.Width / window.Width);
        int Y(int y) => (int)Math.Round((y - window.Top) * (double)full.Height / window.Height);
        return Rectangle.FromLTRB(X(best.Left), Y(best.Top), X(best.Right), Y(best.Bottom));
    }
}
