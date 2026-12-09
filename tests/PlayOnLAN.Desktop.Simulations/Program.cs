using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PlayOnLAN.Desktop;

internal static class Program
{
[STAThread]
static int Main()
{
    try
    {
        // No window is shown and RealMode is left unchecked throughout.
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        var window = new MainWindow();
        var mode = Find<CheckBox>(window, "RealMode");
        var name = Find<TextBox>(window, "NetworkName");
        var masked = Find<PasswordBox>(window, "MaskedPassword");
        var visible = Find<TextBox>(window, "VisiblePassword");
        var reveal = Find<Button>(window, "RevealButton");
        var action = Find<Button>(window, "ActionButton");
        var network = Find<TextBlock>(window, "NetworkStatus");
        Check(mode.IsChecked != true && masked.Password.Length == 8);
        name.Text = "Simulation Test";
        masked.Password = "TestPassword9";
        for (int i = 0; i < 2; i++)
        {
            Check(mode.IsChecked != true);
            Click(action);
            Check(name.IsReadOnly && !masked.IsEnabled && visible.IsReadOnly && reveal.IsEnabled && !mode.IsEnabled);
            WaitUntil(() => network.Text == "Active");
            Click(reveal);
            Check(visible.Visibility == Visibility.Visible && visible.IsReadOnly && visible.Text == "TestPassword9");
            Click(reveal);
            Check(visible.Visibility == Visibility.Collapsed && visible.Text.Length == 0);
            Click(action);
            WaitUntil(() => action.IsEnabled && !name.IsReadOnly);
            Check(masked.IsEnabled && !visible.IsReadOnly && mode.IsEnabled);
            Check(name.Text == "Simulation Test" && masked.Password == "TestPassword9");
            Check(network.Text == "Not running");
        }
        window.Close();
        Console.WriteLine("PASS desktop simulation: credential locking, reveal and repeated sessions");
        return 0;
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"FAIL desktop simulation: {error.GetType().Name}");
        return 1;
    }
}
static T Find<T>(Window window, string name) where T : class => (T)window.FindName(name);
static void Check(bool condition) { if (!condition) throw new InvalidOperationException("Assertion failed"); }
static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
static void WaitUntil(Func<bool> condition)
{
    var deadline = Stopwatch.StartNew();
    while (!condition())
    {
        if (deadline.Elapsed > TimeSpan.FromSeconds(3)) throw new TimeoutException();
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
        timer.Tick += (_, _) => { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}

}
