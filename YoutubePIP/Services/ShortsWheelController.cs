using System.ComponentModel;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

internal sealed record ShortsWheelContext(IntPtr Source, uint ProcessId, Rectangle VideoScreen, Rectangle SourceRegion, long Generation, bool Webtoon = false)
{
    public ShortsWheelContext(IntPtr source,uint processId,Rectangle videoScreen,Rectangle sourceRegion,long generation)
        : this(source,processId,videoScreen,sourceRegion,generation,false) { }
}

internal sealed class ShortsWheelAccumulator
{
    private int _remainder;
    private long _lastSent = -1;
    internal int Push(int delta, long milliseconds)
    {
        if (delta == 0) return 0;
        if (Math.Sign(delta) != Math.Sign(_remainder)) _remainder = 0;
        _remainder += delta;
        if (Math.Abs(_remainder) < 120) return 0;
        int result = Math.Sign(_remainder) * 120;
        _remainder = 0;
        // Shorts transitions animate; a fast wheel burst must not skip several videos.
        if (_lastSent >= 0 && milliseconds - _lastSent < 450) return 0;
        _lastSent = milliseconds;
        return result;
    }
}

// Only forwards wheel input over the PIP video to its selected Chromium browser.
// Never activates a window, moves the cursor or uses SendInput.
internal sealed class ShortsWheelController : IDisposable
{
    internal const int DispatchMessage = 0x8000 + 83;
    private const int MouseWheelMessage = 0x020A;
    private readonly IntPtr _host;
    private readonly Func<Point, ShortsWheelContext?> _getContext;
    private readonly Queue<PendingWheel> _pending = new();
    private readonly HookProc _callback;
    private ShortsWheelAccumulator _accumulator = new();
    private IntPtr _hook;
    private long _lastError;
    private long _lastHookTrace;
    private CancellationTokenSource _navigationCancel = new();
    private int _navigationBusy;
    private int _epoch;
    private int _webtoonPending;
    private ShortsWheelContext? _webtoonContext;
    private readonly ConcurrentQueue<(int Epoch, string Error)> _feedback = new();
    private bool _disposed;
    private readonly record struct PendingWheel(ShortsWheelContext Context, Point Point, int Delta, long Time);
    internal event Action<string>? DeliveryFailed;

    internal ShortsWheelController(IntPtr host, Func<Point, ShortsWheelContext?> getContext)
    {
        _host = host; _getContext = getContext; _callback = OnMouseInput;
    }

