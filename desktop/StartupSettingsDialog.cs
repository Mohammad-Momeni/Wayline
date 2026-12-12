using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace Wayline;

public sealed class StartupSettingsDialog : Window
{
    internal Task StartupRead { get; private set; } = Task.CompletedTask;
    public StartupSettingsDialog(DesktopPreferences preferences)
    {
        Title = "Wayline settings"; Width = 560; Height = 660; MinWidth = 460; MinHeight = 440;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = AppTheme.Background; Foreground = AppTheme.Text; FontSize = 14;
        var shell = new DockPanel { Margin = new Thickness(24) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        var save = new Button { Content = "Save settings", IsDefault = true, Padding = new Thickness(18, 9, 18, 9) };
        var cancel = new Button { Content = "Cancel", IsCancel = true, Padding = new Thickness(18, 9, 18, 9), Margin = new Thickness(10, 0, 0, 0) };
        actions.Children.Add(save); actions.Children.Add(cancel); DockPanel.SetDock(actions, Dock.Bottom); shell.Children.Add(actions);
        var panel = new StackPanel(); shell.Children.Add(new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); Content = shell;
        void Heading(string title) => panel.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 12) });
        void Note(string text) => panel.Children.Add(new TextBlock { Text = text, Foreground = AppTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 12), FontSize = 12 });
        CheckBox Check(string text, bool value) { var box = new CheckBox { Content = text, IsChecked = value, Margin = new Thickness(0, 6, 0, 6) }; panel.Children.Add(box); return box; }
        Heading("Windows startup");
        bool startupReadable = false;
        var progress = new TextBlock { Text = "Checking Windows startup…", Foreground = AppTheme.Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        panel.Children.Add(progress);
        var login = Check("Start Wayline when I sign in to Windows", false);
        var administrator = Check("Start with administrator privileges", false);
        login.IsEnabled = administrator.IsEnabled = false;
        login.Click += (_, _) => administrator.IsEnabled = login.IsChecked == true;
        async Task ReadStartup()
        {
            try
            {
                var state = await Task.Run(WindowsStartup.ReadState);
                login.IsChecked = state.Enabled; administrator.IsChecked = state.Administrator;
                login.IsEnabled = true; administrator.IsEnabled = state.Enabled;
                startupReadable = true; progress.Visibility = Visibility.Collapsed;
            }
            catch (Exception e) { progress.Text = "Could not read Windows startup registration: " + e.Message; }
        }
        Loaded += (_, _) => StartupRead = ReadStartup();
        Note("Administrator startup uses a scheduled task for this Windows account. Windows asks for permission when you enable or change it. Keep the extracted app in a permanent folder.");
        var minimized = Check("Start in the notification area at Windows sign-in", preferences.StartMinimized);
        Heading("Connection");
        Note("When another profile already uses VPN mode");
        var conflict=new ComboBox{ItemsSource=new[]{"Refuse connection","Switch automatically","Ask before switching"},SelectedIndex=preferences.VpnConflict=="switch"?1:preferences.VpnConflict=="ask"?2:0};panel.Children.Add(conflict);
        var autoConnect = Check("Connect to the last selected profile when Wayline starts", preferences.AutoConnect);
        Note("Save the profile and remember its VPN and proxy passwords first. Certificate approval and other errors remain visible; a hidden window never approves a certificate automatically.");
        Heading("Window behaviour");
        var close = Check("Close button hides Wayline in the notification area", preferences.CloseToTray);
        var minimize = Check("Minimize button also hides Wayline in the notification area", preferences.MinimizeToTray);
        Note("Hiding keeps the VPN connected. Double-click the tray icon to restore Wayline. Choose Exit Wayline from its menu to disconnect and quit. With Close hiding disabled, closing the window disconnects and quits.");
        Note("Current process: " + (WindowsStartup.IsAdministrator ? "Administrator" : "Standard user"));
        bool saving = false;
        Closing += (_, e) => { if (saving) e.Cancel = true; };
        save.Click += async (_, _) =>
        {
            saving = true; save.IsEnabled = false; cancel.IsEnabled = false;
            try
            {
                if (startupReadable) await WindowsStartup.ConfigureAsync(login.IsChecked == true, administrator.IsChecked == true);
                var updated = new DesktopPreferences { Shortcuts=preferences.Shortcuts,MonitorTraffic=preferences.MonitorTraffic, VpnConflict=conflict.SelectedIndex==1?"switch":conflict.SelectedIndex==2?"ask":"refuse", CloseToTray = close.IsChecked == true, MinimizeToTray = minimize.IsChecked == true, StartMinimized = minimized.IsChecked == true, AutoConnect = autoConnect.IsChecked == true, LastProfileId = preferences.LastProfileId, RecentProfileIds = preferences.RecentProfileIds };
                updated.Save();
                preferences.VpnConflict=updated.VpnConflict;preferences.CloseToTray = updated.CloseToTray; preferences.MinimizeToTray = updated.MinimizeToTray; preferences.StartMinimized = updated.StartMinimized; preferences.AutoConnect = updated.AutoConnect;
                saving = false; DialogResult = true;
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { MessageBox.Show(this, "Administrator permission was cancelled. Your settings were not saved.", "Wayline", MessageBoxButton.OK, MessageBoxImage.Information); }
            catch (Exception e) { MessageBox.Show(this, e.Message, "Wayline settings", MessageBoxButton.OK, MessageBoxImage.Error); }
            finally { saving = false; save.IsEnabled = true; cancel.IsEnabled = true; }
        };
    }
}
