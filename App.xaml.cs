using System.Threading;
using System.Windows;

namespace TradingWorkspace;

public partial class App : Application
{
    private Mutex? instance;

    protected override void OnStartup(StartupEventArgs e)
    {
        if (System.Array.IndexOf(e.Args, "--smoke-test") >= 0)
        {
            try { DesktopSmoke.Run(); Shutdown(0); }
            catch (System.Exception error)
            {
                System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "TradingWorkspace-smoke-error.txt"), error.ToString());
                Shutdown(1);
            }
            return;
        }
        instance = new Mutex(true, @"Local\TradingWorkspace", out var first);
        if (!first)
        {
            instance.Dispose();
            instance = null;
            MessageBox.Show("Trading Workspace is already open.", "Trading Workspace");
            Shutdown();
            return;
        }
        base.OnStartup(e);
        new MainWindow().Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        instance?.ReleaseMutex();
        instance?.Dispose();
        base.OnExit(e);
    }
}
