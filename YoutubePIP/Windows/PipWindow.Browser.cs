using System.Drawing;
using System.Windows.Forms;
using YoutubePIP.Native;
using YoutubePIP.Services;

namespace YoutubePIP.Windows;

public sealed partial class PipWindow
{
    private readonly WebtoonClickRouter _tabCloseClicks = new();
    private BrowserAddressForm? _addressForm;
    private CancellationTokenSource? _browserInput;
    private readonly record struct PagePress(Point Point, Point Screen, IntPtr Renderer, long Time);
    private readonly System.Collections.Concurrent.ConcurrentQueue<PagePress> _pagePresses = new();
    private (PagePress Press, IntPtr Foreground)? _afterSwitch;
    private bool _dispatchingClicks;
    private Task? _pageWorker;
    private ShortsWheelContext? _clickBatchContext;
    private IntPtr _clickForeground;
    private bool _pageAccepted;
    private bool _pageMissed;
    private IntPtr _clickedRenderer;

    private void CancelBrowserInput()
    {
        ResetInputFeedback();
        _pagePresses.Clear();
        _afterSwitch = null;
        _clickBatchContext = null;
        _browserInput?.Cancel();
        _addressForm?.Close();
    }

    private bool BrowserCurrent(ShortsWheelContext context) =>
        !_closing && !IsDisposed && _activeView && !_selectingCrop && !_shortcutSettingsOpen &&
        !_settings.ClickThrough && _settings.WebtoonModeEnabled && _shortsContext == context &&
        _sourceGeneration == context.Generation && _activePopup?.Visible != true && SourceInputTarget.IsCurrent(context);

    private void CloseBrowserTab(Point point, IntPtr original)
    {
        if (GetShortsContext(point) is { } context && BrowserControls.TryMap(context, point, out var screen))
            _ = HandleBrowserClick(context, point, screen, original, middle: true);
    }

