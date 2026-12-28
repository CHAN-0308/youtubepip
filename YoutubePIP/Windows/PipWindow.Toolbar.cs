using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using YoutubePIP.Services;

namespace YoutubePIP.Windows;

public sealed partial class PipWindow
{
    private enum ToolbarAction { None, Choose, Fit, Playback, Control, Settings }
    private Rectangle _windowButton, _videoFitButton, _playbackButton, _sourceControlButton, _gearButton;
    private readonly System.Windows.Forms.Timer _toolbarHoverTimer = new() { Interval = 500 };
    private ToolbarAction _hoveredAction;
    private ToolbarHint? _toolbarTip;

    private ToolbarAction ToolbarHit(Point point) =>
        _windowButton.Contains(point) ? ToolbarAction.Choose :
        _videoFitButton.Contains(point) ? ToolbarAction.Fit :
        _playbackButton.Contains(point) ? ToolbarAction.Playback :
        _sourceControlButton.Contains(point) ? ToolbarAction.Control :
        _gearButton.Contains(point) ? ToolbarAction.Settings : ToolbarAction.None;

    private Rectangle ToolbarBounds(ToolbarAction action) => action switch
    {
        ToolbarAction.Choose => _windowButton,
        ToolbarAction.Fit => _videoFitButton,
        ToolbarAction.Playback => _playbackButton,
        ToolbarAction.Control => _sourceControlButton,
        ToolbarAction.Settings => _gearButton,
        _ => Rectangle.Empty
    };

    private bool TryToolbarClick(Point point)
    {
        var action = ToolbarHit(point);
        if (action == ToolbarAction.None) return false;
        if (!CanUseToolbar) return true;
        DismissToolbarHint();
        switch (action)
        {
            case ToolbarAction.Choose:
                ShowPopup(PointToScreen(new Point(_windowButton.Right, _windowButton.Top - 3)), windowsOnly: true);
                break;
            case ToolbarAction.Fit:
                FitVideoFromButton();
                break;
            case ToolbarAction.Playback:
                RequestPlayback(PlaybackCommand.Toggle);
                break;
            case ToolbarAction.Control:
                if (_sourcePid == 0 || !SourceIsCurrent()) ShowNotice("먼저 복제할 창을 선택하세요.");
                else ToggleSourceControl();
                break;
            case ToolbarAction.Settings:
                OpenSettings();
                break;
        }
        return true;
    }

    private (string Title, string Description) DescribeAction(ToolbarAction action) => action switch
    {
        ToolbarAction.Choose => ("창 선택", "PIP에 표시할 창을 선택합니다."),
        ToolbarAction.Fit => ("영상 자동 맞춤", _shortsSourcePid == 0 ? "지원 브라우저를 연결한 뒤 눌러 주세요." :
            _pendingFitRevision == _cropRevision ? "다시 누르면 영상 찾기를 취소합니다." :
            _settings.CropFromVideoFit ? (_beforeVideoFit.HasValue ? "맞춤 전 화면으로 돌아갑니다." : "전체 창으로 돌아갑니다.") :
            "영상에 맞추고 다시 누르면 돌아갑니다."),
        ToolbarAction.Playback => ("재생 / 일시정지", _shortsSourcePid == 0 ? "유튜브가 열린 브라우저를 선택하세요." :
            "선택한 창의 유튜브 영상을 멈추거나 다시 재생합니다."),
        ToolbarAction.Control => ("조작 모드", _sourcePid == 0 ? "먼저 복제할 창을 선택하세요." :
            _settings.WebtoonModeEnabled ? "원본 창으로 클릭과 휠 전달을 끕니다." : "원본 창에 클릭과 휠을 전달합니다."),
        ToolbarAction.Settings => ("설정", "PIP 기능과 단축키를 설정합니다."),
        _ => ("", "")
    };

    // Non-activating hints are owned windows, but should never block global shortcuts.
    private bool HasOpenDialog => OwnedForms.Any(f => f.Visible && f.AccessibleRole != AccessibleRole.ToolTip);

    private bool CanUseToolbar => _activeView && !_closing && !_selectingCrop && !_settings.ClickThrough &&
        !_shortcutSettingsOpen && _activePopup?.Visible != true && Visible && WindowState == FormWindowState.Normal;

