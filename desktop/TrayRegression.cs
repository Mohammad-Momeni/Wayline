using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Wayline;

internal static class TrayRegression
{
    internal static void Run(List<string> results)
    {
        var profiles = Enumerable.Range(1, 12).Select(i => new Profile { Name = "Profile " + i }).ToList();
        profiles[2].Name = "Office_&_Home";
        var preferences = new DesktopPreferences { RecentProfileIds = [profiles[4].Id, profiles[2].Id, "deleted-profile"] };
        var ordered = TrayProfileOrder.Build(profiles, preferences, profiles[7].Id);
        if (ordered[0].Id != profiles[7].Id || ordered[1].Id != profiles[4].Id || ordered[2].Id != profiles[2].Id || ordered.Count != 12 || ordered.Count(p => p.Selected) != 1)
            throw new Exception("Tray profiles are missing, duplicated or incorrectly ordered.");
        bool busy = false; string? selected = null,stopped=null;
        using var tray = new TrayIcon(() => { }, () => { }, () => { }, () => { }, () => { }, () => busy,
            (uint operation, ref TrayIcon.NotifyData data) => true, profiles: () => ordered, selectProfile: id => selected = id,stopProfile:id=>stopped=id);
        var menu = tray.RefreshMenu();
        var connect = (MenuItem)menu.Items[2]; var choices = (MenuItem)menu.Items[3]; var disconnect = (MenuItem)menu.Items[4];
        if ((string)connect.Header != "Connect" || choices.Items.Count != 9 || ((MenuItem)choices.Items[8]).Items.Count != 4 || !((MenuItem)choices.Items[0]).IsChecked)
            throw new Exception("Tray command labels, overflow list or selected profile mark are incorrect.");
        var pick = (MenuItem)choices.Items[1]; pick.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, pick));
        if (selected != profiles[4].Id) throw new Exception("Tray profile action selected the wrong profile.");
        selected=null;var checkedSnapshot=(MenuItem)choices.Items[0];ordered=ordered.Select(p=>p with {Selected=false}).ToList();checkedSnapshot.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent,checkedSnapshot));if(stopped!=profiles[7].Id||selected!=null)throw new Exception("A stale tray Disconnect became Connect after the network session ended");ordered=TrayProfileOrder.Build(profiles,preferences,profiles[7].Id);results.Add("PASS: a tray Disconnect snapshot stays Disconnect after a session drops; it never becomes a new Connect request.");
        busy = true; tray.RefreshMenu();
        if (connect.IsEnabled || !choices.IsEnabled || !disconnect.IsEnabled) throw new Exception("Tray switch menu is unavailable during an active session.");
        busy = false; menu = tray.RefreshMenu();
        menu.Measure(new Size(500, 800)); menu.Arrange(new Rect(menu.DesiredSize)); menu.UpdateLayout();
        if (VisualTreeHelper.GetChild(menu, 0) is not Border surface || surface.Background is not SolidColorBrush brush || brush.Color != ((SolidColorBrush)AppTheme.Panel).Color)
            throw new Exception("Tray menu root is using an unthemed system surface.");
        choices.ApplyTemplate();
        var popup = choices.Template.FindName("PART_Popup", choices);
        if (popup is not Popup) throw new Exception("Custom tray item template lost its submenu popup.");
        if (((Popup)popup).Child is not Border submenu || submenu.Background is not SolidColorBrush submenuBrush || submenuBrush.Color != ((SolidColorBrush)AppTheme.Panel).Color)
            throw new Exception("Tray submenu lost the theme surface.");
        profiles[2].Name = "Renamed profile";
        ordered = TrayProfileOrder.Build(profiles, preferences, profiles[7].Id);
        tray.RefreshMenu();
        if (((MenuItem)choices.Items[2]).Header is not TextBlock renamed || renamed.Text != "Renamed profile") throw new Exception("Tray profile names became stale after rename.");
        string? previews = Environment.GetEnvironmentVariable("WAYLINE_TEST_PREVIEWS");
        if (!string.IsNullOrEmpty(previews))
        {
            Directory.CreateDirectory(previews);
            Save(menu, Path.Combine(previews, AppTheme.Dark ? "tray-dark.png" : "tray-light.png"));
            // Render actual submenu entries with the same templates/resources, including selected and highlighted states.
            var list = new ContextMenu(); TrayMenuTheme.Apply(list);
            foreach (var entry in ordered.Take(8)) list.Items.Add(new MenuItem { Header = entry.Name, IsChecked = entry.Selected });
            list.Measure(new Size(500, 800)); list.Arrange(new Rect(list.DesiredSize)); list.UpdateLayout();
            Save(list, Path.Combine(previews, AppTheme.Dark ? "profiles-dark.png" : "profiles-light.png"));
        }
        results.Add("PASS: themed tray templates, profile names, current/recent ordering, overflow menu, selected mark and busy-state controls.");
    }
    static void Save(FrameworkElement view, string path)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(view.ActualWidth), (int)Math.Ceiling(view.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view); var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path); encoder.Save(file);
    }
}
