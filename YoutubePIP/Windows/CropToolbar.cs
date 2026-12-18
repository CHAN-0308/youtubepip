using System.Drawing;
using System.Windows.Forms;

namespace YoutubePIP.Windows;

// Small controls window. It stays owned by the PIP and can be dragged over it.
internal sealed class CropToolbar : Form
{
    private readonly Button _apply;
    public CropToolbar(Action apply, Action reset, Action cancel)
    {
        Text = "YoutubePIP · 영역 선택";
        FormBorderStyle = FormBorderStyle.FixedToolWindow;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(280, 126);
        BackColor = Color.FromArgb(32, 40, 56);
        ForeColor = Color.White;
        Font = new Font("맑은 고딕", 9);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 2, RowCount = 2 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        var hint = new Label { Text = "영상에서 드래그해 범위를 지정하세요", Dock = DockStyle.Fill,
            AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Color.Gainsboro };
        _apply = MakeButton("적용", 0, 0, 120, Color.FromArgb(53, 117, 214));
        _apply.Enabled = false;
        var resetButton = MakeButton("초기화", 0, 0, 120, Color.FromArgb(66, 80, 104));
        resetButton.Dock = _apply.Dock = DockStyle.Fill;
        resetButton.Margin = new Padding(0, 0, 5, 0);
        _apply.Margin = new Padding(5, 0, 0, 0);
        _apply.Click += (_, _) => apply();
        resetButton.Click += (_, _) => reset();
        layout.Controls.Add(hint, 0, 0); layout.SetColumnSpan(hint, 2);
        layout.Controls.Add(resetButton, 0, 1); layout.Controls.Add(_apply, 1, 1);
        Controls.Add(layout);
        SettingsTheme.Apply(this);
        SettingsTheme.SetPrimary(_apply);
        FormClosed += (_, _) => cancel();
    }

    public void SetHasSelection(bool hasSelection) => _apply.Enabled = hasSelection;

    private static Button MakeButton(string text, int x, int y, int w, Color bg) => new()
    {
        Text = text, Location = new Point(x, y), Size = new Size(w, 30),
        BackColor = bg, ForeColor = Color.White, FlatStyle = FlatStyle.Flat,
        UseVisualStyleBackColor = false, TabStop = true
    };
}
