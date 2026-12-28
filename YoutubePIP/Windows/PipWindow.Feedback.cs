using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using YoutubePIP.Native;
using YoutubePIP.Services;

namespace YoutubePIP.Windows;

public sealed partial class PipWindow
{
    private readonly System.Windows.Forms.Timer _hoverDelay = new() { Interval = 150 };
    private readonly System.Windows.Forms.Timer _pulseDelay = new() { Interval = 200 };
    private ClickPulse? _pulse;
    private Point? _hoverPoint;
    private int _hoverGeneration;
    private bool _probing, _hand;
    private string _sourceStatus = "";

    [DllImport("user32.dll")]
    private static extern bool IsHungAppWindow(IntPtr window);

    private void CheckSourceStatus()
    {
        if (_source == IntPtr.Zero) return;
        if (!SourceIsCurrent())
        {
            ClearSource(rememberBrowser: true);
            ShowNotice("원본 창 종료 · 창을 다시 선택하세요.");
            return;
        }
        string status = NativeMethods.IsIconic(_source) ? "원본 창 최소화 · 복원하면 다시 연결됩니다." :
            IsHungAppWindow(_source) ? "원본 창 응답 없음 · 조작 일시 중지" :
            !NativeMethods.IsWindowVisible(_source) ? "원본 창 숨김 · 조작 일시 중지" : "";
        if (status == _sourceStatus) return;
        _sourceStatus = status;
        _sourceGeneration++;
        _shortsContext = null;
        _shortsWheel?.CancelPending();
        CancelBrowserInput();
        if (status.Length == 0) ShowNotice("원본 창 연결이 복구됐습니다.");
        else Invalidate();
    }

    private void InitializeInputFeedback()
    {
        _pulseDelay.Tick += (_, _) => HidePulse();
        _hoverDelay.Tick += async (_, _) =>
        {
            _hoverDelay.Stop();
            if (!_probing) await RunInputOnUi(ProbePointer);
        };
        MouseMove += (_, e) =>
        {
            if (_hoverPoint == e.Location && e.Button == MouseButtons.None) return;
            ResetPointer();
            if (e.Button == MouseButtons.None && CanProbe && GetVideoRectangle().Contains(e.Location))
            {
                _hoverPoint = e.Location;
                _hoverDelay.Start();
            }
        };
        MouseLeave += (_, _) => ResetPointer();
        Move += (_, _) => ResetInputFeedback();
        Resize += (_, _) => ResetInputFeedback();
        Disposed += (_, _) =>
        {
            _hoverDelay.Dispose();
            _pulseDelay.Dispose();
            _pulse?.Dispose();
        };
    }

    private bool CanProbe => !_closing && !IsDisposed && !Disposing && _activeView && _sourceStatus.Length == 0 &&
        _addressForm == null && _browserInput == null && !_dispatchingClicks && _shortsWheel?.WorkerBusy != true &&
        _settings.WebtoonModeEnabled && !_settings.ClickThrough && !_selectingCrop && !_shortcutSettingsOpen &&
        _activePopup?.Visible != true;

    private void ResetPointer()
    {
        _hoverPoint = null;
        _hoverGeneration++;
        _hoverDelay.Stop();
        if (_hand && _hoveredAction == ToolbarAction.None && Cursor == Cursors.Hand) Cursor = Cursors.Default;
        _hand = false;
    }

    private void HidePulse()
    {
        _pulseDelay.Stop();
        if (_pulse is { Visible: true, IsDisposed: false }) _pulse.Hide();
    }

    private void ResetInputFeedback()
    {
        ResetPointer();
        HidePulse();
    }

    private void PulseClick(Point point)
    {
        ResetPointer();
        if (_closing || IsDisposed || !Visible) return;
        if (_pulse == null || _pulse.IsDisposed) _pulse = new ClickPulse();
        _pulse.Present(this, point);
        _pulseDelay.Stop();
        _pulseDelay.Start();
    }

    // One read-only hit test after the pointer rests. No polling or UIA
    // action, and no reuse of a hover result to route a later click.
    private async Task ProbePointer()
    {
        _probing = true;
        int generation = _hoverGeneration;
        try
        {
            Point point = Cursor.Position;
            if (!CanProbe || GetShortsContext(point) is not { } context || !SourceInputTarget.IsCurrent(context)) return;
            bool Current() => generation == _hoverGeneration && CanProbe && Cursor.Position == point &&
                GetShortsContext(point) == context && SourceInputTarget.IsCurrent(context);
            if (!ShortsWheelController.TryMapPoint(context, point, out var mapped) ||
                !NativeMethods.GetWindowRect(context.Source, out var window)) return;
            mapped.Offset(window.Left, window.Top);
            bool clickable;
            if (_shortsSourcePid != 0)
            {
                if (WebtoonNavigation.NeedsPreview(context, mapped, NativeMethods.GetForegroundWindow()))
                {
                    _shortsWheel?.ShowBrowserPreview();
                    for (int i = 0; i < 10; ++i)
                    {
                        await Task.Delay(20);
                        if (!Current()) return;
                        if (ShortsWheelController.FindRenderer(context.Source, null) != IntPtr.Zero) break;
                    }
                }
                var renderer = ShortsWheelController.FindRenderer(context.Source, mapped);
                _shortsWheel?.ExtendBrowserPreview();
                clickable = await Task.Run(() => renderer == IntPtr.Zero
                    ? BrowserControls.Inspect(context, mapped, out _) != null
                    : BrowserPageClick.CanInvoke(context, renderer, mapped));
                if (!Current() || ShortsWheelController.FindRenderer(context.Source, mapped) != renderer ||
                    !BrowserControls.TryMapScreen(context, point, out var now) || now != mapped) return;
            }
            else clickable = SourceInputTarget.IsButton(SourceInputTarget.Find(context, mapped, false));
            if (clickable && Current())
            {
                _hand = true;
                Cursor = Cursors.Hand;
            }
        }
        catch (Exception ex) { ShortsWheelTrace.Write($"HOVER unavailable={ex.GetType().Name}"); }
        finally
        {
            _probing = false;
            if (_hoverPoint != null && generation != _hoverGeneration && CanProbe && GetVideoRectangle().Contains(PointToClient(Cursor.Position)))
                _hoverDelay.Start();
        }
    }

    // The DWM thumbnail is composited over the form's paint surface.
    // A hollow, input-transparent owned ring stays above the video.
    private sealed class ClickPulse : Form
    {
        internal ClickPulse()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            AccessibleRole = AccessibleRole.ToolTip;
            BackColor = NewSettingsPaint.Accent;
            Opacity = .88;
        }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 0x20; return p; }
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST) { m.Result = -1; return; }
            base.WndProc(ref m);
        }
        internal void Present(PipWindow owner, Point point)
        {
            int r = Math.Max(8, owner.DeviceDpi / 9);
            int thickness = Math.Max(2, r / 4);
            Bounds = new Rectangle(point.X - r, point.Y - r, 2 * r, 2 * r);
            using var path = new GraphicsPath(FillMode.Alternate);
            path.AddEllipse(ClientRectangle);
            path.AddEllipse(Rectangle.Inflate(ClientRectangle, -thickness, -thickness));
            Region = new Region(path);
            if (!Visible) Show(owner);
        }
    }
}
