using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace YoutubePIP.Windows;

// Keep the native menu's focus, keyboard, scrolling and item activation behavior.
internal sealed class PipMenuRenderer : ToolStripRenderer
{
    private static readonly Color Surface = Color.FromArgb(34, 35, 39);
    private static readonly Color Border = Color.FromArgb(76, 77, 84);
    private static readonly Color Ink = Color.FromArgb(240, 241, 244);
    private static readonly Color Muted = Color.FromArgb(156, 159, 170);
    private static readonly Color Hover = Color.FromArgb(72, 42, 53);

    internal static ContextMenuStrip Create()
    {
        var menu = new ContextMenuStrip();
        new PipMenuRenderer().Style(menu);
        return menu;
    }

    private void Style(ToolStripDropDownMenu menu)
    {
        menu.Renderer = this;
        menu.BackColor = Surface;
        menu.ForeColor = Ink;
        menu.ShowImageMargin = false;
        menu.ShowCheckMargin = true;
        menu.SizeChanged += (_, _) =>
        {
            if (menu.Width < 20 || menu.Height < 20 || menu.Disposing || menu.IsDisposed) return;
            using var path = NewSettingsPaint.Round(menu.ClientRectangle, 9 * menu.DeviceDpi / 96f);
            menu.Region = new Region(path);
        };
        menu.ItemAdded += (_, e) => StyleItem(e.Item);
        foreach (ToolStripItem item in menu.Items) StyleItem(item);
    }

    private void StyleItem(ToolStripItem? item)
    {
        if (item is not ToolStripMenuItem entry) return;
        int gap = Math.Max(4, entry.Font.Height / 4);
        entry.Padding = new Padding(0, gap, 0, gap);
        if (entry.HasDropDownItems && entry.DropDown is ToolStripDropDownMenu child)
            Style(child);
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        using var fill = new SolidBrush(Surface);
        e.Graphics.FillRectangle(fill, e.ToolStrip.ClientRectangle);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var size = e.ToolStrip.ClientSize;
        if (size.Width < 2 || size.Height < 2) return;
        using var path = NewSettingsPaint.Round(new RectangleF(.5f, .5f, size.Width - 1, size.Height - 1),
            9 * (e.ToolStrip?.DeviceDpi ?? 96) / 96f);
        using var line = new Pen(Border);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.DrawPath(line, path);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Enabled || !(e.Item.Selected || e.Item.Pressed)) return;
        float scale = (e.ToolStrip?.DeviceDpi ?? 96) / 96f;
        var bounds = new RectangleF(4 * scale, scale, e.Item.Width - 8 * scale, e.Item.Height - 2 * scale);
        if (bounds.Width < 12 * scale || bounds.Height < 12 * scale) return;
        using var shape = NewSettingsPaint.Round(bounds, 6 * scale);
        using var fill = new SolidBrush(Hover);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.FillPath(fill, shape);
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        bool shortcut = (e.TextFormat & TextFormatFlags.Right) != 0;
        var color = !e.Item.Enabled ? Muted : shortcut ? Color.FromArgb(192, 194, 204) :
            e.Item.Selected || e.Item.Pressed ? Color.White : Ink;
        // WinForms computes the text offset before the additional row padding.
        var bounds = new Rectangle(e.TextRectangle.Left, 0, e.TextRectangle.Width, e.Item.Height);
        TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, bounds, color,
            e.TextFormat | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        float d = (e.ToolStrip?.DeviceDpi ?? 96) / 96f;
        float x = 14 * d, y = e.Item.Height / 2f;
        using var check = new Pen(e.Item.Enabled ? NewSettingsPaint.Accent : Muted, 2 * d)
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.DrawLines(check, new PointF[] { new(x - 5*d, y), new(x - 1.5f*d, y + 3.5f*d), new(x + 5*d, y - 4*d) });
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        if (e.Direction is not (ArrowDirection.Left or ArrowDirection.Right))
        {
            e.ArrowColor = Ink;
            base.OnRenderArrow(e);
            return;
        }
        var box = e.ArrowRectangle;
        float x = box.Left + box.Width / 2f, y = box.Top + box.Height / 2f;
        float d = (e.Item?.Owner?.DeviceDpi ?? 96) / 96f;
        float dx = e.Direction == ArrowDirection.Left ? -2 * d : 2 * d;
        x -= dx;
        using var line = new Pen(e.Item?.Selected == true ? NewSettingsPaint.Accent : Muted, 1.5f * d)
            { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.DrawLines(line, new PointF[] { new(x - dx, y - 4*d), new(x + dx, y), new(x - dx, y + 4*d) });
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        int pad = 10 * (e.ToolStrip?.DeviceDpi ?? 96) / 96;
        using var pen = new Pen(Color.FromArgb(61, 62, 69));
        e.Graphics.DrawLine(pen, pad, e.Item.Height / 2, e.Item.Width - pad, e.Item.Height / 2);
    }
}
