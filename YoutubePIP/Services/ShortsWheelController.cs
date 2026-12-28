using System.ComponentModel;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

internal sealed record ShortsWheelContext(IntPtr Source, uint ProcessId, Rectangle VideoScreen, Rectangle SourceRegion, long Generation);

// One wheel path for every supported source. Video buttons are only used by
// user-configured shortcuts and never by the mouse hook.
internal sealed class ShortsWheelController : IDisposable
{
    internal const int DispatchMessage = 0x8000 + 83;
    private const int MouseWheelMessage = 0x020A;
    private readonly IntPtr _host;
    private readonly System.Windows.Forms.Control? _owner;
    private BrowserThumbnailPreview? _preview;
    private readonly Func<Point, ShortsWheelContext?> _getContext;
    private readonly Queue<PendingInput> _pending = new();
    private readonly HookProc _callback;
    private IntPtr _hook;
    private long _lastError;
    private long _lastHookTrace;
    private CancellationTokenSource _navigationCancel = new();
    private int _navigationBusy;
    private bool _clickInProgress;
    private int _deltaRemainder;
    internal int Sensitivity { get; set; } = 100;
    internal bool WorkerBusy => Volatile.Read(ref _navigationBusy) != 0;
    internal Action? Scrolling { get; set; }

    internal int ScaleDelta(int delta)
    {
        long amount = (long)delta * Math.Clamp(Sensitivity, 50, 200) + _deltaRemainder;
        _deltaRemainder = (int)(amount % 100);
        return (int)Math.Clamp(amount / 100, -short.MaxValue, short.MaxValue);
    }
    private int _epoch;
    // Replace the queue on cancellation so an old worker can never drain the next source.
    private ConcurrentQueue<PendingInput> _work = new();
    private readonly ConcurrentQueue<(int Epoch, string Error)> _feedback = new();
    private bool _disposed;
    private readonly record struct PendingInput(ShortsWheelContext Context, Point Point, int Delta, long Time,
        IntPtr Foreground = default, bool VideoShortcut = false);
    internal event Action<string>? DeliveryFailed;
    internal Func<int, bool>? HandleLocalWheel { get; set; }
    internal Action<ShortsWheelContext, IntPtr>? ProtectVideoShortcut { get; set; }

    internal ShortsWheelController(IntPtr host, Func<Point, ShortsWheelContext?> getContext)
    {
        _host = host; _getContext = getContext; _callback = OnMouseInput;
        _owner = System.Windows.Forms.Control.FromHandle(host);
    }

