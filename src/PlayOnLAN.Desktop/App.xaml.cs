using System.Windows;
namespace PlayOnLAN.Desktop;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool simulation = e.Args.Contains("--simulate", StringComparer.OrdinalIgnoreCase);
        new MainWindow(simulation).Show();
    }
}
