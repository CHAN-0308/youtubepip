using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace YoutubePIP.Windows;

internal sealed class CropToolbar : Form
{
    private readonly CropButton _apply, _reset, _close;
    private float _scale;
    private int Px(int value) => (int)Math.Round(value * _scale);

    public CropToolbar(Action apply, Action reset, Action cancel)
    {
        Text = "YoutubePIP · 영역 선택";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(34, 35, 39);
        ForeColor = Color.White;
        DoubleBuffered = true;

        _reset = new CropButton("초기화");
        _apply = new CropButton("적용", primary: true) { Enabled = false };
        _close = new CropButton("닫기", close: true) { AccessibleName = "영역 선택 취소" };
        _apply.Click += (_, _) => apply();
        _reset.Click += (_, _) => reset();
        _close.Click += (_, _) => Close();
        Controls.AddRange(new Control[] { _reset, _apply, _close });
        AcceptButton = _apply;
        CancelButton = _close;
        FormClosed += (_, _) => cancel();
    }

    protected override bool ShowWithoutActivation => true;

    internal int FitToScreen(int dpi, int availableWidth)
    {
        float scale = Math.Min(dpi / 96f, Math.Max(156, availableWidth) / 260f);
        if (_scale != scale)
        {
            _scale = scale;
            ClientSize = new Size(Px(250), Px(132));
            _close.Bounds = new Rectangle(Px(210), Px(9), Px(30), Px(30));
            _reset.Bounds = new Rectangle(Px(15), Px(82), Px(106), Px(35));
            _apply.Bounds = new Rectangle(Px(129), Px(82), Px(106), Px(35));
            using var frame = NewSettingsPaint.Round(ClientRectangle, Px(12));
            Region = new Region(frame);
            Invalidate(true);
        }
        return Px(10);
    }

    public void SetHasSelection(bool hasSelection)
    {
        _apply.Enabled = hasSelection;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var frame = NewSettingsPaint.Round(new RectangleF(.5f, .5f, Width - 1, Height - 1), Px(12));
        using var border = new Pen(Color.FromArgb(76, 77, 84));
        g.DrawPath(border, frame);

        var state = g.Save();
        g.ScaleTransform(_scale, _scale);
        using var pen = new Pen(NewSettingsPaint.Accent, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        g.TranslateTransform(25, 25);
        for (int i = 0; i < 4; i++)
        {
            g.DrawLines(pen, new Point[] { new(-8, -3), new(-8, -8), new(-3, -8) });
            g.RotateTransform(90);
        }
        g.Restore(state);
        using var title = new Font("맑은 고딕", Px(15), FontStyle.Bold, GraphicsUnit.Pixel);
        using var body = new Font("맑은 고딕", Px(13), GraphicsUnit.Pixel);
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
        TextRenderer.DrawText(g, "영역 선택", title, new Rectangle(Px(43), Px(11), Px(154), Px(28)), ForeColor, flags);
        string hint = _apply.Enabled ? "다시 드래그하면 영역이 바뀝니다." : "PIP에서 원하는 영역을 드래그하세요.";
        TextRenderer.DrawText(g, hint, body, new Rectangle(Px(16), Px(44), Px(218), Px(25)),
            Color.FromArgb(203, 205, 212), flags);
    }

    private sealed class CropButton : Button
    {
        private readonly bool _primary, _close;
        private bool _hover;

        internal CropButton(string text, bool primary = false, bool close = false)
        {
            Text = text;
            _primary = primary;
            _close = close;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
            DoubleBuffered = true;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = Height / (_close ? 30f : 35f);
            bool hot = Enabled && (_hover || (Focused && ShowFocusCues));
            var color = _primary && Enabled ? (hot ? Color.FromArgb(231, 43, 79) : NewSettingsPaint.Accent)
                : hot ? Color.FromArgb(75, 77, 87) : Enabled ? Color.FromArgb(55, 57, 65) : Color.FromArgb(46, 47, 53);
            using var shape = NewSettingsPaint.Round(new RectangleF(.5f, .5f, Width - 1, Height - 1), 8 * s);
            using var fill = new SolidBrush(color);
            if (!_close || hot) g.FillPath(fill, shape);
            if (_close)
            {
                using var pen = new Pen(hot ? Color.White : Color.FromArgb(180, 182, 193), 1.6f * s);
                g.DrawLine(pen, 10*s, 10*s, 20*s, 20*s);
                g.DrawLine(pen, 20*s, 10*s, 10*s, 20*s);
            }
            else
            {
                using var font = new Font("맑은 고딕", 13*s, FontStyle.Bold, GraphicsUnit.Pixel);
                TextRenderer.DrawText(g, Text, font, ClientRectangle, Enabled ? Color.White : Color.FromArgb(140, 142, 153),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
        }
    }
}
