using System.Windows;

namespace Starbright;

public partial class App : Application
{
    Mutex? single;
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (MainWindow != null) return;
        single = new Mutex(true, @"Local\MoonleafAtelier.Starbright", out bool created);
        if (e.Args.Length>0)
        {
            ShutdownMode=ShutdownMode.OnExplicitShutdown;
            Shutdown(await CommandLine.Run(e.Args,created));
            return;
        }
        if (!created)
        {
            MessageBox.Show("Starbright is already open.", "Starbright");
            Shutdown();
            return;
        }
        new MainWindow().Show();
    }
    protected override void OnExit(ExitEventArgs e)
    {
        single?.Dispose();
        base.OnExit(e);
    }
}

