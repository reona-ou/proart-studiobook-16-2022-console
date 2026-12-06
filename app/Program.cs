using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace AsusFanStudio;

internal static class Program
{
    static Mutex _mutex;
    static EventWaitHandle _showSignal;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SetCurrentProcessExplicitAppUserModelID(string id);

    public static void Log(string text)
    {
        try
        {
            string dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ProArtConsole");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "crash.log"),
                DateTime.Now.ToString("HH:mm:ss.fff") + " " + text + Environment.NewLine);
        }
        catch { }
    }

    static string Dump(Exception e)
    {
        if (e is null) return "null";
        string s = e.GetType().FullName + ": " + e.Message + "\n" + e.StackTrace;
        if (e.InnerException is { } inner) s += "\n-- inner --\n" + Dump(inner);
        return s;
    }

    [STAThread]
    static void Main(string[] args)
    {
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log("domain: " + Dump(e.ExceptionObject as Exception));
        Application.ThreadException += (_, e) => Log("ui: " + Dump(e.Exception));

        try { SetCurrentProcessExplicitAppUserModelID("ProArtConsole.Performance"); } catch { }

        Config.Load();
        if (Autostart.Enabled()) Autostart.SyncCommand();

        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ProArtConsole.Show");
        _mutex = new Mutex(true, @"Local\ProArtConsole.Instance", out bool owner);
        if (!owner)
        {
            try { _showSignal.Set(); } catch { }
            return;
        }

        bool startInTray = Array.Exists(args, a =>
            string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(a, "--minimized", StringComparison.OrdinalIgnoreCase));

        MainForm form;
        try
        {
            form = new MainForm(startInTray);
            // 确保隐藏启动时窗口句柄已就绪，以便接收后台唤醒与托盘线程派发
            var _ = form.Handle;
        }
        catch (Exception e)
        {
            Log("launch: " + Dump(e));
            throw;
        }

        new Thread(() =>
        {
            while (_showSignal.WaitOne())
            {
                try
                {
                    if (!form.IsDisposed && form.IsHandleCreated)
                        form.BeginInvoke(form.ShowWindow);
                }
                catch { }
            }
        })
        { IsBackground = true }.Start();

        var ctx = new TrayAppContext(form, startInTray);
        Application.Run(ctx);
    }

    sealed class TrayAppContext : ApplicationContext
    {
        public TrayAppContext(MainForm form, bool startInTray)
        {
            form.ExitRequested += (_, _) => ExitThread();
            if (!startInTray) form.Show();
        }
    }
}
