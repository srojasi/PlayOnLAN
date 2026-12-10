using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using PlayOnLAN.Core;
using Forms = System.Windows.Forms;

namespace PlayOnLAN.Desktop;

public partial class MainWindow
{
    private const double PreferredMinWidth = 520;
    private const double PreferredMinHeight = 750;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        FitWindowToWorkArea();
    }
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        FitWindowToWorkArea(newDpi);
    }
    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        if (new WindowInteropHelper(this).Handle != IntPtr.Zero) FitWindowToWorkArea();
    }
    private static Size MinimumForWorkArea(Size workArea) => new(
        Math.Min(PreferredMinWidth, Math.Max(1, workArea.Width)),
        Math.Min(PreferredMinHeight, Math.Max(1, workArea.Height)));
    private void FitWindowToWorkArea(DpiScale? dpiOverride = null)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        var workArea = Forms.Screen.FromHandle(handle).WorkingArea;
        var dpi = dpiOverride ?? System.Windows.Media.VisualTreeHelper.GetDpi(this);
        var available = new Size(workArea.Width / dpi.DpiScaleX, workArea.Height / dpi.DpiScaleY);
        var minimum = MinimumForWorkArea(available);
        MinWidth = minimum.Width;
        MinHeight = minimum.Height;
        if (WindowState == WindowState.Normal)
        {
            if (Width > available.Width) Width = Math.Max(MinWidth, available.Width);
            if (Height > available.Height) Height = Math.Max(MinHeight, available.Height);
        }
    }
    private void Navigate(int view)
    {
        if (view != 1 && SettingsScroll.Visibility == Visibility.Visible) SaveSettings();
        HomeScroll.Visibility = view == 0 ? Visibility.Visible : Visibility.Collapsed;
        SettingsScroll.Visibility = view == 1 ? Visibility.Visible : Visibility.Collapsed;
        DiagnosticsScroll.Visibility = view == 2 ? Visibility.Visible : Visibility.Collapsed;
        ActionButton.Visibility = view == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void OnHome(object sender, RoutedEventArgs e) => Navigate(0);
    private void OnSettings(object sender, RoutedEventArgs e) => Navigate(1);
    private void OnDiagnostics(object sender, RoutedEventArgs e) => Navigate(2);
    private void OnCopyPassword(object sender, RoutedEventArgs e) => CopyText(MaskedPassword.Password);
    private static bool IsQrAvailable(SessionEngine? current) => current is not null
        && current.PublisherStatus == PublisherStatus.Started
        && current.State is SessionState.WaitingForClient or SessionState.ClientConnected
        && current.Password is not null;
    private void OnWifiQr(object sender, RoutedEventArgs e)
    {
        var current = session;
        if (!IsQrAvailable(current)) return;
        if (qrWindow is not null) { qrWindow.Activate(); return; }
        string ssid = current!.Ssid;
        string? password = current.Password;
        if (password is null) return;
        try
        {
            var image = WifiQrCode.CreateImage(ssid, password);
            if (!ReferenceEquals(session, current) || !IsQrAvailable(current) || current.Ssid != ssid || current.Password != password) return;
            var dialog = new WifiQrWindow(ssid, image, simulated) { Owner = this };
            qrWindow = dialog;
            dialog.Closed += (_, _) => { if (ReferenceEquals(qrWindow, dialog)) qrWindow = null; };
            dialog.Show();
        }
        catch (Exception) { CloseQrWindow(); ValidationMessage.Text = "Could not create the Wi-Fi QR code. Use the password to connect."; }
    }
    private void CloseQrWindow() { var dialog = qrWindow; qrWindow = null; dialog?.Close(); }
    private void OnCopyIp(object sender, RoutedEventArgs e) { if (HostIp.Text != "Unknown") CopyText(HostIp.Text); }
    private void CopyText(string value)
    {
        try { copyToClipboard(value); }
        catch (System.Runtime.InteropServices.ExternalException) { ValidationMessage.Text = "Clipboard is unavailable. Try again."; }
    }
    private void LoadSettings()
    {
        settings = settingsStore!.Load();
        string? savedPassword = settingsStore.LoadPassword(settings);
        string password = savedPassword ?? MaskedPassword.Password;
        if (PlayOnLAN.Core.NetworkSettings.Validate(settings.NetworkName, password) is null) NetworkName.Text = settings.NetworkName;
        MaskedPassword.Password = password;
        RememberPassword.IsChecked = settings.RememberPassword && savedPassword is not null;
        protectedPasswordUnavailable = settings.RememberPassword && savedPassword is null;
        if (protectedPasswordUnavailable) SettingsMessage.Text = "Saved password could not be unlocked. Select remember to replace it, or forget to remove it.";
        MinimizeToTray.IsChecked = settings.MinimizeToTray;
        ConnectionPolicy.SelectedIndex = settings.Dedicated ? 1 : 0;
        CloseBehavior.SelectedIndex = settings.CloseBehavior switch { "Hide" => 1, "Exit" => 2, _ => 0 };
        if (double.IsFinite(settings.Width) && double.IsFinite(settings.Height))
        {
            Width = Math.Clamp(settings.Width, MinWidth, Math.Max(MinWidth, SystemParameters.WorkArea.Width));
            Height = Math.Clamp(settings.Height, MinHeight, Math.Max(MinHeight, SystemParameters.WorkArea.Height));
        }
        if (double.IsFinite(settings.Left) && double.IsFinite(settings.Top))
        {
            // Primary work area is always reachable, including after a monitor is removed.
            Left = Math.Clamp(settings.Left, SystemParameters.WorkArea.Left, Math.Max(SystemParameters.WorkArea.Left, SystemParameters.WorkArea.Right - Width));
            Top = Math.Clamp(settings.Top, SystemParameters.WorkArea.Top, Math.Max(SystemParameters.WorkArea.Top, SystemParameters.WorkArea.Bottom - Height));
            WindowStartupLocation = WindowStartupLocation.Manual;
        }
    }
    private bool SaveSettings()
    {
        if (!persistSettings || settingsStore is null) return true;
        if (protectedPasswordUnavailable) { SettingsMessage.Text = "Saved password could not be unlocked. Select remember to replace it, or forget to remove it."; return false; }
        settings ??= new();
        settings.NetworkName = NetworkName.Text;
        settings.Dedicated = ConnectionPolicy.SelectedIndex == 1;
        settings.RememberPassword = RememberPassword.IsChecked == true;
        settings.MinimizeToTray = MinimizeToTray.IsChecked == true;
        settings.CloseBehavior = CloseBehavior.SelectedIndex switch { 1 => "Hide", 2 => "Exit", _ => "Ask" };
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        settings.Left = bounds.Left; settings.Top = bounds.Top; settings.Width = bounds.Width; settings.Height = bounds.Height;
        try { settingsStore.Save(settings, MaskedPassword.Password); SettingsMessage.Text = ""; return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Security.Cryptography.CryptographicException)
        { SettingsMessage.Text = "Settings could not be saved securely. Check your Windows account and try again."; return false; }
    }
    private void OnRememberChecked(object sender, RoutedEventArgs e) => protectedPasswordUnavailable = false;
    private void OnForgetPassword(object sender, RoutedEventArgs e)
    {
        RememberPassword.IsChecked = false;
        if (!persistSettings) { SettingsMessage.Text = "Simulation: saved credentials were not changed."; return; }
        try { settingsStore?.ForgetPassword(); protectedPasswordUnavailable = false; if (SaveSettings()) SettingsMessage.Text = "Saved password forgotten."; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { SettingsMessage.Text = "Could not remove the saved password."; }
    }
    private void InitializeTray()
    {
        try
        {
            var stream = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/PlayOnLAN.Desktop;component/Assets/playonlan.ico"))?.Stream;
            if (stream is null) { DisableTray(); return; }
            using (stream)
            using (var icon = new System.Drawing.Icon(stream))
                tray = new Forms.NotifyIcon { Icon = (System.Drawing.Icon)icon.Clone(), Text = "PlayOnLAN", Visible = true };
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Show PlayOnLAN", null, (_, _) => ShowFromTray());
            trayStatus = new Forms.ToolStripMenuItem("Normal mode") { Enabled = false };
            menu.Items.Add(trayStatus);
            trayAction = new Forms.ToolStripMenuItem("Start Gaming Mode");
            trayAction.Click += (_, _) => { ShowFromTray(); OnSimulate(ActionButton, new RoutedEventArgs()); };
            menu.Items.Add(trayAction);
            menu.Items.Add("Exit", null, (_, _) => { exiting = true; ShowFromTray(); Close(); });
            tray.ContextMenuStrip = menu;
            tray.DoubleClick += (_, _) => ShowFromTray();
            UpdateTray();
        }
        catch (Exception error) when (error is IOException or System.ComponentModel.Win32Exception or ExternalException or ArgumentException)
        {
            tray?.ContextMenuStrip?.Dispose(); tray?.Icon?.Dispose(); tray?.Dispose(); tray = null;
            DisableTray();
        }
    }
    private void DisableTray() { MinimizeToTray.IsEnabled = false; CloseBehavior.IsEnabled = false; SettingsMessage.Text = "System tray is unavailable; closing will stop the session."; }
    private void UpdateTray()
    {
        if (trayAction is not null) { trayAction.Text = session is null ? "Start Gaming Mode" : "Stop Gaming Mode"; trayAction.Enabled = ActionButton.IsEnabled; }
        if (trayStatus is not null) trayStatus.Text = StateLabel.Text;
        if (tray is not null) tray.Text = "PlayOnLAN — " + (StateLabel.Text.Length > 40 ? StateLabel.Text[..40] : StateLabel.Text);
    }
    private void ShowFromTray() { Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); }
    private void OnWindowStateChanged(object? sender, EventArgs e) { if (WindowState == WindowState.Minimized && MinimizeToTray.IsChecked == true && tray is not null) Hide(); }
    private bool AcquireSessionOwnership(string? name = null)
    {
        var mutex = new Mutex(false, name ?? @"Local\PlayOnLAN.RealSession");
        bool acquired;
        try { acquired = mutex.WaitOne(0); }
        catch (AbandonedMutexException) { acquired = true; }
        if (!acquired) { mutex.Dispose(); return false; }
        sessionMutex = mutex;
        return true;
    }
    private void ReleaseSessionOwnership()
    {
        if (sessionMutex is null) return;
        sessionMutex.ReleaseMutex(); sessionMutex.Dispose(); sessionMutex = null;
    }
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    private void ApplyDarkTitleBar()
    {
        try { int value = 1; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref value, sizeof(int)); }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
    }
}
