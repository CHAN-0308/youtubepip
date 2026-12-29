using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;
using YoutubePIP.Models;
using YoutubePIP.Services;

namespace YoutubePIP.Windows;

public sealed class NewSettingsDialog : Form
{
    private static readonly Color Surface = ColorTranslator.FromHtml("#F7F7F7");
    private static readonly Color Ink = ColorTranslator.FromHtml("#222222");
    private static readonly Color Muted = ColorTranslator.FromHtml("#6A6A6A");
    private static readonly Color Accent = ColorTranslator.FromHtml("#FF385C");
    private static readonly Color Border = ColorTranslator.FromHtml("#DDDDDD");
    private readonly AppSettings _live;
    private readonly SettingsStore _store;
    private AppSettings _baseline, _draft;
    private readonly HashSet<string> _edited = new();
    private readonly Panel _detail = new() { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(30, 20, 30, 16), BackColor = Color.White };
    private readonly TableLayoutPanel _content = new() { AutoSize = true, ColumnCount = 1, Dock = DockStyle.Top, Margin = Padding.Empty };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Muted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Button _save = new NewSettingsButton(), _cancel = new NewSettingsButton();
    private static AppSettings Copy(AppSettings value) => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(value))!;
    private static PropertyInfo Property(string name) => typeof(AppSettings).GetProperty(name)!;

    private int _selected;
    private readonly List<NewSettingsButton> _items = new();
    private readonly (string Title, Action Render)[] _pages;

    public NewSettingsDialog(AppSettings settings, SettingsStore store)
    {
        _store = store;
        _live = settings; _baseline = Copy(settings); _draft = Copy(settings);
        _pages = new (string, Action)[]
        {
            ("화면과 시계", BuildDisplayPage),
            ("재생과 조작", BuildPlaybackPage),
            ("시작 및 복원", BuildStartupPage),
            ("설정 관리", BuildStoragePage)
        };
        Text = "YoutubePIP · 설정"; ClientSize = new Size(900, 680); MinimumSize = new Size(680, 450);
        StartPosition = FormStartPosition.CenterParent; AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None; Padding = new Padding(1); DoubleBuffered = true;
        MaximizedBounds = Screen.FromControl(this).WorkingArea;
        Font = new Font("맑은 고딕", 11); ForeColor = Ink; BackColor = Color.White;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Margin = Padding.Empty };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 48));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(BuildTitleBar(), 0, 0);
        root.Controls.Add(BuildNavigation(), 0, 1);
        _content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _detail.Controls.Add(_content);
        var footer = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(20, 10, 20, 10), ColumnCount = 2, RowCount = 1, BackColor = Surface, Margin = Padding.Empty };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _status.Font = new Font("맑은 고딕",9);_status.Margin = new Padding(0,0,8,0);footer.Controls.Add(_status,0,0);
        var actions = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = Padding.Empty };
        StyleAction(_save, "변경사항 저장", true); StyleAction(_cancel, "취소", false);
        _save.Click += (_, _) => SaveDraft(); _cancel.Click += (_, _) => ResetDraft(); actions.Controls.Add(_save); actions.Controls.Add(_cancel); footer.Controls.Add(actions,1,0);
        root.Controls.Add(footer, 0, 2);
        Controls.Add(root);
        FormClosing += (_, e) =>
        {
            if (_edited.Count > 0 && MessageBox.Show(this, "저장하지 않은 변경사항을 버리고 닫을까요?", "미저장 변경사항", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) e.Cancel = true;
        };
        Shown += (_, _) =>
        {
            if (!TopLevel) return;
            var area = Screen.FromControl(Owner ?? this).WorkingArea;
            MinimumSize = new Size(Math.Min(MinimumSize.Width, area.Width - 24), Math.Min(MinimumSize.Height, area.Height - 24));
            Size = new Size(Math.Min(Width, area.Width - 24), Math.Min(Height, area.Height - 24));
            Location = new Point(Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width)),
                Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height)));
        };
        BuildSettings();
        UpdateState();
    }
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    private Control BuildTitleBar()
    {
        var bar = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Color.White };
        bar.Controls.Add(new Panel { Height = 1, Dock = DockStyle.Bottom, BackColor = Color.FromArgb(237,237,237) });
        var dragArea = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Color.White };
        var title = TextLabel("YoutubePIP · 설정", 14, true);
        title.AutoSize = false;
        title.Dock = DockStyle.Fill;
        title.Padding = new Padding(24, 0, 0, 0);
        title.TextAlign = ContentAlignment.MiddleLeft;
        dragArea.Controls.Add(title);
        title.MouseDown += (_,e) => { if(e.Button == MouseButtons.Left) { ReleaseCapture(); SendMessage(Handle,0xA1,(IntPtr)2,IntPtr.Zero); } };
        var close = new NewSettingsButton { Icon = "close", AccessibleName = "설정창 닫기", Dock = DockStyle.Right, Width = 48, Margin = new Padding(4), BackColor = Color.White };
        close.Click += (_,_) => Close();bar.Controls.Add(dragArea);bar.Controls.Add(close);return bar;
    }
    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 0x84 || WindowState != FormWindowState.Normal || (int)m.Result != 1) return;
        long packed = m.LParam.ToInt64();
        var point = PointToClient(new Point(unchecked((short)(packed & 0xffff)), unchecked((short)((packed >> 16) & 0xffff))));
        int edge = Math.Max(6, 6 * DeviceDpi / 96);
        bool left = point.X < edge, right = point.X >= ClientSize.Width - edge, top = point.Y < edge, bottom = point.Y >= ClientSize.Height - edge;
        int hit = top ? (left ? 13 : right ? 14 : 12) : bottom ? (left ? 16 : right ? 17 : 15) : left ? 10 : right ? 11 : 1;
        m.Result = (IntPtr)hit;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); using var pen = new Pen(Border); e.Graphics.DrawRectangle(pen,0,0,ClientSize.Width-1,ClientSize.Height-1);
    }
    private static Label TextLabel(string text, float size, bool bold = false, Color? color = null) => new()
    {
        Text = text, AutoSize = true, Font = new Font("맑은 고딕", size, bold ? FontStyle.Bold : FontStyle.Regular), ForeColor = color ?? Ink,
        Margin = new Padding(0, 0, 0, 16), UseMnemonic = false
    };
    private static void StyleAction(Button button, string text, bool primary)
    {
        button.Text = text; button.AutoSize = false; button.Size = new Size(primary ? 152 : 74, 42); button.Margin = new Padding(6,0,0,0); button.Padding = new Padding(10, 6, 10, 6); button.FlatStyle = FlatStyle.Flat;
        button.BackColor = primary ? Accent : Color.White; button.ForeColor = primary ? Color.White : Ink; button.FlatAppearance.BorderColor = primary ? Accent : Border;
        button.UseVisualStyleBackColor = false;
        if (button is NewSettingsButton modern) { modern.Primary = primary; modern.CornerRadius = 3; }
    }
    private void Heading(string title)
    {
        var heading = TextLabel(title, 10, true, Muted);
        heading.AutoSize = false;
        heading.Height = 25;
        heading.TextAlign = ContentAlignment.MiddleLeft;
        heading.Paint += (_, e) =>
        {
            int start = TextRenderer.MeasureText(heading.Text, heading.Font).Width + 12;
            using var pen = new Pen(Color.FromArgb(234, 234, 234));
            e.Graphics.DrawLine(pen, start, heading.Height / 2, heading.Width, heading.Height / 2);
        };
        heading.Margin = new Padding(0, 12, 0, 7);
        AddContent(heading);
    }

    private static TableLayoutPanel Pair(bool equal = false)
    {
        var row = new TableLayoutPanel { AutoSize = true, RowCount = 1, ColumnCount = 2, Margin = new Padding(0, 3, 0, 3) };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, equal ? 50 : 100));
        row.ColumnStyles.Add(new ColumnStyle(equal ? SizeType.Percent : SizeType.AutoSize, 50));
        return row;
    }

    private void Toggle(string title, string name)
    {
        var row = Pair();
        var label = TextLabel(title, 10.5f);
        label.Margin = Padding.Empty;
        label.Anchor = AnchorStyles.Left;
        var toggle = new NewSettingsToggle { Checked = (bool)Property(name).GetValue(_draft)!, AccessibleName = title,
            BackColor = Color.White, Size = new Size(54, 36), Margin = Padding.Empty };
        toggle.CheckedChanged += (_, _) => Edit(name, toggle.Checked);
        label.Click += (_, _) => toggle.Checked = !toggle.Checked;
        label.Cursor = Cursors.Hand;
        row.Controls.Add(label, 0, 0);
        row.Controls.Add(toggle, 1, 0);
        AddContent(row);
    }

    private void PercentRow(string title, string name, int min, int max, int step)
    {
        var row = Pair();
        var label = TextLabel(title, 10.5f);
        label.Margin = Padding.Empty;
        label.Anchor = AnchorStyles.Left;
        var value = TextLabel("", 10.5f, true);
        value.AutoSize = false;
        value.Width = 58;
        value.Height = 36;
        value.Margin = Padding.Empty;
        value.TextAlign = ContentAlignment.MiddleRight;
        var slider = new OpacitySlider { Minimum = min, Maximum = max, Step = step, Value = (int)Property(name).GetValue(_draft)!, AccessibleName = title };
        value.Text = slider.Value + "%";
        slider.ValueChanged += (_, _) =>
        {
            value.Text = slider.Value + "%";
            Edit(name, slider.Value);
        };
        var left = new TableLayoutPanel { AutoSize = true, RowCount = 1, ColumnCount = 2, Margin = Padding.Empty };
        left.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        left.Dock = DockStyle.Fill;
        left.Controls.Add(label, 0, 0);
        left.Controls.Add(slider, 1, 0);
        row.Controls.Add(left, 0, 0);
        row.Controls.Add(value, 1, 0);
        AddContent(row);
    }

    private static NewSettingsButton ActionButton(string name, Action click)
    {
        var button = new NewSettingsButton { Text = name, AccessibleName = name, Height = 41, BackColor = Surface,
            Dock = DockStyle.Fill, Margin = new Padding(0, 3, 0, 3), CornerRadius = 8 };
        button.Click += (_, _) => click();
        return button;
    }

    private void Buttons(Button left, Button right)
    {
        var row = Pair(true);
        left.Margin = new Padding(0, 3, 4, 3);
        right.Margin = new Padding(4, 3, 0, 3);
        left.Dock = right.Dock = DockStyle.Fill;
        row.Controls.Add(left, 0, 0);
        row.Controls.Add(right, 1, 0);
        AddContent(row);
    }

    private void ExportSettings()
    {
        using var dialog = new SaveFileDialog { Title = "설정 내보내기", Filter = "YoutubePIP 설정 (*.json)|*.json",
            FileName = $"YoutubePIP-{DateTime.Now:yyyyMMdd-HHmmss}.json", DefaultExt = "json", OverwritePrompt = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            SettingsTransfer.Export(dialog.FileName, _draft, _store.FilePath);
            UpdateState("현재 편집 내용을 내보냈습니다.");
        }
        catch (Exception ex) { UpdateState("내보내기 실패 · " + ex.Message); }
    }

    private void ImportSettings()
    {
        using var dialog = new OpenFileDialog { Title = "설정 가져오기", Filter = "YoutubePIP 설정 (*.json)|*.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { LoadBackup(dialog.FileName); }
        catch (JsonException) { UpdateState("JSON 설정 파일을 읽을 수 없습니다."); }
        catch (Exception ex) { UpdateState("가져오기 실패 · " + ex.Message); }
    }

    private void LoadBackup(string path)
    {
        var changes = SettingsTransfer.Import(path, _draft);
        foreach (var (name, value) in changes) Edit(name, value);
        BuildSettings();
        UpdateState(_edited.Count == 0 ? "기존 설정과 같습니다." : "가져온 내용을 확인한 뒤 저장하세요.");
    }

    private Control BuildNavigation()
    {
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 202));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var sidebar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Surface, Margin = Padding.Empty, Padding = new Padding(12, 16, 0, 8),
            FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true
        };
        for (int i = 0; i < _pages.Length; i++)
        {
            int index = i;
            var button = ActionButton(_pages[i].Title, () => SelectSection(index));
            button.Dock = DockStyle.None;
            button.Size = new Size(174, 46);
            _items.Add(button);
            sidebar.Controls.Add(button);
        }
        sidebar.Controls.Add(new Panel { Width = 174, Height = 1, Margin = new Padding(0, 15, 0, 15), BackColor = Border });
        var shortcuts = ActionButton("단축키 설정", OpenShortcuts);
        shortcuts.Dock = DockStyle.None;
        shortcuts.BackColor = Color.White;
        shortcuts.Size = new Size(174, 46);
        sidebar.Controls.Add(shortcuts);
        body.Controls.Add(sidebar, 0, 0);
        body.Controls.Add(_detail, 1, 0);
        return body;
    }

    private void BuildSettings() => SelectSection(_selected);

    private void SelectSection(int index)
    {
        _selected = index;
        for (int i = 0; i < _items.Count; i++)
        {
            _items[i].Selected = i == index;
            _items[i].AccessibleDescription = i == index ? "현재 항목" : "";
            _items[i].Invalidate();
        }
        _detail.AutoScrollPosition = Point.Empty;
        _content.SuspendLayout();
        try
        {
            foreach (Control control in _content.Controls.Cast<Control>().ToArray()) control.Dispose();
            _content.Controls.Clear();
            _content.RowStyles.Clear();
            _content.RowCount = 0;
            _pages[index].Render();
        }
        finally { _content.ResumeLayout(true); }
    }

    private void PageTitle() => AddContent(TextLabel(_pages[_selected].Title, 19, true));

    private void BuildDisplayPage()
    {
        PageTitle();
        Heading("PIP 창");
        Toggle("항상 위에 표시", nameof(AppSettings.AlwaysOnTop));
        Toggle("원본 비율 유지", nameof(AppSettings.KeepAspectRatio));
        Toggle("위치 및 크기 잠금", nameof(AppSettings.PositionLocked));
        Toggle("클릭스루", nameof(AppSettings.ClickThrough));
        PercentRow("불투명도", nameof(AppSettings.OpacityPercent), 10, 100, 1);
        Heading("시계 표시");
        var clock24 = new NewSettingsButton { Text = "24시간제 · 19:30", AccessibleName = "24시간제", Width = 210, Height = 42, BackColor = Surface, Selected = !_draft.ClockUse12Hour };
        var clock12 = new NewSettingsButton { Text = "12시간제 · 오후 7:30", AccessibleName = "12시간제", Width = 230, Height = 42, BackColor = Surface, Selected = _draft.ClockUse12Hour };
        void SelectClockFormat(bool use12Hour)
        {
            Edit(nameof(AppSettings.ClockUse12Hour), use12Hour);
            clock24.Selected = !use12Hour; clock12.Selected = use12Hour;
            clock24.AccessibleDescription = !use12Hour ? "선택됨" : "";
            clock12.AccessibleDescription = use12Hour ? "선택됨" : "";
            clock24.Invalidate(); clock12.Invalidate();
        }
        clock24.AccessibleDescription = !_draft.ClockUse12Hour ? "선택됨" : "";
        clock12.AccessibleDescription = _draft.ClockUse12Hour ? "선택됨" : "";
        clock24.Click += (_, _) => SelectClockFormat(false);
        clock12.Click += (_, _) => SelectClockFormat(true);
        Buttons(clock24, clock12);
    }

    private void BuildPlaybackPage()
    {
        PageTitle();
        Heading("백그라운드 재생");
        Toggle("창 숨기기 시 영상 일시정지", nameof(AppSettings.PauseOnHide));
        AddContent(TextLabel("PIP를 다시 표시하면 숨길 때 멈춘 유튜브 영상만 이어서 재생합니다.", 9, false, Muted));
        Toggle("디스코드 백그라운드 영상 유지", nameof(AppSettings.KeepDiscordVideoActive));
        AddContent(TextLabel("원본 창이 가려져도 화면공유를 재생합니다. GPU 사용량이 늘 수 있습니다.", 9, false, Muted));
        Heading("마우스 휠");
        PercentRow("조작 모드 스크롤 감도", nameof(AppSettings.ScrollSensitivity), 50, 200, 5);
        AddContent(TextLabel("100%가 기본 감도입니다. 값을 높이면 한 번에 더 많이 스크롤합니다.", 9, false, Muted));
    }

    private void BuildStartupPage()
    {
        PageTitle();
        Heading("시작할 때");
        Toggle("시작할 때 마지막 PIP 크기 복원", nameof(AppSettings.RestorePipSize));
        Toggle("시작할 때 마지막 브라우저 연결", nameof(AppSettings.AutoReconnect));
        Heading("브라우저를 다시 연결할 때");
        Toggle("브라우저 재연결 시 마지막 영역 복원", nameof(AppSettings.RestoreLastCrop));
        Toggle("브라우저 재연결 시 조작 모드 복원", nameof(AppSettings.RestoreSourceControl));
    }

    private void OpenShortcuts()
    {
        var local = Copy(_draft);
        using var popup = new NewSettingsPopup("단축키 설정") { TopMost = TopMost };
        popup.AddShortcuts(local);
        if (popup.ShowDialog(this) != DialogResult.OK) return;
        Edit(nameof(AppSettings.ClickThroughShortcut), local.ClickThroughShortcut);
        Edit(nameof(AppSettings.HideWindowShortcut), local.HideWindowShortcut);
        Edit(nameof(AppSettings.SourceControlShortcut), local.SourceControlShortcut);
        Edit(nameof(AppSettings.ShortcutsEnabled), local.ShortcutsEnabled);
        Edit(nameof(AppSettings.VideoShortcutsInNormalMode), local.VideoShortcutsInNormalMode);
        Edit(nameof(AppSettings.PlayPauseShortcut), local.PlayPauseShortcut);
        Edit(nameof(AppSettings.SeekBackwardShortcut), local.SeekBackwardShortcut);
        Edit(nameof(AppSettings.SeekForwardShortcut), local.SeekForwardShortcut);
        Edit(nameof(AppSettings.ShortsNextShortcut), local.ShortsNextShortcut);
        Edit(nameof(AppSettings.ShortsPreviousShortcut), local.ShortsPreviousShortcut);
    }

    private void BuildStoragePage()
    {
        PageTitle();
        Heading("백업 및 복원");
        AddContent(TextLabel("가져온 설정은 변경사항 저장을 누르면 적용됩니다.", 9, false, Muted));
        Buttons(ActionButton("설정 내보내기", ExportSettings), ActionButton("설정 가져오기", ImportSettings));
        Heading("설정 파일 및 초기화");
        var open=new NewSettingsButton{Text="설정 파일 열기",Height=44,BackColor=Surface,AccessibleName="설정 파일 열기"};
        open.Click+=(_,_)=>
        {
            try
            {
                if(!System.IO.File.Exists(_store.FilePath)){UpdateState("저장된 설정 파일이 없습니다. 먼저 변경사항을 저장하세요.");return;}
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe",$"\"{_store.FilePath}\""){UseShellExecute=true});
            }
            catch(Exception ex){UpdateState("설정 파일 열기 실패 · "+ex.Message);}
        };
        var reset = new NewSettingsButton { Text = "전체 초기화", AccessibleName = "전체 설정 초기화", Height = 44, BackColor = Surface };
        reset.Click += (_, _) => ResetAllDraft();
        Buttons(open, reset);
    }

    private void AddContent(Control control)
    {
        control.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        _content.Controls.Add(control, 0, _content.RowCount++);
    }
    private void Edit(string name, object value)
    {
        Property(name).SetValue(_draft, value);
        if (Equals(Property(name).GetValue(_baseline), value)) _edited.Remove(name); else _edited.Add(name);
        UpdateState();
    }
    private void UpdateState(string? message = null)
    {
        _save.Enabled = _cancel.Enabled = _edited.Count > 0;
        _status.Text = message ?? (_edited.Count > 0 ? $"미저장 변경사항 · {_edited.Count}개 옵션" : "v" + typeof(NewSettingsDialog).Assembly.GetName().Version!.ToString(3));
        _status.AccessibleName = _status.Text;
    }
    private void ResetAllDraft()
    {
        if(MessageBox.Show(this,"PIP 위치와 단축키를 포함한 모든 설정을 기본값으로 초기화할까요?\n변경사항 저장을 눌러야 적용되며, 취소하면 최근 저장값으로 복원됩니다.","전체 초기화",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes)return;
        _draft=new AppSettings();_edited.Clear();
        foreach(var property in typeof(AppSettings).GetProperties().Where(p=>p.CanRead&&p.CanWrite))
            if(!Equals(property.GetValue(_draft),property.GetValue(_baseline)))_edited.Add(property.Name);
        BuildSettings();UpdateState("기본값으로 초기화했습니다. 저장하면 적용됩니다.");
    }
    private void ResetDraft()
    {
        _draft = Copy(_baseline); _edited.Clear(); BuildSettings(); UpdateState("취소했습니다. 최근 저장값으로 복원했습니다.");
    }
    private void SaveDraft()
    {
        try
        {
            // Merge only edited properties so live window geometry and runtime settings survive.
            var candidate = Copy(_live);
            foreach (string name in _edited) Property(name).SetValue(candidate, Property(name).GetValue(_draft));
            var shortcutErrors = ShortcutKeys.ValidateSettings(candidate);
            if (shortcutErrors.Count > 0) { UpdateState(string.Join(" ", shortcutErrors.Values.Distinct())); return; }
            bool shortcutsChanged = _edited.Contains(nameof(AppSettings.ClickThroughShortcut)) ||
                _edited.Contains(nameof(AppSettings.HideWindowShortcut)) ||
                _edited.Contains(nameof(AppSettings.SourceControlShortcut)) ||
                _edited.Contains(nameof(AppSettings.ShortcutsEnabled)) ||
                _edited.Contains(nameof(AppSettings.VideoShortcutsInNormalMode)) ||
                _edited.Contains(nameof(AppSettings.PlayPauseShortcut)) ||
                _edited.Contains(nameof(AppSettings.SeekBackwardShortcut)) ||
                _edited.Contains(nameof(AppSettings.SeekForwardShortcut)) ||
                _edited.Contains(nameof(AppSettings.ShortsNextShortcut)) ||
                _edited.Contains(nameof(AppSettings.ShortsPreviousShortcut));
            if (shortcutsChanged)
            {
                // The owner suspends its shortcuts while this modal editor is open.
                // Reserve all enabled combinations together, even when source control is off.
                using var visibility = new GlobalShortcuts(Handle);
                using var click = new GlobalShortcuts(Handle);
                using var control = new GlobalShortcuts(Handle);
                using var video = new GlobalShortcuts(Handle);
                if (!visibility.TryApplyVisibility(candidate.HideWindowShortcut, out string error) ||
                    !click.TryApplyClickThrough(candidate.ClickThroughShortcut, out error) ||
                    !control.TryApplySourceControl(candidate.SourceControlShortcut, out error) ||
                    !video.TryApply(ShortcutOptions.FromSettings(candidate, candidate.ShortcutsEnabled), out error))
                {
                    UpdateState(error);
                    return;
                }
                _store.Save(candidate);
            }
            else _store.Save(candidate);
            foreach (string name in _edited) Property(name).SetValue(_live, Property(name).GetValue(candidate));
            _baseline = Copy(candidate); _draft = Copy(candidate); _edited.Clear(); BuildSettings(); UpdateState("저장했습니다. 모든 변경사항이 적용되었습니다.");
        }
        catch (Exception ex) { UpdateState($"저장 실패 · 변경사항은 유지됩니다. {ex.Message}"); }
    }
}
