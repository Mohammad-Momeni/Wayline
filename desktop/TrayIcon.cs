using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Wayline;

// Use Windows directly: tray setup must not load Forms or resolve shell icon associations.
public sealed partial class TrayIcon : IDisposable
{
    const int Callback = 0x8011;
    readonly HwndSource source;
    IntPtr image;
    readonly IntPtr baseImage;
    readonly System.Action restore, settings, exit, unavailable;
    readonly Func<bool> busy;
    readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    readonly MenuItem connect, disconnect;
    readonly MenuItem profileMenu = new() { Header = "Connect profile" };
    readonly Func<IReadOnlyList<TrayProfile>> profileChoices;
    readonly System.Action<string> connectProfile,stopProfile;
    ContextMenu? menu;
    string tooltip = "Wayline · disconnected";
    bool disposed, registered;
    internal delegate bool NotificationSender(uint action, ref NotifyData data);
    internal static NotificationSender? TestSender;
    readonly NotificationSender send;
    DispatcherTimer? recovery;
    int recoveryAttempts;
    internal IntPtr WindowHandle => source.Handle;
    internal bool IsRegistered => registered;

    internal TrayIcon(System.Action restore, System.Action connectAction, System.Action disconnectAction, System.Action settings, System.Action exit, Func<bool> busy, System.Action? unavailable = null, Func<IReadOnlyList<TrayProfile>>? profiles = null, System.Action<string>? selectProfile = null,System.Action<string>? stopProfile=null)
        : this(restore, connectAction, disconnectAction, settings, exit, busy, TestSender ?? ShellNotifyIcon, unavailable, profiles, selectProfile,stopProfile) { }
    internal TrayIcon(System.Action restore, System.Action connectAction, System.Action disconnectAction, System.Action settings, System.Action exit, Func<bool> busy, NotificationSender sender, System.Action? unavailable = null, Func<IReadOnlyList<TrayProfile>>? profiles = null, System.Action<string>? selectProfile = null,System.Action<string>? stopProfile=null)
    {
        profileChoices = profiles ?? (() => []); connectProfile = selectProfile ?? (_ => { });this.stopProfile=stopProfile??(_=>{});
        this.unavailable = unavailable ?? restore;
        send = sender;
        this.restore = restore; this.settings = settings; this.exit = exit; this.busy = busy;
        source = new HwndSource(new HwndSourceParameters("Wayline notification area") { WindowStyle = 0, ExtendedWindowStyle = 0x80, Width = 0, Height = 0 });
        try
        {
            source.AddHook(Message);
            // Explorer runs at normal integrity even when Wayline is elevated.
            ChangeWindowMessageFilterEx(source.Handle, taskbarCreated, 1, IntPtr.Zero);
            ChangeWindowMessageFilterEx(source.Handle, Callback, 1, IntPtr.Zero);
            baseImage=LoadApplicationIcon();image=StateIcon("Disconnected");
            connect = Item("Connect", connectAction);
            disconnect = Item("Disconnect", disconnectAction);
            // At sign-in Explorer can appear after the VPN app. Keep the message
            // window alive so TaskbarCreated can register the icon when it is ready.
            RecoverIcon();
        }
        catch { foreach(var icon in stateIcons.Values.Distinct())if(icon!=baseImage)DestroyIcon(icon);if(baseImage!=IntPtr.Zero)DestroyIcon(baseImage); source.Dispose(); throw; }
    }
    static MenuItem Item(string label, System.Action action)
    {
        var item = new MenuItem { Header = label, Padding = new Thickness(12, 7, 12, 7) };
        item.Click += (_, _) => action(); return item;
    }
    ContextMenu Menu()
    {
        if (menu != null) return menu;
        menu = new ContextMenu { Background = AppTheme.Panel, Foreground = AppTheme.Text, BorderBrush = AppTheme.Border, Padding = new Thickness(5), Placement = PlacementMode.AbsolutePoint };
        TrayMenuTheme.Apply(menu);
        menu.Items.Add(Item("Show Wayline", restore)); menu.Items.Add(new Separator());
        menu.Items.Add(connect); menu.Items.Add(profileMenu); menu.Items.Add(disconnect);
        menu.Items.Add(Item("Settings…", settings)); menu.Items.Add(new Separator()); menu.Items.Add(Item("Exit Wayline", exit));
        menu.Closed += (_, _) => { if (!disposed) { var data = Data(); send(3, ref data); PostMessage(source.Handle, 0, IntPtr.Zero, IntPtr.Zero); } };
        return menu;
    }
    internal void ReloadTheme(){if(menu!=null)menu.IsOpen=false;menu=null;}
    internal ContextMenu RefreshMenu()
    {
        var popup = Menu();
        bool active = busy();
        connect.IsEnabled = !active; disconnect.IsEnabled = active;
        profileMenu.Items.Clear();
        var profiles = profileChoices();
        profileMenu.Header="Profiles | connect / disconnect";
        profileMenu.IsEnabled = profiles.Count > 0;
        MenuItem? more = null;
        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];
            var item = Item(profile.Name, () => {if(profile.Selected)stopProfile(profile.Id);else connectProfile(profile.Id); });
            item.Header = new TextBlock { Text = profile.Name, MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis };
            item.ToolTip = profile.Name; item.IsCheckable = true; item.IsChecked = profile.Selected; item.Tag = profile.Id;
            if (i < 8) profileMenu.Items.Add(item);
            else { if (more == null) { more = new MenuItem { Header = "More profiles" }; profileMenu.Items.Add(more); } more.Items.Add(item); }
        }
        return popup;
    }
    void ShowMenu()
    {
        if (disposed) return;
        var popup = Menu();
        RefreshMenu();
        GetCursorPos(out var cursor);
        var position = source.CompositionTarget?.TransformFromDevice.Transform(new Point(cursor.X, cursor.Y)) ?? new Point(cursor.X, cursor.Y);
        popup.HorizontalOffset = position.X; popup.VerticalOffset = position.Y;
        SetForegroundWindow(source.Handle); popup.IsOpen = true;
    }
    IntPtr Message(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (disposed) return IntPtr.Zero;
        if ((uint)message == taskbarCreated) { RecoverIcon(); return IntPtr.Zero; }
        if (message != Callback) return IntPtr.Zero;
        int code = (int)(lParam.ToInt64() & 0xffff);
        handled = true;
        if (code is 0x400 or 0x401 or 0x203 or 0x405) source.Dispatcher.BeginInvoke(new System.Action(() => { if (!disposed) restore(); }));
        else if (code is 0x7b or 0x205) source.Dispatcher.BeginInvoke(new System.Action(ShowMenu));
        return IntPtr.Zero;
    }
    bool AddIcon()
    {
        var data = Data(); data.Flags = 1 | 2 | 4 | 0x80; data.Icon = image; data.CallbackMessage = Callback;
        registered = send(0, ref data);
        if (registered) { data.VersionOrTimeout = 4; send(4, ref data); }
        return registered;
    }
    void RecoverIcon()
    {
        recovery?.Stop();
        if (AddIcon()) return;
        recoveryAttempts = 0;
        recovery ??= new DispatcherTimer(DispatcherPriority.Background, source.Dispatcher) { Interval = TimeSpan.FromSeconds(1) };
        recovery.Tick -= RetryIcon; recovery.Tick += RetryIcon; recovery.Start();
    }
    void RetryIcon(object? sender, EventArgs e)
    {
        if (disposed || AddIcon()) { recovery?.Stop(); return; }
        if (++recoveryAttempts >= 10) { recovery?.Stop(); unavailable(); }
    }
    NotifyData Data() => new() { Size = (uint)Marshal.SizeOf<NotifyData>(), Window = source.Handle, Id = 1, Tip = tooltip, Info = "", InfoTitle = "" };
    public void SetStatus(string text)
    {
        tooltip = "Wayline · " + text;
        if (tooltip.Length > 127) tooltip = tooltip[..127];
        if (disposed) return;
        var data = Data(); image=StateIcon(text);data.Icon=image;data.Flags = 2 | 4 | 0x80; send(1, ref data);
    }
    public void Notify(string message)
    {
        if (disposed) return;
        var data = Data(); data.Flags = 16; data.Info = message.Length > 255 ? message[..255] : message;
        data.InfoTitle = "Wayline"; data.InfoFlags = 1 | 0x80; send(1, ref data);
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        recovery?.Stop();
        if (menu != null) menu.IsOpen = false;
        if (registered) { var data = Data(); send(2, ref data); }
        source.RemoveHook(Message); source.Dispose(); foreach(var icon in stateIcons.Values.Distinct())if(icon!=baseImage)DestroyIcon(icon);DestroyIcon(baseImage);
    }
    static IntPtr LoadApplicationIcon()
    {
        // Load resource data without ever executing the apphost's entry point.
        IntPtr module = LoadLibraryEx(WindowsStartup.Executable, IntPtr.Zero, 0x22);
        if (module == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            IntPtr icon = LoadImage(module, (IntPtr)32512, 1, 32, 32, 0);
            if (icon == IntPtr.Zero)
            {
                EnumResourceNames(module, (IntPtr)14, (handle, type, name, state) => { icon = LoadImage(handle, name, 1, 32, 32, 0); return icon == IntPtr.Zero; }, IntPtr.Zero);
            }
            return icon != IntPtr.Zero ? icon : throw new Win32Exception(Marshal.GetLastWin32Error(), "The application icon resource could not be loaded.");
        }
        finally { FreeLibrary(module); }
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct NotifyData
    {
        public uint Size; public IntPtr Window; public uint Id, Flags, CallbackMessage; public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint VersionOrTimeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags; public Guid Guid; public IntPtr BalloonIcon;
    }
    [StructLayout(LayoutKind.Sequential)] struct NativePoint { public int X, Y; }
    delegate bool ResourceName(IntPtr module, IntPtr type, IntPtr name, IntPtr state);
    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] static extern bool ShellNotifyIcon(uint action, ref NotifyData data);
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string value);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern bool ChangeWindowMessageFilterEx(IntPtr window, uint message, uint action, IntPtr changeFilter);
    [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);
    [DllImport("kernel32.dll")] static extern bool FreeLibrary(IntPtr module);
    [DllImport("kernel32.dll", EntryPoint = "EnumResourceNamesW", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool EnumResourceNames(IntPtr module, IntPtr type, ResourceName callback, IntPtr state);
    [DllImport("user32.dll", EntryPoint = "LoadImageW", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr LoadImage(IntPtr module, IntPtr name, uint type, int width, int height, uint flags);
}
