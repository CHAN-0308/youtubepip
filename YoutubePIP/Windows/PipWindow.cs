using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;
using YoutubePIP.Native;
using YoutubePIP.Models;
using YoutubePIP.Services;

namespace YoutubePIP.Windows;

// One self-contained PIP window.
public sealed partial class PipWindow : Form
{
    private readonly HeaderClockRenderer _headerClock = new();
    private IntPtr _source;
    private IntPtr _thumbnail;
    private readonly AppSettings _settings;
    private readonly SettingsStore _store;
    private readonly System.Windows.Forms.Timer _saveDelay = new() { Interval = 300 };
    private bool _ready, _draggingWindow, _activeView, _geometryPending;
    private Rectangle _lastBounds;
    private long _displayedMinute = -1;
    private (Rectangle Source, Rectangle Destination)? _lastThumbnail;
    private uint _sourcePid;
    private ShortsWheelController? _shortsWheel;
    private GlobalShortcuts? _shortcuts;
    private GlobalShortcuts? _visibilityShortcut, _clickThroughShortcut;
    private Task<Rectangle>? _videoSearch;
    private int _cropRevision;
    private bool _shortcutSettingsOpen;
    private ShortsWheelContext? _shortsContext;
    private readonly WebtoonClickRouter _webtoonClicks = new();
    private readonly WebtoonFocusRestore _webtoonFocusRestore = new();
    private readonly WebtoonForegroundHistory _webtoonForegroundHistory;
    private uint _shortsSourcePid;
    private long _sourceGeneration;
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 800 };
    private readonly System.Windows.Forms.Timer _hiddenExitTimer = new() { Interval = 30 * 60 * 1000 };
    private bool _closing;
    // Selection occurs directly over the currently displayed DWM PIP. No extra windows.
    private bool _selectingCrop;
    private bool _draggingCrop;
    private bool _priorClickThrough;
    private Point _cropStart;
    private Rectangle _cropSelection;
    private CropOutlineWindow? _cropOutline;
    private CropToolbar? _cropToolbar;

    private const int FooterHeight = 34;
    // An activation must follow a genuine focus loss before it cancels click-through.
    private bool _clickThroughReactivationArmed;
    private DateTime _noticeUntil;
    private string _notice = "";

    private const int WM_NCHITTEST = 0x0084;
    private const int WM_SIZING = 0x0214;
    private const int WM_CONTEXTMENU = 0x007B;
    private const int WM_RBUTTONUP = 0x0205;
    private const int WM_NCRBUTTONUP = 0x00A5;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_NCRBUTTONDOWN = 0x00A4;
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    // Track the physical right-button press even when Windows suppresses the
    // first WM_CONTEXTMENU while activating a borderless topmost window.
    private readonly System.Windows.Forms.Timer _rightClickReleasePoll = new() { Interval = 15 };
    private bool _rightClickArmed;
    private DateTime _lastContextShowUtc = DateTime.MinValue;
    private void TraceContext(string detail)
    {
        if (!DiagnosticLog.Enabled) return;
        DiagnosticLog.Context.Write($"{detail} | foreground={IsHandleCreated && NativeMethods.GetForegroundWindow() == Handle} | armed={_rightClickArmed} | menu={_activePopup?.Visible}");
    }
    private Point _rightClickScreenPoint;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int MA_ACTIVATE = 1;
    private const int HTCLIENT = 1, HTCAPTION = 2, HTLEFT = 10, HTRIGHT = 11, HTTOP = 12;
    private const int HTTOPLEFT = 13, HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    public PipWindow(AppSettings settings, SettingsStore store)
    {
        _settings = settings;
        _store = store;
        _webtoonForegroundHistory = new WebtoonForegroundHistory(window =>
        {
            if (window == _source || !NativeMethods.IsWindow(window)) return false;
            NativeMethods.GetWindowThreadProcessId(window, out uint pid);
            return pid != 0 && pid != (uint)Environment.ProcessId;
        });
        _webtoonForegroundHistory.ForegroundChanged += _webtoonFocusRestore.OnForegroundChanged;
        PrepareStartupView();
        Text = "YoutubePIP PIP";
        FormBorderStyle = FormBorderStyle.None;
        MinimumSize = new Size(300, 190);
        Size = settings.RestorePipSize && settings.PipWidth is >= 300 and <= 32768 && settings.PipHeight is >= 190 and <= 32768
            ? new Size(settings.PipWidth, settings.PipHeight) : new Size(644, 364 + FooterHeight);
        StartPosition = FormStartPosition.Manual;
        Location = new Point(settings.PipX, settings.PipY);
        ShowInTaskbar = true;
        TopMost = settings.AlwaysOnTop;
        BackColor = Color.FromArgb(25, 26, 29);
        DoubleBuffered = true;
        // FormClosed handlers can pump WM_PAINT before the native window is destroyed.
        Disposed += (_, _) => _headerClock.Dispose();
        InitializeToolbarHover();
        InitializeInputFeedback();
        HandleDestroyed += (_, _) => ReleaseDiscordPreview();
        // We handle right-click explicitly, including non-client PIP areas.
        // Assigning ContextMenuStrip and handling WM_CONTEXTMENU simultaneously
        // can suppress or duplicate the first click in WinForms.
        _rightClickReleasePoll.Tick += (_, _) =>
        {
            if (!_rightClickArmed) { _rightClickReleasePoll.Stop(); return; }
            if ((Control.MouseButtons & MouseButtons.Right) != 0) return;
            _rightClickReleasePoll.Stop();
            _rightClickArmed = false;
            TraceContext("poll: released");
            ShowRightClickMenu(_rightClickScreenPoint);
        };
        _watch.Tick += (_, _) => RefreshView();
        _hiddenExitTimer.Tick += (_, _) =>
        {
            _hiddenExitTimer.Stop();
            if (!Visible && !_closing && !IsDisposed && !Disposing) Close();
        };
        _saveDelay.Tick += (_, _) => FlushGeometry();
        ResizeBegin += (_, _) => { _draggingWindow = true; _saveDelay.Stop(); };
        ResizeEnd += (_, _) => { _draggingWindow = false; FlushGeometry(); };
        Activated += (_, _) =>
        {
            if (_settings.ClickThrough && _clickThroughReactivationArmed)
            {
                _clickThroughReactivationArmed = false;
                _settings.ClickThrough = false;
                ApplyAppearance();
                Save();
            }
        };
        Deactivate += (_, _) =>
        {
            if (_settings.ClickThrough) _clickThroughReactivationArmed = true;
        };
        Resize += (_, _) =>
        {
            UpdateActivity();
            if (!_activeView) return;
            UpdateThumbnail();
            PositionCropToolbar();
            UpdateCropOutline();
            QueueGeometry();
            Invalidate();
        };
        Move += (_, _) =>
        {
            if (!_activeView || WindowState != FormWindowState.Normal) return;
            UpdateBrowserCoordinates();
            PositionCropToolbar();
            UpdateCropOutline();
            QueueGeometry();
        };
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!_settings.AutoReconnect)
            _settings.LastSourceProcess = _settings.LastSourceTitle = "";
        _settings.ClickThrough = false;
        _clickThroughReactivationArmed = false;
        ApplyAppearance();
        KeepWindowOnScreen();
        _lastBounds = Bounds;
        _ready = true;
        UpdateActivity();
        RefreshWindowShortcuts();
        if (_store.LoadNotice is string message) ShowNotice(message);
        else if (_settings.AutoReconnect && !string.IsNullOrEmpty(_settings.LastSourceProcess))
        {
            var match = WindowCatalog.MatchBrowser(WindowCatalog.GetWindows(), _settings.LastSourceProcess, _settings.LastSourceTitle);
            if (match != null) ConnectSource(match.Handle, match.Title, restoring: true);
            else ShowNotice("이전 브라우저를 찾지 못했습니다. 창을 선택하세요.");
        }
    }

    private void UpdateActivity()
    {
        if (!_ready || _closing || IsDisposed) return;
        bool active = Visible && WindowState != FormWindowState.Minimized;
        if (active == _activeView) return;
        _activeView = active;
        if (!active)
        {
            ReleaseDiscordPreview();
            CancelBrowserInput();
            FlushGeometry();
            _sourceGeneration++; // Invalidate pending browser actions even on a quick restore.
            _watch.Stop();
            _rightClickReleasePoll.Stop();
            _rightClickArmed = false;
            _shortsWheel?.Stop();
            _shortcuts?.Clear();
            _shortsContext = null;
            _webtoonForegroundHistory.Stop();
            return;
        }

        try { _webtoonForegroundHistory.Start(); }
        catch (Exception ex) { CrashLogger.Record(ex, "원본 조작 이전 활성 창 감시"); }
        _lastThumbnail = null;
        CheckSourceStatus();
        RefreshShortsInput();
        RefreshView();
        Invalidate();
    }

    private bool SourceIsCurrent()
    {
        if (_source == IntPtr.Zero) return true;
        NativeMethods.GetWindowThreadProcessId(_source, out uint pid);
        return pid != 0 && pid == _sourcePid;
    }

    private void RefreshView()
    {
        if (!_activeView) return;
        CheckSourceStatus();
        if (_thumbnail != IntPtr.Zero) UpdateThumbnail();
        UpdateDiscordPreview();
        var now = DateTime.Now;
        if (now >= _noticeUntil && (_notice.Length != 0 || now.Ticks / TimeSpan.TicksPerMinute != _displayedMinute))
        {
            _notice = "";
            Invalidate(new Rectangle(0, ClientSize.Height - FooterHeight, ClientSize.Width, FooterHeight));
        }
        ScheduleRefresh(now);
    }

    private void ScheduleRefresh(DateTime now)
    {
        if (!_activeView) return;
        // DWM streams the actual video. Poll only for changes to the source window.
        int delay = _noticeUntil > now ? (int)Math.Ceiling((_noticeUntil - now).TotalMilliseconds)
            : 60000 - now.Second * 1000 - now.Millisecond;
        _watch.Interval = Math.Max(15, _source == IntPtr.Zero ? delay : Math.Min(delay, 800));
        _watch.Start();
    }

    private void QueueGeometry()
    {
        if (_arrangingCrop || _cropReturnBounds.HasValue) return;
        if (!_ready || _closing || WindowState != FormWindowState.Normal || Bounds == _lastBounds) return;
        _lastBounds = Bounds;
        _geometryPending = true;
        _settings.PipX = Left;
        _settings.PipY = Top;
        _settings.PipWidth = Width;
        _settings.PipHeight = Height;
        _saveDelay.Stop();
        if (!_draggingWindow) _saveDelay.Start();
    }

    private void FlushGeometry()
    {
        if (_geometryPending) Save();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_closing || Disposing || IsDisposed) return;
        if (_thumbnail != IntPtr.Zero) { DrawFooter(e.Graphics); return; }
        e.Graphics.Clear(Color.FromArgb(30, 31, 35));
        using var titleFont = new Font("Segoe UI", 15, FontStyle.Bold);
        using var subFont = new Font("Segoe UI", 10);
        using var white = new SolidBrush(Color.FromArgb(245, 245, 245));
        using var muted = new SolidBrush(Color.FromArgb(175, 175, 175));
        int videoHeight = Math.Max(1, ClientSize.Height - FooterHeight);
        using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        e.Graphics.DrawString("YoutubePIP", titleFont, white, new RectangleF(0, Math.Max(2, videoHeight / 2 - 35), ClientSize.Width, 35), center);
        e.Graphics.DrawString("우클릭해서 시작하기", subFont, muted, new RectangleF(0, Math.Max(32, videoHeight / 2), ClientSize.Width, 28), center);
        DrawFooter(e.Graphics);
    }

    internal ContextMenuStrip BuildTrayMenu()
    {
        var menu = BuildContextMenu();
        menu.Opening += (_, e) =>
        {
            PrepareContextMenu(menu);
            e.Cancel = false;
        };
        return menu;
    }

    public ContextMenuStrip BuildContextMenu()
    {
        var menu = PipMenuRenderer.Create();
        // Do not steal foreground activation while the popup is opening.
        // Activating the owner here caused the first menu click to dismiss the popup.
        // Never call Focus/Activate from Opened: it can steal the first click from the popup.

        menu.Opening += (_, e) => TraceContext($"menu: Opening cancel={e.Cancel} items={menu.Items.Count}");
        menu.Opened += (_, _) => TraceContext("menu: Opened");
        menu.Closing += (_, e) => TraceContext($"menu: Closing reason={e.CloseReason} cancel={e.Cancel}");
        menu.Closed += (_, e) => TraceContext($"menu: Closed reason={e.CloseReason}");
        return menu;
    }

    // The PIP popup is populated before Show(). The tray owns a persistent menu
    // and refreshes its window list on Opening even when the PIP is hidden.
    private void AddWindowChoices(ToolStripItemCollection items)
    {
        var windows = WindowCatalog.GetWindows();
        items.Add(new ToolStripMenuItem("복제 없음", null, (_, _) => ClearSource()) { Checked = _source == IntPtr.Zero });
        items.Add(new ToolStripSeparator());
        if (windows.Count == 0) items.Add(new ToolStripMenuItem("선택 가능한 창 없음") { Enabled = false });
        foreach (var w in windows)
        {
            var entry = w;
            items.Add(new ToolStripMenuItem(Trim(entry.Title, 75), null, (_, _) => SetSource(entry.Handle, entry.Title))
            { Checked = entry.Handle == _source, ToolTipText = entry.Title });
        }
    }

    private void PrepareContextMenu(ContextMenuStrip menu)
    {
        menu.SuspendLayout();
        try
        {
            foreach (var item in menu.Items.Cast<ToolStripItem>().ToArray()) item.Dispose();
            var choose = new ToolStripMenuItem("창 선택");
            AddWindowChoices(choose.DropDownItems);
            menu.Items.Add(choose);
            menu.Items.Add(new ToolStripSeparator());
            var region = new ToolStripMenuItem("영역 선택", null, (_, _) => SelectRegion()) { Enabled = _activeView && _source != IntPtr.Zero };
            menu.Items.Add(region);
            menu.Items.Add(new ToolStripMenuItem("영상 자동 맞춤", null, (_, _) => StartVideoFit())
            {
                Enabled = CanFitVideo
            });
            menu.Items.Add(new ToolStripMenuItem("영역 선택 초기화", null, (_, _) =>
            {
                _cropRevision++;
                ClearCrop();
                MatchWindowToSourceRatio();
                KeepWindowOnScreen();
                QueueGeometry();
                UpdateThumbnail();
                Save();
            }) { Enabled = _source != IntPtr.Zero });
            menu.Items.Add(new ToolStripMenuItem("조작 모드", null, (_, _) => ToggleSourceControl())
            {
                ShortcutKeyDisplayString = _settings.SourceControlShortcut == 0 ? "" : ShortcutKeys.Format(_settings.SourceControlShortcut),
                Checked = _settings.WebtoonModeEnabled,
                Enabled = _settings.WebtoonModeEnabled || (_sourcePid != 0 && SourceIsCurrent()),
                ToolTipText = "주소창을 눌러 입력 · 탭 클릭으로 전환 · 탭 위에서 휠 버튼으로 닫기"
            });
            menu.Items.Add(new ToolStripSeparator());
            var opacity = new ToolStripMenuItem("투명도");
            foreach (int percent in new[] { 100, 90, 80, 70, 60, 50, 40, 30, 20, 10 })
            {
                int value = percent;
                opacity.DropDownItems.Add(new ToolStripMenuItem($"{value}%", null, (_, _) => { _settings.OpacityPercent = value; ApplyAppearance(); Save(); }) { Checked = value == _settings.OpacityPercent });
            }
            menu.Items.Add(opacity);
            menu.Items.Add(new ToolStripMenuItem("클릭스루", null, (_, _) => ToggleClickThrough())
            { Checked = _settings.ClickThrough });
            var lockPosition = new ToolStripMenuItem("위치 잠금", null, (_, _) => { _settings.PositionLocked = !_settings.PositionLocked; Save(); }) { Checked = _settings.PositionLocked };
            menu.Items.Add(lockPosition);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("설정", null, (_, _) => OpenSettings()) { Enabled = !_shortcutSettingsOpen && !_selectingCrop });
            menu.Items.Add(new ToolStripMenuItem("최소화", null, (_, _) => WindowState = FormWindowState.Minimized));
            menu.Items.Add(new ToolStripMenuItem("YoutubePIP 종료", null, (_, _) => Close()));
        }
        finally { menu.ResumeLayout(false); }
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    private void SetSource(IntPtr hwnd, string title) => ConnectSource(hwnd, title, restoring: false);

    private void ConnectSource(IntPtr hwnd, string title, bool restoring)
    {
        if (!NativeMethods.IsWindow(hwnd)) return;
        CancelCropSelection();
        Unregister();
        if (_source != hwnd) _settings.WebtoonModeEnabled = false;
        _sourceStatus = "";
        _playbackPaused = false;
        _source = hwnd;
        NativeMethods.GetWindowThreadProcessId(hwnd, out _sourcePid);
        _discordSource = IsDiscordProcess(_sourcePid);
        _sourceGeneration++;
        _settings.LastSourceTitle = title;
        _settings.LastSourceProcess = WindowCatalog.BrowserName(hwnd);
        ClearCrop();
        int hr = NativeMethods.DwmRegisterThumbnail(Handle, _source, out _thumbnail);
        if (hr < 0 || _thumbnail == IntPtr.Zero)
        {
            _thumbnail = IntPtr.Zero;
            ClearSource(rememberBrowser: restoring);
            if (restoring) { ShowNotice("이전 브라우저를 복제할 수 없습니다."); return; }
            MessageBox.Show($"DWM 복제 등록 실패: 0x{hr:X8}", "YoutubePIP", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _store.PreserveDisconnectedView = false;
        if (restoring) RestoreStartupView();
        RefreshShortsInput();
        if (!restoring || !_settings.RestorePipSize) MatchWindowToSourceRatio();
        KeepWindowOnScreen();
        UpdateThumbnail();
        UpdateDiscordPreview();
        ScheduleRefresh(DateTime.Now);
        Invalidate();
        if (restoring)
        {
            _saveDelay.Stop();
            _geometryPending = false;
            if (_startupAutoFit) StartVideoFit();
        }
        else Save();
    }

    private void ClearSource(bool rememberBrowser = false)
    {
        _store.PreserveDisconnectedView = rememberBrowser && _settings.AutoReconnect;
        CancelCropSelection();
        Unregister();
        _sourceStatus = "";
        _playbackPaused = false;
        _source = IntPtr.Zero;
        _sourcePid = 0;
        _sourceGeneration++;
        _settings.WebtoonModeEnabled = false;
        ClearCrop();
        _notice = "";
        _noticeUntil = default;
        ScheduleRefresh(DateTime.Now);
        ClearToolbarHover();
        _shortsSourcePid = 0;
        _shortsContext = null;
        _shortsWheel?.Stop();
        _shortcuts?.Clear();
        if (!rememberBrowser || !_settings.AutoReconnect)
            _settings.LastSourceProcess = _settings.LastSourceTitle = "";
        Save();
        Invalidate();
    }

    private void Unregister()
    {
        ReleaseDiscordPreview();
        _discordSource = false;
        CancelBrowserInput();
        _lastThumbnail = null;
        if (_thumbnail != IntPtr.Zero) NativeMethods.DwmUnregisterThumbnail(_thumbnail);
        _thumbnail = IntPtr.Zero;
    }

    private void SelectRegion()
    {
        if (!_activeView || !Visible || WindowState != FormWindowState.Normal) return;
        if (_source == IntPtr.Zero || !NativeMethods.IsWindow(_source) || _thumbnail == IntPtr.Zero) return;
        if (_selectingCrop) { CancelCropSelection(); return; }
        _shortsWheel?.CancelPending();
        _cropRevision++;
        _priorClickThrough = _settings.ClickThrough;
        CancelBrowserInput();
        ClearToolbarHover();
        _selectingCrop = true;
        _draggingCrop = false;
        _cropSelection = Rectangle.Empty;
        if (_priorClickThrough) SetClickThrough(false);
        Cursor = Cursors.Cross;

        // Overlay is only a click-through drawing layer, not a new video/editor window.
        _cropOutline = new CropOutlineWindow();
        _cropOutline.Show(this);
        _cropToolbar = new CropToolbar(ApplySelectedCrop, ResetCropFromToolbar, () =>
        {
            _cropToolbar = null;
            CancelCropSelection();
        });
        PositionCropToolbar();
        _cropToolbar.Show(this);
        UpdateCropOutline();
        Activate();
    }

    // These bounds only make room for the toolbar. Never persist them as the user's layout.
    private Rectangle? _cropReturnBounds;
    private bool _arrangingCrop;

    private void PositionCropToolbar()
    {
        if (_arrangingCrop || !_selectingCrop || _cropToolbar is not { IsDisposed: false } bar ||
            WindowState != FormWindowState.Normal || _closing) return;
        _arrangingCrop = true;
        try
        {
            var area = Screen.FromRectangle(Bounds).WorkingArea;
            int gap = bar.FitToScreen(DeviceDpi, area.Width - MinimumSize.Width);
            int rightLimit = area.Right - gap - bar.Width;
            int width = Math.Min(Width, Math.Max(MinimumSize.Width, rightLimit - area.Left));
            int left = Math.Min(Left, rightLimit - width);
            if (Left != left || Width != width)
            {
                _cropReturnBounds ??= Bounds;
                Bounds = new Rectangle(left, Top, width, Height);
            }
            int top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - bar.Height));
            bar.Location = new Point(Right + gap, top);
        }
        finally { _arrangingCrop = false; }
    }

    private void RestoreCropLayout()
    {
        if (_cropReturnBounds is not Rectangle previous) return;
        _arrangingCrop = true;
        try
        {
            if (!_closing && !IsDisposed && !Disposing && WindowState == FormWindowState.Normal)
                Bounds = previous;
        }
        finally
        {
            _cropReturnBounds = null;
            _arrangingCrop = false;
        }
    }

    private void ResetCropFromToolbar()
    {
        // Reset is explicit: show the whole source again, but remain in crop mode.
        RestoreCropLayout();
        ClearCrop();
        _cropSelection = Rectangle.Empty;
        // The source rectangle must be explicitly reset to the whole source; omitting
        // DWM_TNP_RECTSOURCE can leave its previously configured clipping rectangle intact.
        if (_settings.KeepAspectRatio) MatchWindowToSourceRatio();
        KeepWindowOnScreen();
        UpdateThumbnail();
        PositionCropToolbar();
        UpdateCropOutline();
        _cropToolbar?.SetHasSelection(false);
        Invalidate();
        Save();
    }

    private void ApplySelectedCrop()
    {
        if (!_selectingCrop || _draggingCrop || _cropSelection.Width < 8 || _cropSelection.Height < 8) return;
        var selected = _cropSelection;
        var video = GetVideoRectangle();
        var fullSize = GetFullSourceSize();
        if (video.Width <= 0 || video.Height <= 0 || fullSize.Width <= 0 || fullSize.Height <= 0) return;
        var currentSource = CurrentCrop() ?? GetDefaultSourceRectangle();
        var crop = new Rectangle(
            currentSource.Left + (int)Math.Round((selected.Left - video.Left) * currentSource.Width / (double)video.Width),
            currentSource.Top + (int)Math.Round((selected.Top - video.Top) * currentSource.Height / (double)video.Height),
            Math.Max(1, (int)Math.Round(selected.Width * currentSource.Width / (double)video.Width)),
            Math.Max(1, (int)Math.Round(selected.Height * currentSource.Height / (double)video.Height)));
        crop = Rectangle.Intersect(crop, currentSource);
        if (crop.Width < 2 || crop.Height < 2) return;
        ApplyCrop(crop);
    }

    private async Task FitVideoAsync()
    {
        if (!CanFitVideo) return;
        var source = _source;
        var generation = _sourceGeneration;
        var title = WindowCatalog.ReadTitle(source);
        var revision = ++_cropRevision;
        var full = GetFullSourceSize();
        if (!NativeMethods.GetWindowRect(source, out var original)) return;
        _pendingFitRevision = revision;
        ShowNotice("영상 영역을 찾고 있습니다…");
        Rectangle crop;
        try
        {
            _videoSearch = Task.Run(() => VideoRegion.Find(source, full));
            crop = await _videoSearch.WaitAsync(TimeSpan.FromSeconds(4));
        }
        catch (Exception ex)
        {
            if (DiagnosticLog.Enabled) DiagnosticLog.Context.Write("Video fit " + ex.GetType().Name);
            crop = Rectangle.Empty;
        }

        // Finish the entire transition on the window thread, even if the caller has
        // no WinForms synchronization context. A second click must see a complete layout.
        if (IsDisposed || Disposing || !IsHandleCreated) return;
        if (InvokeRequired)
        {
            try { BeginInvoke((Action)Finish); }
            catch (InvalidOperationException) when (_closing || IsDisposed || !IsHandleCreated) { }
        }
        else Finish();

        void Finish()
        {
            if (_pendingFitRevision != revision) return;
            _pendingFitRevision = null;
            if (IsDisposed || Disposing) return;
            try
            {
                if (_closing || !_activeView || _shortcutSettingsOpen || _selectingCrop || revision != _cropRevision ||
                    generation != _sourceGeneration || !SourceIsCurrent()) return;
                if (crop.Width < 2 || crop.Height < 2 || title != WindowCatalog.ReadTitle(source) || full != GetFullSourceSize() || NativeMethods.IsIconic(source) ||
                    !NativeMethods.GetWindowRect(source, out var current) || !original.Equals(current))
                {
                    ShowNotice("영상을 찾지 못했습니다. ‘영역 선택’을 사용하세요.");
                    return;
                }
                ApplyCrop(crop, automatic: true);
                ShowNotice("영상에 맞췄습니다. 하단 버튼으로 되돌릴 수 있습니다.");
            }
            catch (Exception ex)
            {
                CrashLogger.Record(ex, "영상 자동 맞춤 적용");
                ShowNotice("영상을 맞출 수 없습니다.");
            }
        }
    }

    private void ApplyCrop(Rectangle crop, bool automatic = false)
    {
        _cropRevision++;
        if (automatic && !_settings.CropFromVideoFit)
        {
            // Retain the original coordinates so resizing the source does not round the crop twice.
            _beforeVideoFit = new FitView(
                new Rectangle(_settings.CropX, _settings.CropY, _settings.CropWidth, _settings.CropHeight),
                new Size(_settings.CropSourceWidth, _settings.CropSourceHeight), Bounds);
        }
        RememberCrop(crop, GetFullSourceSize(), automatic);
        CancelCropSelection();
        // Auto-fit changes the source rectangle only. DWM fits it inside the
        // existing viewport, including when switching between wide and tall video.
        if (!automatic)
        {
            MatchWindowToSourceRatio();
            KeepWindowOnScreen();
        }
        QueueGeometry();
        UpdateThumbnail();
        Invalidate();
        Save();
    }

    private void ToggleClickThrough()
    {
        if (_closing || _shortcutSettingsOpen || _selectingCrop) return;
        _settings.ClickThrough = !_settings.ClickThrough;
        _clickThroughReactivationArmed = _settings.ClickThrough && !ContainsFocus;
        ApplyAppearance();
        Save();
        ShowNotice(_settings.ClickThrough ? "클릭스루 켜짐" : "클릭스루 꺼짐");
    }

    private void SetClickThrough(bool enabled)
    {
        if (enabled) ClearToolbarHover();
        long style = NativeMethods.GetWindowLongPtr(Handle, NativeMethods.GWL_EXSTYLE).ToInt64();
        style |= NativeMethods.WS_EX_LAYERED;
        style = enabled ? style | NativeMethods.WS_EX_TRANSPARENT : style & ~NativeMethods.WS_EX_TRANSPARENT;
        NativeMethods.SetWindowLongPtr(Handle, NativeMethods.GWL_EXSTYLE, new IntPtr(style));
    }

    private void CancelCropSelection()
    {
        if (!_selectingCrop) return;
        _selectingCrop = false;
        RestoreCropLayout();
        _draggingCrop = false;
        _cropSelection = Rectangle.Empty;
        Cursor = Cursors.Default;
        Capture = false;
        if (_cropToolbar is not null)
        {
            var bar = _cropToolbar;
            _cropToolbar = null;
            bar.Close();
            bar.Dispose();
        }
        if (_cropOutline is not null)
        {
            var outline = _cropOutline;
            _cropOutline = null;
            outline.Close();
            outline.Dispose();
        }
        if (_priorClickThrough && !IsDisposed && IsHandleCreated) SetClickThrough(true);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (_selectingCrop && keyData == Keys.Escape)
        {
            CancelCropSelection();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        // The PIP/video area deliberately returns HTCLIENT to make right-click
        // reach this form reliably. Recreate title-bar dragging only on LEFT-down.
        // Preserve resize-edge hit tests, footer clicks, crop selection and lock.
        if (!_selectingCrop && e.Button == MouseButtons.Left
            && !_settings.PositionLocked && !_settings.ClickThrough && !_settings.WebtoonModeEnabled
            && e.Y < ClientSize.Height - FooterHeight
            && e.X >= 9 && e.X < ClientSize.Width - 9
            && e.Y >= 9 && e.Y < ClientSize.Height - FooterHeight - 4)
        {
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
            return;
        }
        if (!_selectingCrop) return;
        if (e.Button == MouseButtons.Right) { CancelCropSelection(); return; }
        if (e.Button != MouseButtons.Left) return;
        Rectangle video = GetVideoRectangle();
        if (video.Width <= 0 || video.Height <= 0 || !video.Contains(e.Location)) return;
        _cropStart = e.Location;
        _cropSelection = Rectangle.Empty;
        _cropToolbar?.SetHasSelection(false);
        _draggingCrop = true;
        Capture = true;
        UpdateCropOutline();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_selectingCrop || !_draggingCrop) return;
        Rectangle area = GetVideoRectangle();
        Point current = ClampPoint(e.Location, area);
        _cropSelection = Rectangle.FromLTRB(
            Math.Min(_cropStart.X, current.X), Math.Min(_cropStart.Y, current.Y),
            Math.Max(_cropStart.X, current.X), Math.Max(_cropStart.Y, current.Y));
        UpdateCropOutline();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (!_selectingCrop || !_draggingCrop || e.Button != MouseButtons.Left) return;
        _draggingCrop = false;
        Capture = false;
        if (_cropSelection.Width < 8 || _cropSelection.Height < 8)
        {
            // Too small to crop: remain in selection mode for another drag.
            _cropSelection = Rectangle.Empty;
            UpdateCropOutline();
            return;
        }
        // Keep the highlighted selection visible until the user clicks "적용".
        UpdateCropOutline();
        _cropToolbar?.SetHasSelection(true);
    }

    private Size GetFullSourceSize()
    {
        if (_thumbnail == IntPtr.Zero || NativeMethods.DwmQueryThumbnailSourceSize(_thumbnail, out var size) < 0)
            return Size.Empty;
        return size.Width > 0 && size.Height > 0 ? new Size(size.Width, size.Height) : Size.Empty;
    }

    private Rectangle GetVideoRectangle()
    {
        var rect = GetThumbnailDestination(GetSourceSize());
        return Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
    }

    private static Point ClampPoint(Point point, Rectangle area) => new(
        Math.Clamp(point.X, area.Left, area.Right),
        Math.Clamp(point.Y, area.Top, area.Bottom));

    private void UpdateCropOutline()
    {
        if (!_selectingCrop || _cropOutline is null || _cropOutline.IsDisposed) return;
        // Overlay coordinates are relative to the same client area as the DWM thumbnail.
        var clientOrigin = PointToScreen(Point.Empty);
        _cropOutline.SetSelection(_cropSelection, new Rectangle(clientOrigin, ClientSize));
    }

    private Rectangle? CurrentCrop()
    {
        if (_settings.CropWidth <= 0 || _settings.CropHeight <= 0) return null;
        var crop = new Rectangle(_settings.CropX, _settings.CropY, _settings.CropWidth, _settings.CropHeight);
        if (_thumbnail == IntPtr.Zero) return crop;
        // Always scale from the actual selection, never from an already rounded frame.
        var original = new Size(_settings.CropSourceWidth, _settings.CropSourceHeight);
        var current = GetFullSourceSize();
        if (current.IsEmpty) return Rectangle.Empty;
        return ResizeSavedCrop(crop, original, current);
    }

    private Size GetSourceSize()
    {
        return (CurrentCrop() ?? GetDefaultSourceRectangle()).Size;
    }

    private Rectangle GetDefaultSourceRectangle()
    {
        var full = new Rectangle(Point.Empty, GetFullSourceSize());
        if (full.IsEmpty || _source == IntPtr.Zero) return full;
        // Thumbnail coordinates include invisible resize borders. Use the visible
        // DWM frame, expressed in that same source coordinate system.
        if (!NativeMethods.GetWindowRect(_source, out var window)) return full;
        var source = VideoRegion.VisibleFrame(_source);
        source.Offset(-window.Left, -window.Top);
        // A visible-size thumbnail already excludes the borders from its dimensions.
        if (source.Size != full.Size) source = Rectangle.Intersect(full, source);
        if (source.Width < 32 || source.Height < 32) return full;
        // Windows 11 paints transparent rounded corners into the source image.
        // Trim its outer 8 logical pixels; changing the source window's own
        // corner preference would affect the user's browser outside YoutubePIP.
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) && !NativeMethods.IsZoomed(_source))
        {
            int inset = Math.Max(1, (int)Math.Ceiling(8 * NativeMethods.GetDpiForWindow(_source) / 96.0));
            if (source.Width > inset * 2 + 16 && source.Height > inset * 2 + 16)
                source.Inflate(-inset, -inset);
        }
        return source;
    }

    private void MatchWindowToSourceRatio()
    {
        if (_settings.PositionLocked || !_settings.KeepAspectRatio) return;
        Size src = GetSourceSize();
        if (src.Width <= 0 || src.Height <= 0) return;
        var area = GetSafeArea();
        Size fitted = GetAspectWindowSize(src, Width, MinimumSize, area.Size, FooterHeight);
        if (Size != fitted) Size = fitted;
    }

    private static Size GetAspectWindowSize(Size source, int preferredWidth, Size minimum, Size maximum, int footerHeight)
    {
        const int border = 4;
        double ratio = source.Height / (double)source.Width;
        double minimumVideoWidth = Math.Max(minimum.Width - border, Math.Max(1, minimum.Height - footerHeight - border) / ratio);
        double maximumVideoWidth = Math.Min(Math.Max(1, maximum.Width - border), Math.Max(1, maximum.Height - footerHeight - border) / ratio);
        // If a very extreme source ratio conflicts with OS minimum dimensions,
        // keep the legal minimum and let the normal screen clamp handle it.
        double videoWidth = Math.Clamp(preferredWidth - border, minimumVideoWidth, Math.Max(minimumVideoWidth, maximumVideoWidth));
        int width = Math.Clamp((int)Math.Round(videoWidth) + border, minimum.Width, Math.Max(minimum.Width, maximum.Width));
        int height = Math.Clamp((int)Math.Round((width - border) * ratio) + footerHeight + border,
            minimum.Height, Math.Max(minimum.Height, maximum.Height));
        return new Size(width, height);
    }

    private static Rectangle FitSizingEdge(Rectangle proposed, int edge, Size source, Size minimum)
    {
        // WMSZ_TOP/BOTTOM change height. Corners and side grips are width-driven.
        const int border = 4;
        double ratio = (double)source.Width / source.Height;
        int preferredWidth = edge is 3 or 6
            ? border + (int)Math.Round(Math.Max(1, proposed.Height - FooterHeight - border) * ratio)
            : proposed.Width;
        var size = GetAspectWindowSize(source, preferredWidth, minimum, new Size(int.MaxValue, int.MaxValue), FooterHeight);
        int x = edge is 1 or 4 or 7 ? proposed.Right - size.Width : proposed.Left;
        int y = edge is 3 or 4 or 5 ? proposed.Bottom - size.Height : proposed.Top;
        return new Rectangle(x, y, size.Width, size.Height);
    }

    private void ApplyAppearance()
    {
        int squareCorners = 1; // DWMWCP_DONOTROUND, ignored by older Windows.
        NativeMethods.DwmSetWindowAttribute(Handle, 33, ref squareCorners, sizeof(int));
        TopMost = _settings.AlwaysOnTop;
        Opacity = Math.Clamp(_settings.OpacityPercent, 10, 100) / 100d;
        SetClickThrough(_settings.ClickThrough);
    }

    private void UpdateThumbnail()
    {
        if (_sourceStatus.Length > 0 || !_activeView || _thumbnail == IntPtr.Zero || IsDisposed || ClientSize.Width <= 0 || ClientSize.Height <= 0)
            return;
        var source = CurrentCrop() ?? GetDefaultSourceRectangle();
        if (source.Width <= 0 || source.Height <= 0)
        {
            _shortsContext = null;
            _lastThumbnail = null;
            return;
        }
        if (_lastThumbnail is { } old && old.Source != source)
        {
            _sourceGeneration++;
            _shortsWheel?.CancelPending();
            _shortsContext = null;
        }
        var dest = GetThumbnailDestination(source.Size);
        var destination = Rectangle.FromLTRB(dest.Left, dest.Top, dest.Right, dest.Bottom);
        if (_lastThumbnail == (source, destination) &&
            (!NeedsInputContext || _shortsContext?.Generation == _sourceGeneration))
            return;

        var properties = new NativeMethods.DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = NativeMethods.DWM_TNP_RECTDESTINATION | NativeMethods.DWM_TNP_RECTSOURCE |
                NativeMethods.DWM_TNP_OPACITY | NativeMethods.DWM_TNP_VISIBLE | NativeMethods.DWM_TNP_SOURCECLIENTAREAONLY,
            rcDestination = dest,
            rcSource = new NativeMethods.RECT(source.Left, source.Top, source.Right, source.Bottom),
            opacity = 255, fVisible = true, fSourceClientAreaOnly = false
        };
        if (NativeMethods.DwmUpdateThumbnailProperties(_thumbnail, ref properties) < 0)
        {
            _shortsContext = null;
            _lastThumbnail = null;
            return;
        }
        _lastThumbnail = (source, destination);
        UpdateBrowserCoordinates();
    }

    private void UpdateBrowserCoordinates()
    {
        _shortsContext = null;
        if (!NeedsInputContext || _sourcePid == 0 || _lastThumbnail is not { } frame) return;
        var destination = frame.Destination;
        destination.Offset(PointToScreen(Point.Empty));
        // rcSource and browser input are both relative to the outer window.
        _shortsContext = new ShortsWheelContext(_source, _sourcePid, destination, frame.Source, _sourceGeneration);
    }

    private NativeMethods.RECT GetThumbnailDestination(Size src)
    {
        // Calculate all four edges from one inner rectangle. The previous
        // independent width/height rounding could leave a visibly asymmetric
        // right bezel when the source and the PIP had different aspect ratios.
        const int frame = 2;
        int videoHeight = Math.Max(1, ClientSize.Height - FooterHeight);
        var inner = Rectangle.FromLTRB(frame, frame,
            Math.Max(frame + 1, ClientSize.Width - frame),
            Math.Max(frame + 1, videoHeight - frame));
        if (!_settings.KeepAspectRatio)
            return new NativeMethods.RECT(inner.Left, inner.Top, inner.Right, inner.Bottom);
        if (src.Width <= 0 || src.Height <= 0)
            return new NativeMethods.RECT(inner.Left, inner.Top, inner.Right, inner.Bottom);

        // Fit without cropping, and center the unused area equally on both sides.
        // Integer rounding is applied once to the final size; the opposite edge
        // is derived from that same centered rectangle.
        double scale = Math.Min(inner.Width / (double)src.Width, inner.Height / (double)src.Height);
        int w = Math.Clamp((int)Math.Round(src.Width * scale), 1, inner.Width);
        int h = Math.Clamp((int)Math.Round(src.Height * scale), 1, inner.Height);
        int left = inner.Left + (inner.Width - w) / 2;
        int top = inner.Top + (inner.Height - h) / 2;
        return new NativeMethods.RECT(left, top, left + w, top + h);
    }

    private bool _settingsSaveFailureShown;
    private void Save()
    {
        if (!_ready || _closing || IsDisposed) return;
        _saveDelay.Stop();
        try
        {
            _store.Save(_settings);
            _geometryPending = false;
            _settingsSaveFailureShown = false;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // Move/resize autosaves must not produce a modal exception on every event.
            if (_settingsSaveFailureShown) return;
            _settingsSaveFailureShown = true;
            CrashLogger.Record(ex, "설정 자동 저장");
            ShowNotice(_store.LoadNotice ?? $"설정 저장 실패 · {ex.Message}");
        }
    }

    private ContextMenuStrip? _activePopup;

    private void RefreshWindowShortcuts()
    {
        _clickThroughShortcut ??= new GlobalShortcuts(Handle);
        if (!_clickThroughShortcut.TryApplyClickThrough(_settings.ClickThroughShortcut, out string clickError)) ShowNotice(clickError);
        _visibilityShortcut ??= new GlobalShortcuts(Handle);
        if (!_visibilityShortcut.TryApplyVisibility(_settings.HideWindowShortcut, out string error)) ShowNotice(error);
        _sourceControlShortcut ??= new GlobalShortcuts(Handle);
        if (!_sourceControlShortcut.TryApplySourceControl(_settings.SourceControlShortcut, out error)) ShowNotice(error);
    }

    private void ToggleWindowVisibility()
    {
        if (_closing || _selectingCrop || _shortcutSettingsOpen || HasOpenDialog) return;
        if (!_activeView) { RestoreWindow(); return; }
        _activePopup?.Close();
        // Start while the child can still signal a visible thumbnail to Chromium.
        if (_settings.PauseOnHide && _shortsSourcePid != 0)
            (_playbackPreview ??= new BrowserThumbnailPreview(Handle)).Start(videoTransition: true);
        Hide();
        if (!Visible && _settings.PauseOnHide && _shortsSourcePid != 0 && !_closing)
            RequestPlayback(PlaybackCommand.Pause);
        // Only an explicit hide starts the countdown. Temporary hides and minimization do not.
        if (!Visible && !_closing && !IsDisposed) _hiddenExitTimer.Start();
    }

    internal void RestoreWindow()
    {
        if (_closing || IsDisposed) return;
        bool restoringHide = !Visible && _hiddenExitTimer.Enabled;
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        if (!Visible) Show();
        BringToFront();
        UpdateActivity();
        if (restoringHide && _settings.PauseOnHide) RequestPlayback(PlaybackCommand.Resume);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        if (Visible) _hiddenExitTimer.Stop();
        base.OnVisibleChanged(e);
        UpdateActivity();
    }

    private bool VideoShortcutsActive => _shortsSourcePid != 0 && _settings.ShortcutsEnabled &&
        (_settings.WebtoonModeEnabled || _settings.VideoShortcutsInNormalMode);

    private bool PlaybackShortcutsActive => _shortsSourcePid != 0 &&
        (_settings.PlayPauseShortcut != 0 || _settings.SeekBackwardShortcut != 0 || _settings.SeekForwardShortcut != 0);

    private bool NeedsInputContext => _settings.WebtoonModeEnabled || VideoShortcutsActive;

    private void RefreshShortsInput()
    {
        CancelBrowserInput();
        _shortsSourcePid = ShortsWheelController.TryGetBrowserProcess(_source, out var pid) ? pid : 0;
        _shortsWheel?.Stop();
        _shortcuts?.Clear();
        _shortsContext = null;
        if (_sourcePid == 0 || !SourceIsCurrent())
        {
            _settings.WebtoonModeEnabled = false;
            return;
        }
        if (!_activeView || _shortcutSettingsOpen || (!NeedsInputContext && !PlaybackShortcutsActive)) return;
        try
        {
            if (_shortsWheel is null)
            {
                _shortsWheel = new ShortsWheelController(Handle, GetShortsContext);
                _shortsWheel.DeliveryFailed += message => ShowNotice(message);
                _shortsWheel.HandleLocalWheel = QueueLocalWheel;
                _shortsWheel.ProtectVideoShortcut = ProtectVideoShortcutForeground;
            }
            _shortsWheel.Sensitivity = _settings.ScrollSensitivity;
            _shortsWheel.Scrolling = ResetPointer;
            if (_settings.WebtoonModeEnabled) _shortsWheel.Start();
            if (!VideoShortcutsActive && !PlaybackShortcutsActive) return;
            _shortcuts ??= new GlobalShortcuts(Handle);
            var options = ShortcutOptions.FromSettings(_settings, VideoShortcutsActive);
            if (!_shortcuts.TryApply(options, out string error)) ShowNotice(error);
        }
        catch (Exception ex)
        {
            _shortsWheel?.Stop();
            _shortcuts?.Clear();
            _settings.WebtoonModeEnabled = false;
            CrashLogger.Report(ex, "조작 모드 시작");
        }
    }

    private ShortsWheelContext? GetShortsContext(Point point)
    {
        if (_sourceStatus.Length != 0 || _addressForm != null || !_settings.WebtoonModeEnabled || _closing || IsDisposed || !Visible || WindowState != FormWindowState.Normal ||
            _selectingCrop || _activePopup?.Visible == true || _thumbnail == IntPtr.Zero ||
            _shortsContext is not { } context || !context.VideoScreen.Contains(point)) return null;
        // Between refresh ticks never send an input to coordinates from the old source size.
        if (CurrentCrop() is Rectangle crop && crop != context.SourceRegion) return null;
        IntPtr root = NativeMethods.GetAncestor(NativeMethods.WindowFromPoint(point), 2);
        if (root != Handle)
        {
            if (!_settings.ClickThrough)
            {
                ShortsWheelTrace.Write($"SCOPE_REJECT reason=other_window_over_video root=0x{root.ToInt64():X}");
                return null;
            }
            NativeMethods.GetWindowThreadProcessId(root, out var pid);
            if (pid == (uint)Environment.ProcessId) return null;
        }
        return context;
    }

    // This hit test must not depend on browser context/renderer discovery: a stale
    // context should reject delivery, never make a video click activate the PIP.
    private bool IsWebtoonVideoPoint(Point point) =>
        _settings.WebtoonModeEnabled && !_settings.ClickThrough && !_selectingCrop &&
        !_closing && !IsDisposed && _activePopup?.Visible != true &&
        GetVideoRectangle().Contains(PointToClient(point));

    private void ProtectVideoShortcutForeground(ShortsWheelContext context, IntPtr original)
    {
        // Only the explicit video button action can arm this watcher. A wheel
        // gesture must never bring a previously active window to the front.
        if (_closing || !IsHandleCreated || IsDisposed) return;
        BeginInvoke((Action)(() =>
        {
            if (_shortsContext != context || !VideoShortcutsActive ||
                !_activeView || _closing || IsDisposed || _activePopup?.Visible == true) return;
            var current = NativeMethods.GetForegroundWindow();
            if (current != original && current != context.Source) return;
            _ = _webtoonFocusRestore.RestoreAsync(original, Handle, context.Source,
                () => !_closing && _activeView && !IsDisposed && VideoShortcutsActive &&
                    _activePopup?.Visible != true && _shortsContext == context);
        }));
    }

    private async void DeliverWebtoonClick(Point point, IntPtr originalForeground)
    {
        if (_addressForm != null)
        {
            if (!_addressForm.Submitting) _addressForm.CancelButton?.PerformClick();
            return;
        }
        if (GetShortsContext(point) is not { } context)
        {
            ShortsWheelTrace.Write("WEBTOON_CLICK rejected=context_unavailable");
            return;
        }
        if (_shortsSourcePid != 0)
        {
            if (BrowserControls.TryMapScreen(context, point, out var screen))
                await HandleBrowserClick(context, point, screen, originalForeground, middle: false);
            else if (SourceIsCurrent()) ShowNotice("원본 창을 복원하거나 대화상자를 닫아 주세요.");
            return;
        }
        PulseClick(point);
        // Only protect the actual foreground at press time. A saved window may now be in the background.
        _webtoonFocusRestore.Cancel();
        bool protect = originalForeground != IntPtr.Zero &&
            originalForeground != context.Source && originalForeground == NativeMethods.GetForegroundWindow();
        try
        {
            var guard = protect ? _webtoonFocusRestore.RestoreAsync(originalForeground, Handle, context.Source,
                () => _activeView && !_closing && !IsDisposed && _settings.WebtoonModeEnabled &&
                    _activePopup?.Visible != true && _sourceGeneration == context.Generation && _source == context.Source)
                : Task.CompletedTask;
            if (!WebtoonNavigation.Click(context, point, out var error))
            {
                _webtoonFocusRestore.Cancel();
                ShowNotice(error);
            }
            await guard;
        }
        catch (Exception ex) { CrashLogger.Record(ex, "원본 조작 클릭 포커스 복원"); }
    }

    private void ShowRightClickMenu(Point screenPoint) => ShowPopup(screenPoint, windowsOnly: false);

    private void ShowPopup(Point screenPoint, bool windowsOnly)
    {
        if (IsDisposed || !IsHandleCreated || !Visible || _settings.ClickThrough || _selectingCrop) return;
        if (!windowsOnly && (DateTime.UtcNow - _lastContextShowUtc).TotalMilliseconds < 250)
        {
            TraceContext("menu: duplicate suppressed");
            return;
        }
        ClearToolbarHover();
        _lastContextShowUtc = DateTime.UtcNow;
        CancelBrowserInput();
        _shortsWheel?.CancelPending();

        // A reused ContextMenuStrip can retain a native popup/owner state from
        // its previous display. Create a fresh ToolStrip for each invocation.
        // Build items BEFORE showing, not during Opening.
        ContextMenuStrip? popup = null;
        try
        {
            popup = BuildContextMenu();
            if (windowsOnly) AddWindowChoices(popup.Items);
            else PrepareContextMenu(popup);
            TraceContext($"menu: prepared items={popup.Items.Count}");
            if (popup.Items.Count == 0) { popup.Dispose(); return; }
            var shownPopup = popup;
            _activePopup = shownPopup;
            shownPopup.Closed += (_, e) =>
            {
                TraceContext($"menu: dispose queued reason={e.CloseReason}");
                if (ReferenceEquals(_activePopup, shownPopup)) _activePopup = null;
                if (!IsDisposed && IsHandleCreated)
                    BeginInvoke((Action)(() => shownPopup.Dispose()));
                else shownPopup.Dispose();
            };
            // Foreground the owner once, BEFORE opening. Do not call Activate()
            // after this: it can steal hover from the popup window.
            NativeMethods.SetForegroundWindow(Handle);
            // WinForms may retain mouse capture on the borderless PIP after the
            // right-button gesture. A captured owner can prevent ToolStrip from
            // receiving WM_MOUSEMOVE and its first mouse click, even though
            // keyboard navigation works. Hand capture back before Show().
            if (Capture) Capture = false;
            ReleaseCapture();
            TraceContext("menu: owner mouse capture released");
            TraceContext("menu: showing (screen coordinates)");
            // Use the PIP as the explicit owner so ToolStrip receives normal
            // mouse activation, hover and first-click input. The earlier blank
            // popup occurred with an old/rebuilt menu; this version prepares
            // a fresh menu fully before calling Show.
            if (windowsOnly) shownPopup.Show(this, PointToClient(screenPoint), ToolStripDropDownDirection.AboveLeft);
            else shownPopup.Show(this, PointToClient(screenPoint));
            TraceContext($"menu: Show returned visible={shownPopup.Visible} items={shownPopup.Items.Count}");
        }
        catch (Exception ex)
        {
            TraceContext("menu: Show exception=" + ex.GetType().Name + ": " + ex.Message);
            if (popup is not null && !popup.Visible) popup.Dispose();
            CrashLogger.Record(ex, windowsOnly ? "창 선택 목록 표시" : "우클릭 메뉴 표시");
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == GlobalShortcuts.Message &&
            _clickThroughShortcut?.Matches(m.WParam.ToInt32(), m.LParam) == true)
        {
            if (_activeView && !Modal && !HasOpenDialog) ToggleClickThrough();
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == GlobalShortcuts.Message &&
            _visibilityShortcut?.Matches(m.WParam.ToInt32(), m.LParam) == true)
        {
            ToggleWindowVisibility();
            m.Result = IntPtr.Zero;
            return;
        }
        if (HandleControlShortcut(ref m)) return;
        if (m.Msg == GlobalShortcuts.Message && _shortcuts is not null)
        {
            int id = m.WParam.ToInt32();
            if (id is GlobalShortcuts.PlayPauseId or GlobalShortcuts.SeekBackwardId or GlobalShortcuts.SeekForwardId &&
                PlaybackShortcutsActive && _shortcuts.Matches(id, m.LParam))
            {
                RequestPlayback(id switch
                {
                    GlobalShortcuts.SeekBackwardId => PlaybackCommand.Backward,
                    GlobalShortcuts.SeekForwardId => PlaybackCommand.Forward,
                    _ => PlaybackCommand.Toggle
                });
            }
            else if (_shortcuts.TryGetDirection(id, m.LParam, out int delta) &&
                VideoShortcutsActive && _sourceStatus.Length == 0 && _addressForm == null &&
                _activeView && _browserInput == null && !_shortcutSettingsOpen && !_closing && !_selectingCrop &&
                _activePopup?.Visible != true && !Modal && !HasOpenDialog &&
                Visible && WindowState == FormWindowState.Normal && _shortsContext is { } context)
                _shortsWheel?.NavigateVideo(context, delta);
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == ShortsWheelController.DispatchMessage)
        {
            _shortsWheel?.ProcessPending();
            m.Result = IntPtr.Zero;
            return;
        }
        if (_settings is null) { base.WndProc(ref m); return; }
        if (_shortsSourcePid != 0 && _tabCloseClicks.TryHandle(ref m, IsWebtoonVideoPoint,
            CloseBrowserTab, () => _shortsContext, middle: true)) return;
        if (HandleShiftDrag(ref m)) return;
        if (_webtoonClicks.TryHandle(ref m, IsWebtoonVideoPoint, DeliverWebtoonClick, () => _shortsContext)) return;
        if (m.Msg == WM_SIZING && _settings.KeepAspectRatio && !_settings.PositionLocked)
        {
            Size sourceSize = GetSourceSize();
            if (sourceSize.Width > 0 && sourceSize.Height > 0)
            {
                var rect = Marshal.PtrToStructure<NativeMethods.RECT>(m.LParam);
                int sizingEdge = m.WParam.ToInt32();
                var proposed = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
                var result = FitSizingEdge(proposed, sizingEdge, sourceSize, MinimumSize);
                rect = new NativeMethods.RECT(result.Left, result.Top, result.Right, result.Bottom);
                Marshal.StructureToPtr(rect, m.LParam, false);
                m.Result = (IntPtr)1;
                return;
            }
        }
        if (_selectingCrop && m.Msg == WM_NCHITTEST)
        {
            base.WndProc(ref m);
            if (m.Result.ToInt64() == HTCLIENT || m.Result.ToInt64() == HTCAPTION ||
                (m.Result.ToInt64() >= HTLEFT && m.Result.ToInt64() <= HTBOTTOMRIGHT))
                m.Result = (IntPtr)HTCLIENT;
            return;
        }
        // Ensure the first right click works even if the always-on-top window wasn't active.
        if (m.Msg == WM_MOUSEACTIVATE && !_settings.ClickThrough && _activePopup?.Visible != true)
        {
            TraceContext("WM_MOUSEACTIVATE");
            // Webtoon video clicks must also leave the currently active app alone.
            m.Result = IsWebtoonVideoPoint(Cursor.Position)
                ? (IntPtr)3 /* MA_NOACTIVATE: deliver the click without activation */
                : (IntPtr)MA_ACTIVATE;
            return;
        }
        // Do not depend on WM_CONTEXTMENU for the initial click. Some Windows
        // configurations consume that message while activating this borderless
        // topmost window. Arm on button-down, then open after physical release.
        if (m.Msg == WM_RBUTTONDOWN || m.Msg == WM_NCRBUTTONDOWN)
        {
            TraceContext(m.Msg == WM_RBUTTONDOWN ? "WM_RBUTTONDOWN" : "WM_NCRBUTTONDOWN");
            if (!_settings.ClickThrough && !_selectingCrop)
            {
                _rightClickScreenPoint = Cursor.Position;
                _rightClickArmed = true;
                _rightClickReleasePoll.Start();
            }
            base.WndProc(ref m);
            return;
        }
        if (m.Msg == WM_RBUTTONUP || m.Msg == WM_NCRBUTTONUP)
        {
            TraceContext(m.Msg == WM_RBUTTONUP ? "WM_RBUTTONUP" : "WM_NCRBUTTONUP");
            // The polling fallback also handles cases where button-up is eaten.
            if (_rightClickArmed && (Control.MouseButtons & MouseButtons.Right) == 0)
            {
                _rightClickArmed = false;
                _rightClickReleasePoll.Stop();
                var screenPoint = _rightClickScreenPoint;
                BeginInvoke((Action)(() => ShowRightClickMenu(screenPoint)));
            }
            m.Result = IntPtr.Zero;
            return;
        }
        if (m.Msg == WM_CONTEXTMENU)
        {
            TraceContext("WM_CONTEXTMENU lParam=" + m.LParam.ToInt64());
            // Ignore duplicate native context-menu messages for a mouse click.
            // Preserve the keyboard context-menu key (lParam == -1).
            if (!_rightClickArmed && !_settings.ClickThrough && !_selectingCrop
                && (m.LParam.ToInt64() == -1 ||
                    (DateTime.UtcNow - _lastContextShowUtc).TotalMilliseconds >= 250))
            {
                var point = Cursor.Position;
                BeginInvoke((Action)(() => ShowRightClickMenu(point)));
            }
            m.Result = IntPtr.Zero;
            return;
        }
        base.WndProc(ref m);
        if (m.Msg != WM_NCHITTEST || _settings.ClickThrough || m.Result.ToInt64() != HTCLIENT) return;
        if (_settings.PositionLocked) return;
        long packed = m.LParam.ToInt64();
        var cursor = new Point((short)(packed & 0xffff), (short)((packed >> 16) & 0xffff));
        var c = PointToClient(cursor);
        if (ToolbarHit(c) != ToolbarAction.None) return;
        if (c.Y >= ClientSize.Height - FooterHeight + 4 && c.Y < ClientSize.Height - 4)
        {
            m.Result = (IntPtr)HTCLIENT;
            return;
        }
        const int edge = 9;
        // A small PIP can place the entire sidebar icon inside the resize strip.
        // Keep the corners and outer rim for resizing while controlling a page.
        int side = c.Y >= edge && c.Y < ClientSize.Height - edge && IsWebtoonVideoPoint(cursor) ? 4 : edge;
        bool left = c.X < side, right = c.X >= ClientSize.Width - side;
        bool top = c.Y < edge, bottom = c.Y >= ClientSize.Height - edge;
        int hit = top && left ? HTTOPLEFT : top && right ? HTTOPRIGHT
            : bottom && left ? HTBOTTOMLEFT : bottom && right ? HTBOTTOMRIGHT
            : left ? HTLEFT : right ? HTRIGHT : top ? HTTOP : bottom ? HTBOTTOM : HTCLIENT;
        m.Result = (IntPtr)hit;
    }

    // Keep the entire PIP visible within the current monitor's usable desktop area.
    // A percentage limit avoids filling the screen or escaping above the taskbar.
    private Rectangle GetSafeArea()
    {
        var area = Screen.FromRectangle(Bounds).WorkingArea;
        int marginX = Math.Max(12, (int)Math.Round(area.Width * 0.05));
        int marginY = Math.Max(12, (int)Math.Round(area.Height * 0.05));
        return Rectangle.Inflate(area, -marginX, -marginY);
    }

    private void KeepWindowOnScreen()
    {
        if (WindowState != FormWindowState.Normal || (_ready && _settings.PositionLocked)) return;
        var area = GetSafeArea();
        int width = Math.Min(Width, area.Width);
        int height = Math.Min(Height, area.Height);
        int x = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - width));
        int y = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - height));
        var safe = new Rectangle(x, y, width, height);
        if (Bounds != safe) Bounds = safe;
    }

    // Wheel zoom uses the screen working area (90% maximum) and keeps aspect ratio
    // by constraining both dimensions together; never centers beyond screen bounds.
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        var modifier = WheelModifier();
        if (_settings.WebtoonModeEnabled && modifier == Keys.None)
        {
            _shortsWheel?.Capture(PointToScreen(e.Location), e.Delta);
            return;
        }
        base.OnMouseWheel(e);
        AdjustViewWheel(modifier, e.Delta);
    }

    private void ResizeByWheel(int steps)
    {
        var area = GetSafeArea();
        // Two wheel detents now equal the previous single-detent zoom.
        double requested = Math.Pow(1.10, steps / 2.0);
        int maxWidth = Math.Max(MinimumSize.Width, area.Width);
        int maxHeight = Math.Max(MinimumSize.Height, area.Height);
        int width, height;
        var src = _settings.KeepAspectRatio && _source != IntPtr.Zero ? GetSourceSize() : Size.Empty;
        if (src.Width > 0 && src.Height > 0)
        {
            var fitted = GetAspectWindowSize(src, (int)Math.Round(Width * requested), MinimumSize, new Size(maxWidth, maxHeight), FooterHeight);
            width = fitted.Width;
            height = fitted.Height;
        }
        else
        {
            double fit = Math.Min(requested, Math.Min(maxWidth / (double)Width, maxHeight / (double)Height));
            if (requested < 1) fit = requested;
            width = Math.Clamp((int)Math.Round(Width * fit), MinimumSize.Width, maxWidth);
            height = Math.Clamp((int)Math.Round(Height * fit), MinimumSize.Height, maxHeight);
        }
        if (width == Width && height == Height) return;
        int centerX = Left + Width / 2, centerY = Top + Height / 2;
        int newX = Math.Clamp(centerX - width / 2, area.Left, Math.Max(area.Left, area.Right - width));
        int newY = Math.Clamp(centerY - height / 2, area.Top, Math.Max(area.Top, area.Bottom - height));
        Bounds = new Rectangle(newX, newY, width, height);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (_selectingCrop || e.Button != MouseButtons.Left || IsDisposed || Disposing) return;
        try
        {
            if (TryToolbarClick(e.Location)) return;
        }
        catch (Exception ex)
        {
            CrashLogger.Report(ex, "PIP 좌클릭");
        }
    }

    private void ShowNotice(string message)
    {
        _notice = message;
        _noticeUntil = DateTime.Now.AddSeconds(4);
        ScheduleRefresh(DateTime.Now);
        Invalidate(new Rectangle(0, ClientSize.Height - FooterHeight, ClientSize.Width, FooterHeight));
    }

    private void OpenSettings()
    {
        if (_closing || _shortcutSettingsOpen || _selectingCrop) return;
        FlushGeometry();
        CancelBrowserInput();
        _shortsWheel?.Stop();
        ClearToolbarHover();
        _shortcutSettingsOpen = true;
        _shortcuts?.Clear();
        _visibilityShortcut?.Clear();
        _clickThroughShortcut?.Clear();
        _sourceControlShortcut?.Clear();
        _cropRevision++;
        var before = new Rectangle(_settings.PipX, _settings.PipY, _settings.PipWidth, _settings.PipHeight);
        bool keepRatio = _settings.KeepAspectRatio;
        try
        {
            using var dialog = new NewSettingsDialog(_settings, _store) { TopMost = true };
            dialog.ShowDialog(this);
        }
        finally
        {
            _shortcutSettingsOpen = false;
            ResumeAfterSettings(before, keepRatio);
        }
    }

    private void ResumeAfterSettings(Rectangle before, bool keepRatio)
    {
        // The tray or the hidden-window timer can close the owner inside ShowDialog.
        if (_closing || Disposing || IsDisposed || !IsHandleCreated) return;
        var after = new Rectangle(_settings.PipX, _settings.PipY, _settings.PipWidth, _settings.PipHeight);
        if (before != after && WindowState == FormWindowState.Normal)
        {
            Bounds = after;
            KeepWindowOnScreen();
        }
        if (_settings.KeepAspectRatio && (!keepRatio || before != after)) MatchWindowToSourceRatio();
        RefreshShortsInput();
        RefreshWindowShortcuts();
        _clickThroughReactivationArmed = _settings.ClickThrough && !ContainsFocus;
        ApplyAppearance();
        UpdateThumbnail();
        UpdateDiscordPreview();
        Invalidate();
    }

    private void DrawFooter(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int top = ClientSize.Height - FooterHeight;
        using var background = new SolidBrush(Color.FromArgb(34, 35, 39));
        using var border = new Pen(Color.FromArgb(65, 65, 65));
        g.FillRectangle(background, 0, top, ClientSize.Width, FooterHeight);
        g.DrawLine(border, 0, top, ClientSize.Width, top);
        DrawToolbar(g, top, FooterHeight);
        var bounds = new Rectangle(12, top + 1, Math.Max(0, _windowButton.Left - 20), FooterHeight - 2);
        var now = DateTime.Now;
        if (_noticeUntil > now || _sourceStatus.Length > 0)
        {
            TextRenderer.DrawText(g, _sourceStatus.Length > 0 ? _sourceStatus : _notice, Font, bounds, Color.White,
                TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        else
        {
            _displayedMinute = now.Ticks / TimeSpan.TicksPerMinute;
            _headerClock.Draw(g, bounds, now, _settings.ClockUse12Hour);
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _hiddenExitTimer.Dispose();
        if (_settings.AutoReconnect && _source != IntPtr.Zero && _shortsSourcePid != 0 && SourceIsCurrent())
        {
            // The active video may have changed since the browser was selected.
            var title = WindowCatalog.ReadTitle(_source);
            if (title.Length > 0 && title != _settings.LastSourceTitle)
            {
                _settings.LastSourceTitle = title;
                _settings.LastSourceProcess = WindowCatalog.BrowserName(_source);
                Save();
            }
        }
        FlushGeometry();
        _closing = true;
        _activeView = false;
        _saveDelay.Dispose();
        _webtoonForegroundHistory.Dispose();
        _playbackPreview?.Dispose();
        _webtoonFocusRestore.Dispose();
        _shortcuts?.Dispose();
        _visibilityShortcut?.Dispose();
        _clickThroughShortcut?.Dispose();
        _sourceControlShortcut?.Dispose();
        _shortsWheel?.Dispose();
        _shortsContext = null;
        _rightClickReleasePoll.Stop();
        _rightClickReleasePoll.Dispose();
        CancelCropSelection();
        _watch.Stop();
        _watch.Dispose();
        Unregister();
        base.OnFormClosed(e);
    }
}