    internal void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_hook != IntPtr.Zero) return;
        _hook = SetWindowsHookEx(14, _callback, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "조작 모드 휠 감시를 시작하지 못했습니다.");
        ShortsWheelTrace.Write("START hook=installed");
    }
    internal void Stop()
    {
        if (_disposed) return;
        if (_hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
        CancelPending();
        ShortsWheelTrace.Write("STOP pending=cancelled");
    }
    internal void CancelPending() => ClearInput(stopPreview: true);

    // A click supersedes delayed wheel packets but can use the same live
    // thumbnail. Hiding and re-showing it here can detach the target mid-click.
    internal void PrepareBrowserClick()
    {
        _clickInProgress = true;
        ClearInput(stopPreview: false);
        _preview?.ExtendIfActive();
    }

    // Keep wheel packets received during a click in the UI queue. The first
    // click cancels old work, later clicks share the same short pause.
    internal void FinishBrowserClick(bool resume)
    {
        _clickInProgress = false;
        if (_disposed) return;
        if (!resume) _pending.Clear();
        ProcessPending();
    }

    internal void ShowBrowserPreview() => StartPreview(false);

    private void StartPreview(bool videoTransition)
    {
        if (!_disposed && _owner is { IsDisposed: false, IsHandleCreated: true } && _owner.Handle == _host)
            (_preview ??= new BrowserThumbnailPreview(_host)).Start(videoTransition);
    }

    internal void ExtendBrowserPreview(bool videoTransition = false) => _preview?.ExtendIfActive(videoTransition);

    private void ClearInput(bool stopPreview)
    {
        if (_disposed) return;
        _pending.Clear();
        _deltaRemainder = 0;
        if (stopPreview) _clickInProgress = false;
        if (stopPreview) _preview?.Stop();
        _work = new();
        _navigationCancel.Cancel();
        _navigationCancel.Dispose();
        _navigationCancel = new();
        _epoch++;
        while (_feedback.TryDequeue(out _)) { }
        ShortsWheelTrace.Write("CANCEL pending=cancelled");
    }
    internal bool Capture(Point screenPoint, int delta)
    {
        if (_disposed || delta == 0) return false;
        var context = _getContext(screenPoint);
        if (context is null) return false;
        if (HandleLocalWheel?.Invoke(delta) == true) return true;
        delta = ScaleDelta(delta);
        if (delta == 0) return true;
        if (_pending.Count >= 512)
        {
            ShortsWheelTrace.Write("DROP reason=wheel_queue_full");
            return true;
        }
        _pending.Enqueue(new(context, screenPoint, delta, Environment.TickCount64, NativeMethods.GetForegroundWindow()));
        ShortsWheelTrace.Write($"CAPTURE pid={context.ProcessId} delta={delta} generation={context.Generation}");
        if (!PostMessage(_host, DispatchMessage, IntPtr.Zero, IntPtr.Zero)) _pending.Clear();
        return true;
    }
    private IntPtr OnMouseInput(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && message.ToInt32() == MouseWheelMessage)
        {
            try
            {
                var wheel = Marshal.PtrToStructure<MouseHookData>(data);
                bool captured = (wheel.Flags & 1) == 0 && Capture(wheel.Point, (short)(wheel.MouseData >> 16));
                if (Environment.TickCount64 - _lastHookTrace > 1000)
                {
                    _lastHookTrace = Environment.TickCount64;
                    ShortsWheelTrace.Write($"HOOK captured={captured} injected={(wheel.Flags & 1) != 0}");
                }
                if (captured) return (IntPtr)1;
            }
            catch { /* A hook must never break input delivery to other applications. */ }
        }
        return CallNextHookEx(_hook, code, message, data);
    }
    internal void ProcessPending()
    {
        while (_feedback.TryDequeue(out var feedback))
            if (feedback.Epoch == _epoch && feedback.Error.Length > 0) ReportFailure(feedback.Error);
        if (_clickInProgress || _disposed) return;
        if (_pending.Count > 0) Scrolling?.Invoke();
        while (_pending.TryDequeue(out var input))
        {
            if (Environment.TickCount64 - input.Time > 500 || _getContext(input.Point) != input.Context)
            { ShortsWheelTrace.Write("DROP reason=stale_or_scope_changed"); continue; }
            _preview?.ExtendIfActive();
            _work.Enqueue(input);
        }
        StartWorker();
    }

    internal void NavigateVideo(ShortsWheelContext context, int delta)
    {
        if (_disposed || _clickInProgress || delta == 0) return;
        var center = new Point(context.VideoScreen.Left + context.VideoScreen.Width / 2,
            context.VideoScreen.Top + context.VideoScreen.Height / 2);
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == IntPtr.Zero || !SourceInputTarget.IsCurrent(context)) return;
        if (foreground != context.Source && FindRenderer(context.Source, null) == IntPtr.Zero)
            StartPreview(true);
        else
            _preview?.ExtendIfActive();
        _work.Enqueue(new(context, center, delta, Environment.TickCount64, foreground, VideoShortcut: true));
        StartWorker();
    }

    private void StartWorker()
    {
        var queue = _work;
        if (_disposed || queue.IsEmpty || Interlocked.CompareExchange(ref _navigationBusy, 1, 0) != 0) return;
        int epoch = _epoch;
        var cancel = _navigationCancel.Token;
        _ = Task.Run(() =>
        {
            try
            {
                while (!cancel.IsCancellationRequested && queue.TryDequeue(out var input))
                {
                    if (input.Delta == 0) continue;
                    if (Environment.TickCount64 - input.Time > 5000)
                    {
                        ShortsWheelTrace.Write("SOURCE_INPUT drop=expired");
                        continue;
                    }

                    if (NativeMethods.GetForegroundWindow() != input.Foreground) continue;
                    if (input.VideoShortcut)
                    {
                        if (!ShortsNavigation.TryNavigate(input.Context, input.Point, input.Delta,
                            cancel, input.Time + 5000, ProtectVideoShortcut, out var error, input.Foreground) &&
                            !cancel.IsCancellationRequested && error.Length > 0)
                            _feedback.Enqueue((epoch, error));
                        continue;
                    }

                    // Group only contiguous events over the same point. Changes of direction
                    // stay ordered, and a new point gets a fresh scroll provider.
                    int TakeBatch(int amount)
                    {
                        while (queue.TryPeek(out var next) && !next.VideoShortcut && next.Context == input.Context && next.Point == input.Point &&
                               next.Foreground == input.Foreground &&
                               (amount == 0 || Math.Sign(amount) == Math.Sign(next.Delta)) &&
                               Math.Abs((long)amount + next.Delta) <= short.MaxValue)
                        {
                            if (!queue.TryDequeue(out next)) break;
                            amount += next.Delta;
                        }
                        return amount;
                    }
                    int batch = TakeBatch(input.Delta);
                    bool backgroundBrowser = input.Foreground != input.Context.Source && TryGetBrowserProcess(input.Context.Source, out _);
                    int More()
                    {
                        if (!queue.TryPeek(out var next) || Math.Sign(next.Delta) != Math.Sign(batch)) return 0;
                        int merged = TakeBatch(batch);
                        int added = merged - batch;
                        batch = merged;
                        return added;
                    }
                    string status = WebtoonNavigation.Scroll(input.Context, input.Point, batch,
                        cancel, backgroundBrowser ? More : () => TakeBatch(0), video => RequestPreview(input, cancel, video));
                    if (!cancel.IsCancellationRequested && status.Length > 0) _feedback.Enqueue((epoch, status));
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!cancel.IsCancellationRequested) _feedback.Enqueue((epoch, "조작 실패 · " + ex.Message)); }
            finally
            {
                Interlocked.Exchange(ref _navigationBusy, 0);
                if (!_disposed) PostMessage(_host, DispatchMessage, IntPtr.Zero, IntPtr.Zero);
            }
        });
    }
    private void RequestPreview(PendingInput input, CancellationToken cancel, bool videoTransition)
    {
        if (_owner == null || cancel.IsCancellationRequested) return;
        try
        {
            _owner.BeginInvoke((Action)(() =>
            {
                if (_disposed || cancel.IsCancellationRequested || _owner.IsDisposed || !_owner.IsHandleCreated ||
                    _owner.Handle != _host || NativeMethods.GetForegroundWindow() != input.Foreground ||
                    _getContext(input.Point) != input.Context || !SourceInputTarget.IsCurrent(input.Context)) return;
                StartPreview(videoTransition);
            }));
        }
        catch (InvalidOperationException) { /* PIP was closed while the worker was checking the source. */ }
    }
    private void ReportFailure(string error)
    {
        if (Environment.TickCount64 - _lastError <= 2500) return;
        _lastError = Environment.TickCount64;
        DeliveryFailed?.Invoke(error);
    }

    internal static bool TryGetBrowserProcess(IntPtr source, out uint pid)
    {
        pid = 0;
        if (source == IntPtr.Zero || !NativeMethods.IsWindow(source)) return false;
        NativeMethods.GetWindowThreadProcessId(source, out uint found);
        try
        {
            using var process = Process.GetProcessById((int)found);
            if (process.ProcessName.ToLowerInvariant() is not ("whale" or "chrome" or "msedge" or "brave" or "vivaldi" or "opera")) return false;
            pid = found;
            return true;
        }
        catch { return false; }
    }
    internal static bool TryMapPoint(ShortsWheelContext context, Point pipPoint, out Point sourcePoint)
    {
        sourcePoint = Point.Empty;
        var video = context.VideoScreen; var crop = context.SourceRegion;
        if (video.Width <= 0 || video.Height <= 0 || crop.Width <= 0 || crop.Height <= 0 || !video.Contains(pipPoint)) return false;
        sourcePoint = new Point(crop.X + (int)((pipPoint.X - video.X) * (long)crop.Width / video.Width),
            crop.Y + (int)((pipPoint.Y - video.Y) * (long)crop.Height / video.Height));
        return true;
    }
    internal static IntPtr FindRenderer(IntPtr source, Point? screenPoint)
    {
        IntPtr best = IntPtr.Zero; long bestArea = long.MaxValue;
        EnumChildWindows(source, (child, _) =>
        {
            var name = new StringBuilder(128);
            GetClassName(child, name, name.Capacity);
            if (name.ToString() != "Chrome_RenderWidgetHostHWND" || !NativeMethods.IsWindowVisible(child) ||
                !NativeMethods.GetWindowRect(child, out var r)) return true;
            if (screenPoint == null) { best = child; return false; }
            var bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            long area = (long)bounds.Width * bounds.Height;
            if (bounds.Contains(screenPoint.Value) && area < bestArea) { best = child; bestArea = area; }
            return true;
        }, IntPtr.Zero);
        return best;
    }
    internal static bool TryPostWheel(IntPtr target, Point screenPoint, int delta, out string error)
    {
        // WM_MOUSEWHEEL uses signed screen coordinates and no key modifiers.
        var position = new IntPtr(unchecked((int)((ushort)(short)screenPoint.X | ((uint)(ushort)(short)screenPoint.Y << 16))));
        bool sent = PostMessage(target, MouseWheelMessage, new IntPtr(unchecked((int)((uint)(ushort)(short)delta << 16))), position);
        int code = sent ? 0 : Marshal.GetLastWin32Error();
        error = sent ? "" : code == 5 ? "브라우저와 YoutubePIP의 실행 권한이 달라 휠을 전달하지 못했습니다." : $"휠 전달 실패 ({code})";
        return sent;
    }
    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _preview?.Dispose();
        _navigationCancel.Dispose();
        _disposed = true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseHookData { public Point Point; public uint MouseData, Flags, Time; public UIntPtr ExtraInfo; }
    private delegate IntPtr HookProc(int code, IntPtr message, IntPtr data);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc callback, IntPtr module, uint thread);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool EnumChildWindows(IntPtr parent, NativeMethods.EnumWindowsProc callback, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int maxCount);
}
