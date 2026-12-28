using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using YoutubePIP.Services;

namespace YoutubePIP.Windows;

public sealed partial class PipWindow
{
    private readonly record struct FitView(Rectangle Crop, Size SourceSize, Rectangle Bounds);
    private FitView? _beforeVideoFit;
    private int? _pendingFitRevision;
    private GlobalShortcuts? _sourceControlShortcut;
    private Rectangle _startupCrop;
    private Size _startupSource;
    private bool _startupAutoFit, _startupControl;
    private int _zoomRemainder, _opacityRemainder;

    private void PrepareStartupView()
    {
        _store.PreserveDisconnectedView = _settings.AutoReconnect;
        // Hold the saved view aside until the existing reconnect check finds one exact browser match.
        if (_settings.AutoReconnect)
        {
            if (_settings.RestoreLastCrop)
            {
                _startupCrop = CurrentCrop() ?? Rectangle.Empty;
                _startupSource = new Size(_settings.CropSourceWidth, _settings.CropSourceHeight);
                _startupAutoFit = _settings.CropFromVideoFit;
            }
            _startupControl = _settings.RestoreSourceControl && _settings.WebtoonModeEnabled;
        }
        _settings.WebtoonModeEnabled = false;
        ClearCrop();
    }

    private void ClearCrop()
    {
        _beforeVideoFit = null;
        _pendingFitRevision = null;
        _settings.CropX = _settings.CropY = _settings.CropWidth = _settings.CropHeight = 0;
        _settings.CropSourceWidth = _settings.CropSourceHeight = 0;
        _settings.CropFromVideoFit = false;
    }

    private void RememberCrop(Rectangle crop, Size source, bool automatic)
    {
        if (!automatic) _beforeVideoFit = null;
        _settings.CropX = crop.X;
        _settings.CropY = crop.Y;
        _settings.CropWidth = crop.Width;
        _settings.CropHeight = crop.Height;
        _settings.CropSourceWidth = source.Width;
        _settings.CropSourceHeight = source.Height;
        _settings.CropFromVideoFit = automatic;
    }

    private static Rectangle ResizeSavedCrop(Rectangle crop, Size original, Size current)
    {
        // The compositor can briefly return no dimensions just after a reconnect.
        if (current.IsEmpty) current = original;
        if (current.Width < 2 || current.Height < 2 || crop.Width < 2 || crop.Height < 2 ||
            crop.X < 0 || crop.Y < 0) return Rectangle.Empty;
        if (original.IsEmpty) original = current;
        if (original.Width < 2 || original.Height < 2 || (long)crop.X + crop.Width > original.Width ||
            (long)crop.Y + crop.Height > original.Height) return Rectangle.Empty;
        int X(int x) => (int)Math.Round(x * (double)current.Width / original.Width);
        int Y(int y) => (int)Math.Round(y * (double)current.Height / original.Height);
        int left = Math.Min(X(crop.Left), current.Width - 2);
        int top = Math.Min(Y(crop.Top), current.Height - 2);
        return Rectangle.FromLTRB(left, top, Math.Max(left + 2, X(crop.Right)), Math.Max(top + 2, Y(crop.Bottom)));
    }

    private void RestoreStartupView()
    {
        var source = GetFullSourceSize();
        var crop = ResizeSavedCrop(_startupCrop, _startupSource, source);
        if (!crop.IsEmpty) RememberCrop(crop, source.IsEmpty ? _startupSource : source, _startupAutoFit);
        _settings.WebtoonModeEnabled = _startupControl;
    }

    private bool CanUseViewCommands => _activeView && !_closing && !IsDisposed && !_selectingCrop &&
        !_shortcutSettingsOpen && !Modal && _addressForm is null && _browserInput is null &&
        _thumbnail != IntPtr.Zero && _source != IntPtr.Zero && SourceIsCurrent();

    private void ToggleSourceControl()
    {
        if (_closing || _selectingCrop || _shortcutSettingsOpen || _sourcePid == 0 || !SourceIsCurrent()) return;
        DismissToolbarHint();
        _settings.WebtoonModeEnabled = !_settings.WebtoonModeEnabled;
        _sourceGeneration++;
        RefreshShortsInput();
        UpdateThumbnail();
        Save();
        ShowNotice(_settings.WebtoonModeEnabled ? "조작 모드 · PIP에서 클릭 및 휠 사용" : "조작 모드 꺼짐");
    }

