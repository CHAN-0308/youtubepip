using System.Runtime.InteropServices;

namespace YoutubePIP.Native;

// IUIAutomation2 is required: the managed UIA client does not expose
// AutoSetFocus. Slots below follow Microsoft's UIAutomationClient.h ABI.
internal static class BackgroundAutomation
{
    internal static Action<string>? ScrollDiagnostic = null;
    private static void TraceScroll(string text){YoutubePIP.Services.ShortsWheelTrace.Write(text);ScrollDiagnostic?.Invoke(text);}
    // The managed ValuePattern.SetValue client can focus its target before
    // writing. Resolve the same verified omnibox on a non-focusing UIA2 client.
    internal static bool SetAddress(IntPtr window, int[] identity, string text, Func<bool> current)
    {
        int initialized = CoInitializeEx(IntPtr.Zero, 0);
        if (initialized < 0 && initialized != unchecked((int)0x80010106)) Check(initialized);
        IntPtr client = 0, root = 0, condition = 0, matches = 0, element = 0, unknown = 0, pattern = 0;
        try
        {
            var clsid = new Guid("e22ad333-b25f-460c-83d0-0581107395c9");
            var iid = new Guid("34723aff-0c9d-49d0-9896-7ab52df8cd8a");
            Check(CoCreateInstance(ref clsid, 0, 1, ref iid, out client));
            Check(Method<SetInt>(client, 59)(client, 0));
            Check(Method<GetInt>(client, 58)(client, out int autoFocus));
            if (autoFocus != 0) return false;
            Check(Method<SetInt>(client, 61)(client, 1500));
            Check(Method<SetInt>(client, 63)(client, 1500));
            Check(Method<FromHandle>(client, 6)(client, window, out root));
            int property = System.Windows.Automation.AutomationElement.ClassNameProperty.Id;
            Check(Method<PropertyCondition>(client, 23)(client, property, "OmniboxViewViews", out condition));
            Check(Method<FindAll>(root, 6)(root, 4, condition, out matches));
            if (matches == 0) return false;
            Check(Method<GetInt>(matches, 3)(matches, out int count));
            if (count != 1) return false;
            Check(Method<GetElement>(matches, 4)(matches, 0, out element));
            Check(Method<RuntimeId>(element, 4)(element, out int[] actual));
            if (identity.Length == 0 || !identity.SequenceEqual(actual)) return false;
            Check(Method<GetPattern>(element, 16)(element, 10002, out unknown)); // UIA_ValuePatternId
            if (unknown == 0) return false;
            var id = new Guid("a94cd8b1-0844-4cd6-9d2d-640537ab39e9");
            Check(Marshal.QueryInterface(unknown, ref id, out pattern));
            if (pattern == 0 || !current()) return false;
            Check(Method<SetText>(pattern, 3)(pattern, text));
            return true;
        }
        finally
        {
            foreach (var ptr in new[] { pattern, unknown, element, matches, condition, root, client })
                if (ptr != IntPtr.Zero) Marshal.Release(ptr);
            if (initialized >= 0) CoUninitialize();
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int RuntimeId(IntPtr self, [MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_I4)] out int[] identity);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetText(IntPtr self, [MarshalAs(UnmanagedType.BStr)] string value);

    internal static string? Scroll(IntPtr window,System.Drawing.Point point,int delta,CancellationToken cancel,long deadline,out bool invoked,Func<int>? takeMore = null, Func<bool>? targetCurrent = null,
        Func<System.Drawing.Rectangle, List<System.Drawing.Rectangle>, int, bool>? tryVisibleWheel = null)
    {
        invoked=false;int initialized=CoInitializeEx(IntPtr.Zero,0);
        if(initialized<0&&initialized!=unchecked((int)0x80010106))Marshal.ThrowExceptionForHR(initialized);
        IntPtr automation=IntPtr.Zero,root=IntPtr.Zero,best=IntPtr.Zero;
        try
        {
            var clsid=new Guid("e22ad333-b25f-460c-83d0-0581107395c9");var iid=new Guid("34723aff-0c9d-49d0-9896-7ab52df8cd8a");
            Check(CoCreateInstance(ref clsid,IntPtr.Zero,1,ref iid,out automation));
            Check(Method<SetInt>(automation,59)(automation,0));Check(Method<GetInt>(automation,58)(automation,out int focus));if(focus!=0)throw new InvalidOperationException("AutoSetFocus remains enabled");
            Check(Method<SetInt>(automation,61)(automation,2000));Check(Method<SetInt>(automation,63)(automation,2000));
            Check(Method<FromHandle>(automation,6)(automation,window,out root));double bestArea=double.MaxValue;
            var panes = new List<System.Drawing.Rectangle>();
            var selected = System.Drawing.Rectangle.Empty;
            foreach(var element in ScrollElements(automation, root, () => tryVisibleWheel == null && best != IntPtr.Zero, cancel, deadline))
            {
                IntPtr pattern=IntPtr.Zero,unknown=IntPtr.Zero;
                try
                {
                    cancel.ThrowIfCancellationRequested();if(Environment.TickCount64>deadline)throw new TimeoutException();
                    Check(Method<GetInt>(element,38)(element,out int offscreen));Check(Method<GetRect>(element,43)(element,out var r));
                    TraceScroll($"SCROLL candidate offscreen={offscreen} rect={r.Left},{r.Top},{r.Right},{r.Bottom} point={point}");
                    if (offscreen != 0 || r.Left >= r.Right || r.Top >= r.Bottom) continue;
                    var pane = System.Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                    panes.Add(pane);
                    if(point.X<r.Left||point.X>=r.Right||point.Y<r.Top||point.Y>=r.Bottom)continue;
                    int patternResult=Method<GetPattern>(element,16)(element,10004,out unknown);TraceScroll($"SCROLL patternResult={patternResult:X} unknown={unknown}");if(patternResult<0||unknown==IntPtr.Zero)continue;
                    var scrollId=new Guid("88f4d42a-e881-459d-a77c-73bbbb7e02dc");if(Marshal.QueryInterface(unknown,ref scrollId,out pattern)<0||pattern==IntPtr.Zero)continue;
                    Check(Method<GetInt>(pattern,10)(pattern,out int vertical));TraceScroll($"SCROLL vertical={vertical}");double area=(double)(r.Right-r.Left)*(r.Bottom-r.Top);
                    if(vertical==0||area>bestArea)continue;
                    selected = pane;
                    if(best!=IntPtr.Zero)Marshal.Release(best);best=pattern;pattern=IntPtr.Zero;bestArea=area;
                }
                catch (COMException ex) { TraceScroll($"SCROLL stale_candidate hresult={ex.HResult:X}"); }
                finally{if(pattern!=IntPtr.Zero)Marshal.Release(pattern);if(unknown!=IntPtr.Zero)Marshal.Release(unknown);}
            }
            if(best==IntPtr.Zero){TraceScroll("SCROLL no matching scroll provider");return null;}
            Check(Method<GetDouble>(best,6)(best,out double before));
            Check(Method<GetDouble>(best,8)(best,out double viewPercent));
            if (!double.IsFinite(before) || before < 0 || before > 100 ||
                !double.IsFinite(viewPercent) || viewPercent <= 0 || viewPercent >= 100) return null;
            if (targetCurrent?.Invoke() == false) throw new OperationCanceledException();
            // Chromium may ignore a wheel message over an occluded point. Prefer
            // a verified exposed point of this same pane over activating the browser.
            bool singleStep = tryVisibleWheel != null;
            // Reuse this pane lookup for packets received while the browser
            // was waking up. The worker checks direction, point and foreground.
            if (singleStep && takeMore != null)
            {
                delta += takeMore();
                takeMore = null;
            }
            if (tryVisibleWheel?.Invoke(selected, panes, delta) == true)
            {
                invoked = true;
                // A site may replace a video without changing scroll percent.
                // A posted wheel cannot be safely retried or diagnosed by position.
                TraceScroll("SOURCE_WHEEL posted movement=unverified");
                return "";
            }
            // Convert a wheel detent to a fraction of the visible viewport, then
            // interpolate percentages rather than issuing chunky SmallIncrement calls.
            double viewportStep=Math.Clamp(viewPercent,0.001,99.9)/(100-Math.Clamp(viewPercent,0.001,99.9))*100*.16;
            double position=before,target=before;int direction=Math.Sign(delta);
            void AddTarget(int amount)
            {
                if(amount==0)return;
                if(Math.Sign(amount)!=direction){target=position;direction=Math.Sign(amount);}
                target=Math.Clamp(target-amount/120.0*viewportStep,0,100);
            }
            AddTarget(delta);var motion=System.Diagnostics.Stopwatch.StartNew();long last=0,idle=0;
            bool reduced = singleStep || !System.Windows.SystemParameters.ClientAreaAnimation;
            while(true)
            {
                cancel.ThrowIfCancellationRequested();
                if (targetCurrent?.Invoke() == false) throw new OperationCanceledException();
                int more=takeMore?.Invoke()??0;if(more!=0){AddTarget(more);idle=0;}
                long now=motion.ElapsedMilliseconds;double elapsed=Math.Max(1,now-last);last=now;
                double remaining=target-position;
                if(Math.Abs(remaining)<Math.Max(.000001,viewportStep*.001))
                {
                    position=target;
                    if(takeMore is null)break;
                    if(idle==0)idle=now;
                    if(now-idle>=100)break;
                }
                else
                {
                    idle=0;
                    position = reduced || Math.Abs(remaining) < viewportStep * .008
                        ? target : position + remaining * (1 - Math.Exp(-Math.Max(12,elapsed) / 45.0));
                    var scroll = Method<SetScrollPosition>(best, 4);
                    // A Chromium provider can still focus the browser after a
                    // toolbar query, even with AutoSetFocus verified above.
                    // Protect just the provider call, never the discovery phase.
                    using var guard = singleStep ? BrowserScrollGuard.TryEnter(window) : null;
                    if (singleStep && guard == null) return "원본 창을 활성화하지 않고 스크롤할 수 없습니다.";
                    cancel.ThrowIfCancellationRequested();
                    if (targetCurrent?.Invoke() == false) throw new OperationCanceledException();
                    invoked = true;
                    Check(scroll(best, -1, Math.Clamp(position, 0, 100)));
                }
                // A bounded gesture session reuses the provider while wheel input arrives.
                if(now>=4000)break;
                cancel.WaitHandle.WaitOne(16);
            }
            double after=before;Check(Method<GetDouble>(best,6)(best,out after));
            TraceScroll($"WEBTOON UIA smooth before={before:F3} after={after:F3} autoSetFocus=false duration={motion.ElapsedMilliseconds}ms");
            if (Math.Abs(after-before) > .000001) return "";
            if (invoked && Math.Abs(target-before) < .000001) return "";
            if(direction<0&&before>=99.99||direction>0&&before<=.01)return "스크롤 영역의 끝입니다.";
            return "스크롤 요청 후 위치 변화가 확인되지 않았습니다.";
        }
        finally{foreach(var ptr in new[]{best,root,automation})if(ptr!=IntPtr.Zero)Marshal.Release(ptr);if(initialized>=0)CoUninitialize();}
    }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetScrollPosition(IntPtr self,double horizontal,double vertical);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetDouble(IntPtr self,out double value);
    // Keep every search rooted at the selected window. A filtered tree walk can
    // otherwise treat controls in other desktop windows as siblings.
    private static IEnumerable<IntPtr> ScrollElements(IntPtr automation, IntPtr parent,
        Func<bool> hasPane, CancellationToken cancel, long deadline)
    {
        IntPtr condition = IntPtr.Zero;
        try
        {
            int property = System.Windows.Automation.AutomationElement.IsScrollPatternAvailableProperty.Id;
            Check(Method<PropertyCondition>(automation, 23)(automation, property, true, out condition));
            // Check immediate panes before walking an entire document. This also
            // avoids visiting all rows of a large native ScrollViewer.
            foreach (int scope in new[] { 2, 4 }) // Children, Descendants
            {
                cancel.ThrowIfCancellationRequested();
                IntPtr array = IntPtr.Zero;
                try
                {
                    Check(Method<FindAll>(parent, 6)(parent, scope, condition, out array));
                    if (array == IntPtr.Zero) continue;
                    Check(Method<GetInt>(array, 3)(array, out int length));
                    var get = Method<GetElement>(array, 4);
                    for (int i = 0; i < length; i++)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (Environment.TickCount64 > deadline) throw new TimeoutException();
                        if (get(array, i, out var child) < 0 || child == IntPtr.Zero) continue;
                        try { yield return child; }
                        finally { Marshal.Release(child); }
                    }
                    if (scope == 2 && hasPane()) yield break;
                }
                finally { if (array != IntPtr.Zero) Marshal.Release(array); }
            }
        }
        finally { if (condition != IntPtr.Zero) Marshal.Release(condition); }
    }
    private static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));
    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetInt(IntPtr self, int value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetInt(IntPtr self, out int value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FromHandle(IntPtr self, IntPtr hwnd, out IntPtr element);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int PropertyCondition(IntPtr self, int property, [MarshalAs(UnmanagedType.Struct)] object value, out IntPtr condition);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FindAll(IntPtr self, int scope, IntPtr condition, out IntPtr array);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetElement(IntPtr self, int index, out IntPtr element);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetPattern(IntPtr self, int pattern, out IntPtr value);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetRect(IntPtr self, out Rect value);
    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint flags);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    [DllImport("ole32.dll")] private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid, out IntPtr instance);
}