    private void InitializeToolbarHover()
    {
        MouseMove += (_, e) =>
        {
            var action = CanUseToolbar && e.Button == MouseButtons.None ? ToolbarHit(e.Location) : ToolbarAction.None;
            if (action == _hoveredAction) return;
            ClearToolbarHover();
            if (action == ToolbarAction.None) return;
            _hoveredAction = action;
            if (action == ToolbarAction.Playback && _shortsSourcePid != 0 && _playbackPending == 0)
                RequestPlayback(PlaybackCommand.Inspect);
            Cursor = Cursors.Hand;
            Invalidate(Rectangle.Inflate(ToolbarBounds(action), 3, 1));
            _toolbarHoverTimer.Start();
        };
        _toolbarHoverTimer.Tick += (_, _) =>
        {
            _toolbarHoverTimer.Stop();
            if (_hoveredAction == ToolbarAction.None || !CanUseToolbar) return;
            _toolbarTip ??= new ToolbarHint();
            _toolbarTip.Present(this, RectangleToScreen(ToolbarBounds(_hoveredAction)), _hoveredAction);
        };
        MouseLeave += (_, _) => ClearToolbarHover();
        MouseDown += (_, _) => DismissToolbarHint();
        Move += (_, _) => ClearToolbarHover();
        Resize += (_, _) => ClearToolbarHover();
        Deactivate += (_, _) => ClearToolbarHover();
        VisibleChanged += (_, _) => ClearToolbarHover();
        Disposed += (_, _) =>
        {
            _toolbarHoverTimer.Dispose();
            _toolbarTip?.Dispose();
        };
    }

    private void DismissToolbarHint()
    {
        _toolbarHoverTimer.Stop();
        if (_toolbarTip is { Visible: true }) _toolbarTip.Hide();
    }

    private void ClearToolbarHover()
    {
        if (_hoveredAction == ToolbarAction.None) return;
        var bounds = ToolbarBounds(_hoveredAction);
        _hoveredAction = ToolbarAction.None;
        DismissToolbarHint();
        if (Cursor == Cursors.Hand) Cursor = Cursors.Default;
        Invalidate(Rectangle.Inflate(bounds, 3, 1));
    }

    private void DrawToolbar(Graphics g, int top, int height)
    {
        Rectangle Slot(int offset) => new(ClientSize.Width - 44 - 37 * offset, top + (height - 28) / 2, 32, 28);
        _windowButton = Slot(4);
        _videoFitButton = Slot(3);
        _playbackButton = Slot(2);
        _sourceControlButton = Slot(1);
        _gearButton = Slot(0);
        var accent = NewSettingsPaint.Accent;
        var muted = Color.FromArgb(143, 147, 156);
        Draw(ToolbarAction.Choose, accent);
        Draw(ToolbarAction.Fit, CanFitVideo ? accent : muted);
        Draw(ToolbarAction.Playback, _shortsSourcePid == 0 ? muted : accent);
        Draw(ToolbarAction.Control, _sourcePid == 0 ? muted :
            _settings.WebtoonModeEnabled ? accent : Color.FromArgb(222, 224, 230));
        Draw(ToolbarAction.Settings, accent);

        void Draw(ToolbarAction action, Color color)
        {
            var rect = ToolbarBounds(action);
            if ((action == ToolbarAction.Control && _settings.WebtoonModeEnabled) ||
                (action == ToolbarAction.Fit && _settings.CropFromVideoFit))
            {
                using var badge = NewSettingsPaint.Round(Rectangle.Inflate(rect, -1, -1), 7);
                using var tint = new SolidBrush(Color.FromArgb(44, accent));
                g.FillPath(tint, badge);
            }
            DrawToolbarIcon(g, action, rect.Left + 16, rect.Top + 14, color, action == _hoveredAction, _playbackPaused);
        }
    }

