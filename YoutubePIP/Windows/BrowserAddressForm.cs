using System.Drawing;
using System.Windows.Forms;

namespace YoutubePIP.Windows;

internal sealed class BrowserAddressForm : Form
{
    private readonly TextBox _input;
    private readonly Button _go;
    internal bool Submitting { get; private set; }
    internal event Action<string>? Submitted;
    internal event Action? Cancelled;

    internal BrowserAddressForm(Rectangle video, Point click, int dpi, string address)
    {
        Text = "PIP 주소 입력";
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Color.FromArgb(35, 39, 47);
        int ScalePx(int px) => (int)Math.Round(px * dpi / 96.0);
        Rectangle work = Screen.FromPoint(click).WorkingArea;
        int w = Math.Min(work.Width, Math.Clamp(video.Width - ScalePx(16), ScalePx(308), ScalePx(680)));
        int h = ScalePx(46);
        Bounds = new Rectangle(Math.Clamp(video.Left + (video.Width - w) / 2, work.Left, work.Right - w),
            Math.Clamp(click.Y - h / 2, work.Top, Math.Max(work.Top, work.Bottom - h)), w, h);
        int gap = ScalePx(7);
        var cancel = new Button
        {
            Text = "취소", ForeColor = Color.White, BackColor = BackColor, FlatStyle = FlatStyle.Flat,
            Bounds = new Rectangle(w - gap - ScalePx(48), gap, ScalePx(48), h - 2 * gap), TabIndex = 2
        };
        _go = new Button
        {
            Text = "이동", ForeColor = Color.White, BackColor = Color.FromArgb(38, 103, 211), FlatStyle = FlatStyle.Flat,
            Bounds = new Rectangle(cancel.Left - ScalePx(56), gap, ScalePx(56), h - 2 * gap), TabIndex = 1
        };
        cancel.FlatAppearance.BorderSize = _go.FlatAppearance.BorderSize = 0;
        var field = new Panel { BackColor = Color.White, Bounds = new Rectangle(gap, gap, _go.Left - gap, h - 2 * gap) };
        _input = new TextBox
        {
            AccessibleName = "주소 또는 검색어", PlaceholderText = "주소 또는 검색어 입력",
            BorderStyle = BorderStyle.None, Text = address, MaxLength = 8192, Width = field.Width - 2 * gap
        };
        _input.Location = new Point(gap, Math.Max(0, (field.Height - _input.PreferredHeight) / 2));
        field.Controls.Add(_input);
        Controls.AddRange([field, _go, cancel]);
        AcceptButton = _go;
        CancelButton = cancel;
        _go.Click += (_, _) => { if (!Submitting) Submitted?.Invoke(_input.Text.Trim()); };
        cancel.Click += (_, _) => { if (!Submitting) Cancelled?.Invoke(); };
        Shown += (_, _) => SelectAddress();
        Deactivate += (_, _) =>
        {
            // Closing during WM_ACTIVATE can invalidate the pending foreground transition.
            if (!Submitting && !IsDisposed && IsHandleCreated)
                BeginInvoke((Action)(() => { if (!Submitting && !IsDisposed && !ContainsFocus) Close(); }));
        };
    }

    internal void SelectAddress()
    {
        _input.Focus();
        _input.SelectAll();
    }

    internal void BeginSubmit()
    {
        Submitting = true;
        _input.ReadOnly = true;
        _go.Text = "…";
    }
}
