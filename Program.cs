using System;
using System.Threading;
using System.Windows.Forms;

namespace RazerBatteryTaskbarCS;

static class Program
{
    private static Mutex? mutex = null;

    [STAThread]
    static void Main()
    {
        const string appName = "com.github.razerbatterytaskbar";
        bool createdNew;

        mutex = new Mutex(true, appName, out createdNew);

        if (!createdNew)
        {
            // App is already running
            return;
        }

        // Phase 6: Zombie Process shield for headless applications.
        // Catch exceptions silently instead of showing an error box and freezing in the background.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (sender, args) => { /* Swallow exception */ };
        AppDomain.CurrentDomain.UnhandledException += (sender, args) => { /* Swallow exception */ };

        ApplicationConfiguration.Initialize();
        Application.Run(new BatteryTaskbarApp());
    }
}