    private static void DrawToolbarIcon(Graphics g, ToolbarAction action, int x, int y, Color color, bool hover, bool paused)
    {
        using var icon = new GraphicsPath();
        switch (action)
        {
            case ToolbarAction.Choose:
                // Two overlapping windows, with the back outline interrupted at the front window.
                icon.AddArc(x - 11, y, 4, 4, 90, 90);
                icon.AddArc(x - 11, y - 9, 4, 4, 180, 90);
                icon.AddArc(x + 2, y - 9, 4, 4, 270, 90);
                using (var front = NewSettingsPaint.Round(new RectangleF(x - 6, y - 4, 17, 13), 2.5f))
                    icon.AddPath(front, false);
                break;
            case ToolbarAction.Fit:
                using (var outline = NewSettingsPaint.Round(new RectangleF(x - 12, y - 8, 24, 16), 4))
                    icon.AddPath(outline, false);
                icon.AddPolygon(new[] { new Point(x - 2, y - 4), new Point(x + 4, y), new Point(x - 2, y + 4) });
                break;
            case ToolbarAction.Playback when paused:
                icon.AddPolygon(new[] { new Point(x - 6, y - 9), new Point(x + 9, y), new Point(x - 6, y + 9) });
                break;
            case ToolbarAction.Playback:
                using (var left = NewSettingsPaint.Round(new RectangleF(x - 7, y - 9, 4, 18), 1.5f))
                using (var right = NewSettingsPaint.Round(new RectangleF(x + 3, y - 9, 4, 18), 1.5f))
                {
                    icon.AddPath(left, false);
                    icon.AddPath(right, false);
                }
                break;
            case ToolbarAction.Control:
                icon.AddPolygon(new PointF[] {
                    new(x - 6, y - 6), new(x + 10, y), new(x + 4, y + 2), new(x + 9, y + 7),
                    new(x + 6, y + 10), new(x + 1, y + 5), new(x - 1, y + 10)
                });
                icon.StartFigure();
                icon.AddLine(x - 10, y, x - 8, y - 1);
                icon.StartFigure();
                icon.AddLine(x - 1, y - 9, x, y - 11);
                break;
            case ToolbarAction.Settings:
                // A single scalloped outline leaves the hub and the gaps between teeth clear.
                var rim = new PointF[8 * 4];
                for (int tooth = 0; tooth < 8; tooth++)
                {
                    double angle = tooth * Math.PI / 4;
                    PointF At(double offset, double radius) => new(
                        x + (float)(Math.Cos(angle + offset) * radius),
                        y + (float)(Math.Sin(angle + offset) * radius));
                    rim[4 * tooth] = At(-0.25, 8.2);
                    rim[4 * tooth + 1] = At(-0.16, 10.8);
                    rim[4 * tooth + 2] = At(0.16, 10.8);
                    rim[4 * tooth + 3] = At(0.25, 8.2);
                }
                icon.AddPolygon(rim);
                icon.AddEllipse(x - 3.5f, y - 3.5f, 7, 7);
                break;
        }
        if (hover)
        {
            using var halo = new Pen(Color.FromArgb(12, color), 11) { LineJoin = LineJoin.Round };
            g.DrawPath(halo, icon);
            halo.Color = Color.FromArgb(22, color);
            halo.Width = 8;
            g.DrawPath(halo, icon);
            halo.Color = Color.FromArgb(44, color);
            halo.Width = 5;
            g.DrawPath(halo, icon);
            color = ControlPaint.Light(color, 0.2f);
        }
        using var pen = new Pen(color, 2) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawPath(pen, icon);
    }

    private sealed class ToolbarHint : Form
    {
        private ToolbarAction _action;
        private string _heading = "";
        private string _description = "";
        private float _scale;

        internal ToolbarHint()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.FromArgb(34, 35, 39);
            AccessibleRole = AccessibleRole.ToolTip;
            DoubleBuffered = true;
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x80, WS_EX_TRANSPARENT = 0x20;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST) { m.Result = (IntPtr)(-1); return; } // HTTRANSPARENT
            base.WndProc(ref m);
        }

        private int Px(int value) => (int)Math.Round(value * _scale);

        internal void Present(PipWindow owner, Rectangle button, ToolbarAction action)
        {
            _action = action;
            (_heading, _description) = owner.DescribeAction(action);
            AccessibleName = _heading + ". " + _description;
            _scale = owner.DeviceDpi / 96f;
            var area = Screen.FromRectangle(button).WorkingArea;
            int width = Px(270), height = Px(68), gap = Px(7);
            int x = button.Right + Px(8) - width;
            int y = button.Top - gap - height;
            if (y < area.Top) y = button.Bottom + gap;
            Bounds = new Rectangle(Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width)),
                Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height)), width, height);
            using var frame = NewSettingsPaint.Round(ClientRectangle, Px(10));
            Region = new Region(frame);
            Show(owner);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var frame = NewSettingsPaint.Round(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Px(10));
            using var border = new Pen(Color.FromArgb(77, 78, 85));
            g.DrawPath(border, frame);
            var state = g.Save();
            g.ScaleTransform(_scale, _scale);
            DrawToolbarIcon(g, _action, 26, 21, NewSettingsPaint.Accent, false, Owner is PipWindow pip && pip._playbackPaused);
            g.Restore(state);
            using var title = new Font("맑은 고딕", Px(14), FontStyle.Bold, GraphicsUnit.Pixel);
            using var body = new Font("맑은 고딕", Px(13), FontStyle.Regular, GraphicsUnit.Pixel);
            const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, _heading, title, new Rectangle(Px(47), Px(9), Width - Px(58), Px(23)),
                Color.White, flags);
            TextRenderer.DrawText(g, _description, body, new Rectangle(Px(14), Px(33), Width - Px(26), Px(24)),
                Color.FromArgb(203, 205, 212), flags);
        }
    }
}
