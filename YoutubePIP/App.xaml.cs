using System.Windows;
using YoutubePIP.Services;
using YoutubePIP.Windows;
using Forms = System.Windows.Forms;

namespace YoutubePIP;
public partial class App : System.Windows.Application
{
    private PipWindow? _pip;
    private Forms.NotifyIcon? _tray;
    private System.Drawing.Icon? _applicationIcon;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Capture exceptions that otherwise close a WinExe without a visible console.
        Forms.Application.SetUnhandledExceptionMode(Forms.UnhandledExceptionMode.CatchException);
        Forms.Application.ThreadException += (_, args) => CrashLogger.Report(args.Exception, "Windows Forms UI");
        DispatcherUnhandledException += (_, args) =>
        {
            CrashLogger.Report(args.Exception, "WPF UI");
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex) CrashLogger.Record(ex, "프로세스 예외");
        };
        var store = new SettingsStore(AppDataMigration.FilePath);
        var settings = store.Load(AppDataMigration.ReadableSettings());
        using (var stream = typeof(App).Assembly.GetManifestResourceStream("YoutubePIP.app.ico")
            ?? throw new InvalidOperationException("앱 아이콘 리소스를 찾을 수 없습니다."))
        using (var icon = new System.Drawing.Icon(stream, 256, 256))
            _applicationIcon = (System.Drawing.Icon)icon.Clone();
        _pip = new PipWindow(settings, store) { Icon = _applicationIcon };
        _pip.FormClosed += (_, _) => { _tray?.Dispose(); Shutdown(); };
        _pip.Show();
        _tray = new Forms.NotifyIcon
        {
            Icon = _applicationIcon,
            Text = "YoutubePIP - 우클릭 메뉴 / PIP 표시",
            Visible = true,
            ContextMenuStrip = _pip.BuildTrayMenu()
        };
        _tray.DoubleClick += (_, _) => { if (_pip is { IsDisposed: false }) { _pip.RestoreWindow(); } };
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _applicationIcon?.Dispose();
        base.OnExit(e);
    }
}
