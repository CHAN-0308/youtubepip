using System.Diagnostics;
using System.Drawing;
using YoutubePIP.Native;
using YoutubePIP.Services;

namespace YoutubePIP.Windows;

public sealed partial class PipWindow
{
    private bool _discordSource;
    private BrowserThumbnailPreview? _discordPreview;
    private long _nextDiscordRetry;

    private static bool IsDiscordProcess(uint pid)
    {
        if (pid == 0) return false;
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName.ToLowerInvariant() is "discord" or "discordptb" or "discordcanary";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private void ReleaseDiscordPreview()
    {
        _discordPreview?.Dispose();
        _discordPreview = null;
        _nextDiscordRetry = 0;
    }

    // Use the PIP's existing source check. Never activate, reposition or send
    // input to Discord. The preview hint can also wake unrelated Chromium tabs,
    // so only start it after Discord actually suspends its renderer.
    private void UpdateDiscordPreview()
    {
        if (!_discordSource || !_settings.KeepDiscordVideoActive || !_activeView ||
            _closing || !IsHandleCreated || !Visible || !NativeMethods.IsWindowVisible(Handle) ||
            NativeMethods.IsIconic(Handle) || _thumbnail == IntPtr.Zero ||
            _sourceStatus.Length != 0 || !SourceIsCurrent() || NativeMethods.IsIconic(_source) ||
            !NativeMethods.IsWindowVisible(_source) || NativeMethods.GetForegroundWindow() == _source)
        {
            ReleaseDiscordPreview();
            return;
        }

        bool rendering = ShortsWheelController.FindRenderer(_source, null) != IntPtr.Zero;
        if (_discordPreview == null && rendering) return;
        if (DiscordIsExposed())
        {
            ReleaseDiscordPreview();
            return;
        }
        // A taskbar preview ending can clear Chromium's hint. Only reissue
        // after the renderer disappears again, with a bounded retry rate.
        if (rendering || Environment.TickCount64 < _nextDiscordRetry) return;
        // A newly restored PIP can be visible before the desktop is ready.
        // Retry the first hint sooner, then back off on unsupported renderers.
        _nextDiscordRetry = Environment.TickCount64 + (_discordPreview == null ? 1100 : 3000);
        _discordPreview?.Dispose();
        _discordPreview = new BrowserThumbnailPreview(Handle);
        _discordPreview.Hold();
    }

    private bool DiscordIsExposed()
    {
        if (!NativeMethods.GetWindowRect(_source, out var bounds)) return true;
        int width = bounds.Right - bounds.Left, height = bounds.Bottom - bounds.Top;
        if (width <= 0 || height <= 0) return true;
        // Ignore the invisible resize borders. A single exposed content point
        // is enough to let the normal desktop rendering policy take over.
        for (int y = 1; y <= 9; y += 4)
        for (int x = 1; x <= 9; x += 4)
        {
            var point = new Point(bounds.Left + width * x / 10, bounds.Top + height * y / 10);
            if (NativeMethods.GetAncestor(NativeMethods.WindowFromPoint(point), 2) == _source) return true;
        }
        return false;
    }
}
