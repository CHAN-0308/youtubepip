using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

internal enum PlaybackCommand { Inspect, Pause, Toggle, Backward, Forward, Resume }

internal sealed record PausedVideo(ShortsWheelContext Context, string Address, int[] Document, int[] Player)
{
    internal bool Matches(ShortsWheelContext context, string address, int[] document, int[] player) =>
        Context == context && Address == address && Document.SequenceEqual(document) && Player.SequenceEqual(player);
}

internal static class YouTubePlayback
{
    private static string? Address(AutomationElement page) =>
        page.GetCurrentPropertyValue(ValuePattern.ValueProperty, true) as string;

    internal static bool Execute(ShortsWheelContext context, PlaybackCommand command, IntPtr original,
        CancellationToken token, Func<bool> confirm, PausedVideo? resume, out bool? paused, out PausedVideo? stopped)
    {
        paused = null;
        stopped = null;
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
            if (command == PlaybackCommand.Resume && (resume == null ||
                !resume.Matches(context, address!, page.GetRuntimeId(), player.GetRuntimeId()))) return false;
            bool seek = command is PlaybackCommand.Backward or PlaybackCommand.Forward;
            if (seek && shorts) return false;
            var cache = new CacheRequest();
            cache.Add(AutomationElement.ClassNameProperty);
            cache.Add(AutomationElement.NameProperty);
            cache.Add(AutomationElement.IsOffscreenProperty);
            cache.Add(AutomationElement.BoundingRectangleProperty);
            var buttons = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button);
            var sliders = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Slider);
            AutomationElement? target = null;
            using (cache.Activate())
            {
                foreach (AutomationElement item in player.FindAll(TreeScope.Descendants,
                    seek ? sliders : buttons))
                {
                    if (item.Cached.IsOffscreen || item.Cached.BoundingRectangle.IsEmpty) continue;
                    var css = item.Cached.ClassName.Split(' ');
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
            // Automatic actions are conditional. A toggle on an already changed
            // player would do the opposite of what the user asked for.
            bool? requiredPlaying = command switch
            {
                PlaybackCommand.Pause => true,
                PlaybackCommand.Resume => false,
                _ => null
            };
            if (requiredPlaying.HasValue && before != requiredPlaying)
            {
                paused = !before;
                return true;
            }

            var candidate = command == PlaybackCommand.Pause
                ? new PausedVideo(context, address!, page.GetRuntimeId(), player.GetRuntimeId()) : null;
            var renderer = ShortsWheelController.FindRenderer(context.Source, point);
            if (!Current() || !SourceInputTarget.BelongsToSource(context, renderer)) return false;
            bool Commit() => Current() && Address(page) == address && !target.Current.IsOffscreen &&
                target.Current.BoundingRectangle == bounds && target.Current.IsEnabled &&
                (!requiredPlaying.HasValue || Playing(target.Current.Name) == requiredPlaying) &&
                ShortsWheelController.FindRenderer(context.Source, point) == renderer && confirm() && Current();
            using var guard = original == context.Source ? null : BrowserScrollGuard.TryEnter(context.Source);
            if (original != context.Source && guard == null) return false;
            if (seek)
            {
                // Only address the verified YouTube window. Never turn a
                // transport command into Ctrl+L or Ctrl+J in the browser.
                if (ModifiersDown() || !Commit()) return false;
                // A newly opened tab can still route keys to the address bar.
                // Select only the verified player slider, never invoke or click it.
                var slider = BrowserPageClick.Resolve(renderer, point, null, token, Environment.TickCount64 + 350);
                if (slider is { } item &&
                    item.Element.get_accRole(item.Child) is int sliderRole &&
                    sliderRole == (int)System.Windows.Forms.AccessibleRole.Slider)
                {
                    if (!Commit()) return false;
                    item.Element.accSelect(1 /* SELFLAG_TAKEFOCUS */, item.Child);
                    if (token.WaitHandle.WaitOne(60)) return false;
                }
                if (!Commit() || ModifiersDown()) return false;
                bool forward = command == PlaybackCommand.Forward;
                // Deliver YouTube's L/J key events without queuing WM_CHAR in a
                // browser text field. Never inject keys into the active desktop.
                int key = forward ? 'L' : 'J';
                int scan = forward ? 0x00260001 : 0x00240001;
                bool down = SendMessageTimeout(context.Source, 0x0100, key, scan, 2, 180, out _) != 0;
                bool sent = SendMessageTimeout(context.Source, 0x0101, key, scan | unchecked((int)0xC0000000),
                    2, 180, out _) != 0 && down;
                Thread.Sleep(130);
                return sent;
            }
            // Prefer the button's own action: no pointer movement or keyboard focus.
            if (BrowserPageClick.Resolve(renderer, point, null, token, Environment.TickCount64 + 450) is { } hit &&
                hit.Element.get_accRole(hit.Child) is int role && role == (int)System.Windows.Forms.AccessibleRole.PushButton &&
                Playing(hit.Element.get_accName(hit.Child) ?? "") is bool playing)
            {
                if (requiredPlaying.HasValue && playing != requiredPlaying) { paused = !playing; return true; }
                if (!Commit()) return false;
                hit.Element.accDoDefaultAction(hit.Child);
            }
            else if (!BrowserPageClick.ClickAt(renderer, point, token, Commit)) return false;
            // The player can replace the button as soon as it changes state.
            paused = before;
            try
            {
                int attempts = requiredPlaying.HasValue ? 9 : 4;
                for (int i = 0; i < attempts && !token.WaitHandle.WaitOne(55); i++)
                {
                    if (Playing(target.Current.Name) is not bool now) continue;
                    paused = !now;
                    if (now == before) continue;
                    // Only a confirmed playing -> paused transition can be resumed.
                    if (candidate != null && !now && Address(page) == address) stopped = candidate;
                    break;
                }
            }
            catch (ElementNotAvailableException) { }
            catch (COMException) { }
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ElementNotAvailableException or
            COMException or ArgumentException or OperationCanceledException or TimeoutException) { return false; }
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    internal static bool ModifiersDown() => GetAsyncKeyState(0x10) < 0 || GetAsyncKeyState(0x11) < 0 ||
        GetAsyncKeyState(0x12) < 0 || GetAsyncKeyState(0x5B) < 0 || GetAsyncKeyState(0x5C) < 0;

    [DllImport("user32.dll")]
    private static extern nint SendMessageTimeout(nint window, int message, nint wParam, nint lParam,
        uint flags, uint timeout, out nint result);

    private static bool? Playing(string label) => label.Replace(" ", "").ToLowerInvariant() switch
    {
        "일시중지(k)" or "pause(k)" or "일시중지키보드단축키k" or "pausekeyboardshortcutk" => true,
        "재생(k)" or "play(k)" or "재생키보드단축키k" or "playkeyboardshortcutk" => false,
        _ => null
    };
}
