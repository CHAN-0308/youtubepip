using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using YoutubePIP.Native;
namespace YoutubePIP.Services;
public sealed record WindowEntry(IntPtr Handle, string Title)
{
    public override string ToString() => $"{Title}   [0x{Handle.ToInt64():X}]";
}
public static class WindowCatalog
{
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr window,uint command);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr window,StringBuilder value,int count);
    [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")] private static extern int GetCloaked(IntPtr window,int attribute,out uint cloaked,int size);
    private static readonly HashSet<string> ShellClasses=new(StringComparer.OrdinalIgnoreCase)
    { "Progman","WorkerW","Shell_TrayWnd","Shell_SecondaryTrayWnd","MultitaskingViewFrame","TaskSwitcherWnd","ForegroundStaging" };
    private static readonly HashSet<string> BackgroundProcesses=new(StringComparer.OrdinalIgnoreCase)
    { "TextInputHost","ShellExperienceHost","StartMenuExperienceHost","SearchHost","SearchApp","GameBar","GameBarFTServer","NVIDIA Overlay","NVIDIA Share" };
    internal static string BrowserName(IntPtr window)
    {
        if (!ShortsWheelController.TryGetBrowserProcess(window, out var pid)) return "";
        try
        {
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return ""; }
    }

    internal static WindowEntry? MatchBrowser(IEnumerable<WindowEntry> windows, string process, string title)
    {
        if (string.IsNullOrWhiteSpace(process) || string.IsNullOrWhiteSpace(title)) return null;
        var matches = windows.Where(entry => entry.Title == title &&
            string.Equals(BrowserName(entry.Handle), process, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal static string ReadTitle(IntPtr window)
    {
        int length = NativeMethods.GetWindowTextLength(window);
        if (length < 2) return "";
        var text = new StringBuilder(length + 1);
        NativeMethods.GetWindowText(window, text, text.Capacity);
        return text.ToString().Trim();
    }

    public static List<WindowEntry> GetWindows()
    {
        var result = new List<WindowEntry>();
        var processCache=new Dictionary<uint,bool>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            // IsWindowVisible alone also accepts cloaked UWP/virtual-desktop windows.
            if (!NativeMethods.IsWindowVisible(hwnd)||NativeMethods.IsIconic(hwnd)) return true;
            if(GetCloaked(hwnd,14,out uint cloaked,sizeof(uint))==0&&cloaked!=0)return true;
            long style=NativeMethods.GetWindowLongPtr(hwnd,-20).ToInt64();
            if((style&(0x80L|0x08000000L))!=0)return true; // tool windows / non-activating overlays
            if(GetWindow(hwnd,4)!=IntPtr.Zero&&(style&0x40000L)==0)return true; // owned helper windows
            if(!NativeMethods.GetWindowRect(hwnd,out var bounds)||bounds.Width<64||bounds.Height<40)return true;
            var windowClass=new StringBuilder(256);GetClassName(hwnd,windowClass,windowClass.Capacity);
            if(ShellClasses.Contains(windowClass.ToString()))return true;
            NativeMethods.GetWindowThreadProcessId(hwnd,out uint pid);
            if(pid==(uint)Environment.ProcessId)return true;
            if(!processCache.TryGetValue(pid,out bool background))
            {
                try{using var process=Process.GetProcessById((int)pid);background=BackgroundProcesses.Contains(process.ProcessName);}
                catch{background=false;}
                processCache[pid]=background;
            }
            if(background)return true;
            var title = ReadTitle(hwnd);
            if (title.Length == 0 || title.StartsWith("YoutubePIP", StringComparison.OrdinalIgnoreCase)) return true;
            result.Add(new WindowEntry(hwnd, title));
            return true;
        }, IntPtr.Zero);
        return result.OrderBy(x => x.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
