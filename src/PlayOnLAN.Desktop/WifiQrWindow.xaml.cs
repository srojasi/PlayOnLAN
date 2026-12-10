using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Interop;
using System.Runtime.InteropServices;

namespace PlayOnLAN.Desktop;

public partial class WifiQrWindow : Window
{
    public WifiQrWindow(string ssid, BitmapSource image, bool simulated)
    {
        InitializeComponent();
        NetworkLabel.Text = ssid;
        SimulationLabel.Visibility = simulated ? Visibility.Visible : Visibility.Collapsed;
        QrImage.Source = image;
    }
    private void OnClose(object sender, RoutedEventArgs e) => Close();
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        try { int value = 1; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref value, sizeof(int)); }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }
    private void OnKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Close(); } }
    protected override void OnClosed(EventArgs e) { QrImage.Source = null; NetworkLabel.Text = ""; base.OnClosed(e); }
}