    // A native window message can arrive outside a WPF dispatcher callback.
    // Keep continuations (including address editor creation) on the owning UI
    // thread even if the ambient context only posts to the thread pool.
    private Task RunInputOnUi(Func<Task> run)
    {
        if (_closing || IsDisposed || !IsHandleCreated || InvokeRequired) return Task.CompletedTask;
        var previous = SynchronizationContext.Current;
        if (previous is WindowsFormsSynchronizationContext or System.Windows.Threading.DispatcherSynchronizationContext)
            return run();
        SynchronizationContext.SetSynchronizationContext(
            new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        try { return run(); }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private Task HandleBrowserClick(ShortsWheelContext context, Point point, Point screen, IntPtr original, bool middle) =>
        RunInputOnUi(() => DispatchBrowserClick(context, point, screen, original, middle));

    private async Task DispatchBrowserClick(ShortsWheelContext context, Point point, Point screen, IntPtr original, bool middle)
    {
        if (_addressForm != null || original == IntPtr.Zero || !BrowserCurrent(context)) return;
        if (_dispatchingClicks)
        {
            // Never queue tab closes, navigation or an address submission.
            var renderer = ShortsWheelController.FindRenderer(context.Source, screen);
            if (!middle && _clickBatchContext == context && _clickForeground != original &&
                NativeMethods.GetForegroundWindow() == original)
            {
                // The previous worker still owns the guard. Let it unwind, then
                // start the new press with a fresh token and foreground check.
                _pagePresses.Clear();
                _afterSwitch = (new(point, screen, renderer, Environment.TickCount64), original);
                _browserInput?.Cancel();
                return;
            }
            if (middle || _pagePresses.Count >= 6 || _browserInput?.IsCancellationRequested == true ||
                _clickBatchContext != context || _clickForeground != original ||
                (renderer != IntPtr.Zero && _clickedRenderer != IntPtr.Zero && renderer != _clickedRenderer))
            {
                ShowNotice("이전 클릭을 처리 중입니다.");
                return;
            }
            _pagePresses.Enqueue(new(point, screen, renderer, Environment.TickCount64));
            PulseClick(point);
            return;
        }
        if (_browserInput != null) return;
        // Between two async continuations the prior per-click token may
        // already be disposed. Keep the batch identity until the queue drains.
        _dispatchingClicks = true;
        _clickBatchContext = context;
        _clickForeground = original;
        _clickedRenderer = IntPtr.Zero;
        bool resume = false;
        bool pageOnly = false;
        try
        {
            PulseClick(point);
            _shortsWheel?.PrepareBrowserClick();
            do
            {
                _pageAccepted = _pageMissed = false;
                await SendBrowserClick(context, point, screen, original, middle, pageOnly);
                original = _clickForeground;
                if (_afterSwitch is { } pending)
                {
                    _afterSwitch = null;
                    var press = pending.Press;
                    if (_clickBatchContext != context || !BrowserCurrent(context) ||
                        NativeMethods.GetForegroundWindow() != pending.Foreground ||
                        Environment.TickCount64 - press.Time > 700 ||
                        GetShortsContext(press.Point) != context ||
                        !BrowserControls.TryMapScreen(context, press.Point, out var mapped) || mapped != press.Screen)
                        break;
                    _clickForeground = original = pending.Foreground;
                    _clickedRenderer = press.Renderer;
                    point = press.Point;
                    screen = press.Screen;
                    middle = false;
                    pageOnly = true;
                    PulseClick(point);
                    continue;
                }
                resume = (_pageAccepted || _pageMissed) && _clickBatchContext == context &&
                    BrowserCurrent(context) && NativeMethods.GetForegroundWindow() == original;
                if (!resume || !_pagePresses.TryDequeue(out var next)) break;
                if (Environment.TickCount64 - next.Time > 700 ||
                    (next.Renderer != IntPtr.Zero && next.Renderer != _clickedRenderer) ||
                    ShortsWheelController.FindRenderer(context.Source, next.Screen) != _clickedRenderer ||
                    !BrowserControls.TryMapScreen(context, next.Point, out var now) || now != next.Screen)
                {
                    ShowNotice("화면이 바뀌었거나 대기 시간이 지나 클릭을 취소했습니다.");
                    break;
                }
                point = next.Point;
                screen = next.Screen;
            } while (true);
        }
        catch (Exception ex)
        {
            ShortsWheelTrace.Write($"CLICK_QUEUE failed={ex.GetType().Name}");
            if (BrowserCurrent(context)) ShowNotice("클릭을 처리하지 못했습니다.");
        }
        finally
        {
            _pagePresses.Clear();
            _afterSwitch = null;
            _dispatchingClicks = false;
            _clickBatchContext = null;
            _shortsWheel?.FinishBrowserClick(resume);
        }
    }

    private async Task SendBrowserClick(ShortsWheelContext context, Point point, Point screen, IntPtr original, bool middle, bool pageOnly)
    {
        _webtoonFocusRestore.Cancel();
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        _browserInput = request;
        var token = request.Token;
        long started = Environment.TickCount64;
        bool committed = false;
        bool ForegroundMatches()
        {
            var current = NativeMethods.GetForegroundWindow();
            if (current == original) return true;
            if (middle || pageOnly || committed || current != Handle || original == context.Source ||
                Environment.TickCount64 - started > 350) return false;
            // The activation from this press may arrive during thumbnail warm-up.
            _clickForeground = original = current;
            return true;
        }
        bool Current() => !token.IsCancellationRequested && _browserInput == request && BrowserCurrent(context) &&
            ForegroundMatches() && GetShortsContext(point) == context &&
            BrowserControls.TryMapScreen(context, point, out var mapped) && mapped == screen;
        try
        {
            if (!Current()) return;
            long waitUntil = Environment.TickCount64 + 450;
            // Cancelling the wait cannot interrupt a COM call. Do not overlap
            // its no-activation guard with a new click after a focus change.
            while (_shortsWheel?.WorkerBusy == true || _pageWorker is { IsCompleted: false })
            {
                if (Environment.TickCount64 >= waitUntil)
                {
                    ShowNotice(_pageWorker is { IsCompleted: false } ? "이전 클릭을 처리 중입니다." :
                        "스크롤 처리 중입니다. 멈춘 뒤 다시 클릭하세요.");
                    return;
                }
                await Task.Delay(10, token);
                if (!Current()) return;
            }
            // A fully covered tab loses its renderer. Wait for the selected
            // document before deciding whether this point belongs to the toolbar.
            if (!middle && original != context.Source &&
                NativeMethods.GetAncestor(NativeMethods.WindowFromPoint(screen), 2) != context.Source)
            {
                // A task switch can leave the old renderer visible for a frame
                // while Chromium is suspending it. Keep the preview alive through
                // discovery, even when a handle is still present on entry.
                _shortsWheel?.ShowBrowserPreview();
                long until = Environment.TickCount64 + 850;
                while (ShortsWheelController.FindRenderer(context.Source, null) == IntPtr.Zero &&
                       Environment.TickCount64 < until)
                {
                    await Task.Delay(20, token);
                    if (!Current()) return;
                    _shortsWheel?.ExtendBrowserPreview();
                }
            }
            var renderer = ShortsWheelController.FindRenderer(context.Source, screen);
            if (renderer != IntPtr.Zero)
            {
                if (middle || !Current() || (_clickedRenderer != IntPtr.Zero && _clickedRenderer != renderer)) return;
                _clickedRenderer = renderer;
                if (context.Source == original)
                {
                    _pageAccepted = WebtoonNavigation.Click(context, point, out var error);
                    if (!_pageAccepted) ShowNotice(error);
                    return;
                }
                bool Confirm() => Current() && ShortsWheelController.FindRenderer(context.Source, screen) == renderer;
                bool ArmRestore()
                {
                    if (!Confirm()) return false;
                    if (committed) return true;
                    committed = true;
                    // Snapshot focus and stacking immediately before dispatch,
                    // not while the browser is still resuming the document.
                    _ = _webtoonFocusRestore.WatchPageAsync(original, Handle, context.Source,
                        () => BrowserCurrent(context));
                    return true;
                }
                _shortsWheel?.ExtendBrowserPreview();
                var initialForeground = original;
                var pipWindow = Handle;
                var action = Task.Run(() => BrowserPageClick.InvokePage(context, renderer, screen, initialForeground, token,
                    () => (bool)Invoke((Func<bool>)ArmRestore), () => !_pagePresses.IsEmpty,
                    middle || pageOnly ? IntPtr.Zero : pipWindow), token);
                _pageWorker = action;
                while (!action.IsCompleted && await Task.WhenAny(action, Task.Delay(150, token)) != action)
                {
                    if (!Confirm()) { request.Cancel(); return; }
                    _shortsWheel?.ExtendBrowserPreview();
                }
                _pageAccepted = await action.WaitAsync(token);
                if (_pageAccepted && Current()) _shortsWheel?.ExtendBrowserPreview(videoTransition: true);
                if (!_pageAccepted && Confirm())
                {
                    _pageMissed = !_pagePresses.IsEmpty;
                    if (!_pageMissed) ShowNotice("클릭 가능한 버튼이나 링크를 찾지 못했습니다.");
                }
                return;
            }

            if (pageOnly || _clickedRenderer != IntPtr.Zero) return;
            var target = await Task.Run(() => BrowserControls.Inspect(context, screen, out _), request.Token)
                .WaitAsync(request.Token);
            if (!Current() || ShortsWheelController.FindRenderer(context.Source, screen) != IntPtr.Zero) return;
            if (target == null || (middle && !BrowserControls.CanClose(target)))
            {
                ShowNotice(middle ? "탭 두 개 이상에서만 닫을 수 있습니다." :
                    ShortsWheelController.FindRenderer(context.Source, null) == IntPtr.Zero
                    ? "본문이 아직 준비되지 않았습니다. 잠시 후 다시 클릭하세요."
                    : "지원하지 않거나 비활성화된 브라우저 버튼입니다.");
                return;
            }
            if (target.Action == BrowserAction.Address)
            {
                OpenAddress(context, point, screen, target, original);
                return;
            }
            if (target.Action is BrowserAction.Tab or BrowserAction.NewTab)
            {
                var latest = await Task.Run(() => BrowserControls.Inspect(context, screen, out _), token).WaitAsync(token);
                if (!Current() || !BrowserControls.SameTarget(target, latest, middle))
                {
                    if (BrowserCurrent(context)) ShowNotice("탭 목록이 바뀌어 조작을 취소했습니다.");
                    return;
                }
            }
            if (!Current()) return;
            bool background = original != context.Source;
            using var protection = background ? BrowserScrollGuard.TryEnter(context.Source) : null;
            if (background && protection == null)
            {
                ShowNotice("원본 창을 활성화하지 않고 조작할 수 없습니다.");
                return;
            }
            if (!Current()) return;
            var guard = _webtoonFocusRestore.RestoreAsync(original, Handle, context.Source, () => BrowserCurrent(context));
            if (!BrowserControls.Post(context, target, middle))
                ShowNotice("브라우저에 조작을 전달하지 못했습니다.");
            await guard;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (BrowserCurrent(context) && NativeMethods.GetForegroundWindow() == original)
                ShowNotice("클릭 처리 시간이 초과됐습니다. 원본 상태를 확인하세요.");
        }
        catch (TimeoutException)
        {
            if (BrowserCurrent(context)) ShowNotice("원본 응답이 늦어 클릭을 취소했습니다.");
        }
        catch (Exception ex)
        {
            // Provider error messages may contain page content. Never log them or the address.
            ShortsWheelTrace.Write($"BROWSER_CONTROL failed={ex.GetType().Name}");
            if (BrowserCurrent(context))
                ShowNotice("브라우저의 클릭 대상을 확인하지 못했습니다.");
        }
        finally { _browserInput = null; }
    }

    private void OpenAddress(ShortsWheelContext context, Point point, Point screen, BrowserTarget target, IntPtr original)
    {
        var bar = new BrowserAddressForm(context.VideoScreen, point, DeviceDpi, target.Address) { TopMost = TopMost };
        _addressForm = bar;
        bar.FormClosed += (_, _) =>
        {
            _addressForm = null;
            if (bar.Submitting) _browserInput?.Cancel();
        };
        void Finish()
        {
            if (bar.IsDisposed) return;
            var current = NativeMethods.GetForegroundWindow();
            if ((current == bar.Handle || current == Handle) && original != context.Source &&
                NativeMethods.IsWindowVisible(original) && !NativeMethods.IsIconic(original))
                NativeMethods.SetForegroundWindow(original);
            if (!bar.IsDisposed) bar.Close();
        }
        bar.Cancelled += Finish;
        async Task Submit(string text)
        {
            if (_browserInput != null || !BrowserCurrent(context)) { Finish(); return; }
            if (!BrowserControls.AcceptsInput(text))
            {
                ShowNotice("웹 주소(http, https) 또는 검색어를 입력하세요.");
                bar.SelectAddress();
                return;
            }
            bar.BeginSubmit();
            using var request = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            var token = request.Token;
            _browserInput = request;
            Task guard = Task.CompletedTask;
            var editing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool BeginSend()
            {
                if (token.IsCancellationRequested || !BrowserCurrent(context) || _addressForm != bar ||
                    NativeMethods.GetForegroundWindow() != bar.Handle ||
                    !BrowserControls.TryMap(context, point, out var now) || now != screen) return false;
                guard = _webtoonFocusRestore.WatchAsync(original, bar.Handle, context.Source,
                    () => _addressForm == bar && BrowserCurrent(context), editing.Task);
                return true;
            }
            try
            {
                bool sent = await Task.Run(() => BrowserControls.Navigate(context, screen, target, text,
                    () => (bool)Invoke((Func<bool>)BeginSend), token), token).WaitAsync(token);
                // Let Chromium process the posted Enter before returning keyboard focus.
                if (sent) await Task.Delay(40);
                editing.TrySetResult();
                await guard;
                if (!sent && BrowserCurrent(context)) ShowNotice("주소 이동을 확인하지 못했습니다. 탭과 주소창을 다시 확인하세요.");
            }
            catch (Exception ex)
            {
                ShortsWheelTrace.Write($"BROWSER_ADDRESS failed={ex.GetType().Name}");
                if (BrowserCurrent(context)) ShowNotice("주소를 전달하지 못했습니다.");
            }
            finally
            {
                editing.TrySetResult();
                _browserInput = null;
                Finish();
            }
        }
        bar.Submitted += text => _ = RunInputOnUi(() => Submit(text));
        bar.Show(this);
        bar.Activate();
    }
}
