using System.Diagnostics;
using System.Text;
using System.IO;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Wayline;

public static class Program
{
    [STAThread]
    public static void Main()
    {
        var args = Environment.GetCommandLineArgs();
        int startupProbe = Array.IndexOf(args, "--startup-read-probe");
        if (startupProbe >= 0 && startupProbe + 1 < args.Length) { StartupTrace.ProbeStartup(args[startupProbe + 1]); return; }
        int benchmark = Array.IndexOf(args, "--startup-benchmark");
        StartupTrace.Start(benchmark >= 0 && benchmark + 1 < args.Length ? args[benchmark + 1] : null);
        if (WindowsStartup.HandleHelper(args)) return;
        if (args.Contains("--instance-probe"))
        {
            using var probe = new SingleInstance(args.Length>2?args[2]:null);
            if (!probe.Acquire(false)) { probe.RequestRestore(); Environment.ExitCode = 3; }
            return;
        }
        if (args.Contains("--session-probe")) { while (Console.In.ReadLine() != null) { } return; }
        if (args.Contains("--engine-probe"))
        {
            if (Console.In.ReadLine() != null) { Console.Out.WriteLine("{\"type\":\"status\",\"message\":\"Connected\"}"); Console.Out.Flush(); while (Console.In.ReadLine() != null) { } }
            return;
        }
        if(args.Contains("--preview-domains")){
            var previewApp=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};AppTheme.Load();previewApp.Resources=AppTheme.Resources();
            var picker=new DomainPolicyDialog(new DomainPolicy{Mode="exclude",Rules=[new DomainRule{Domain="university.example",Subdomains=true},new DomainRule{Domain="library.example"},new DomainRule{Domain="disabled.example",Enabled=false}]},true);picker.Show();picker.UpdateLayout();var bitmap=new RenderTargetBitmap((int)picker.ActualWidth,(int)picker.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(picker);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var f=File.Create(args[Array.IndexOf(args,"--preview-domains")+1]))encoder.Save(f);picker.Close();previewApp.Shutdown();return;
        }
        if(args.Contains("--preview-apps")){
            var appPreview=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};AppTheme.Load();appPreview.Resources=AppTheme.Resources();
            var picker=new AppPickerDialog(new[]{@"C:\Applications\Browser\browser.exe",@"C:\Applications\Music\music.exe",@"C:\Program Files\Media Player\player.exe"},false);picker.Show();picker.UpdateLayout();
            var bitmap=new RenderTargetBitmap((int)picker.ActualWidth,(int)picker.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(picker);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using(var imageFile=File.Create(args[Array.IndexOf(args,"--preview-apps")+1]))encoder.Save(imageFile);picker.Close();appPreview.Shutdown();return;
        }
        if (args.Contains("--self-test")) { SelfTest.Run(); return; }
        bool previewMode = args.Contains("--preview");
        using var instance = previewMode ? null : new SingleInstance();
        if (instance != null && !instance.Acquire(args.Contains("--handoff")))
        {
            if (!args.Contains("--startup")) instance.RequestRestore();
            return;
        }
        StartupTrace.Mark("instance ready");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        StartupTrace.Mark("application created");
        AppTheme.Load(); app.Resources = AppTheme.Resources();
        StartupTrace.Mark("theme ready");
        app.DispatcherUnhandledException += (_, e) =>
        {
            try { Directory.CreateDirectory(Store.DirectoryPath); File.AppendAllText(Path.Combine(Store.DirectoryPath, "desktop-error.txt"), e.Exception.ToString()); } catch { }
            (app.MainWindow as MainWindow)?.RestoreFromTray();
            MessageBox.Show(e.Exception.Message, "Wayline", MessageBoxButton.OK, MessageBoxImage.Error); e.Handled = true;
        };
        var preferences = DesktopPreferences.Load();
        StartupTrace.Mark("preferences loaded");
        var window = new MainWindow(preferences, previewMode);
        StartupTrace.Mark("window constructed");
        window.ContentRendered += async (_, _) =>
        {
            StartupTrace.Mark("first frame");
            if (StartupTrace.Enabled) { StartupTrace.Mark("startup ready"); StartupTrace.Finish(); await window.ExitAsync(); }
        };
        instance?.Listen(() => app.Dispatcher.BeginInvoke(new System.Action(() => (app.MainWindow as MainWindow)?.RestoreFromTray())));
        app.SessionEnding += (_, _) => (app.MainWindow as MainWindow)?.EndWindowsSession();
        int preview = Array.IndexOf(args, "--preview");
        if (preview >= 0 && preview + 1 < args.Length)
        {
            if (args.Contains("--preview-connected")) window.PreviewConnected();
            if (preview + 3 < args.Length && int.TryParse(args[preview + 2], out int width) && int.TryParse(args[preview + 3], out int height)) { window.Width = width; window.Height = height; }
            int pageIndex = Array.IndexOf(args, "--preview-page"); if (pageIndex >= 0 && pageIndex + 1 < args.Length) window.SelectPage(args[pageIndex + 1]);
            window.Loaded += (_, _) => window.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new System.Action(async () =>
            {
                Window rendered = window;
                if (args.Contains("--preview-settings"))
                {
                    rendered = new StartupSettingsDialog(preferences) { Owner = window };
                    rendered.Show(); rendered.UpdateLayout();
                    await ((StartupSettingsDialog)rendered).StartupRead;
                }
                rendered.UpdateLayout();
                var image = new RenderTargetBitmap((int)rendered.ActualWidth, (int)rendered.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                image.Render(rendered);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
                using (var stream = File.Create(args[preview + 1])) encoder.Save(stream);
                if (rendered != window) rendered.Close();
                window.Close();
            }));
        }
        else if (!StartupTrace.Enabled)
        {
            bool hidden = StartupConnection.StartHidden(args, preferences);
            bool launchHandled = false;
            if (hidden) { window.ShowInTaskbar = false; window.Opacity = 0; }
            window.Loaded += async (_, _) =>
            {
                if (launchHandled) return; launchHandled = true;
                if (hidden) { window.HideToTray(); window.Opacity = 1; }
                await window.ConnectOnStart(args.Contains("--connect"));
            };
        }
        app.Run(window);
    }
}

