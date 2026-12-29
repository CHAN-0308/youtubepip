using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using YoutubePIP.Models;
using YoutubePIP.Services;

namespace YoutubePIP.Windows;

// Popups edit a private copy; only confirmation merges values into the parent draft.
internal sealed class NewSettingsPopup : Form
{
    private string? _shortcutProperty;
    private NewSettingsButton? _shortcutButton;
    private AppSettings? _shortcutDraft;
    private readonly Dictionary<string, (NewSettingsButton Key, Label Error)> _shortcutControls = new();
    private readonly NewSettingsButton _applyButton;
    private readonly TableLayoutPanel _content = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1, Margin = Padding.Empty };
    internal NewSettingsPopup(string title)
    {
        Text = title; Font = new Font("맑은 고딕", 10.5f); ForeColor = Color.FromArgb(34,34,34); BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(560, 650); Padding = new Padding(1); KeyPreview = true;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute,60)); layout.RowStyles.Add(new RowStyle(SizeType.Percent,100)); layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var header = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Margin = Padding.Empty };
        var heading = new Label { Text = title, AccessibleName = title, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(20,0,0,0), Font = new Font(Font,FontStyle.Bold) };
        var close = ActionButton("×",()=>Close()); close.Text="";close.Icon="close";close.Dock=DockStyle.Right;close.Width=48;close.AccessibleName="팝업 닫기";
        header.Controls.Add(heading);header.Controls.Add(close);
        Point grab = Point.Empty; heading.MouseDown += (_,e)=>{if(e.Button==MouseButtons.Left)grab=e.Location;}; heading.MouseMove += (_,e)=>{if(e.Button==MouseButtons.Left){Left+=e.X-grab.X;Top+=e.Y-grab.Y;}};
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, AutoScrollMargin = new Size(0,12), Padding = new Padding(22, 6, 22, 6), Margin = Padding.Empty };
        _content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));scroll.Controls.Add(_content);
        void FitContent()
        {
            int width = Math.Max(100,scroll.ClientSize.Width-scroll.Padding.Horizontal);
            if (_content.MaximumSize.Width == width) return;
            _content.MinimumSize = new Size(width,0); _content.MaximumSize = new Size(width,0); _content.Width = width;
        }
        scroll.ClientSizeChanged += (_,_)=>FitContent();Shown += (_,_)=>FitContent();
        var footer = new FlowLayoutPanel { Dock=DockStyle.Fill, AutoSize=true, AutoSizeMode=AutoSizeMode.GrowAndShrink, WrapContents=false, FlowDirection=FlowDirection.RightToLeft, Padding=new Padding(14), BackColor=Color.FromArgb(247,247,247), Margin=Padding.Empty };
        _applyButton = ActionButton("편집에 반영",()=>{DialogResult=DialogResult.OK;Close();});var apply = _applyButton;apply.Primary=true;apply.Width=140;
        var cancel=ActionButton("취소",()=>{DialogResult=DialogResult.Cancel;Close();});CancelButton=cancel;
        footer.Controls.Add(apply);footer.Controls.Add(cancel);layout.Controls.Add(header,0,0);layout.Controls.Add(scroll,0,1);layout.Controls.Add(footer,0,2);Controls.Add(layout);
        Shown += (_,_)=>FitOwner();
    }
    private void FitOwner()
    {
        var area=Screen.FromControl(Owner??this).WorkingArea;
        Size=new Size(Math.Min(Width,area.Width-24),Math.Min(Height,area.Height-24));
        if(Owner is not null) Location=new Point(Math.Clamp(Owner.Left+(Owner.Width-Width)/2,area.Left,Math.Max(area.Left,area.Right-Width)),Math.Clamp(Owner.Top+(Owner.Height-Height)/2,area.Top,Math.Max(area.Top,area.Bottom-Height)));
    }
    private static PropertyInfo Property(string name)=>typeof(AppSettings).GetProperty(name)!;
    private static NewSettingsButton ActionButton(string text,Action click)
    {
        var button=new NewSettingsButton { Text=text,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,MinimumSize=new Size(82,40),Padding=new Padding(12,8,12,8),Width=94,Height=40,BackColor=Color.White,Margin=new Padding(6,0,0,0) };button.Click+=(_,_)=>click();return button;
    }
    private void Add(Control control)
    {
        control.Anchor=AnchorStyles.Left|AnchorStyles.Right;control.Margin=new Padding(0,0,0,7);_content.Controls.Add(control,0,_content.RowCount++);
    }
    private void AddText(string text,bool heading=true)=>Add(new Label {Text=text,AutoSize=true,ForeColor=heading?Color.FromArgb(34,34,34):Color.FromArgb(106,106,106),Font=new Font(Font,heading?FontStyle.Bold:FontStyle.Regular)});
    internal void AddShortcuts(AppSettings draft)
    {
        ClientSize = new Size(780, 866);
        _shortcutDraft = draft;
        AddText("Ctrl 또는 Alt와 키를 함께 누르세요. Esc로 해제합니다.", false);
        AddText("Ctrl + 휠로 크기 조절 · Alt + 휠로 투명도 조절 · Shift + 드래그로 이동", false);
        void Binding(string title, string property, string accessible)
        {
            var key = ActionButton(ShortcutKeys.Format((int)Property(property).GetValue(draft)!), () => { });
            key.AccessibleName = accessible; key.Width = 340;
            var error = new Label { AutoSize = true, ForeColor = Color.FromArgb(180, 25, 55), Visible = false, Margin = new Padding(0, 0, 0, 8), AccessibleName = title + " 오류" };
            _shortcutControls[property] = (key, error);
            key.Click += (_, _) =>
            {
                if (_shortcutButton is not null && _shortcutProperty is not null)
                    _shortcutButton.Text = ShortcutKeys.Format((int)Property(_shortcutProperty).GetValue(draft)!);
                _shortcutProperty = property; _shortcutButton = key;
                key.Text = "Ctrl 또는 Alt + 키 입력 · ESC 해제"; key.Focus();
            };
            var row = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, RowCount = 1 };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.Controls.Add(new Label { Text = title, AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
            key.Dock = DockStyle.Fill;
            key.BackColor = Color.FromArgb(247, 247, 247);
            key.Margin = Padding.Empty;
            var clear = ActionButton("해제", () =>
            {
                if (_shortcutProperty == property) { _shortcutProperty = null; _shortcutButton = null; }
                Property(property).SetValue(draft, 0);
                key.Text = ShortcutKeys.Format(0);
                RefreshShortcutValidation();
            });
            clear.AccessibleName = accessible + " 해제";
            row.Controls.Add(key, 1, 0);
            row.Controls.Add(clear, 2, 0);
            Add(row);
            Add(error);
        }
        Binding("화면 숨기기 / 다시 표시", nameof(AppSettings.HideWindowShortcut), "화면 숨기기 단축키");
        Binding("클릭스루 켜기 / 끄기", nameof(AppSettings.ClickThroughShortcut), "클릭스루 단축키");
        Binding("조작 모드 켜기 / 끄기", nameof(AppSettings.SourceControlShortcut), "조작 모드 단축키");
        AddText("유튜브 재생 제어");
        AddText("두 모드 모두 사용 가능 · 영상 뒤로는 J, 앞으로는 L 키로 이동합니다.", false);
        Binding("재생 / 일시정지", nameof(AppSettings.PlayPauseShortcut), "재생 / 일시정지 단축키");
        Binding("영상 뒤로", nameof(AppSettings.SeekBackwardShortcut), "영상 뒤로 단축키");
        Binding("영상 앞으로", nameof(AppSettings.SeekForwardShortcut), "영상 앞으로 단축키");
        var group = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, RowCount = 1 };
        group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        group.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var toggle = new NewSettingsToggle { Checked = draft.ShortcutsEnabled, AccessibleName = "영상 이동 단축키 사용",
            Width = 54, Height = 34, BackColor = Color.White, Margin = Padding.Empty };
        toggle.CheckedChanged += (_, _) => { draft.ShortcutsEnabled = toggle.Checked; RefreshShortcutValidation(); };
        group.Controls.Add(new Label { Text = "영상 이동 단축키 사용", AutoSize = true, Anchor = AnchorStyles.Left,
            Font = new Font(Font,FontStyle.Bold) }, 0, 0);
        group.Controls.Add(toggle, 1, 0);
        group.RowCount = 2;
        var normal = new NewSettingsToggle { Checked = draft.VideoShortcutsInNormalMode,
            AccessibleName = "일반 모드에서도 영상 이동 단축키 사용", Width = 54, Height = 34,
            BackColor = Color.White, Margin = Padding.Empty };
        var normalLabel = new Label { Text = normal.AccessibleName, AutoSize = true, Anchor = AnchorStyles.Left };
        void RefreshNormalOption() => normalLabel.Enabled = normal.Enabled = toggle.Checked;
        normal.CheckedChanged += (_, _) => draft.VideoShortcutsInNormalMode = normal.Checked;
        toggle.CheckedChanged += (_, _) => RefreshNormalOption();
        RefreshNormalOption();
        group.Controls.Add(normalLabel, 0, 1);
        group.Controls.Add(normal, 1, 1);
        Add(group);
        Binding("다음 영상", nameof(AppSettings.ShortsNextShortcut), "다음 영상 단축키");
        Binding("이전 영상", nameof(AppSettings.ShortsPreviousShortcut), "이전 영상 단축키");
        RefreshShortcutValidation();
        FormClosing += (_, e) =>
        {
            if (DialogResult != DialogResult.OK) return;
            if (!RefreshShortcutValidation()) { e.Cancel = true; DialogResult = DialogResult.None; }
        };
    }
    private bool RefreshShortcutValidation()
    {
        if (_shortcutDraft is null) return true;
        var errors = ShortcutKeys.ValidateSettings(_shortcutDraft);
        foreach (var (property, controls) in _shortcutControls)
        {
            bool invalid = errors.TryGetValue(property, out string? message);
            controls.Key.HasError = invalid;
            controls.Key.AccessibleDescription = message ?? "";
            controls.Key.Invalidate();
            controls.Error.Text = message ?? ""; controls.Error.Visible = invalid;
        }
        _applyButton.Enabled = errors.Count == 0;
        return errors.Count == 0;
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_shortcutProperty is null || _shortcutButton is null || _shortcutDraft is null) return base.ProcessCmdKey(ref msg, keyData);
        var key = keyData & Keys.KeyCode;
        if (key is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return true;
        int value = key == Keys.Escape ? 0 : (int)keyData;
        string? error = ShortcutKeys.Validate(new ShortcutOptions(false, value, 0));
        if (error is not null) { _shortcutButton.Text = "Ctrl 또는 Alt와 함께 입력하세요 · ESC 해제"; return true; }
        Property(_shortcutProperty).SetValue(_shortcutDraft, value);
        _shortcutButton.Text = ShortcutKeys.Format(value); _shortcutProperty = null;
        RefreshShortcutValidation();
        return true;
    }
    protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);using var pen=new Pen(Color.FromArgb(221,221,221));e.Graphics.DrawRectangle(pen,0,0,Width-1,Height-1);}
}