    private void RestoreBeforeVideoFit()
    {
        var previous = _beforeVideoFit;
        _cropRevision++;
        ClearCrop();
        if (previous is FitView view)
        {
            if (!view.Crop.IsEmpty) RememberCrop(view.Crop, view.SourceSize, automatic: false);
            if (!_settings.PositionLocked) Bounds = view.Bounds;
        }
        else
        {
            // A fit restored at startup has no earlier selection in this session.
            MatchWindowToSourceRatio();
        }
        KeepWindowOnScreen();
        QueueGeometry();
        UpdateThumbnail();
        Invalidate();
        Save();
        ShowNotice(previous.HasValue ? "맞춤 전 화면으로 돌아왔습니다." : "전체 창으로 돌아왔습니다.");
    }

    private bool HandleControlShortcut(ref Message message)
    {
        if (message.Msg != GlobalShortcuts.Message ||
            _sourceControlShortcut?.Matches(message.WParam.ToInt32(), message.LParam) != true) return false;
        if (CanUseViewCommands && _activePopup?.Visible != true && !HasOpenDialog)
            ToggleSourceControl();
        message.Result = IntPtr.Zero;
        return true;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    private static Keys WheelModifier()
    {
        if (GetAsyncKeyState((int)Keys.ControlKey) < 0) return Keys.Control;
        if (GetAsyncKeyState((int)Keys.Menu) < 0) return Keys.Alt;
        return Keys.None;
    }

    // A low-level wheel callback must return immediately. Keep modified input local to the PIP.
    private bool QueueLocalWheel(int delta)
    {
        var key = WheelModifier();
        if (key == Keys.None) return false;
        long generation = _sourceGeneration;
        BeginInvoke((Action)(() =>
        {
            if (generation == _sourceGeneration && _settings.WebtoonModeEnabled) AdjustViewWheel(key, delta);
        }));
        return true;
    }

    private void AdjustViewWheel(Keys modifier, int delta)
    {
        if (!_activeView || _closing || IsDisposed || _selectingCrop || _shortcutSettingsOpen ||
            _activePopup?.Visible == true || WindowState != FormWindowState.Normal) return;
        if (modifier == Keys.Alt)
        {
            _opacityRemainder += delta;
            int steps = _opacityRemainder / SystemInformation.MouseWheelScrollDelta;
            _opacityRemainder %= SystemInformation.MouseWheelScrollDelta;
            if (steps == 0) return;
            int opacity = Math.Clamp(_settings.OpacityPercent + steps * 5, 10, 100);
            if (_settings.OpacityPercent == opacity) return;
            _settings.OpacityPercent = opacity;
            Opacity = opacity / 100d;
            ShowNotice($"불투명도 {opacity}%");
            Save();
            return;
        }
        if (_settings.PositionLocked) return;
        _zoomRemainder += delta;
        int zoom = _zoomRemainder / SystemInformation.MouseWheelScrollDelta;
        _zoomRemainder %= SystemInformation.MouseWheelScrollDelta;
        if (zoom != 0) ResizeByWheel(zoom);
    }

    private bool HandleShiftDrag(ref Message message)
    {
        if (message.Msg != 0x0201 || (message.WParam.ToInt64() & 4) == 0 || !_settings.WebtoonModeEnabled) return false;
        long pos = message.LParam.ToInt64();
        var point = new Point((short)pos, (short)(pos >> 16));
        if (!IsWebtoonVideoPoint(PointToScreen(point))) return false;
        if (!_settings.PositionLocked && CanUseViewCommands)
        {
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }
        message.Result = IntPtr.Zero;
        return true;
    }

    private bool CanFitVideo => _activeView && !_selectingCrop && _shortsSourcePid != 0 &&
        _videoSearch?.IsCompleted != false && !_shortcutSettingsOpen && !_closing;

    private void FitVideoFromButton()
    {
        if (_shortsSourcePid == 0) { ShowNotice("지원되는 브라우저 창을 먼저 선택하세요."); return; }
        if (!CanUseViewCommands) return;
        if (_pendingFitRevision == _cropRevision)
        {
            // Ignore a late search result if the button was pressed again while searching.
            _cropRevision++;
            _pendingFitRevision = null;
            ShowNotice("영상 자동 맞춤을 취소했습니다.");
            return;
        }
        if (_settings.CropFromVideoFit) RestoreBeforeVideoFit();
        else StartVideoFit();
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && _videoFitButton.Contains(e.Location) && CanUseToolbar)
            TryToolbarClick(e.Location);
    }

    private async void StartVideoFit()
    {
        if (_shortsSourcePid == 0) { ShowNotice("지원되는 브라우저 창을 먼저 선택하세요."); return; }
        try { await FitVideoAsync(); }
        catch (Exception ex) { CrashLogger.Record(ex, "영상 자동 맞춤"); ShowNotice("영상 영역을 맞출 수 없습니다."); }
    }
}