    internal void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_hook != IntPtr.Zero) return;
        _hook = SetWindowsHookEx(14, _callback, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "쇼츠 모드 휠 감시를 시작하지 못했습니다.");
        ShortsWheelTrace.Write("START hook=installed");
    }
    internal void Stop()
    {
        if (_disposed) return;
        if (_hook != IntPtr.Zero) { UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; }
        CancelPending();
        ShortsWheelTrace.Write("STOP pending=cancelled");
    }
    internal void CancelPending()
    {
        if (_disposed) return;
        _pending.Clear(); _accumulator = new();
        Interlocked.Exchange(ref _webtoonPending,0);_webtoonContext=null;
        _navigationCancel.Cancel();
        _navigationCancel.Dispose();
        _navigationCancel = new();
        _epoch++;
        while (_feedback.TryDequeue(out _)) { }
        ShortsWheelTrace.Write("CANCEL pending=cancelled");
    }
    internal bool Capture(Point screenPoint, int delta)
    {
        if (_disposed) return false;
        var context = _getContext(screenPoint);
        if (context is null) return false;
        if (_pending.Count >= 32) return true;
        _pending.Enqueue(new(context, screenPoint, delta, Environment.TickCount64));
        ShortsWheelTrace.Write($"CAPTURE webtoon={context.Webtoon} pid={context.ProcessId} delta={delta} generation={context.Generation}");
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
        if(_webtoonContext is { } pendingContext && Volatile.Read(ref _webtoonPending)!=0) BeginWebtoon(pendingContext,0);
        while (_pending.TryDequeue(out var input))
        {
            if (Environment.TickCount64 - input.Time > 500 || _getContext(input.Point) != input.Context)
            { ShortsWheelTrace.Write("DROP reason=stale_or_scope_changed"); continue; }
            if(input.Context.Webtoon)
            {
                BeginWebtoon(input.Context,input.Delta);continue;
            }
            int delta = _accumulator.Push(input.Delta, input.Time);
            if (delta == 0) { ShortsWheelTrace.Write("DROP reason=partial_detent_or_debounce"); continue; }
            if (NativeMethods.GetForegroundWindow() == input.Context.Source)
            {
                bool posted = TryForward(input.Context, input.Point, delta, out string error);
                ShortsWheelTrace.Write($"NATIVE_POST activeBrowser=true success={posted}");
                if (!posted) ReportFailure(error);
            }
            else
            {
                BeginNavigation(input.Context, input.Point, delta, input.Time);
            }
        }
    }
    internal void Navigate(ShortsWheelContext context, int delta)
    {
        if (_disposed) return;
        if(context.Webtoon){BeginWebtoon(context,delta);return;}
        long time = Environment.TickCount64;
        delta = _accumulator.Push(delta, time);
        if (delta == 0) return;
        var point = new Point(context.VideoScreen.Left + context.VideoScreen.Width / 2, context.VideoScreen.Top + context.VideoScreen.Height / 2);
        BeginNavigation(context, point, delta, time);
    }
    private void BeginWebtoon(ShortsWheelContext context,int delta)
    {
        _webtoonContext=context;
        if(delta!=0)
        {
            // Preserve high-resolution wheel deltas instead of waiting for a full notch.
            Interlocked.Add(ref _webtoonPending,Math.Clamp(delta,-960,960));
        }
        if(Volatile.Read(ref _webtoonPending)==0)return;
        if(Interlocked.CompareExchange(ref _navigationBusy,1,0)!=0)return;
        int epoch=_epoch;var cancel=_navigationCancel.Token;
        _=Task.Run(()=>
        {
            try
            {
                while(!cancel.IsCancellationRequested)
                {
                    int pending=Interlocked.Exchange(ref _webtoonPending,0);if(pending==0)break;
                    string status=WebtoonNavigation.Scroll(context,Math.Clamp(pending,-960,960),cancel,()=>Math.Clamp(Interlocked.Exchange(ref _webtoonPending,0),-960,960));
                    if(!cancel.IsCancellationRequested&&status.Length>0)_feedback.Enqueue((epoch,status));
                }
            }
            catch(OperationCanceledException){}
            catch(Exception ex){if(!cancel.IsCancellationRequested)_feedback.Enqueue((epoch,"웹툰 스크롤 실패 · "+ex.Message));}
            finally{Interlocked.Exchange(ref _navigationBusy,0);if(!_disposed)PostMessage(_host,DispatchMessage,IntPtr.Zero,IntPtr.Zero);}
        });
    }
    private void BeginNavigation(ShortsWheelContext context, Point point, int delta, long time)
    {
        if (Interlocked.CompareExchange(ref _navigationBusy, 1, 0) != 0)
        { ShortsWheelTrace.Write("DROP reason=browser_navigation_busy"); return; }
        int epoch = _epoch;
        var cancel = _navigationCancel.Token;
        ShortsWheelTrace.Write("ROUTE method=UIA");
        _ = Task.Run(() =>
        {
            try
            {
                bool invoked = ShortsNavigation.TryInvoke(context, point, delta, cancel, time + 5000, out string error);
                if (!invoked && !cancel.IsCancellationRequested) _feedback.Enqueue((epoch, error));
            }
            finally
            {
                Interlocked.Exchange(ref _navigationBusy, 0);
                if (!cancel.IsCancellationRequested) PostMessage(_host, DispatchMessage, IntPtr.Zero, IntPtr.Zero);
            }
        });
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
    internal static bool TryForward(ShortsWheelContext context, Point point, int delta, out string error)
    {
        error = "브라우저에 스크롤을 전달하지 못했습니다.";
        if (!TryGetBrowserProcess(context.Source, out var pid) || pid != context.ProcessId || NativeMethods.IsIconic(context.Source) ||
            !TryMapPoint(context, point, out var sourcePoint) || !NativeMethods.GetWindowRect(context.Source, out var window))
        { error = "연결된 브라우저 창을 복원하거나 다시 선택해 주세요."; return false; }
        sourcePoint.Offset(window.Left, window.Top);
        IntPtr target = FindRenderer(context.Source, sourcePoint);
        if (target == IntPtr.Zero)
        { error = "영상 영역에서 휠을 사용해 주세요. 브라우저의 활성 탭도 확인해 주세요."; return false; }
        if (sourcePoint.X is < short.MinValue or > short.MaxValue || sourcePoint.Y is < short.MinValue or > short.MaxValue)
        { error = "이 모니터 위치에서는 휠 좌표를 전달할 수 없습니다."; return false; }
        return TryPostWheel(target, sourcePoint, delta, out error);
    }
    internal static IntPtr FindRenderer(IntPtr source, Point screenPoint)
    {
        IntPtr best = IntPtr.Zero; long bestArea = long.MaxValue;
        EnumChildWindows(source, (child, _) =>
        {
            var name = new StringBuilder(128);
            GetClassName(child, name, name.Capacity);
            if (name.ToString() != "Chrome_RenderWidgetHostHWND" || !NativeMethods.IsWindowVisible(child) ||
                !NativeMethods.GetWindowRect(child, out var r)) return true;
            var bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            long area = (long)bounds.Width * bounds.Height;
            if (bounds.Contains(screenPoint) && area < bestArea) { best = child; bestArea = area; }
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
