using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace YoutubePIP.Windows;

/// <summary>Shared WinForms visual layer. Does not own or modify any settings.</summary>
internal static class SettingsTheme
{
    internal static readonly Color Background = Color.FromArgb(15, 21, 32);
    internal static readonly Color Elevated = Color.FromArgb(37, 49, 67);
    internal static readonly Color Border = Color.FromArgb(65, 81, 104);
    internal static readonly Color Text = Color.FromArgb(238, 244, 251);
    internal static readonly Color Muted = Color.FromArgb(166, 183, 201);
    internal static readonly Color Accent = Color.FromArgb(66, 211, 184);
    internal static readonly Color AccentDark = Color.FromArgb(23, 111, 107);

    internal static void Apply(Form form)
    {
        form.BackColor = Background;
        form.ForeColor = Text;
        form.Font = new Font("맑은 고딕", 9.5f);
        StyleRecursive(form);
    }

    internal static void StyleRecursive(Control parent)
    {
        foreach (Control control in parent.Controls)
        {
            if (control is Button button) StyleButton(button);
            StyleRecursive(control);
        }
    }

    internal static void StyleButton(Button b, bool primary = false)
    {
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.BorderColor = primary ? AccentDark : Border;
        b.BackColor = primary ? AccentDark : Elevated;
        b.ForeColor = Text;
        b.Cursor = Cursors.Hand;
        b.UseVisualStyleBackColor = false;
        b.Font = new Font("맑은 고딕", 9, FontStyle.Bold);
        b.MouseEnter -= ButtonEnter;
        b.MouseLeave -= ButtonLeave;
        b.MouseEnter += ButtonEnter;
        b.MouseLeave += ButtonLeave;
        b.Paint -= PaintButton;
        b.Paint += PaintButton;
        var oldRegion = b.Region;
        b.Region = null;
        oldRegion?.Dispose();
    }
    private static void ButtonEnter(object? sender, EventArgs e)
    {
        if (sender is Button b && b.Enabled) b.BackColor = Color.FromArgb(51, 79, 99);
    }
    private static void ButtonLeave(object? sender, EventArgs e)
    {
        if (sender is Button b) b.BackColor = b.Tag is "primary" ? AccentDark : Elevated;
    }
    private static void PaintButton(object? sender, PaintEventArgs e)
    {
        if (sender is not Button b || b.Width < 4 || b.Height < 4) return;
        var g = e.Graphics;
        g.Clear(b.Parent?.BackColor ?? Background);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool primary = b.Tag is "primary";
        bool hover = b.Enabled && b.ClientRectangle.Contains(b.PointToClient(Control.MousePosition));
        bool pressed = hover && (Control.MouseButtons & MouseButtons.Left) != 0;
        var bounds = new RectangleF(.5f, .5f, b.Width - 1f, b.Height - 1f);
        const float diameter = 12f;
        using var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        Color fill = primary ? AccentDark : Elevated;
        if (hover) fill = primary ? Color.FromArgb(27, 133, 122) : Color.FromArgb(46, 62, 82);
        if (pressed) fill = primary ? Color.FromArgb(19, 94, 91) : Color.FromArgb(30, 43, 60);
        using var brush = new SolidBrush(fill);
        using var outline = new Pen(b.Focused || hover ? Accent : primary ? AccentDark : Border, 1);
        g.FillPath(brush, path);
        g.DrawPath(outline, path);
        var textBounds = Rectangle.Inflate(b.ClientRectangle, -8, -2);
        if (pressed) textBounds.Offset(0, 1);
        TextRenderer.DrawText(g, b.Text, b.Font, textBounds, b.Enabled ? Text : Muted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }
    internal static void SetPrimary(Button button)
    {
        button.Tag = "primary";
        StyleButton(button, true);
    }
}
