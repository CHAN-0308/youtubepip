using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Automation;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

internal enum PlaybackCommand { Inspect, Pause, Toggle, Backward, Forward }

internal static class YouTubePlayback
{
    private static string? Address(AutomationElement page) =>
        page.GetCurrentPropertyValue(ValuePattern.ValueProperty, true) as string;

    internal static bool Execute(ShortsWheelContext context, PlaybackCommand command, IntPtr original,
        CancellationToken token, Func<bool> confirm, out bool? paused)
    {
        paused = null;
        bool Current() => !token.IsCancellationRequested && NativeMethods.GetForegroundWindow() == original &&
            SourceInputTarget.IsCurrent(context);
        try
        {
            if (!Current()) return false;
            var root = AutomationElement.FromHandle(context.Source);
            var documents = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document);
            AutomationElement? page = null;
            // A cold Chromium window may initially expose only the accessibility host.
            for (int i = 0; i < 9 && Current(); i++)
            {
                page = root.FindFirst(TreeScope.Descendants, documents);
                if (page != null && !page.Current.IsOffscreen) break;
                if (token.WaitHandle.WaitOne(80)) return false;
            }
            if (page == null || page.Current.IsOffscreen || !Current()) return false;
            var address = Address(page);
            bool shorts = ShortsNavigation.IsFeedDocument(address);
            if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                uri.Host is not ("www.youtube.com" or "youtube.com" or "m.youtube.com") ||
                !(shorts || uri.AbsolutePath == "/watch" || uri.AbsolutePath.StartsWith("/live/", StringComparison.Ordinal)))
                return false;

            var player = shorts ? page : page.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "movie_player"));
            if (player == null || player.Current.IsOffscreen) return false;
            bool seek = command is PlaybackCommand.Backward or PlaybackCommand.Forward;
            var cache = new CacheRequest();
            cache.Add(AutomationElement.ClassNameProperty);
            cache.Add(AutomationElement.NameProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            cache.Add(AutomationElement.BoundingRectangleProperty);
            var buttons = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var sliders = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider);
            AutomationElement? target = null;
            string? clock = null;
            using (cache.Activate())
            {
                foreach (AutomationElement item in player.FindAll(TreeScope.Descendants,
                    seek ? new OrCondition(buttons, sliders) : buttons))
                {
                    if (item.Cached.IsOffscreen || item.Cached.BoundingRectangle.IsEmpty) continue;
                    var css = item.Cached.ClassName.Split(' ');
                    if (css.Contains("ytp-time-contents")) clock = item.Cached.Name;
                    if (seek ? !css.Contains("ytp-progress-bar") :
                        shorts ? Playing(item.Cached.Name) == null : !css.Contains("ytp-play-button")) continue;
                    if (target != null) return false;
                    target = item;
                }
            }
            if (target == null || !target.Current.IsEnabled || !Current()) return false;
            var bounds = target.Cached.BoundingRectangle;
            var point = new Point((int)(bounds.Left + bounds.Width / 2), (int)(bounds.Top + bounds.Height / 2));
            bool? before = seek ? null : Playing(target.Cached.Name);
            if (command == PlaybackCommand.Inspect)
            {
                paused = !before;
                return true;
            }
            if (seek)
            {
                if (!target.TryGetCurrentPattern(RangeValuePattern.Pattern, out var pattern)) return false;
                var range = ((RangeValuePattern)pattern).Current;
                if (range.Minimum != 0 || !double.IsFinite(range.Maximum) || range.Maximum <= 0 ||
                    bounds.Width < 10 || !double.IsFinite(range.Value)) return false;
                // Aim for the middle of the displayed second to avoid rounding down
                // on every repeated seek when a second spans multiple pixels.
                double time = Elapsed(clock, range.Maximum) + 0.5 ?? range.Value;
                double next = Math.Clamp(time + (command == PlaybackCommand.Forward ? 5 : -5), 0, range.Maximum);
                double offset = bounds.Width * next / range.Maximum;
                // UIA rounds the left edge down to a whole screen pixel.
                point.X = (int)bounds.Left + Math.Min((int)bounds.Width - 1,
                    (int)(bounds.Width >= range.Maximum ? Math.Ceiling(offset) : Math.Round(offset)));
            }
            else if (command == PlaybackCommand.Pause && before != true)
            {
                paused = !before;
                return true; // Never toggle a paused, ended or unknown player when hiding.
            }

            var renderer = ShortsWheelController.FindRenderer(context.Source, point);
            if (!Current() || !SourceInputTarget.BelongsToSource(context, renderer)) return false;
            bool Commit() => Current() && Address(page) == address && !target.Current.IsOffscreen &&
                target.Current.BoundingRectangle == bounds && target.Current.IsEnabled &&
                (command != PlaybackCommand.Pause || Playing(target.Current.Name) == true) &&
                ShortsWheelController.FindRenderer(context.Source, point) == renderer && confirm() && Current();
            using var guard = original == context.Source ? null : BrowserScrollGuard.TryEnter(context.Source);
            if (original != context.Source && guard == null) return false;
            // Prefer the button's own action: no pointer movement or keyboard focus.
            if (!seek && BrowserPageClick.Resolve(renderer, point, null, token, Environment.TickCount64 + 450) is { } hit &&
                hit.Element.get_accRole(hit.Child) is int role && role == (int)System.Windows.Forms.AccessibleRole.PushButton &&
                Playing(hit.Element.get_accName(hit.Child) ?? "") is bool playing)
            {
                if (command == PlaybackCommand.Pause && !playing) { paused = true; return true; }
                if (!Commit()) return false;
                hit.Element.accDoDefaultAction(hit.Child);
            }
            else if (!BrowserPageClick.ClickAt(renderer, point, token, Commit)) return false;
            if (!seek)
            {
                // The player can replace the button as soon as it changes state.
                paused = before;
                try
                {
                    for (int i = 0; i < 4 && !token.WaitHandle.WaitOne(55); i++)
                    {
                        if (Playing(target.Current.Name) is not bool now) break;
                        if (now != before || i == 3) { paused = !now; break; }
                    }
                }
                catch (ElementNotAvailableException) { }
                catch (COMException) { }
            }
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ElementNotAvailableException or
            COMException or ArgumentException or OperationCanceledException or TimeoutException) { return false; }
    }

    private static bool? Playing(string label) => label.Replace(" ", "").ToLowerInvariant() switch
    {
        "일시중지(k)" or "pause(k)" or "일시중지키보드단축키k" or "pausekeyboardshortcutk" => true,
        "재생(k)" or "play(k)" or "재생키보드단축키k" or "playkeyboardshortcutk" => false,
        _ => null
    };

    // Chromium can retain the old slider value after a seek. Prefer the displayed clock
    // only when its duration agrees with the slider's range.
    internal static double? Elapsed(string? clock, double duration)
    {
        static double? Seconds(string part)
        {
            var fields = Regex.Matches(part, "[0-9]+");
            if (fields.Count is < 1 or > 3) return null;
            double result = 0;
            foreach (Match field in fields)
            {
                if (!int.TryParse(field.Value, out int number)) return null;
                result = result * 60 + number;
            }
            return result;
        }
        if (clock?.Split('/') is not [var current, var total] || Seconds(total) is not double length ||
            Math.Abs(length - duration) > 1 || Seconds(current) is not double time || time > length) return null;
        return time;
    }
}
