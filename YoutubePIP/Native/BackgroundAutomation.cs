using System.Runtime.InteropServices;

namespace YoutubePIP.Native;

// IUIAutomation2 is required: the managed UIA client does not expose
// AutoSetFocus. Slots below follow Microsoft's UIAutomationClient.h ABI.
internal static class BackgroundAutomation
{
    internal static bool Invoke(IntPtr window, System.Drawing.Point point, int delta, CancellationToken cancel, long deadline)
    {
        int initialized = CoInitializeEx(IntPtr.Zero, 0);
        if (initialized < 0 && initialized != unchecked((int)0x80010106)) Marshal.ThrowExceptionForHR(initialized);
        IntPtr automation = IntPtr.Zero, root = IntPtr.Zero, element = IntPtr.Zero, pattern = IntPtr.Zero;
        try
        {
            NativeMethods.GetWindowThreadProcessId(window, out uint sourcePid);
            var clsid = new Guid("e22ad333-b25f-460c-83d0-0581107395c9");
            var iid = new Guid("34723aff-0c9d-49d0-9896-7ab52df8cd8a");
            Check(CoCreateInstance(ref clsid, IntPtr.Zero, 1, ref iid, out automation));
            Check(Method<SetInt>(automation, 59)(automation, 0)); // AutoSetFocus = false
            Check(Method<GetInt>(automation, 58)(automation, out int focus));
            if (focus != 0) throw new InvalidOperationException("UIA AutoSetFocus was not disabled.");
            Check(Method<SetInt>(automation, 61)(automation, 3000));
            Check(Method<SetInt>(automation, 63)(automation, 3000));
            Check(Method<FromHandle>(automation, 6)(automation, window, out root));
            var ids = new HashSet<string>();
            foreach (var document in FindAll(automation, root, 50030))
            {
                try
                {
                    cancel.ThrowIfCancellationRequested();
                    Check(Method<GetInt>(document, 38)(document, out int offscreen));
                    Check(Method<GetRect>(document, 43)(document, out var bounds));
                    if (offscreen != 0 || point.X < bounds.Left || point.X >= bounds.Right || point.Y < bounds.Top || point.Y >= bounds.Bottom) continue;
                    foreach (var button in FindAll(automation, document, 50000))
                    {
                        bool retain = false;
                        try
                        {
                            cancel.ThrowIfCancellationRequested();
                            if (Environment.TickCount64 > deadline) throw new TimeoutException();
                            Check(Method<GetString>(button, 23)(button, out string name));
                            Check(Method<GetInt>(button, 38)(button, out offscreen));
                            Check(Method<GetInt>(button, 28)(button, out int enabled));
                            if (offscreen != 0 || enabled == 0 || !YoutubePIP.Services.ShortsNavigation.IsNavigationName(name, delta)) continue;
                            Check(Method<GetIds>(button, 4)(button, out var runtimeId));
                            if (!ids.Add(string.Join(",", runtimeId))) continue;
                            if (element == IntPtr.Zero) { element = button; retain = true; }
                        }
                        finally { if (!retain) Marshal.Release(button); }
                    }
                }
                finally { Marshal.Release(document); }
            }
            YoutubePIP.Services.ShortsWheelTrace.Write($"UIA_SEARCH direction={Math.Sign(delta)} candidates={ids.Count}");
            if (ids.Count != 1 || element == IntPtr.Zero) return false;
            var invokeId = new Guid("fb377fbe-8ea6-46d5-9c73-6499642d3059");
            Check(Method<GetPattern>(element, 16)(element, 10000, out var unknown));
            try { Check(Marshal.QueryInterface(unknown, ref invokeId, out pattern)); }
            finally { if (unknown != IntPtr.Zero) Marshal.Release(unknown); }
            cancel.ThrowIfCancellationRequested();
            if (Environment.TickCount64 > deadline) throw new TimeoutException();
            NativeMethods.GetWindowThreadProcessId(window, out uint currentPid);
            if (sourcePid == 0 || currentPid != sourcePid || !NativeMethods.IsWindow(window) || NativeMethods.IsIconic(window)) return false;
            YoutubePIP.Services.ShortsWheelTrace.Write($"UIA_NATIVE beforeInvoke={NativeMethods.GetForegroundWindow()} autoSetFocus={focus}");
            Check(Method<InvokeAction>(pattern, 3)(pattern));
            return true;
        }
        finally
        {
            foreach (var pointer in new[] { pattern, element, root, automation })
                if (pointer != IntPtr.Zero) Marshal.Release(pointer);
            if (initialized >= 0) CoUninitialize();
        }
    }
    internal static Action<string>? ScrollDiagnostic = null;
    private static void TraceScroll(string text){YoutubePIP.Services.ShortsWheelTrace.Write(text);ScrollDiagnostic?.Invoke(text);}
    internal static string? Scroll(IntPtr window,System.Drawing.Point point,int delta,CancellationToken cancel,long deadline,out bool invoked,Func<int>? takeMore = null)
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
            foreach(var element in FindFirstProperty(automation,root,System.Windows.Automation.AutomationElement.IsScrollPatternAvailableProperty.Id,true))
            {
                IntPtr pattern=IntPtr.Zero,unknown=IntPtr.Zero;
                try
                {
                    cancel.ThrowIfCancellationRequested();if(Environment.TickCount64>deadline)throw new TimeoutException();
                    Check(Method<GetInt>(element,38)(element,out int offscreen));Check(Method<GetRect>(element,43)(element,out var r));
                    TraceScroll($"SCROLL candidate offscreen={offscreen} rect={r.Left},{r.Top},{r.Right},{r.Bottom} point={point}");
                    if(offscreen!=0||point.X<r.Left||point.X>=r.Right||point.Y<r.Top||point.Y>=r.Bottom)continue;
                    int patternResult=Method<GetPattern>(element,16)(element,10004,out unknown);TraceScroll($"SCROLL patternResult={patternResult:X} unknown={unknown}");if(patternResult<0||unknown==IntPtr.Zero)continue;
                    var scrollId=new Guid("88f4d42a-e881-459d-a77c-73bbbb7e02dc");if(Marshal.QueryInterface(unknown,ref scrollId,out pattern)<0||pattern==IntPtr.Zero)continue;
                    Check(Method<GetInt>(pattern,10)(pattern,out int vertical));TraceScroll($"SCROLL vertical={vertical}");double area=(double)(r.Right-r.Left)*(r.Bottom-r.Top);
                    if(vertical==0||area>=bestArea)continue;
                    if(best!=IntPtr.Zero)Marshal.Release(best);best=pattern;pattern=IntPtr.Zero;bestArea=area;
                }
                finally{if(pattern!=IntPtr.Zero)Marshal.Release(pattern);if(unknown!=IntPtr.Zero)Marshal.Release(unknown);Marshal.Release(element);}
            }
            if(best==IntPtr.Zero){TraceScroll("SCROLL no matching scroll provider");return null;}
            Check(Method<GetDouble>(best,6)(best,out double before));
            Check(Method<GetDouble>(best,8)(best,out double viewPercent));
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
            bool reduced=!System.Windows.SystemParameters.ClientAreaAnimation;
            while(true)
            {
                cancel.ThrowIfCancellationRequested();
                int more=takeMore?.Invoke()??0;if(more!=0){AddTarget(more);idle=0;}
                long now=motion.ElapsedMilliseconds;double elapsed=Math.Max(1,now-last);last=now;
                double remaining=target-position;
                if(Math.Abs(remaining)<.00001)
                {
                    position=target;
                    if(takeMore is null)break;
                    if(idle==0)idle=now;
                    if(now-idle>=100)break;
                }
                else
                {
                    idle=0;
                    position=reduced?target:position+remaining*(1-Math.Exp(-elapsed/45.0));
                    invoked=true;Check(Method<SetScrollPosition>(best,4)(best,-1,Math.Clamp(position,0,100)));
                }
                // A bounded gesture session reuses the provider while wheel input arrives.
                if(now>=4000)break;
                cancel.WaitHandle.WaitOne(16);
            }
            double after=before;Check(Method<GetDouble>(best,6)(best,out after));
            YoutubePIP.Services.ShortsWheelTrace.Write($"WEBTOON UIA smooth before={before:F3} after={after:F3} autoSetFocus=false duration={motion.ElapsedMilliseconds}ms");
            if(Math.Abs(after-before)>.001)return "";
            if(delta<0&&before>=99.99||delta>0&&before<=.01)return "웹툰 페이지의 끝입니다.";
            return "스크롤 요청 후 위치 변화가 확인되지 않았습니다.";
        }
        finally{foreach(var ptr in new[]{best,root,automation})if(ptr!=IntPtr.Zero)Marshal.Release(ptr);if(initialized>=0)CoUninitialize();}
    }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetScrollPosition(IntPtr self,double horizontal,double vertical);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetDouble(IntPtr self,out double value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int ScrollAction(IntPtr self,int horizontal,int vertical);
    private static IEnumerable<IntPtr> FindFirstProperty(IntPtr automation,IntPtr parent,int property,object value)
    {
        IntPtr condition=IntPtr.Zero;
        try
        {
            Check(Method<PropertyCondition>(automation,23)(automation,property,value,out condition));
            Check(Method<FindFirst>(parent,5)(parent,4,condition,out var element));
            if(element!=IntPtr.Zero)yield return element;
        }
        finally{if(condition!=IntPtr.Zero)Marshal.Release(condition);}
    }
    private static IEnumerable<IntPtr> FindAll(IntPtr automation, IntPtr parent, int controlType) => FindAllProperty(automation,parent,30003,controlType);
    private static IEnumerable<IntPtr> FindAllProperty(IntPtr automation, IntPtr parent, int property, object value)
    {
        IntPtr condition = IntPtr.Zero, array = IntPtr.Zero;
        try
        {
            Check(Method<PropertyCondition>(automation, 23)(automation, property, value, out condition));
            Check(Method<FindFirst>(parent, 6)(parent, 4, condition, out array));
            Check(Method<GetInt>(array, 3)(array, out int length));
            for (int index = 0; index < length; index++)
            {
                Check(Method<GetElement>(array, 4)(array, index, out var element));
                yield return element;
            }
        }
        finally
        {
            if (array != IntPtr.Zero) Marshal.Release(array);
            if (condition != IntPtr.Zero) Marshal.Release(condition);
        }
    }
    private static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));
    private static void Check(int result) => Marshal.ThrowExceptionForHR(result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int SetInt(IntPtr self, int value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetInt(IntPtr self, out int value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FromHandle(IntPtr self, IntPtr hwnd, out IntPtr element);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int PropertyCondition(IntPtr self, int property, [MarshalAs(UnmanagedType.Struct)] object value, out IntPtr condition);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int FindFirst(IntPtr self, int scope, IntPtr condition, out IntPtr element);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetPattern(IntPtr self, int pattern, out IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetElement(IntPtr self, int index, out IntPtr value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetString(IntPtr self, [MarshalAs(UnmanagedType.BStr)] out string value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetIds(IntPtr self, [MarshalAs(UnmanagedType.SafeArray, SafeArraySubType=VarEnum.VT_I4)] out int[] value);
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetRect(IntPtr self, out Rect value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int InvokeAction(IntPtr self);
    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint flags);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    [DllImport("ole32.dll")] private static extern int CoCreateInstance(ref Guid clsid, IntPtr outer, uint context, ref Guid iid, out IntPtr instance);
}
