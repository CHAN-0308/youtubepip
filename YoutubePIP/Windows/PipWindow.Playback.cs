using System.Drawing;
using System.Windows.Forms;
using YoutubePIP.Native;
using YoutubePIP.Services;

namespace YoutubePIP.Windows;

public sealed partial class PipWindow
{
    private BrowserThumbnailPreview? _playbackPreview;
    private Task _playbackTail = Task.CompletedTask;
    private int _playbackPending;
    private bool _playbackPaused;

    private void RequestPlayback(PlaybackCommand command)
    {
        bool hiding = command == PlaybackCommand.Pause;
        if (_shortsSourcePid == 0)
        {
            if (!hiding) ShowNotice("유튜브가 열린 브라우저를 선택하세요.");
            return;
        }
        if (!hiding && _playbackPending >= 6) return;

        var context = new ShortsWheelContext(_source, _sourcePid, Rectangle.Empty, Rectangle.Empty, _sourceGeneration);
        bool Current() => !_closing && !IsDisposed && IsHandleCreated && _sourceGeneration == context.Generation &&
            _source == context.Source && SourceInputTarget.IsCurrent(context) &&
            (hiding ? !Visible && _settings.PauseOnHide :
                _activeView && Visible && _sourceStatus.Length == 0 && !_shortcutSettingsOpen && !_selectingCrop &&
                _activePopup?.Visible != true && !HasOpenDialog && !Modal && _addressForm == null);

        if (!Current()) return;
        var previous = _playbackTail;
        _playbackTail = RunInputOnUi(async () =>
        {
            _playbackPending++;
            try
            {
                await previous;
                if (!Current()) return;
                using var timeout = new CancellationTokenSource(2800);
                var token = timeout.Token;
                while (_browserInput != null || _shortsWheel?.WorkerBusy == true || _pageWorker is { IsCompleted: false })
                {
                    await Task.Delay(30, token);
                    if (!Current()) return;
                }
                (_playbackPreview ??= new BrowserThumbnailPreview(Handle)).Start(videoTransition: true);
                await Task.Delay(120, token);
                if (!Current()) return;
                var original = NativeMethods.GetForegroundWindow();
                if (original == IntPtr.Zero) return;
                bool armed = false;
                bool Confirm()
                {
                    if (token.IsCancellationRequested || !Current() || _browserInput != null ||
                        _shortsWheel?.WorkerBusy == true || NativeMethods.GetForegroundWindow() != original) return false;
                    if (!armed && original != context.Source)
                    {
                        armed = true;
                        _ = _webtoonFocusRestore.WatchPageAsync(original, Handle, context.Source,
                            () => !_closing && !IsDisposed && _source == context.Source && SourceInputTarget.IsCurrent(context));
                    }
                    return true;
                }

                bool? paused = null;
                var action = Task.Run(() => YouTubePlayback.Execute(context, command, original, token,
                    () => (bool)Invoke((Func<bool>)Confirm), out paused), token);
                _pageWorker = action;
                if (await action.WaitAsync(token))
                {
                    if (paused.HasValue && Current() && _playbackPaused != paused.Value)
                    {
                        _playbackPaused = paused.Value;
                        Invalidate(_playbackButton);
                        _toolbarTip?.Invalidate();
                    }
                    return;
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { CrashLogger.Record(ex, "유튜브 재생 제어"); }
            finally { _playbackPending--; }
            if (!hiding && command != PlaybackCommand.Inspect && Current()) ShowNotice("유튜브 재생 컨트롤을 확인할 수 없습니다.");
        });
    }
}
