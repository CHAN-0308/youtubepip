using System.Drawing;
using YoutubePIP.Native;

namespace YoutubePIP.Services;

// Run only on a worker thread: browser accessibility providers can block.
internal static class ShortsNavigation
{
    internal static bool IsNavigationName(string name, int delta)
    {
        string[] names = delta < 0 ? new[] { "다음 동영상", "Next video" } : new[] { "이전 동영상", "Previous video" };
        string value = name.Trim();
        return names.Any(label => value.Equals(label, StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith(label + " (", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith(label + "(", StringComparison.OrdinalIgnoreCase));
    }

    internal static bool TryInvoke(ShortsWheelContext context, Point point, int delta, CancellationToken cancel, long deadline, out string error)
    {
        error = "쇼츠의 다음·이전 동영상 버튼을 찾지 못했습니다. 웨일의 활성 탭과 쇼츠 페이지를 확인해 주세요.";
        try
        {
            cancel.ThrowIfCancellationRequested();
            if (!ShortsWheelController.TryGetBrowserProcess(context.Source, out var pid) || pid != context.ProcessId ||
                NativeMethods.IsIconic(context.Source) || !ShortsWheelController.TryMapPoint(context, point, out var mapped) ||
                !NativeMethods.GetWindowRect(context.Source, out var window)) return false;
            mapped.Offset(window.Left, window.Top);
            var foreground = NativeMethods.GetForegroundWindow();
            // Invoke does not request SetFocus/SetForegroundWindow or synthesize
            // a keyboard/mouse click. Chromium executes the button's default action.
            if (!BackgroundAutomation.Invoke(context.Source, mapped, delta, cancel, deadline)) return false;
            var after = NativeMethods.GetForegroundWindow();
            ShortsWheelTrace.Write($"UIA_INVOKED pid={pid} direction={Math.Sign(delta)} foregroundUnchanged={foreground == after} before={foreground} after={after}");
            if (foreground != after)
            { error = "브라우저 접근성 동작 중 활성 창이 달라졌습니다. 쇼츠 모드를 끄고 로그를 확인해 주세요."; return false; }
            error = "";
            return true;
        }
        catch (OperationCanceledException) { error = ""; return false; }
        catch (TimeoutException)
        {
            ShortsWheelTrace.Write("UIA_TIMEOUT input=cancelled");
            error = "브라우저 응답이 늦어 이번 휠 입력을 취소했습니다. 다시 시도해 주세요.";
            return false;
        }
        catch (Exception ex)
        {
            ShortsWheelTrace.Write($"UIA_ERROR type={ex.GetType().Name} hresult={ex.HResult:X}");
            error = "브라우저의 쇼츠 조작 요소를 읽지 못했습니다. 창을 복원하고 다시 시도해 주세요.";
            return false;
        }
    }
}

internal static class ShortsWheelTrace
{
    internal static void Write(string message)
    {
        if (DiagnosticLog.Enabled) DiagnosticLog.Wheel.Write(message);
    }
}
