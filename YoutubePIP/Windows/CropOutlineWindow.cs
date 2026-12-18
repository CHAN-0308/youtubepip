using System.Drawing;
using System.Windows.Forms;
using YoutubePIP.Native;

namespace YoutubePIP.Windows;

// Four tiny, opaque top-level overlay windows. Unlike drawing into a transparent
// WinForms overlay, these solid borders are composed ABOVE the DWM thumbnail.
// They have no input and never intercept the mouse being used for cropping.
internal sealed class CropOutlineWindow : Form
{
    private readonly BorderSegment[] _edges = new BorderSegment[4];
    private Rectangle _selection;
    private Rectangle _screenBounds;
    private bool _shown;

    public CropOutlineWindow()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        ShowIcon = false;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-32000, -32000);
        Size = new Size(1, 1);
        Opacity = 0;
        TopMost = true;
        for (var i = 0; i < 4; i++) _edges[i] = new BorderSegment();
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= (int)(NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_LAYERED) | 0x08000000 | 0x00000080;
            return cp;
        }
    }

    public void SetSelection(Rectangle rect, Rectangle screenBounds)
    {
        if (_selection == rect && _screenBounds == screenBounds) return;
        _selection = rect;
        _screenBounds = screenBounds;
        RenderEdges();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!_shown)
        {
            _shown = true;
            foreach (var edge in _edges) edge.Show(Owner);
        }
        RenderEdges();
    }

    private void RenderEdges()
    {
        if (!_shown || Owner is null || Owner.IsDisposed) return;
        var visible = _selection.Width >= 2 && _selection.Height >= 2;
        if (!visible)
        {
            foreach (var edge in _edges) edge.Hide();
            return;
        }
        // Stored bounds are the PIP client rectangle in screen coordinates.
        // Selection is relative to that client rectangle.
        var x = _screenBounds.Left + _selection.Left;
        var y = _screenBounds.Top + _selection.Top;
        var w = _selection.Width;
        var h = _selection.Height;
        int thickness = Math.Min(3, Math.Min(w, h));
        var frames = new[]
        {
            new Rectangle(x, y, w, thickness),
            new Rectangle(x, y + h - thickness, w, thickness),
            new Rectangle(x, y, thickness, h),
            new Rectangle(x + w - thickness, y, thickness, h)
        };
        // Move all four edges in one compositor update without activation or
        // repeatedly changing their z-order during mouse capture.
        IntPtr batch = NativeMethods.BeginDeferWindowPos(4);
        bool batched = batch != IntPtr.Zero;
        for (var i = 0; i < 4 && batched; i++)
        {
            var frame = frames[i];
            batch = NativeMethods.DeferWindowPos(batch, _edges[i].Handle, IntPtr.Zero,
                frame.X, frame.Y, frame.Width, frame.Height, 0x0014 | 0x0200);
            batched = batch != IntPtr.Zero;
        }
        if (batched) batched = NativeMethods.EndDeferWindowPos(batch);
        for (var i = 0; i < 4; i++)
        {
            if (!batched && _edges[i].Bounds != frames[i]) _edges[i].Bounds = frames[i];
            if (!_edges[i].Visible) _edges[i].Show(Owner);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) foreach (var edge in _edges) edge.Dispose();
        base.Dispose(disposing);
    }

    private sealed class BorderSegment : Form
    {
        public BorderSegment()
        {
            DoubleBuffered = true;
            BackColor = Color.FromArgb(255, 63, 76);
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            ShowIcon = false;
            TopMost = true;
        }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= (int)NativeMethods.WS_EX_TRANSPARENT | 0x08000000 | 0x00000080;
                return cp;
            }
        }
    }
}
