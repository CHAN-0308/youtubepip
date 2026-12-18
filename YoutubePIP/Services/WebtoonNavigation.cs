using System.Drawing;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

internal static class WebtoonNavigation
{
    internal static bool Click(ShortsWheelContext context, Point pipPoint, out string error)
    {
        error = "클릭할 브라우저를 복원하거나 다시 선택하세요.";
        if (!context.Webtoon || !ShortsWheelController.TryGetBrowserProcess(context.Source, out var pid) ||
            pid != context.ProcessId || NativeMethods.IsIconic(context.Source) ||
            !ShortsWheelController.TryMapPoint(context, pipPoint, out var point) ||
            !NativeMethods.GetWindowRect(context.Source, out var bounds)) return false;
        point.Offset(bounds.Left, bounds.Top);
        var target = ShortsWheelController.FindRenderer(context.Source, point);
        var client = point;
        if (target != IntPtr.Zero && ScreenToClient(target, ref client) &&
            client.X is >= 0 and <= short.MaxValue && client.Y is >= 0 and <= short.MaxValue)
        {
            var position = new IntPtr(client.X | (client.Y << 16));
            var foreground = NativeMethods.GetForegroundWindow();
            bool down = PostMessage(target, 0x0201, new IntPtr(1), position);
            bool up = PostMessage(target, 0x0202, IntPtr.Zero, position);
            ShortsWheelTrace.Write($"WEBTOON_CLICK posted down={down} up={up} before=0x{foreground.ToInt64():X} after=0x{NativeMethods.GetForegroundWindow().ToInt64():X} browser=0x{context.Source.ToInt64():X} renderer=0x{target.ToInt64():X}");
            if (down && up) { error = ""; return true; }
            // Never retry after a partial click: it could activate the link twice.
            if (down) { error = "클릭 완료 여부를 확인하지 못했습니다."; return false; }
        }
        error = "포커스를 유지한 채 브라우저에 클릭을 전달하지 못했습니다.";
        return false;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr window, ref Point point);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    internal static string Scroll(ShortsWheelContext context,int delta,CancellationToken cancel,Func<int>? takeMore = null)
    {
        if(!ShortsWheelController.TryGetBrowserProcess(context.Source,out var pid)||pid!=context.ProcessId||NativeMethods.IsIconic(context.Source))return "웹툰 브라우저를 복원하거나 다시 선택하세요.";
        var point=new Point(context.VideoScreen.Left+context.VideoScreen.Width/2,context.VideoScreen.Top+context.VideoScreen.Height/2);
        if(!ShortsWheelController.TryMapPoint(context,point,out var mapped)||!NativeMethods.GetWindowRect(context.Source,out var bounds))return "웹툰 영역 좌표를 확인하지 못했습니다.";
        mapped.Offset(bounds.Left,bounds.Top);var foreground=NativeMethods.GetForegroundWindow();bool invoked=false;
        try
        {
            cancel.ThrowIfCancellationRequested();
            string? result=BackgroundAutomation.Scroll(context.Source,mapped,delta,cancel,Environment.TickCount64+5000,out invoked,takeMore);
            if(foreground!=NativeMethods.GetForegroundWindow())return "웹툰 조작 중 포커스가 달라졌습니다. 진단 로그를 확인하세요.";
            if(result is not null)return result;
        }
        catch(OperationCanceledException){return "";}
        catch(Exception ex){BackgroundAutomation.ScrollDiagnostic?.Invoke(ex.ToString());ShortsWheelTrace.Write($"WEBTOON UIA failure={ex.GetType().Name} invoked={invoked}");if(invoked)return "스크롤 결과를 확인하지 못했습니다. 중복 전달은 생략했습니다.";}
        cancel.ThrowIfCancellationRequested();
        // Explicit fallback: message delivery alone is never reported as confirmed scrolling.
        bool sent=ShortsWheelController.TryForward(context,point,delta,out string error);
        ShortsWheelTrace.Write($"WEBTOON NATIVE posted={sent} movement=unverified focusUnchanged={foreground==NativeMethods.GetForegroundWindow()}");
        return sent?"휠 전달됨 · 실제 스크롤은 화면에서 확인하세요.":error;
    }
}