public sealed partial class MainWindow : Window
{
    readonly ComboBox profiles = new(){ItemTemplate=ProfileLabelTemplate.Create()};
    readonly TextBox name = new(), gateway = new(), port = new(), user = new(), realm = new(), cert = new(), listen = new(), dns = new();
    readonly PasswordBox password = new();
    readonly CheckBox remember = new() { Content = "Remember password securely for this Windows account" };
    readonly CheckBox mainVpn = new() {Content="Enable main VPN hop (Fortinet SSL-VPN)",IsChecked=true};
    readonly CheckBox reconnect = new() { Content = "Auto reconnect after connection loss" };
    readonly StackPanel xrayLibrary = new();
    readonly ComboBox appFilter=new(){ItemsSource=new[]{"All apps","Only selected apps","Exclude selected apps"}};
    readonly TextBlock appFilterSummary=new(){Foreground=AppTheme.Muted};
    readonly ComboBox mode = new() { ItemsSource = new[] { "Proxy only", "VPN · system traffic" } };
    readonly ListBox before = new(), after = new();
    readonly TextBlock xrayLabel = new() { Foreground = AppTheme.Muted, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock status = new() { Text = "DISCONNECTED", TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold }, flow = new() { TextWrapping = TextWrapping.Wrap }, explanation = new() { TextWrapping = TextWrapping.Wrap };
    readonly TextBox logs = new() { IsReadOnly = true, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Consolas"), FontSize = 12, MinHeight = 150 };
    readonly Button connect = new() { Content = "Connect", MinWidth = 120 }, disconnect = new() { Content = "Disconnect", IsEnabled = false };
    readonly List<Profile> data;
    readonly Dictionary<string,RunningSession> sessions=[];
    sealed class RunningSession {public required Profile Profile;public required Process Process;public int Port;public int PublicPort;public DateTime TrafficAt;public long BytesIn,BytesOut;public JsonElement? Traffic;public string CachedPassword="";public Dictionary<string,string> ProxyPasswords=[];public string Status="Connecting";public string Readiness="setting-up";public long RequestToken;public bool CertificateRetry;public string? CertificatePin;}
    readonly CheckBox vpnProxy=new(){Content="Enable local proxy while in VPN mode"};
    readonly ComboBox afterFilter=new(){ItemsSource=new[]{"All apps","Only selected apps","All except selected apps"}};
    readonly TextBlock afterSummary=new();
    readonly TabControl navigation=new();
    readonly StackPanel editor = new(), chainEditor = new(), xrayEditor = new();
    string? onceFingerprint;
    readonly ConnectionIntent connectionIntent=new();
    readonly StackPanel sidebar = new() { Width = 175, Margin = new Thickness(0, 0, 24, 0) };
    Profile? current;
    Process? engine;
    bool loading;
    readonly DesktopPreferences preferences;
    readonly bool previewMode;
    TrayIcon? tray;
    bool exitRequested, forceClose;
    WindowState visibleState = WindowState.Normal;
    bool hiddenNoticeShown;
    bool lastProfileAvailable = true;
    bool selectingInitialProfile = true;
    readonly HashSet<string> unavailableCredentials = [];
    CancellationTokenSource? startupCancellation;
    bool startupAttempted, taskbarFallback;
    internal bool IsTrayAvailable => tray?.IsRegistered == true;
    internal Func<ProcessStartInfo, Process?>? SessionLauncher { get; set; }
    string? lastFingerprint;

    void SetStatus(string text) { status.Text = text;status.Foreground=text.Contains("ROUTE RESPONDING",StringComparison.OrdinalIgnoreCase)?AppTheme.Accent:AppTheme.Text;tray?.SetStatus(text); }
    void QueueRoutingUpdate(){if(loading||current==null)return;var target=current;SaveProfile(false);RefreshDomainSummary();routingDebounce.Stop();queuedRouting=target;routingDebounce.Start();}
    Profile? queuedRouting;
    readonly DispatcherTimer routingDebounce=new(){Interval=TimeSpan.FromMilliseconds(650)};
    Button RoutingButton(string title,System.Action action){var button=Action(title,action);button.Tag="routing-ui";return button;}


    static Brush Ink => AppTheme.Text;
    static Brush Accent => AppTheme.Accent;
    public MainWindow(DesktopPreferences? preferences = null, bool previewMode = false)
    {
        this.preferences = preferences ?? DesktopPreferences.Load();
        this.previewMode = previewMode;
        string version = typeof(Program).Assembly.GetName().Version!.ToString(3);
        Title = "Wayline " + version; Width = Math.Min(1040, SystemParameters.WorkArea.Width - 32); Height = Math.Min(800, SystemParameters.WorkArea.Height - 40); MinWidth = 680; MinHeight = 480;
        Background = AppTheme.Background; Foreground = Ink;
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/wayline.png"));
        FontFamily = new FontFamily("Segoe UI"); FontSize = 14; WindowStartupLocation = WindowStartupLocation.CenterScreen;
        routingDebounce.Tick+=(_,_)=>{routingDebounce.Stop();if(queuedRouting is Profile p)_ = RestartEditedProfile(p);};Closed+=(_,_)=>routingDebounce.Stop();
        appFilter.Tag=afterFilter.Tag="routing-ui";appFilter.SelectionChanged+=(_,_)=>{if(!loading&&IsLoaded)QueueRoutingUpdate();};afterFilter.SelectionChanged+=(_,_)=>{if(!loading&&IsLoaded)QueueRoutingUpdate();};
        AddStyles();flow.Foreground=Ink;explanation.Foreground=AppTheme.Muted;
        var shell = new DockPanel { Margin = new Thickness(16) };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 20) };
        var appIcon = new Image { Source = Icon, Width = 42, Height = 42, Margin = new Thickness(0, 0, 12, 0) };
        header.Children.Add(appIcon);
        var logo = new StackPanel(); logo.Children.Add(new TextBlock { Text = "Wayline", FontSize = 27, FontWeight = FontWeights.Bold, Foreground = Accent });
        logo.Children.Add(new TextBlock { Text = "VPN · Version " + version, Foreground = AppTheme.Muted, Margin = new Thickness(0, 4, 0, 0) });
        header.Children.Add(logo); status.HorizontalAlignment = HorizontalAlignment.Right; status.VerticalAlignment = VerticalAlignment.Center; header.Children.Add(status);
        DockPanel.SetDock(header, Dock.Top); shell.Children.Add(header);
        InitializeActivityTools();
        sidebar.Children.Add(Heading("Connections")); sidebar.Children.Add(profiles);
        sidebar.Children.Add(Action("＋ New profile", NewProfile));
        sidebar.Children.Add(Action("Duplicate combination",()=>Try(DuplicateCombination)));
        sidebar.Children.Add(Action("Rename profile", () => Try(RenameProfile)));
        sidebar.Children.Add(Action("Save profile", () => Try(SaveCurrent)));
        themeButton=Action(AppTheme.Dark ? "☀ Light mode" : "☾ Dark mode",()=>Try(ToggleThemeLive));sidebar.Children.Add(themeButton);
        sidebar.Children.Add(Action("Delete profile", DeleteProfile));
        sidebar.Children.Add(new Separator { Margin = new Thickness(0, 16, 0, 16) });
        sidebar.Children.Add(Action("Import profile…", Import)); sidebar.Children.Add(Action("Export profile…", Export));
        sidebar.Children.Add(SidebarInfo("Privacy & sharing",new TextBlock{Text="Profiles and traffic samples stay on this device. Exports omit saved passwords. Review server addresses and share links before sharing.",TextWrapping=TextWrapping.Wrap,Foreground=AppTheme.Muted,FontSize=12}));
        sidebar.Children.Add(new Separator { Margin = new Thickness(0, 20, 0, 16) });
        sidebar.Children.Add(SidebarInfo("Selected connection",capabilitySummary));
        sidebar.Margin = new Thickness(0, 0, 12, 0);
        var sidebarScroll = new ScrollViewer { Content = sidebar, Width = 195, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        DockPanel.SetDock(sidebarScroll, Dock.Left); shell.Children.Add(sidebarScroll);
        var tabs=navigation;tabs.Background=AppTheme.Background;tabs.Foreground=Ink;tabs.BorderThickness=new Thickness(0);
        void Page(string title, FrameworkElement content) { tabs.Items.Add(new TabItem { Header = title, Foreground=Ink,Background=AppTheme.Panel,Padding = new Thickness(16, 10, 16, 10), Content = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(16) } }); }
        editor.Children.Add(Heading("Connection"));editor.Children.Add(mainVpn);mainVpn.Checked+=(_,_)=>UpdateFlow();mainVpn.Unchecked+=(_,_)=>UpdateFlow();
        editor.Children.Add(Row(Field("Profile name", name), Field("Traffic mode", mode)));
        editor.Children.Add(Row(Field("Gateway", gateway), Field("Port", port)));
        editor.Children.Add(Row(Field("Username", user), Field("Password", password)));
        editor.Children.Add(remember);editor.Children.Add(reconnect);editor.Children.Add(vpnProxy);
        editor.Children.Add(Field("Apps using all After hops",afterFilter));editor.Children.Add(afterSummary);editor.Children.Add(RoutingButton("Choose After-chain apps",()=>{if(current==null)return;var picker=new AppPickerDialog(current.AfterFilterApps){Owner=this};if(picker.ShowDialog()==true){current.AfterFilterApps=picker.Paths;afterSummary.Text=$"{picker.Paths.Count} apps selected";Store.Save(data!);QueueRoutingUpdate();}}));editor.Children.Add(new TextBlock{Text="Apps skipping After hops still use the main VPN. Individual hop rules also apply. Proxy requests use the full chain.",TextWrapping=TextWrapping.Wrap,Foreground=AppTheme.Muted});
        editor.Children.Add(Field("Apps using the VPN",appFilter));editor.Children.Add(appFilterSummary);editor.Children.Add(RoutingButton("Choose apps",()=>Try(ChooseApps)));editor.Children.Add(new TextBlock {Text="VPN mode only. Enabled domain policies take priority over app rules. Choose executables that make network connections, including any helper processes.",TextWrapping=TextWrapping.Wrap,FontSize=12,Foreground=AppTheme.Muted});
        var domainsBar=new WrapPanel();domainsBar.Children.Add(RoutingButton("Connection domains…",()=>EditDomains("connection")));domainsBar.Children.Add(RoutingButton("After-chain domains…",()=>EditDomains("after")));editor.Children.Add(domainsBar);editor.Children.Add(domainSummary);
        var advanced = new Expander { Header = "Advanced options", Margin = new Thickness(0, 20, 0, 12) };
        var options = new StackPanel();options.Children.Add(Row(Field("Realm", realm), Field("Local proxy port", listen)));
        options.Children.Add(Field("Trusted certificate SHA-256", cert));options.Children.Add(Action("Manage trusted fingerprints", ManageCertificates));options.Children.Add(Field("DNS override · IPv4 addresses", dns));advanced.Content=options;editor.Children.Add(advanced);Page("Connection",editor);
        chainEditor.Children.Add(Heading("Traffic chain"));chainEditor.Children.Add(new TextBlock { Text="Enabled hops run from top to bottom. Add saved configurations from the Xrays page.",TextWrapping=TextWrapping.Wrap,Foreground=AppTheme.Muted });
        chainEditor.Children.Add(ChainPanel("Before VPN · entry",before,true));var mainHop=new CheckBox {Tag="main-hop",Content="Main VPN hop · Fortinet SSL-VPN",Margin=new Thickness(0,16,0,12)};mainHop.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,new System.Windows.Data.Binding("IsChecked"){Source=mainVpn,Mode=System.Windows.Data.BindingMode.TwoWay});chainEditor.Children.Add(mainHop);chainEditor.Children.Add(ChainPanel("After VPN · exit",after,false));
        chainEditor.Children.Add(new Border { Background=AppTheme.Highlight,CornerRadius=new CornerRadius(12),Padding=new Thickness(14),Child=flow,Margin=new Thickness(0,16,0,0) });chainEditor.Children.Add(explanation);Page("Chain",chainEditor);
        xrayEditor.Children.Add(Heading("Your Xrays"));xrayEditor.Children.Add(new TextBlock { Text="Named configurations, their settings, and exactly where they are used.",Foreground=AppTheme.Muted });
        var imports=new WrapPanel { Margin=new Thickness(0,12,0,12) };imports.Children.Add(Action("Import JSON file",ConfigureXray));imports.Children.Add(Action("Paste from clipboard",()=>Try(()=>ConfigureXrayText(Clipboard.ContainsText()?Clipboard.GetText():""))));imports.Children.Add(Action("Share link",()=>Try(()=>ConfigureXrayText(""))));imports.Children.Add(Action("Subscription…",()=>_ = ImportLibraryDialog()));imports.Children.Add(Action("Refresh subscriptions",()=>_ = RefreshSubscriptions()));imports.Children.Add(Action("Manage subscriptions",ShowSubscriptions));xrayEditor.Children.Add(imports);xrayEditor.Children.Add(directDownload);xrayEditor.Children.Add(subscriptionTabs);subscriptionTabs.SelectionChanged+=(_,e)=>{if(!syncingSubscriptions && e.Source==subscriptionTabs){selectedSubscription=((TabItem)subscriptionTabs.SelectedItem).Tag?.ToString()??"*";xrayPage=0;RenderXrays();}};xrayEditor.Children.Add(xrayLabel);xrayEditor.Children.Add(xrayLibrary);Page("Xrays",xrayEditor);
        var activity=new DockPanel();var logActions=new WrapPanel();logActions.Children.Add(Action("Copy logs",()=>Clipboard.SetText(logs.Text)));logActions.Children.Add(Action("Clear logs",()=>logs.Clear()));logActions.Children.Add(Action("Copy fingerprint",()=>{if(lastFingerprint!=null)Clipboard.SetText(lastFingerprint);}));DockPanel.SetDock(logActions,Dock.Top);activity.Children.Add(logActions);logs.MinHeight=300;activity.Children.Add(logs);Page("Logs",activity);
        var controls=new StackPanel { Orientation=Orientation.Horizontal,Margin=new Thickness(0,14,0,0) };connect.Background=Accent;connect.Foreground=AppTheme.Background;connect.FontWeight=FontWeights.SemiBold;connect.Click+=async(_,_)=>await Connect();disconnect.Click+=async(_,_)=>await Stop();controls.Children.Add(connect);controls.Children.Add(disconnect);controls.Children.Add(Action("Active connections", ShowActiveSessions));controls.Children.Add(Action("Settings…", ShowSettings));DockPanel.SetDock(controls,Dock.Bottom);shell.Children.Add(controls);shell.Children.Add(tabs);Content=shell;
        StartupTrace.Mark("controls constructed");
        data = Store.Load(); if (data.Count == 0) data.Add(new Profile());
        StartupTrace.Mark("profiles loaded");
        lastProfileAvailable = this.preferences.LastProfileId.Length == 0 || data.Any(p => p.Id == this.preferences.LastProfileId);
        profiles.MouseDoubleClick+=(_,_)=>_ = ConnectFromTray(profiles.SelectedItem is Profile selected?selected.Id:null);
        profiles.ItemsSource = data; profiles.SelectionChanged += (_, _) => { if (profiles.SelectedItem is Profile p) LoadProfile(p); };
        profiles.SelectedItem = data.FirstOrDefault(p => p.Id == this.preferences.LastProfileId) ?? data[0];
        selectingInitialProfile = false;
        StartupTrace.Mark("profile selected");
        mode.SelectionChanged += (_, _) => UpdateFlow(); gateway.TextChanged += (_, _) => UpdateFlow(); listen.TextChanged += (_, _) => UpdateFlow();
        if (!previewMode)
        {
            try { tray = new TrayIcon(RestoreFromTray, () => _ = ConnectFromTray(), () => _ = Stop(), ShowSettings, () => _ = ExitAsync(), () => engine != null || startupCancellation != null, MinimizeWithoutTray, () => TrayProfileOrder.Build(data, this.preferences, current?.Id).Select(p=>p with {Selected=sessions.ContainsKey(p.Id),Name=p.Name+(sessions.TryGetValue(p.Id,out var s)?$" | {s.Profile.Mode} | {s.Status} | {s.PublicPort}":"")}).ToList(), id => _ = ConnectFromTray(id),stopProfile:id=>DisconnectProfileFromTray(id)); }
            catch (Exception e) { Log("Notification area unavailable: " + e.Message); }
        }
        StartupTrace.Mark("tray ready");
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && this.preferences.MinimizeToTray && !exitRequested && !taskbarFallback) HideToTray();
            else if (WindowState != WindowState.Minimized) visibleState = WindowState;
        };
        Closing += (_, e) =>
        {
            if (forceClose || previewMode) return;
            e.Cancel = true;
            if (!exitRequested && this.preferences.CloseToTray && tray != null) HideToTray();
            else Dispatcher.BeginInvoke(new System.Action(async () => await ExitAsync()));
        };
        Closed += (_, _) => { tray?.Dispose(); tray = null; Application.Current.Shutdown(); };

    }

    public void SelectPage(string title){foreach(TabItem page in navigation.Items)if((string)page.Header==title)navigation.SelectedItem=page;}
    public void PreviewConnected(){connect.IsEnabled=false;disconnect.IsEnabled=true;SetSessionLock(true);SetStatus("CONNECTED · PREVIEW");}
    void AddStyles()
    {
        var text = new Style(typeof(TextBox), (Style)Application.Current.Resources[typeof(TextBox)]); text.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(9, 7, 9, 7))); text.Setters.Add(new Setter(Control.BorderBrushProperty, AppTheme.Border)); text.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(1))); Resources.Add(typeof(TextBox), text);
        var pb = new Style(typeof(PasswordBox), (Style)Application.Current.Resources[typeof(PasswordBox)]); pb.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(9, 7, 9, 7))); Resources.Add(typeof(PasswordBox), pb);
        var button = new Style(typeof(Button), (Style)Application.Current.Resources[typeof(Button)]); button.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(13, 8, 13, 8))); button.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(0, 4, 8, 4))); button.Setters.Add(new Setter(Control.BackgroundProperty, AppTheme.Panel)); button.Setters.Add(new Setter(Control.BorderBrushProperty, AppTheme.Border)); Resources.Add(typeof(Button), button);
        var combo = new Style(typeof(ComboBox), (Style)Application.Current.Resources[typeof(ComboBox)]); combo.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8))); combo.Setters.Add(new Setter(FrameworkElement.MinHeightProperty, 35.0)); Resources.Add(typeof(ComboBox), combo);
    }
    static TextBlock Heading(string text) => new() { Text = text, FontSize = 16, Foreground=AppTheme.Text,FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 12) };
    static FrameworkElement Field(string text, Control control)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 12, 12) }; p.Children.Add(new TextBlock { Text = text, FontSize = 12, Foreground = AppTheme.Muted, Margin = new Thickness(0, 0, 0, 5) }); p.Children.Add(control); return p;
    }
    static Grid Row(FrameworkElement a, FrameworkElement b)
    {
        var g = new Grid(); g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition()); g.Children.Add(a); Grid.SetColumn(b, 1); g.Children.Add(b); return g;
    }
    static Button Action(string title, System.Action action)
    {
        var b = new Button { Content = title, HorizontalContentAlignment = HorizontalAlignment.Left }; b.Click += (_, _) => action(); return b;
    }
    FrameworkElement ChainPanel(string title, ListBox list, bool isBefore)
    {
        var row = new FrameworkElementFactory(typeof(CheckBox));
        row.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new System.Windows.Data.Binding(nameof(Hop.Enabled)) { Mode = System.Windows.Data.BindingMode.TwoWay });
        row.SetBinding(ContentControl.ContentProperty, new System.Windows.Data.Binding());
        // Click represents user intent. Checked also fires when WPF realizes/rebinds a row.
        row.AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent,new RoutedEventHandler((sender,args)=>{
            if(loading||sender is not CheckBox box||box.DataContext is not Hop hop)return;
            list.SelectedItem=hop;UpdateFlow();RenderXrays();Try(QueueRoutingUpdate);
        }));
        list.ItemTemplate = new DataTemplate { VisualTree = row };
        var p = new StackPanel { Margin = new Thickness(0, 12, 12, 0) }; p.Children.Add(new TextBlock { Text = title, Foreground=AppTheme.Text,FontWeight = FontWeights.SemiBold }); list.Height = 88; list.Margin = new Thickness(0, 8, 0, 0); p.Children.Add(list);
        var bar = new WrapPanel();
        bar.Children.Add(Action("Add", () => EditHop(isBefore, null)));
        bar.Children.Add(Action("Edit", () => { if (list.SelectedItem is Hop h) EditHop(isBefore, h); }));
        if (!isBefore){bar.Children.Add(Action("Apps…", () => { if (list.SelectedItem is Hop hop) EditHopApps(hop); }));bar.Children.Add(Action("Domains…",()=>{if(list.SelectedItem is Hop hop)EditDomains("hop",hop);}));}
        bar.Children.Add(Action("Remove", () => { if (current == null || list.SelectedItem is not Hop h) return; (isBefore ? current.Before : current.After).Remove(h); Try(() => Vault.Remove(h.Id)); RefreshChains();QueueRoutingUpdate(); }));
        bar.Children.Add(Action("↑", () => { if (current == null || list.SelectedItem is not Hop h) return; var items = isBefore ? current.Before : current.After; int i = items.IndexOf(h); if (i > 0) { items.RemoveAt(i); items.Insert(i - 1, h); RefreshChains(); list.SelectedItem = h;QueueRoutingUpdate(); } }));
        p.Children.Add(bar); return p;
    }
    void EditHop(bool isBefore, Hop? h)
    {
        if (current == null) return;
        if (h?.Type == "xray")
        {
            var saved = current.Xrays.FirstOrDefault(x => x.Id == h.XrayId);
            if (saved != null) EditSavedXray(saved);
            return;
        }
        var dialog = new HopDialog(h ?? new Hop { Host = isBefore ? "127.0.0.1" : "" }) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            if (h == null) (isBefore ? current.Before : current.After).Add(dialog.Value);
            else { h.Type = dialog.Value.Type; h.Host = dialog.Value.Host; h.Port = dialog.Value.Port; h.Username = dialog.Value.Username; h.Password = dialog.Value.Password; }
            RefreshChains();QueueRoutingUpdate();
        }
    }
    void EditHopApps(Hop hop)
    {
        var dialog = new Window { Title="Apps using this hop", Width=520,Height=390,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=AppTheme.Background,Foreground=Ink };
        var panel=new StackPanel {Margin=new Thickness(22)};dialog.Content=panel;
        var policy=new ComboBox {ItemsSource=new[]{"All apps","Only selected apps","All except selected apps"},SelectedIndex=hop.AppFilterMode=="include"?1:hop.AppFilterMode=="exclude"?2:0};
        var selected=hop.AppFilterApps.ToList();var summary=new TextBlock {Text=$"{selected.Count} apps selected",Margin=new Thickness(0,12,0,8)};
        panel.Children.Add(Heading("Apps using this hop"));panel.Children.Add(policy);panel.Children.Add(summary);
        panel.Children.Add(Action("Choose apps",()=>{var picker=new AppPickerDialog(selected){Owner=dialog};if(picker.ShowDialog()==true){selected=picker.Paths;summary.Text=$"{selected.Count} apps selected";}}));
        panel.Children.Add(new TextBlock {Text="VPN mode only. Apps skipping this hop use the preceding chain and other matching hops. The main VPN is included only when enabled; domain decisions take priority over app rules.",TextWrapping=TextWrapping.Wrap,Foreground=AppTheme.Muted,Margin=new Thickness(0,10,0,12)});
        var buttons=new WrapPanel();buttons.Children.Add(Action("Save",()=>{hop.AppFilterMode=policy.SelectedIndex==1?"include":policy.SelectedIndex==2?"exclude":"all";hop.AppFilterApps=selected;Store.Save(data);RefreshChains();QueueRoutingUpdate();dialog.DialogResult=true;}));buttons.Children.Add(Action("Cancel",()=>dialog.Close()));panel.Children.Add(buttons);dialog.ShowDialog();
    }
    void RefreshChains()
    {
        if (current != null)
            foreach (var hop in current.Before.Concat(current.After).Where(h => h.Type == "xray"))
                hop.XrayName = current.Xrays.FirstOrDefault(x => x.Id == hop.XrayId)?.Name ?? "Missing configuration";
        before.ItemsSource = null; after.ItemsSource = null; before.ItemsSource = current?.Before; after.ItemsSource = current?.After; UpdateFlow();
        RenderXrays();
    }
    void UpdateFlow()
    {
        if (current == null) return;
        var parts = new List<string> { mode.SelectedIndex == 1 ? "System traffic" : $"Apps · 127.0.0.1:{listen.Text}" };
        // Tunnel entry hops establish the VPN transport; exit hops are application destinations inside that transport.
        parts.AddRange(current.Before.Where(x => x.Enabled).Select(x => x.Type == "xray" ? x.XrayName : $"{x.Host}:{x.Port}")); if(mainVpn.IsChecked==true)parts.Add("VPN");
        if (current.XrayExit != null) parts.Add("Xray");
        parts.AddRange(current.After.Where(x => x.Enabled).Select(x => x.Type == "xray" ? x.XrayName : $"{x.Host}:{x.Port}")); parts.Add("Destination"); flow.Text = string.Join("  →  ", parts);
        capabilitySummary.Text=$"{(mode.SelectedIndex==1?"Device VPN":"Local proxy")}\n{current.Before.Count(h=>h.Enabled)} Before · {current.After.Count(h=>h.Enabled)} After hops\n"+(mainVpn.IsChecked==true?"Fortinet SSL-VPN\nIPv4 tunnel · password login":"Main VPN disabled\nProxy / Xray chain only");
        xrayLabel.Text = $"{current.Xrays.Count} saved Xray configurations";
        explanation.Text = mode.SelectedIndex == 1 ? "Device VPN needs administrator access. Fortinet uses an IPv4 tunnel; direct bypass can use IPv6. TCP proxy hops may reject general UDP. Apply app/domain rules while connected to restart only this profile. Disconnect restores owned routes." : $"Proxy mode: set your app's SOCKS5 or HTTP proxy to 127.0.0.1:{listen.Text}. Use remote DNS (socks5h). Other apps keep their normal connection. After-VPN chains support TCP only.";
    }
    void ConfigureXray()
    {
        if (current == null) return;
        var dialog = new XrayExitDialog(null) { Owner = this };
        if (dialog.ShowDialog() == true) AddXray(dialog.Value!, dialog.SavedName,true);
    }
    void ConfigureXrayText(string initial)
    {
        if (current == null) return;
        var dialog = new XrayTextDialog(initial) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if(dialog.Value.TrimStart().StartsWith("https://",StringComparison.OrdinalIgnoreCase) || dialog.Value.Contains("\n") && !dialog.Value.TrimStart().StartsWith("{")){_ = ImportLibrary(current,dialog.Value);return;}
        var enginePath = Path.Combine(AppContext.BaseDirectory, "engine", "wayline-engine.exe");
        var info = new ProcessStartInfo(enginePath, "--import-xray") { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8, StandardInputEncoding=new UTF8Encoding(false), UseShellExecute = false, CreateNoWindow = true };
        using var child = Process.Start(info) ?? throw new InvalidOperationException("Could not start the Xray importer.");
        var output = child.StandardOutput.ReadToEndAsync();
        var errors = child.StandardError.ReadToEndAsync();
        child.StandardInput.Write(dialog.Value);
        child.StandardInput.Close();
        if (!child.WaitForExit(10000)) { child.Kill(); throw new InvalidOperationException("Xray import timed out."); }
        if (child.ExitCode != 0) throw new InvalidOperationException(errors.GetAwaiter().GetResult());
        Directory.CreateDirectory(Store.DirectoryPath);
        var configPath = Path.Combine(Store.DirectoryPath, "xray-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(configPath, output.GetAwaiter().GetResult());
        var picker = new XrayExitDialog(new XrayExit(current.Xrays.LastOrDefault()?.Exit.Executable ?? "", configPath, "")) { Owner = this };
        try{if (picker.ShowDialog() == true) AddXray(picker.Value!, picker.SavedName, true);}finally{File.Delete(configPath);}
    }
    void AddXray(XrayExit value, string name, bool owned = false)
    {
        if (current == null) return;
        var saved = new SavedXray { Name = name, Exit = value, OwnedFile = owned };
        current.Xrays.Add(saved);
        if(engine==null)current.After.Add(new Hop { Type = "xray", XrayId = saved.Id });
        Store.Save(data);
        RefreshChains();
    }
    void DisableXrays()
    {
        if (current == null) return;
        foreach (var hop in current.Before.Concat(current.After).Where(h => h.Type == "xray")) hop.Enabled = false;
        Try(() => Store.Save(data));
        RefreshChains();
    }
    void EditSavedXray(SavedXray saved)
    {
        var dialog = new XrayExitDialog(saved.Exit, saved.Name) { Owner = this };
        if (dialog.ShowDialog() == true)
        {
            saved.OwnedFile = true;
            saved.Exit = dialog.Value!;
            saved.Name = dialog.SavedName;
            Store.Save(data);
            RefreshChains();
            QueueRoutingUpdate();
        }
    }
    internal int LibraryRenderCount;
    void RenderXrays()
    {
        LibraryRenderCount++;
        xrayLibrary.Children.Clear();
        if (current == null) return;
        SyncSubscriptionTabs();
        var filtered=current.Xrays.Where(x=>selectedSubscription=="*" || x.SubscriptionId==selectedSubscription).ToList();
        xrayPage=Math.Clamp(xrayPage,0,Math.Max(0,(filtered.Count-1)/32));
        var paging=new WrapPanel();paging.Children.Add(Action("‹ Previous",()=>{xrayPage=Math.Max(0,xrayPage-1);RenderXrays();}));paging.Children.Add(new TextBlock{Text=$"Page {xrayPage+1} / {Math.Max(1,(filtered.Count+31)/32)} · {filtered.Count} nodes",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(10)});paging.Children.Add(Action("Next ›",()=>{if((xrayPage+1)*32<filtered.Count)xrayPage++;RenderXrays();}));xrayLibrary.Children.Add(paging);
        foreach (var saved in filtered.Skip(xrayPage*32).Take(32))
        {
            var panel = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var toggle = new CheckBox { FontSize=18,FontWeight=FontWeights.SemiBold,Content = saved.Name, IsChecked = current.Before.Concat(current.After).Any(h => h.XrayId == saved.Id && h.Enabled) };
            toggle.Click += (_, _) => Try(() =>
            {
                var references = current.Before.Concat(current.After).Where(h => h.XrayId == saved.Id).ToList();
                if (references.Count == 0 && toggle.IsChecked == true) current.After.Add(new Hop { Type = "xray", XrayId = saved.Id });
                foreach (var hop in references) hop.Enabled = toggle.IsChecked == true;
                Store.Save(data);
                RefreshChains();
            });
            panel.Children.Add(toggle);
            var positions=current.Before.Select((h,i)=>(h,i,side:"Entry")).Concat(current.After.Select((h,i)=>(h,i,side:"Exit"))).Where(x=>x.h.XrayId==saved.Id).Select(x=>$"{x.side} #{x.i+1} · {(x.h.Enabled?"On":"Off")}");
            panel.Children.Add(new TextBlock {Text=string.Join("   ",positions.DefaultIfEmpty("Saved · not in chain")),Foreground=AppTheme.Muted,Margin=new Thickness(22,6,0,8)});
            var actions = new WrapPanel();
            actions.Children.Add(Action("Settings", () => EditSavedXray(saved)));
            actions.Children.Add(Action("Before hop", () => { current.Before.Add(new Hop { Type = "xray", XrayId = saved.Id }); Try(() => Store.Save(data)); RefreshChains(); }));
            actions.Children.Add(Action("After hop", () => { current.After.Add(new Hop { Type = "xray", XrayId = saved.Id }); Try(() => Store.Save(data)); RefreshChains(); }));
            actions.Children.Add(Action("Delete", () => Try(() =>
            {
                if (MessageBox.Show("Delete this saved Xray configuration and its chain references?", "Wayline", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
                current.Before.RemoveAll(h => h.XrayId == saved.Id);
                current.After.RemoveAll(h => h.XrayId == saved.Id);
                current.Xrays.Remove(saved);
                Store.Save(data);
                if (saved.OwnedFile && Path.GetDirectoryName(Path.GetFullPath(saved.Exit.ConfigFile)) == Store.DirectoryPath && !current.Xrays.Any(x => x.Exit.ConfigFile == saved.Exit.ConfigFile))
                    File.Delete(saved.Exit.ConfigFile);
                RefreshChains();
            })));
            panel.Children.Add(actions);
            xrayLibrary.Children.Add(new Border {Child=panel,Background=AppTheme.Panel,BorderBrush=AppTheme.Border,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14),Padding=new Thickness(16),Margin=new Thickness(0,8,0,4)});
        }
        SetLibraryLock(engine!=null);
    }
    void LoadProfile(Profile p)
    {
        if (!selectingInitialProfile) startupCancellation?.Cancel();
        engine=sessions.TryGetValue(p.Id,out var selectedSession)?selectedSession.Process:null;
        unavailableCredentials.Clear();
        loading = true; current = p; mainVpn.IsChecked=p.MainVpnEnabled; name.Text = p.Name; gateway.Text = p.Gateway; port.Text = p.Port.ToString(); user.Text = p.Username; realm.Text = p.Realm; cert.Text = p.CertificateSha256; listen.Text = p.ListenPort.ToString(); dns.Text = string.Join(", ", p.Dns); remember.IsChecked = p.RememberPassword; password.Password = p.RememberPassword ? ReadSavedCredential(p.Id) : "";
        foreach (var h in p.Before.Concat(p.After)) h.Password = h.RememberPassword ? ReadSavedCredential(h.Id) : "";
        RefreshDomainSummary();reconnect.IsChecked = p.AutoReconnect;appFilter.SelectedIndex=p.AppFilterMode=="include"?1:p.AppFilterMode=="exclude"?2:0;appFilterSummary.Text=$"{p.AppFilterApps.Count} apps selected";
        vpnProxy.IsChecked=p.VpnProxyEnabled;afterFilter.SelectedIndex=p.AfterFilterMode=="include"?1:p.AfterFilterMode=="exclude"?2:0;afterSummary.Text=$"{p.AfterFilterApps.Count} apps selected";
        mode.SelectedIndex = p.Mode == "vpn" ? 1 : 0; RefreshChains(); loading = false;SetSessionLock(engine!=null);if(selectedSession!=null)SetStatus($"{selectedSession.Status} · proxy {selectedSession.PublicPort}");else SetStatus("DISCONNECTED");
        if (!selectingInitialProfile) lastProfileAvailable = true;
        if (!previewMode && lastProfileAvailable) { preferences.LastProfileId = p.Id; preferences.Save(); }
    }
    void SaveCurrent() => SaveProfile(true);
    void SaveProfile(bool persistCredentials)
    {
        if (loading || current == null) return;
        if (string.IsNullOrWhiteSpace(name.Text)) throw new InvalidOperationException("Enter a profile name.");
        if (!int.TryParse(port.Text, out int vpnPort) || vpnPort < 1 || vpnPort > 65535 || !int.TryParse(listen.Text, out int proxyPort) || proxyPort < 1 || proxyPort > 65535) throw new InvalidOperationException("Ports must be between 1 and 65535.");
        if(current.Gateway!=gateway.Text.Trim()||current.Port!=vpnPort)current.TrustedCertificates.Clear();
        bool previouslyRemembered = current.RememberPassword;
        current.VpnProxyEnabled=vpnProxy.IsChecked==true;current.AfterFilterMode=afterFilter.SelectedIndex==1?"include":afterFilter.SelectedIndex==2?"exclude":"all";
        current.MainVpnEnabled=mainVpn.IsChecked==true;current.AutoReconnect = reconnect.IsChecked == true;current.AppFilterMode=appFilter.SelectedIndex==1?"include":appFilter.SelectedIndex==2?"exclude":"all";
        current.Name = name.Text.Trim(); current.Gateway = gateway.Text.Trim(); current.Port = vpnPort; current.Username = user.Text.Trim(); current.Realm = realm.Text.Trim(); current.CertificateSha256 = cert.Text.Trim(); current.Mode = mode.SelectedIndex == 1 ? "vpn" : "proxy"; current.ListenPort = proxyPort; current.Dns = dns.Text.Split(new[] { ',', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries).ToList(); current.RememberPassword = remember.IsChecked == true;
        if (persistCredentials) PersistCredentials(previouslyRemembered);
        Store.Save(data); profiles.Items.Refresh();
        preferences.LastProfileId = current.Id; preferences.Save(); lastProfileAvailable = true;
    }
    void PersistCredentials(bool previouslyRemembered)
    {
        if (current == null) return;
        if (current.RememberPassword)
        {
            if (password.Password.Length > 0 || !unavailableCredentials.Contains(current.Id)) Vault.Set(current.Id, password.Password);
        }
        else if (previouslyRemembered) Vault.Remove(current.Id);
        foreach (var hop in current.Before.Concat(current.After))
        {
            if (hop.Password.Length > 0) { Vault.Set(hop.Id, hop.Password); hop.RememberPassword = true; }
            else if (hop.RememberPassword && !unavailableCredentials.Contains(hop.Id)) { Vault.Remove(hop.Id); hop.RememberPassword = false; }
        }
    }
    string ReadSavedCredential(string id)
    {
        try { return Vault.Get(id); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or System.IO.IOException or System.Security.Cryptography.CryptographicException or UnauthorizedAccessException)
        {
            if (Vault.SessionUnavailable(e)) unavailableCredentials.Add(id);
            Log("Windows secure storage is not available for a saved password. Existing saved credentials have been kept. " + e.Message); return "";
        }
    }
    async Task<bool> RefreshStartupCredentials(string profileId)
    {
        if (exitRequested || current?.Id != profileId) return false;
        var ids = unavailableCredentials.Where(id=>id!=current.Id || current.MainVpnEnabled).ToArray();
        var results = await Task.Run(() => ids.Select(id => {
            try { return (id, value: Vault.Get(id), retry: false); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or System.IO.IOException or System.Security.Cryptography.CryptographicException or UnauthorizedAccessException)
            { return (id, value: "", retry: Vault.SessionUnavailable(e)); }
        }).ToArray());
        if (exitRequested || current?.Id != profileId) return false;
        foreach (var result in results)
        {
            if (result.retry) continue;
            unavailableCredentials.Remove(result.id);
            if (result.id == current.Id && password.Password.Length == 0) password.Password = result.value;
            foreach (var hop in current.Before.Concat(current.After).Where(h => h.Id == result.id && h.Password.Length == 0)) hop.Password = result.value;
        }
        // Typing a password manually need not wait for a store that is unavailable.
        return unavailableCredentials.All(id => id == current.Id ? !current.MainVpnEnabled || password.Password.Length > 0 :
            current.Before.Concat(current.After).Where(h => h.Id == id && h.Enabled).All(h => h.Password.Length > 0));
    }
    void NewProfile() { if(current!=null)Try(SaveCurrent);var p = new Profile(); data.Add(p);Store.Save(data); profiles.Items.Refresh(); profiles.SelectedItem = p; }
    void ChooseApps(){if(current==null)return;var picker=new AppPickerDialog(current.AppFilterApps){Owner=this};if(picker.ShowDialog()==true){current.AppFilterApps=picker.Paths;Store.Save(data);appFilterSummary.Text=$"{picker.Paths.Count} apps selected";QueueRoutingUpdate();}}
    void RenameProfile()
    {
        if(current==null)return;var dialog=new TextPrompt("Rename VPN profile",name.Text){Owner=this};if(dialog.ShowDialog()!=true)return;current.Name=dialog.Value;name.Text=dialog.Value;Store.Save(data);profiles.Items.Refresh();
    }
    void ManageCertificates()
    {
        if(current==null)return;var dialog=new Window {Title="Trusted fingerprints",Width=620,Height=340,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner};var panel=new StackPanel {Margin=new Thickness(20)};var list=new ListBox {ItemsSource=current.TrustedCertificates,Height=180};panel.Children.Add(new TextBlock {Text="Remembered only for this VPN profile",Margin=new Thickness(0,0,0,12)});panel.Children.Add(list);panel.Children.Add(Action("Remove selected",()=>{if(list.SelectedItem is string value){current.TrustedCertificates.Remove(value);Store.Save(data);list.Items.Refresh();}}));dialog.Content=panel;dialog.ShowDialog();
    }
    void DeleteProfile()
    {
        if (current == null || MessageBox.Show($"Delete {current.Name} and its saved credentials?", "Wayline", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        Try(() => { if (current.RememberPassword) Vault.Remove(current.Id); foreach (var h in current.Before.Concat(current.After)) if (h.RememberPassword) Vault.Remove(h.Id); data.Remove(current); if (data.Count == 0) data.Add(new Profile()); Store.Save(data); profiles.Items.Refresh(); profiles.SelectedIndex = 0; });
    }
    void Import()
    {
        var dialog = new OpenFileDialog { Filter = "Wayline profile (*.json)|*.json" };
        if (dialog.ShowDialog() != true) return;
        Try(() => { var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(dialog.FileName), Store.Options) ?? throw new InvalidOperationException("Empty profile."); p.Id = Guid.NewGuid().ToString("N"); p.Subscriptions.Clear(); p.RememberPassword = false;p.AppFilterMode="all";p.AppFilterApps.Clear(); p.XrayExit = null; p.Xrays.Clear(); p.Before.RemoveAll(h => h.Type == "xray"); p.After.RemoveAll(h => h.Type == "xray"); foreach (var h in p.Before.Concat(p.After)) { h.Id = Guid.NewGuid().ToString("N"); h.RememberPassword = false; h.AppFilterMode="all";h.AppFilterApps.Clear(); } data.Add(p); Store.Save(data); profiles.Items.Refresh(); profiles.SelectedItem = p; });
    }
    void Export()
    {
        Try(() => { SaveCurrent(); if (current == null) return; var dialog = new SaveFileDialog { Filter = "Wayline profile (*.json)|*.json", FileName = "connection.json" }; if (dialog.ShowDialog() != true) return; var copy = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(current, Store.Options), Store.Options)!; copy.Subscriptions.Clear();copy.RememberPassword = false;copy.AppFilterMode="all";copy.AppFilterApps.Clear();copy.AfterFilterMode="all";copy.AfterFilterApps.Clear(); copy.XrayExit = null; copy.Xrays.Clear(); copy.Before.RemoveAll(h => h.Type == "xray"); copy.After.RemoveAll(h => h.Type == "xray"); foreach(var h in copy.Before.Concat(copy.After)){h.AppFilterMode="all";h.AppFilterApps.Clear();} if (MessageBox.Show("Remove usernames from the exported profile?", "Export profile", MessageBoxButton.YesNo) == MessageBoxResult.Yes) { copy.Username = ""; foreach (var h in copy.Before.Concat(copy.After)) h.Username = ""; } File.WriteAllText(dialog.FileName, JsonSerializer.Serialize(copy, Store.Options)); });
    }
    static void Try(System.Action action) { try { action(); } catch (Exception e) { MessageBox.Show(e.Message, "Wayline", MessageBoxButton.OK, MessageBoxImage.Error); } }
    void Log(string text)
    {
        foreach (var secret in new[] { password.Password }.Concat(current?.Before.Concat(current.After).Select(h => h.Password) ?? [])) if (!string.IsNullOrEmpty(secret)) text = text.Replace(secret, "[redacted]", StringComparison.Ordinal);
        logs.AppendText($"{DateTime.Now:HH:mm:ss}  {text}\n"); if (logs.Text.Length > 100000) logs.Text = logs.Text[^70000..]; logs.ScrollToEnd();
    }
    void DisconnectProfileFromTray(string id){if(queuedRouting?.Id==id){routingDebounce.Stop();queuedRouting=null;}connectionIntent.Stop(id);if(current?.Id==id){startupCancellation?.Cancel();onceFingerprint=null;}if(sessions.TryGetValue(id,out var session)){session.CertificateRetry=false;_ = StopSession(session);}else if(current?.Id==id)SetStatus("DISCONNECTED");}
    internal async Task ConnectFromTray(string? profileId = null)
    {
        if (switchingProfile || exitRequested) return;
        startupCancellation?.Cancel();startupCancellation=null;
        if(engine!=null && (profileId==null || profileId==current?.Id))return;
        switchingProfile=true;
        try
        {
            if(profileId!=null && sessions.TryGetValue(profileId,out var running)){await StopSession(running);return;}
            if (profileId != null && current?.Id != profileId)
            {
                var target = data.FirstOrDefault(p => p.Id == profileId) ?? throw new InvalidOperationException("This profile no longer exists.");
                SaveProfile(false); profiles.SelectedItem = target;
            }
            if (current == null || current.MainVpnEnabled && (string.IsNullOrWhiteSpace(gateway.Text) || string.IsNullOrWhiteSpace(user.Text) || password.Password.Length == 0))
            {
                Log("Open the profile to enter its gateway, username and password before connecting.");
                RestoreFromTray(); SelectPage("Connection");
                if (password.Password.Length == 0) password.Focus();
                return;
            }
            _ = Connect(background: true);
        }
        catch (Exception e) { Log(e.Message); tray?.Notify(e.Message); }
        finally{switchingProfile=false;}
    }
    Task? activeConnection;
    bool switchingProfile;
    bool vpnSwitchBusy;
    internal Func<string,string,bool>? VpnSwitchPrompt;
    Task Connect(bool automatic=false,bool background=false)=>activeConnection=ConnectCore(automatic,background);
    async Task ConnectCore(bool automatic = false, bool background = false)
    {
        if (engine != null || exitRequested || libraryImporting || vpnSwitchBusy) return;
        if (!automatic) startupCancellation?.Cancel();
        RunningSession? launched=null;
        try
        {
            bool wasRemembered = current?.RememberPassword == true;
            SaveProfile(false); var p = current!;if(p.MainVpnEnabled && (string.IsNullOrWhiteSpace(p.Gateway)||string.IsNullOrWhiteSpace(p.Username)))throw new InvalidOperationException("Enter a gateway and username.");
            if (SessionLauncher == null && p.Mode == "vpn" && !new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator))
            {
                if (automatic) throw new InvalidOperationException("VPN auto-connect needs administrator access. Enable administrator startup in Settings, or reopen Wayline as administrator.");
                if (!background) RestoreFromTray();
                if (MessageBox.Show("VPN mode needs administrator access. Reopen Wayline as administrator? Unsaved passwords must be entered again.", "VPN mode", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                {
                    var start = new ProcessStartInfo(WindowsStartup.Executable) { UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory };
                    start.ArgumentList.Add("--handoff"); start.ArgumentList.Add("--connect");
                    if (background) start.ArgumentList.Add("--minimized");
                    Process.Start(start); await ExitAsync();
                }
                return;
            }
            if (p.MainVpnEnabled && password.Password.Length == 0) throw new InvalidOperationException("Enter your VPN password first.");
            if(p.Mode=="vpn" && sessions.Values.FirstOrDefault(s=>s.Profile.Mode=="vpn") is {} previousVpn){
                if(preferences.VpnConflict is not ("switch" or "ask"))throw new InvalidOperationException("Another profile is already using VPN mode. Change VPN switching in Settings to switch automatically or ask.");
                if(preferences.VpnConflict=="ask"&&!(VpnSwitchPrompt?.Invoke(previousVpn.Profile.Name,p.Name)??(MessageBox.Show($"Disconnect {previousVpn.Profile.Name} and connect to {p.Name}?","Switch VPN connection",MessageBoxButton.YesNo,MessageBoxImage.Question)==MessageBoxResult.Yes)))return;
                long switchRequest=connectionIntent.Begin(p.Id);if(vpnSwitchBusy)return;vpnSwitchBusy=true;try{await StopSession(previousVpn);while(sessions.ContainsKey(previousVpn.Profile.Id)){await Task.Delay(25);if(exitRequested)return;}}finally{vpnSwitchBusy=false;}
                if(!connectionIntent.Allowed(p.Id,switchRequest)||exitRequested||current?.Id!=p.Id||sessions.Values.Any(s=>s.Profile.Mode=="vpn"))return;
            }
            StartupConnection.PersistForConnection(automatic, () => { PersistCredentials(wasRemembered); Store.Save(data); },
                e => Log("Connecting with the entered password. Windows could not remember it in this session; existing saved credentials were kept. " + e.Message));
            var path = Path.Combine(AppContext.BaseDirectory, "engine", "wayline-engine.exe"); if (SessionLauncher == null && !File.Exists(path)) throw new FileNotFoundException("The VPN engine is missing. Keep the engine folder beside Wayline.exe.");
            var psi = new ProcessStartInfo(path, "--session") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding=Encoding.UTF8, StandardErrorEncoding=Encoding.UTF8, StandardInputEncoding=new UTF8Encoding(false), CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(path)! };
            preferences.RecordConnection(p.Id);
            engine = (SessionLauncher == null ? Process.Start(psi) : SessionLauncher(psi)) ?? throw new InvalidOperationException("Could not start the VPN engine."); var process = engine;
            launched=new RunningSession{CachedPassword=password.Password,ProxyPasswords=p.Before.Concat(p.After).GroupBy(h=>h.Id).ToDictionary(g=>g.Key,g=>g.First().Password),Profile=p,Process=process,Port=p.ListenPort,PublicPort=p.ListenPort,RequestToken=connectionIntent.Begin(p.Id)};sessions.Add(p.Id,launched);
            SetSessionLock(true); SetStatus("CONNECTING");
            var config = new { monitorTraffic=preferences.MonitorTraffic,domainPolicy=p.DomainPolicy,afterDomainPolicy=p.AfterDomainPolicy,directDns=p.DirectDns,domainLeaseFile=Path.Combine(Store.DirectoryPath,"domain-leases-v1.jsonl"),vpnProxyEnabled=p.VpnProxyEnabled,afterFilterMode=p.AfterFilterMode,afterFilterApps=p.AfterFilterApps,mainVpnEnabled=p.MainVpnEnabled, gateway = p.Gateway, port = p.Port, username = p.Username, password = password.Password, realm = p.Realm, certificateSha256 = onceFingerprint ?? p.CertificateSha256, trustedCertificates=p.TrustedCertificates,appFilterMode=p.AppFilterMode,appFilterApps=p.AppFilterApps, mode = p.Mode, listenPort = p.ListenPort, before = p.Before.Where(h => h.Enabled).Select(p.WireHop), after = p.After.Where(h => h.Enabled).Select(p.WireHop), dns = p.Dns, tunName = "Wayline", autoReconnect = p.AutoReconnect };
            onceFingerprint=null;await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(config)); await process.StandardInput.FlushAsync();
            var stdout = ReadOutput(process.StandardOutput, true,launched); var stderr = ReadOutput(process.StandardError, false,launched);
            await process.WaitForExitAsync(); await Task.WhenAll(stdout, stderr); Log($"Engine exited ({process.ExitCode}).");
        }
        catch (Exception e) { if(launched!=null&&!connectionIntent.Allowed(launched.Profile.Id,launched.RequestToken)){Log("Connection cancelled.");}else{Log(e.Message); if (automatic || background) tray?.Notify(e.Message); else { RestoreFromTray(); MessageBox.Show(this, e.Message, "Wayline", MessageBoxButton.OK, MessageBoxImage.Error); }} }
        finally { if(launched!=null){var process=launched.Process;if(!process.HasExited){try{process.Kill(true);}catch{}}sessions.Remove(launched.Profile.Id);if(engine==process)engine=null;process.Dispose();}SetSessionLock(engine!=null);if(engine==null)SetStatus($"DISCONNECTED · {sessions.Count} other sessions");if(launched is {CertificateRetry:true} completed && !exitRequested){_ = Dispatcher.BeginInvoke(new System.Action(()=>RetryCertificateConnection(completed)));} }
    }
    void RetryCertificateConnection(RunningSession session){
        if(exitRequested||!connectionIntent.Allowed(session.Profile.Id,session.RequestToken)||sessions.ContainsKey(session.Profile.Id))return;
        try{if(current?.Id!=session.Profile.Id){SaveProfile(false);profiles.SelectedItem=session.Profile;}onceFingerprint=session.CertificatePin;_ = Connect(background:true);}catch(Exception e){onceFingerprint=null;Log("Certificate retry cancelled: "+e.Message);}
    }
    async Task ReadOutput(StreamReader reader, bool json,RunningSession session)
    {
        while (await reader.ReadLineAsync() is { } line)
        {
            if (!json) { Log($"[{session.Profile.Name}] {line}"); continue; }
            try
            {
                using var doc = JsonDocument.Parse(line); var root = doc.RootElement;
                string type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
                string message = root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";
                if(type=="traffic"){if(connectionIntent.Allowed(session.Profile.Id,session.RequestToken)){session.Traffic=root.Clone();session.TrafficAt=DateTime.UtcNow;}continue;}
                if(type=="listener"){session.Port=root.GetProperty("listenPort").GetInt32();session.PublicPort=root.GetProperty("proxyPort").GetInt32();Log($"[{session.Profile.Name}] "+(session.PublicPort>0?$"SOCKS5 / HTTP · 127.0.0.1:{session.PublicPort}":"Local proxy disabled"));continue;}
                if(!connectionIntent.Allowed(session.Profile.Id,session.RequestToken) && (type is "status" or "stats" or "retry" or "certificate" or "readiness"))continue;
                if(type=="retry"||type=="status"&&message!="Connected")session.Traffic=null;
                if (type == "certificate")
                {
                    lastFingerprint = root.TryGetProperty("sha256", out var fp) ? fp.GetString() : null;
                    Log("Certificate rejected. Verify this SHA-256 with your IT team before saving it: " + lastFingerprint);
                    if(lastFingerprint is {Length:64}) {
                        profiles.SelectedItem=session.Profile;RestoreFromTray();
                        var decision=new CertificateDialog(lastFingerprint){Owner=this};
                        if(decision.ShowDialog()==true){if(decision.Remember){if(session.Profile.TrustedCertificates.Count>=31)throw new InvalidOperationException("Remove an old fingerprint first.");if(!session.Profile.TrustedCertificates.Contains(lastFingerprint))session.Profile.TrustedCertificates.Add(lastFingerprint);Store.Save(data);}else session.CertificatePin=lastFingerprint;session.CertificateRetry=true;}
                    }
                }
                else if(type=="readiness"){session.Readiness=root.GetProperty("state").GetString()??"unverified";session.Status=message=="Connected"?"Tunnel ready · checking route":message;if(type=="retry")session.Readiness="retrying";if(current?.Id==session.Profile.Id)SetStatus(session.Status.ToUpperInvariant());}
                else if (type == "stats") { long incoming = root.TryGetProperty("bytesIn", out var bi) ? bi.GetInt64() : 0; long outgoing = root.TryGetProperty("bytesOut", out var bo) ? bo.GetInt64() : 0;session.BytesIn=incoming;session.BytesOut=outgoing; if(current?.Id==session.Profile.Id)SetStatus($"{session.Status.ToUpperInvariant()}  ↓ {incoming / 1048576.0:F1} MB  ↑ {outgoing / 1048576.0:F1} MB"); }
                else { if (message.Length > 0) Log(message); if (type == "status" || type == "retry"){session.Status=message=="Connected"?"Tunnel ready · checking route":message;if(type=="retry")session.Readiness="retrying";if(current?.Id==session.Profile.Id)SetStatus(session.Status.ToUpperInvariant()+$" | proxy {session.PublicPort} | {sessions.Count} sessions");} }
            }
            catch (JsonException) { Log(line); }
        }
    }
    async Task Stop()
    {
        routingDebounce.Stop();queuedRouting=null;startupCancellation?.Cancel();onceFingerprint=null;if(current!=null)connectionIntent.Stop(current.Id);
        var process = engine; if (process == null) return; disconnect.IsEnabled = false; SetStatus("DISCONNECTING");
        await StopProcess(process);
    }
    public void RestoreFromTray()
    {
        taskbarFallback = false;
        ShowActivated = true;
        ShowInTaskbar = true; Show();
        WindowState = visibleState == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        Activate();
    }
    public void HideToTray()
    {
        if (tray == null) { MinimizeWithoutTray(); return; }
        Hide(); ShowInTaskbar = false;
        if (!hiddenNoticeShown) { hiddenNoticeShown = true; tray.Notify("Wayline is still running. Double-click its icon to restore it, or choose Exit Wayline to disconnect and quit."); }
    }
    void ShowSettings()
    {
        RestoreFromTray();
        new StartupSettingsDialog(preferences) { Owner = this }.ShowDialog();
    }
    public void MinimizeWithoutTray()
    {
        if (exitRequested) return;
        taskbarFallback = true; ShowActivated = false; Opacity = 1;
        WindowState = WindowState.Minimized; ShowInTaskbar = true; Show();
    }
    public async Task ConnectOnStart(bool explicitlyRequested = false)
    {
        if ((!preferences.AutoConnect && !explicitlyRequested) || exitRequested || startupAttempted || connectionIntent.ManuallyStopped) return;
        startupAttempted = true;
        using var cancellation = new CancellationTokenSource(); startupCancellation = cancellation;
        try
        {
            if (unavailableCredentials.Count > 0 && current != null)
            {
                string profileId = current.Id;
                SetStatus("WAITING FOR WINDOWS SECURE STORAGE"); disconnect.IsEnabled = true;
                Log("Waiting for Windows secure storage before auto-connect.");
                if (!await StartupConnection.WaitForCredentials(() => RefreshStartupCredentials(profileId), cancellation.Token))
                {
                    Log("Auto-connect paused: Windows secure storage is unavailable. Open the profile and save its password once in your Windows account.");
                    SetStatus("AUTO-CONNECT PAUSED"); tray?.Notify("Auto-connect is paused. Open Wayline to enter or save the profile password."); return;
                }
            }
            cancellation.Token.ThrowIfCancellationRequested();if(connectionIntent.ManuallyStopped)return;
            string? problem = !lastProfileAvailable ? "The last selected profile no longer exists. Select and save a profile first." : DesktopPreferences.AutoConnectProblem(current, password.Password);
            if (problem != null)
            {
                Log("Auto-connect skipped: " + problem); SetStatus("AUTO-CONNECT PAUSED"); tray?.Notify(problem);
                if (explicitlyRequested) RestoreFromTray(); return;
            }
            Log("Connecting to the last selected profile.");
            var startupSession=Connect(automatic:true);if(ReferenceEquals(startupCancellation,cancellation))startupCancellation=null;await startupSession;
        }
        catch (OperationCanceledException) { Log("Startup auto-connect cancelled."); if (engine == null) SetStatus("DISCONNECTED"); }
        finally { if (ReferenceEquals(startupCancellation, cancellation)) startupCancellation = null; disconnect.IsEnabled = engine != null; }
    }
    public async Task ExitAsync()
    {
        if (exitRequested) return;
        exitRequested = true;
        try { await StopAllSessions();await Stop(); }
        finally { forceClose = true; Close(); }
    }
    // Windows logoff/shutdown must never be converted into a close-to-tray action.
    public void EndWindowsSession()
    {
        exitRequested = true; forceClose = true; startupCancellation?.Cancel();
        foreach(var running in sessions.Values){try{running.Process.StandardInput.Close();}catch{}}
        try { engine?.StandardInput.Close(); } catch { }
        try { if (engine is { HasExited: false } && !engine.WaitForExit(1500)) engine.Kill(true); } catch { }
        tray?.Dispose(); tray = null;
    }
}

public sealed class HopDialog : Window
{
    public Hop Value { get; private set; }
    public HopDialog(Hop? existing)
    {
        Value = existing ?? new Hop(); Title = existing == null ? "Add proxy hop" : "Edit proxy hop"; Width = 420; Height = 520; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner; FontFamily = new FontFamily("Segoe UI"); FontSize = 14;
        var panel = new StackPanel { Margin = new Thickness(24) }; Content = panel;
        var type = new ComboBox { ItemsSource = new[] { "socks5", "http", "https" }, SelectedItem = Value.Type };
        var host = new TextBox { Text = Value.Host }; var port = new TextBox { Text = Value.Port.ToString() }; var username = new TextBox { Text = Value.Username }; var password = new PasswordBox { Password = Value.Password };
        void Add(string label, Control c) { panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 5) }); c.Padding = new Thickness(8); panel.Children.Add(c); }
        Add("Protocol", type); Add("Host or proxy URL", host); Add("Port", port); Add("Username (optional)", username); Add("Password (optional)", password);
        panel.Children.Add(new TextBlock { Text = "Hop passwords are saved in Windows Credential Manager when you save or connect the profile.", TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = AppTheme.Muted, Margin = new Thickness(0, 12, 0, 0) });
        var save = new Button { Content = "Save hop", Padding = new Thickness(12), Margin = new Thickness(0, 14, 0, 0), IsDefault = true };
        save.Click += (_, _) =>
        {
            string target = host.Text.Trim();
            string protocol = (string)type.SelectedItem;
            int.TryParse(port.Text, out int number);
            if (target.Contains("://"))
            {
                if (!Uri.TryCreate(target, UriKind.Absolute, out var uri) || uri.Scheme is not ("socks5" or "http" or "https") || uri.UserInfo.Length != 0 || uri.PathAndQuery is not ("" or "/") || uri.Fragment.Length != 0)
                { MessageBox.Show("Use a SOCKS5, HTTP or HTTPS URL with a host and port. Enter credentials in the fields below."); return; }
                target = uri.IdnHost.Trim('[', ']'); protocol = uri.Scheme; number = uri.Port;
            }
            if (string.IsNullOrWhiteSpace(target) || number is < 1 or > 65535) { MessageBox.Show("Enter a host and a port from 1 to 65535."); return; }
            Value = new Hop { Id = Value.Id, Type = protocol, Host = target, Port = number, Username = username.Text, Password = password.Password };
            DialogResult = true;
        };
        panel.Children.Add(save);
    }
}
