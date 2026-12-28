using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace YoutubePIP.Windows;

internal static class NewSettingsPaint
{
    internal static readonly Color Accent = ColorTranslator.FromHtml("#FF385C");
    internal static GraphicsPath Round(RectangleF bounds, float radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0) { path.AddRectangle(bounds); return path; }
        float d = radius * 2;
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90); path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90); path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90); path.CloseFigure(); return path;
    }
}

// CheckBox semantics retain native keyboard and screen-reader state, with custom visuals.
internal sealed class NewSettingsToggle : CheckBox
{
    public NewSettingsToggle()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AutoSize = false; Height = 42; Cursor = Cursors.Hand; AccessibleRole = AccessibleRole.CheckButton;
        CheckedChanged += (_, _) => Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias; e.Graphics.Clear(BackColor);
        if (Width <= 4 || Height <= 4) return;
        // Fit the entire track inside the actual client bounds at any DPI.
        float s = Math.Min(DeviceDpi / 96f, Math.Min((Width-4)/46f,(Height-4)/26f));
        var track = new RectangleF((Width-46*s)/2,(Height-26*s)/2,46*s,26*s);
        using var shape = NewSettingsPaint.Round(track, 13 * s);
        using var fill = new SolidBrush(Checked ? NewSettingsPaint.Accent : Color.FromArgb(135, 135, 135)); e.Graphics.FillPath(fill, shape);
        using var white = new SolidBrush(Color.White);
        e.Graphics.FillEllipse(white, track.X + (Checked ? 23 : 3) * s, track.Y + 3 * s, 20 * s, 20 * s);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(0, 0, Width - 1, Height - 1));
    }
}

internal sealed class NewSettingsButton : Button
{
    internal string? Icon { get; set; }
    internal float CornerRadius { get; set; } = 10;
    internal bool Primary { get; set; }
    internal bool Selected { get; set; }
    internal bool HasError { get; set; }
    private bool _hover;
    public NewSettingsButton()
    {
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand; UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Color.White); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        float s = DeviceDpi / 96f;
        var bounds = new RectangleF(1, 1, Width - 3, Height - 3);
        bool iconButton = Icon is not null;
        if (iconButton)
        {
            float side = Math.Max(1, Math.Min(Math.Min(Width, Height) - 4, 40 * s));
            bounds = new RectangleF((Width-side)/2, (Height-side)/2, side, side);
        }
        using var path = NewSettingsPaint.Round(bounds, iconButton ? Math.Min(6*s,bounds.Height/2) : Math.Min(CornerRadius*s,(Height-3)/2f));
        Color bg = !Enabled ? Color.FromArgb(235, 235, 235) : HasError ? Color.FromArgb(255, 237, 241) : Primary ? (_hover ? Color.FromArgb(226, 38, 75) : NewSettingsPaint.Accent) : Selected ? Color.FromArgb(255, 237, 241) : _hover ? Color.FromArgb(238, 238, 238) : BackColor;
        // Icon buttons never paint a resting surface, regardless of BackColor.
        if (!iconButton || (_hover && Enabled))
        {
            using var brush = new SolidBrush(iconButton ? Color.FromArgb(238,238,238) : bg);
            e.Graphics.FillPath(brush, path);
        }
        using var pen = new Pen(HasError ? Color.FromArgb(180, 25, 55) : NewSettingsPaint.Accent);
        if ((Selected || HasError) && !iconButton) e.Graphics.DrawPath(pen, path);
        var ink = !Enabled ? Color.FromArgb(115, 115, 115) : HasError ? Color.FromArgb(180, 25, 55) : Primary ? Color.White : Color.FromArgb(34, 34, 34);
        if (Icon is not null) DrawIcon(e.Graphics, ink);
        else { using var bold = new Font(Font, FontStyle.Bold); var caption = new Rectangle((int)(8*s), 2, Math.Max(1,Width-(int)(16*s)), Math.Max(1,Height-4)); TextRenderer.DrawText(e.Graphics,Text,bold,caption,ink,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine); }
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle,-5,-5));
    }
    private void DrawIcon(Graphics g, Color color)
    {
        var state = g.Save();
        float size = Math.Min(22 * DeviceDpi / 96f, Math.Min(Width, Height) - 12);
        g.TranslateTransform((Width-size)/2, (Height-size)/2); g.ScaleTransform(size/24,size/24);
        using var pen = new Pen(color,2.4f) { StartCap=LineCap.Round,EndCap=LineCap.Round,LineJoin=LineJoin.Round };
        g.DrawLine(pen, 6, 6, 18, 18);
        g.DrawLine(pen, 18, 6, 6, 18);
        g.Restore(state);
    }

}

internal sealed class OpacitySlider : Control
{
    internal int Minimum { get; init; } = 10;
    internal int Maximum { get; init; } = 100;
    internal int Step { get; init; } = 1;
    private int _value = 100;
    internal event EventHandler? ValueChanged;
    internal int Value
    {
        get => _value;
        set
        {
            int next = Math.Clamp(value, Minimum, Maximum);
            if (_value == next) return;
            _value = next;
            AccessibleDescription = $"{next}%";
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    internal OpacitySlider()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Cursor = Cursors.Hand;
        TabStop = true;
        Dock = DockStyle.Fill;
        Size = new Size(150, 36);
        Margin = new Padding(24, 0, 0, 0);
        AccessibleRole = AccessibleRole.Slider;
        AccessibleDescription = "100%";
    }

    private int Inset => Math.Max(8, 10 * DeviceDpi / 96);
    private void Pick(int x) => Value = Minimum + Step * (int)Math.Round((x - Inset) * (double)(Maximum - Minimum) / (Step * Math.Max(1, Width - 2 * Inset)));
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left) { Focus(); Capture = true; Pick(e.X); }
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Capture && e.Button == MouseButtons.Left) Pick(e.X);
    }
    protected override bool IsInputKey(Keys key) => key is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Home or Keys.End || base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        Value = e.KeyCode switch
        {
            Keys.Left or Keys.Down => Value - Step, Keys.Right or Keys.Up => Value + Step,
            Keys.Home => Minimum, Keys.End => Maximum, _ => Value
        };
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        float radius = Inset * .78f, y = Height / 2f;
        float x = Inset + (Width - 2 * Inset) * (Value - Minimum) / (float)(Maximum - Minimum);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(Color.FromArgb(226,226,226), Inset * .45f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLine(pen, Inset, y, Width - Inset, y);
        pen.Color = NewSettingsPaint.Accent;
        g.DrawLine(pen, Inset, y, x, y);
        using var fill = new SolidBrush(NewSettingsPaint.Accent);
        g.FillEllipse(fill, x-radius, y-radius, 2*radius, 2*radius);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
    }
}
