using System.IO;
using System.Diagnostics;
using System.Threading;
using System.Xml.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
namespace Wayline;

public static class SelfTest
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern uint RegisterWindowMessage(string message);
    public static void Run()
    {
        var report = Path.Combine(AppContext.BaseDirectory, "desktop-self-test.txt");
        var results = new List<string>();
        try
        {
            TrayIcon.TestSender=(uint action, ref TrayIcon.NotifyData data)=>true;
            AppTheme.Load();
            string persian="نام فارسی · تهران 🇮🇷";
            System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
            string broken=System.Text.Encoding.GetEncoding(1252).GetString(System.Text.Encoding.UTF8.GetBytes(persian));
            if(ImportText.Repair(broken)!=persian || ImportText.Repair(persian)!=persian || ImportText.Repair("Crème Øresund")!="Crème Øresund")throw new Exception("Unicode import/name repair failed");
            results.Add("PASS: Persian and emoji survive UTF-8 decoding; legacy mojibake repairs without changing valid names.");
            var domainProfile=new Profile{DomainPolicy=new DomainPolicy{Mode="exclude",Rules=[new DomainRule{Domain=DomainRule.Normalize("University.example."),Subdomains=true,Enabled=false}]},After=[new Hop{DomainPolicy=new DomainPolicy{Mode="include",Rules=[new DomainRule{Domain="library.example"}]}}]};
            var domainCopy=JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(domainProfile,Store.Options),Store.Options)!;
            if(domainCopy.DomainPolicy.Active||domainCopy.DomainPolicy.Rules[0].Domain!="university.example"||!domainCopy.DomainPolicy.Rules[0].Subdomains||!domainCopy.After[0].DomainPolicy.Active||!JsonSerializer.Serialize(domainCopy.WireHop(domainCopy.After[0]),Store.Options).Contains("domainPolicy"))throw new Exception("Domain policy persistence/wire format failed");
            results.Add("PASS: connection and hop domain rules preserve enabled state, subdomains and modes through profile/wire serialization.");
            if(DomainRule.Normalize("203.0.113.8/24")!="203.0.113.8/24"||!DomainRule.Normalize("2001:db8::8").Contains(":"))throw new Exception("IP/CIDR entry rejected");
            string regexPattern=@"(?:.*\.)?example\.(?:edu|ac)";DomainRule.ValidateRegex(regexPattern);foreach(string invalid in new[]{"[","(?=a)a",@"(a)\1","(?i)example","a{1001}"}){bool rejected=false;try{DomainRule.ValidateRegex(invalid);}catch(ArgumentException){rejected=true;}if(!rejected)throw new Exception("Accepted unsupported domain regex");}
            var regexRule=JsonSerializer.Deserialize<DomainRule>(JsonSerializer.Serialize(new DomainRule{Domain=regexPattern,Regex=true},Store.Options),Store.Options)!;if(!regexRule.Regex||regexRule.Domain!=regexPattern)throw new Exception("Regex profile persistence failed");results.Add("PASS: whole-hostname regex validates before save and survives serialization; unsupported expressions are rejected.");
            var shortcutPreferences=new DesktopPreferences{Shortcuts=[new ShortcutBinding{Action="Disconnect all",Gesture="Ctrl+Alt+F9",Global=true}]};var shortcutCopy=JsonSerializer.Deserialize<DesktopPreferences>(JsonSerializer.Serialize(shortcutPreferences,Store.Options),Store.Options)!;if(shortcutCopy.Shortcuts.Count!=1||!shortcutCopy.Shortcuts[0].Global)throw new Exception("Shortcut preferences lost global scope");var parseShortcut=typeof(MainWindow).GetMethod("ParseShortcut",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!;parseShortcut.Invoke(null,["Ctrl+Alt+F9"]);bool invalidShortcut=false;try{parseShortcut.Invoke(null,["D"]);}catch(System.Reflection.TargetInvocationException){invalidShortcut=true;}if(!invalidShortcut)throw new Exception("Unmodified typing key accepted as shortcut");results.Add("PASS: shortcut preferences preserve system-wide scope and reject unmodified typing keys.");
            var intentGate=new ConnectionIntent();long firstRequest=intentGate.Begin("one"),otherRequest=intentGate.Begin("two");intentGate.Stop("one");if(intentGate.Allowed("one",firstRequest)||!intentGate.Allowed("two",otherRequest)||!intentGate.ManuallyStopped)throw new Exception("Manual stop did not invalidate only its profile's queued retries");long nextRequest=intentGate.Begin("one");if(!intentGate.Allowed("one",nextRequest)||intentGate.Allowed("one",firstRequest))throw new Exception("Explicit reconnect revived an older request");results.Add("PASS: manual disconnect invalidates queued profile retries; explicit reconnect cannot revive older callbacks.");
            var blank = new Profile();
            if (blank.Gateway != "" || blank.Username != "" || blank.CertificateSha256 != "" || blank.Before.Count != 0 || blank.After.Count != 0)
                throw new Exception("New profiles contain connection data.");
            if (!File.Exists(Store.FilePath) && Store.Load().Count != 0)
                throw new Exception("A clean install created saved profile data.");
            results.Add("PASS: new profiles are blank and clean installations have no saved profile data.");
            var p = new Profile { Name = "roundtrip", Before = [new Hop { Password = "must-never-appear", Username = "user" }], After = [new Hop { Host = "exit.test", Port = 443, Password = "also-secret" }] };
            string json = JsonSerializer.Serialize(p, Store.Options);
            if (json.Contains("must-never-appear") || json.Contains("also-secret") || json.Contains("\"Password\"")) throw new Exception("Profile serialization contains passwords.");
            var restored = JsonSerializer.Deserialize<Profile>(json, Store.Options)!;
            if (restored.Before.Count != 1 || restored.After[0].Host != "exit.test" || restored.Before[0].Password != "") throw new Exception("Profile roundtrip failed.");
            if (!restored.Before[0].Enabled) throw new Exception("Legacy hops must default to enabled.");
            restored.Before[0].Enabled = false;
            var disabled = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(restored, Store.Options), Store.Options)!;
            if (disabled.Before[0].Enabled || !disabled.After[0].Enabled) throw new Exception("Hop enabled state was lost.");
            results.Add("PASS: profile roundtrip preserves both chain directions; passwords are excluded.");
            var saved = new SavedXray { Name = "Test exit", Exit = new XrayExit("xray-test", "private-test.json", "exit") };
            restored.Xrays.Add(saved);
            restored.After.Add(new Hop { Type = "xray", XrayId = saved.Id, Enabled = false });
            restored.Before.Add(new Hop { Type = "xray", XrayId = saved.Id });
            restored.AutoReconnect = true;restored.TrustedCertificates.Add(new string('a',64));restored.AppFilterMode="include";restored.AppFilterApps.Add(@"C:\Apps\browser.exe");var stableId=restored.Id;restored.Name="Renamed profile";
            var library = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(restored, Store.Options), Store.Options)!;
            if(library.Id!=stableId||library.Name!="Renamed profile"||library.TrustedCertificates.Count!=1||library.AppFilterMode!="include"||library.AppFilterApps.Count!=1)throw new Exception("Rename, trust list or app filter did not persist.");
            if (library.Xrays.Single().Name != "Test exit" || !library.AutoReconnect || library.After.Last().Enabled)
                throw new Exception("Xray library or reconnect state was lost.");
            library.Before.Last().AppFilterMode="exclude";library.Before.Last().AppFilterApps=[@"C:\Apps\one.exe"];
            var perHopWire=JsonSerializer.Serialize(library.WireHop(library.Before.Last()),Store.Options);
            if(!perHopWire.Contains("appFilterMode")||!perHopWire.Contains("one.exe"))throw new Exception("Xray hop app rules were lost in the session wire config.");
            var normalHop=new Hop{AppFilterMode="include",AppFilterApps=[@"C:\Apps\two.exe"]};
            if(!JsonSerializer.Serialize(normalHop.Wire(),Store.Options).Contains("two.exe"))throw new Exception("Proxy hop app rules were lost in the wire config.");
            results.Add("PASS: ordinary and managed Xray hops preserve independent app rules in profile and engine configuration.");
            var wire = JsonSerializer.Serialize(library.WireHop(library.Before.Last()), Store.Options);
            if (!wire.Contains("private-test.json") || !wire.Contains("outboundTag")) throw new Exception("Xray chain resolution failed.");
            if (!WindowsStartup.Command.StartsWith("\"") || !WindowsStartup.Command.EndsWith("\" --startup")) throw new Exception("Startup executable is not quoted.");
            results.Add("PASS: named Xray references, independent hop states, reconnect persistence and quoted startup command.");
            var app=Application.Current??new Application();
            app.ShutdownMode=ShutdownMode.OnExplicitShutdown;app.Resources=AppTheme.Resources();
            var hopList=new ListBox {Style=(Style)app.Resources[typeof(ListBox)]};
            hopList.Items.Add(new ListBoxItem {Content="SOCKS5 · loopback",Style=(Style)app.Resources[typeof(ListBoxItem)]});
            hopList.SelectedIndex=0;
            hopList.IsEnabled=false;
            hopList.Measure(new Size(320,100));hopList.Arrange(new Rect(0,0,320,100));hopList.UpdateLayout();
            var frame=VisualTreeHelper.GetChild(hopList,0) as Border;
            if(frame?.Background is not SolidColorBrush background || background.Color!=((SolidColorBrush)AppTheme.Input).Color)
                throw new Exception("Disabled hop list lost the theme background.");
            if(hopList.ItemContainerGenerator.ContainerFromIndex(0) is ListBoxItem selectedItem) {
                selectedItem.ApplyTemplate();
                var itemFrame=VisualTreeHelper.GetChild(selectedItem,0) as Border;
                if(itemFrame?.Background is not SolidColorBrush selection || selection.Color!=((SolidColorBrush)AppTheme.Highlight).Color)
                    throw new Exception("Disabled selected hop lost the theme selection.");
            } else throw new Exception("Hop selection container was not generated.");
            results.Add("PASS: disabled and selected hop lists preserve dark-theme surfaces.");
            string id = "self-test-" + Guid.NewGuid().ToString("N");
            bool written = false;
            try
            {
                Vault.Set(id, "temporary-credential-✓");
                written = true;
                if (Vault.Get(id) != "temporary-credential-✓") throw new Exception("Credential Manager roundtrip failed.");
                results.Add("PASS: Windows secure password storage Unicode roundtrip.");
            }
            catch (System.ComponentModel.Win32Exception e) when (e.NativeErrorCode == 1312) { results.Add("SKIP: Windows secure-storage roundtrip unavailable in sandbox (no interactive user profile or credential set)."); }
            finally { if (written) Vault.Remove(id); }
            if (written) { if (Vault.Get(id) != "") throw new Exception("Credential Manager deletion failed."); results.Add("PASS: credential deletion; no test secret retained."); }
            StartupRegression.Run(results);
            TrayRegression.Run(results);
            var preferences = new DesktopPreferences { CloseToTray = false, MinimizeToTray = true, StartMinimized = true, AutoConnect = true, LastProfileId = stableId };
            string settingsJson = JsonSerializer.Serialize(preferences, Store.Options);
            var restoredSettings = JsonSerializer.Deserialize<DesktopPreferences>(settingsJson, Store.Options)!;
            if (restoredSettings.CloseToTray || !restoredSettings.MinimizeToTray || !restoredSettings.StartMinimized || !restoredSettings.AutoConnect || restoredSettings.LastProfileId != stableId) throw new Exception("Desktop preferences did not roundtrip.");
            if (settingsJson.Contains("password", StringComparison.OrdinalIgnoreCase) || settingsJson.Contains("gateway", StringComparison.OrdinalIgnoreCase)) throw new Exception("Desktop preferences contain connection secrets.");
            var ready = new Profile { Gateway = "gateway.example.invalid", Username = "test", RememberPassword = true };
            if (DesktopPreferences.AutoConnectProblem(ready, "saved-password") != null) throw new Exception("Ready profile cannot auto-connect.");
            ready.Before.Add(new Hop { Username = "proxy-user", RememberPassword = false });
            if (DesktopPreferences.AutoConnectProblem(ready, "saved-password") == null) throw new Exception("Missing hop credentials passed auto-connect validation.");
            ready.Before[0].Enabled = false;
            if (DesktopPreferences.AutoConnectProblem(ready, "saved-password") != null) throw new Exception("A disabled hop blocks auto-connect.");
            if (DesktopPreferences.AutoConnectProblem(ready, "") == null) throw new Exception("Missing VPN credentials passed auto-connect validation.");
            results.Add("PASS: independent desktop preferences and unattended connection credential checks.");
            foreach (var missing in new Exception[] {
                new FileNotFoundException(), new DirectoryNotFoundException(),
                new System.Runtime.InteropServices.COMException("No task", unchecked((int)0x80070002)),
                new System.Runtime.InteropServices.COMException("No task folder", unchecked((int)0x80070003)),
                new System.Runtime.InteropServices.COMException("Task not found", unchecked((int)0x8004130F)) })
                if (WindowsStartup.FindTask(() => throw missing) != null) throw new Exception("Absent startup task was reported as present.");
            var presentTask = new object();
            if (!ReferenceEquals(WindowsStartup.FindTask(() => presentTask), presentTask)) throw new Exception("An existing startup task was discarded.");
            foreach (var failure in new Exception[] { new UnauthorizedAccessException(), new System.Runtime.InteropServices.COMException("Scheduler unavailable", unchecked((int)0x800706BA)) })
            {
                try { WindowsStartup.FindTask(() => throw failure); throw new Exception("A real startup failure was hidden."); }
                catch (Exception observed) when (ReferenceEquals(observed, failure)) { }
            }
            results.Add("PASS: missing COM/IO startup tasks and task folders are disabled; access-denied and service failures remain errors.");
            var startupState = WindowsStartup.ReadState();
            results.Add("PASS: reading real Windows startup state does not fail when the task folder is absent.");
            XNamespace taskNs = "http://schemas.microsoft.com/windows/2004/02/mit/task";
            var task = XDocument.Parse(WindowsStartup.TaskXml(@"G:\Apps & Tools\Wayline\Wayline.exe", WindowsStartup.UserSid));
            string Value(string element) => task.Descendants(taskNs + element).Single().Value;
            if (Value("RunLevel") != "HighestAvailable" || Value("LogonType") != "InteractiveToken" || Value("Command") != @"G:\Apps & Tools\Wayline\Wayline.exe" || Value("Arguments") != "--startup" || Value("ExecutionTimeLimit") != "PT0S" || Value("DisallowStartIfOnBatteries") != "false" || Value("MultipleInstancesPolicy") != "IgnoreNew") throw new Exception("Elevated startup task has invalid identity, arguments or lifecycle settings.");
            if (task.Descendants(taskNs + "UserId").Any(x => x.Value != WindowsStartup.UserSid) || task.ToString().Contains("Password")) throw new Exception("Startup task stores a password or changes users.");
            results.Add("PASS: scheduled task XML uses the current interactive account, highest privileges, escaped paths, no passwords, no battery/runtime cutoff.");
            try
            {
                dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service")!)!;
                scheduler.Connect(); dynamic definition = scheduler.NewTask(0);
                definition.XmlText = WindowsStartup.TaskXml(WindowsStartup.Executable, WindowsStartup.UserSid);
                if ((int)definition.Principal.RunLevel != 1 || (int)definition.Principal.LogonType != 3) throw new Exception("Task Scheduler changed the requested startup security context.");
                results.Add("PASS: Windows Task Scheduler accepts the actual startup XML without registering a task.");
            }
            catch (System.Runtime.InteropServices.COMException e) when (e.HResult == unchecked((int)0x80070005) || e.HResult == unchecked((int)0x800706BA)) { results.Add("SKIP: Task Scheduler XML validation unavailable in this Windows session."); }

            string instanceScope=Guid.NewGuid().ToString("N");
            using (var owner = new SingleInstance(instanceScope))
            {
                if (!owner.Acquire(false)) throw new Exception("Could not acquire isolated single-instance ownership.");
                using var restoredEvent = new ManualResetEvent(false);
                owner.Listen(() => restoredEvent.Set());
                using var child = Process.Start(new ProcessStartInfo(WindowsStartup.Executable, "--instance-probe "+instanceScope) { UseShellExecute = false, CreateNoWindow = true })!;
                if (!child.WaitForExit(10000)) { child.Kill(); throw new Exception("Duplicate instance did not exit."); }
                if (child.ExitCode != 3 || !restoredEvent.WaitOne(5000)) throw new Exception("Duplicate launch failed to notify the existing instance.");
            }
            results.Add("PASS: a second process exits and requests restoration of the existing instance.");
            // Exercise real hidden HWND/icon resources and callback dispatch without needing Explorer in CI.
            int activations = 0; var notifications = new List<uint>();
            var nativeTray = new TrayIcon(() => activations++, () => { }, () => { }, () => { }, () => { }, () => true,
                (uint operation, ref TrayIcon.NotifyData data) => {
                    if (data.Size != (IntPtr.Size == 8 ? 976 : 956) || data.Window == IntPtr.Zero) throw new Exception("Invalid notification-area ABI.");
                    if (operation == 0 && data.Icon == IntPtr.Zero) throw new Exception("Native application icon was not loaded.");
                    notifications.Add(operation); return true;
                });
            var badgeField=typeof(TrayIcon).GetField("image",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
            var badgeHandles=new HashSet<IntPtr>();foreach(string state in new[]{"Disconnected","Connecting","Route responding · DNS path verified","Tunnel ready · DNS route not verified"}){nativeTray.SetStatus(state);badgeHandles.Add((IntPtr)badgeField.GetValue(nativeTray)!);}if(badgeHandles.Count!=4||badgeHandles.Contains(IntPtr.Zero))throw new Exception("Tray state badges are missing or identical");
            results.Add("PASS: native tray icon has distinct disconnected, setup, verified-route and unverified-route badges.");
            SendMessage(nativeTray.WindowHandle, 0x8011, IntPtr.Zero, (IntPtr)0x401);
            var callbackFrame = new System.Windows.Threading.DispatcherFrame();
            app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle, new System.Action(() => callbackFrame.Continue = false));
            System.Windows.Threading.Dispatcher.PushFrame(callbackFrame);
            if (activations != 1) throw new Exception("Keyboard tray activation did not restore the window.");
            SendMessage(nativeTray.WindowHandle, (int)RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
            if (notifications.Count(x => x == 0) != 2 || notifications.Count(x => x == 4) != 2) throw new Exception("Explorer restart did not re-register the notification icon and protocol version.");
            nativeTray.SetStatus(new string('x', 200)); nativeTray.Notify(new string('y', 300));
            nativeTray.Dispose(); nativeTray.Dispose();
            if (notifications.Count(x => x == 2) != 1) throw new Exception("Tray resource cleanup is not idempotent.");
            results.Add("PASS: native HWND/icon resources, notification ABI, keyboard activation, Explorer recovery and cleanup with an isolated shell transport.");
            string runtimeFixture=Path.GetTempFileName();try{if(BundledRuntime.ResolveXray(@"F:\Wayline\engine\xray.exe",runtimeFixture)!=runtimeFixture || BundledRuntime.ResolveXray(@"G:\Apps\Wayline-0.7.0\Wayline-0.7.0-Windows\engine\xray.exe",runtimeFixture)!=runtimeFixture || BundledRuntime.ResolveXray(@"C:\custom\xray.exe",runtimeFixture)!=@"C:\custom\xray.exe")throw new Exception("Packaged Xray runtime migration changed a custom executable or retained the old runtime");}finally{File.Delete(runtimeFixture);}bool missingRejected=false;try{BundledRuntime.ResolveXray(@"G:\Apps\Wayline-0.7.0-Windows\engine\xray.exe",runtimeFixture);}catch(FileNotFoundException){missingRejected=true;}if(!missingRejected)throw new Exception("Missing current runtime fell back to an old release");if(BundledRuntime.PersistXray(@"F:\Wayline\engine\xray.exe")!=""||BundledRuntime.PersistXray(@"C:\custom\xray.exe")!=@"C:\custom\xray.exe")throw new Exception("Saved bundle references are not portable");results.Add("PASS: packaged Xray paths migrate to the current bundled runtime; custom executables are preserved.");
            var renamedProfile=new Profile{Name="Original label"};var renamePicker=new ComboBox{ItemTemplate=ProfileLabelTemplate.Create(),ItemsSource=new[]{renamedProfile},SelectedIndex=0,Width=320,Style=(Style)app.Resources[typeof(ComboBox)]};renamePicker.Measure(new Size(320,48));renamePicker.Arrange(new Rect(0,0,320,48));renamePicker.UpdateLayout();var labelHost=new Window{Content=renamePicker,Width=360,Height=100,ShowActivated=false,ShowInTaskbar=false};labelHost.Show();renamePicker.UpdateLayout();renamedProfile.Name="Renamed immediately";System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(()=>{},System.Windows.Threading.DispatcherPriority.DataBind);renamePicker.UpdateLayout();
            IEnumerable<DependencyObject> VisualNodes(DependencyObject node){yield return node;for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)foreach(var child in VisualNodes(VisualTreeHelper.GetChild(node,i)))yield return child;}
            if(!VisualNodes(renamePicker).OfType<TextBlock>().Any(t=>t.Text=="Renamed immediately"))throw new Exception("Selected profile label did not update after rename");labelHost.Close();results.Add("PASS: selected connection name refreshes immediately through observable display binding.");
            {var profile=new Profile();var sub=new XraySubscription{Name="Old",Url="https://example.invalid/old"};profile.Subscriptions.Add(sub);var node=new SavedXray{SubscriptionId=sub.Id,RemoteKey="one"};profile.Xrays.Add(node);profile.After.Add(new Hop{Type="xray",XrayId=node.Id});string identity=sub.Id;SubscriptionChanges.Edit(sub,"New","https://example.invalid/new");if(sub.Id!=identity||sub.Name!="New")throw new Exception("Subscription edit changed identity");SubscriptionChanges.Remove(profile,sub,false);if(node.SubscriptionId!=""||profile.After.Count!=1||profile.Xrays.Count!=1)throw new Exception("Keep-nodes delete broke references");node.SubscriptionId=sub.Id;profile.Subscriptions.Add(sub);if(SubscriptionChanges.Remove(profile,sub,true).Count!=1||profile.Xrays.Count!=0||profile.After.Count!=0)throw new Exception("Remove-nodes delete left broken references");results.Add("PASS: subscription rename/URL changes preserve identity; delete either keeps manual nodes or removes their chain references.");}
            string? previousData = Environment.GetEnvironmentVariable("WAYLINE_DATA_DIR");
            string testData = Path.Combine(Path.GetTempPath(), "Wayline-desktop-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                Environment.SetEnvironmentVariable("WAYLINE_DATA_DIR", testData);
                var options = new DesktopPreferences { CloseToTray = true, MinimizeToTray = true, StartMinimized = true, AutoConnect = false };
                options.Save();
                if (!DesktopPreferences.Load().StartMinimized || !DesktopPreferences.Load().CloseToTray) throw new Exception("Desktop settings did not persist to disk.");
                using var session = Process.Start(new ProcessStartInfo(WindowsStartup.Executable, "--session-probe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true })!;
                var window = new MainWindow(options);
                window.HideToTray();
                var portInput = (TextBox)typeof(MainWindow).GetField("port", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                string savedPort = portInput.Text; portInput.Text = "invalid-test-port";
                ((Task)typeof(MainWindow).GetMethod("Connect", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [true, false])!).GetAwaiter().GetResult();
                if (window.IsVisible) throw new Exception("An automatic connection failure restored the hidden startup window.");
                portInput.Text = savedPort;
                results.Add("PASS: a real automatic preflight failure keeps the startup window hidden and never opens a modal error dialog.");
                var gatewayInput = (TextBox)typeof(MainWindow).GetField("gateway", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                var userInput = (TextBox)typeof(MainWindow).GetField("user", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                var passwordInput = (PasswordBox)typeof(MainWindow).GetField("password", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                var shortcutPrefs=(DesktopPreferences)typeof(MainWindow).GetField("preferences",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;var originalShortcuts=shortcutPrefs.Shortcuts;bool originalDark=AppTheme.Dark;
                shortcutPrefs.Shortcuts=[new ShortcutBinding{Action="Toggle theme",Gesture="Ctrl+Alt+Shift+F24",Global=true}];typeof(MainWindow).GetMethod("ApplyShortcuts",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[]);
                var registered=(System.Collections.IDictionary)typeof(MainWindow).GetField("globalShortcuts",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                if(registered.Count>0){var nativeSource=(System.Windows.Interop.HwndSource)typeof(MainWindow).GetField("shortcutSource",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;int hotkey=registered.Keys.Cast<int>().First();SendMessage(nativeSource.Handle,0x0312,new IntPtr(hotkey),IntPtr.Zero);if(AppTheme.Dark==originalDark||window.IsVisible)throw new Exception("Global hotkey did not dispatch to the hidden app");window.ToggleThemeLive();results.Add("PASS: native global shortcut registration and WM_HOTKEY dispatch work without restoring the main window.");}else{string registrationError=(string)typeof(MainWindow).GetField("shortcutErrors",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;if(registrationError.Length==0)throw new Exception("Global shortcut failure was silent");results.Add("SKIP: this session cannot register the test global key; the unavailable binding is explicitly reported.");}
                shortcutPrefs.Shortcuts=originalShortcuts;typeof(MainWindow).GetMethod("ApplyShortcuts",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[]);
                gatewayInput.Text = "test.example.invalid"; userInput.Text = "test"; passwordInput.Password = "ephemeral-test-password";
                var profileData = (List<Profile>)typeof(MainWindow).GetField("data", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                var extraProfile = new Profile { Name = "Second test profile", MainVpnEnabled=false, Gateway = "other.example.invalid", Username = "test", After=[new Hop{Host="exit.invalid",Port=1080}] };
                profileData.Add(extraProfile);
                using var probeSession = Process.Start(new ProcessStartInfo(WindowsStartup.Executable, "--engine-probe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
                int firstProbeId=probeSession.Id;
                var extraProbes=new List<Process>();
                bool firstProbe=true;
                window.SessionLauncher = _ => {if(firstProbe){firstProbe=false;return probeSession;}var next=Process.Start(new ProcessStartInfo(WindowsStartup.Executable,"--engine-probe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true})!;extraProbes.Add(next);return next;};
                Exception? trayFailure = null;
                var connectFrame = new System.Windows.Threading.DispatcherFrame();
                app.Dispatcher.BeginInvoke(new System.Action(async () => {
                    try {
                var trayTask = window.ConnectFromTray();
                if (window.IsVisible) throw new Exception("Tray Connect restored the hidden window before starting its engine.");
                if(window.ConnectFromTray().IsCompleted!=true)throw new Exception("Duplicate Connect did not leave the active profile alone.");
                        await Task.Delay(150);
                        if (window.IsVisible) throw new Exception("A running tray connection restored the hidden window.");
                        var selectedProfile=(Profile)typeof(MainWindow).GetField("current",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                        var fixtureHop=new Hop{Host="proxy.example.invalid",Port=1080,Enabled=true};selectedProfile.After.Add(fixtureHop);
                        var fixtureNodes=Enumerable.Range(0,1000).Select(i=>new SavedXray{Name="Node "+i}).ToList();selectedProfile.Xrays.AddRange(fixtureNodes);
                        int renders=window.LibraryRenderCount;window.Show();for(int i=0;i<8;i++){typeof(MainWindow).GetMethod("RefreshChains",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[]);window.UpdateLayout();}await Task.Delay(150);
                        if(window.LibraryRenderCount-renders>10)throw new Exception("Hop realization enqueued a library-render feedback loop");
                        var debounce=(System.Windows.Threading.DispatcherTimer)typeof(MainWindow).GetField("routingDebounce",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;if(debounce.IsEnabled||probeSession.HasExited)throw new Exception("Rebinding hop rows scheduled a connection restart");
                        var cards=(StackPanel)typeof(MainWindow).GetField("xrayLibrary",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;if(cards.Children.Count>33)throw new Exception("Library eagerly renders all 1000 nodes");
                        selectedProfile.After.Remove(fixtureHop);foreach(var node in fixtureNodes)selectedProfile.Xrays.Remove(node);typeof(MainWindow).GetMethod("RefreshChains",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[]);window.HideToTray();
                        results.Add("PASS: repeated live hop rebinding causes no render loop or reconnect; a 1000-node library renders at most 32 node cards.");
                        var sourceFixture=new XraySubscription{Name="Example source",Url="https://example.invalid/private-source"};selectedProfile.Subscriptions.Add(sourceFixture);
                        _ = app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new System.Action(()=>{var manager=app.Windows.Cast<Window>().Single(w=>w.Title=="Subscriptions");manager.UpdateLayout();var nodes=((IEnumerable<System.Windows.DependencyObject>)typeof(MainWindow).GetMethod("Descendants",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!.Invoke(null,[manager])!).ToList();if(!nodes.OfType<Button>().Any(b=>b.Content?.ToString()=="Edit name / URL")||!nodes.OfType<Button>().Any(b=>b.Content?.ToString()=="Update now"))throw new Exception("Subscription source controls are missing");if(Environment.GetEnvironmentVariable("WAYLINE_TEST_PREVIEWS") is {} dir){var image=new System.Windows.Media.Imaging.RenderTargetBitmap((int)manager.ActualWidth,(int)manager.ActualHeight,96,96,PixelFormats.Pbgra32);image.Render(manager);var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(image));using var file=File.Create(Path.Combine(dir,AppTheme.Dark?"subscriptions-dark.png":"subscriptions-light.png"));png.Save(file);}manager.Close();}));
                        typeof(MainWindow).GetMethod("ShowSubscriptions",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[]);selectedProfile.Subscriptions.Remove(sourceFixture);
                        results.Add("PASS: subscription source manager renders edit/update/delete controls while a profile is active.");

                        bool darkBefore=AppTheme.Dark;window.ToggleThemeLive();
                        if(AppTheme.Dark==darkBefore || probeSession.HasExited || window.IsVisible || !gatewayInput.IsReadOnly)throw new Exception("Live theme change interrupted connection or unlocked active connection fields.");
                        window.ToggleThemeLive();
                        var library=(StackPanel)typeof(MainWindow).GetField("xrayEditor",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                        if(!library.IsEnabled)throw new Exception("Connected library imports are disabled");
                        var monitorSessions=(System.Collections.IDictionary)typeof(MainWindow).GetField("sessions",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;object monitorSession=monitorSessions.Values.Cast<object>().First();var trafficField=monitorSession.GetType().GetField("Traffic")!;var trafficTime=monitorSession.GetType().GetField("TrafficAt")!;
                        using(var snapshot=JsonDocument.Parse("{\"apps\":[{\"app\":\"Browser\",\"upload\":100,\"download\":200,\"upRate\":10,\"downRate\":20,\"connections\":1},{\"app\":\"Music\",\"upload\":30,\"download\":1000,\"upRate\":1,\"downRate\":200,\"connections\":1}]}")){trafficField.SetValue(monitorSession,snapshot.RootElement.Clone());trafficTime.SetValue(monitorSession,DateTime.UtcNow);}
                        typeof(MainWindow).GetMethod("ShowTrafficMonitor",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[]);var monitorWindow=(Window)typeof(MainWindow).GetField("trafficWindow",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;window.RefreshTrafficPreview!();var table=((IEnumerable<System.Windows.DependencyObject>)typeof(MainWindow).GetMethod("Descendants",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!.Invoke(null,[monitorWindow])!).OfType<DataGrid>().First();var originalRow=table.Items[0];table.SelectedItem=originalRow;
                        using(var snapshot=JsonDocument.Parse("{\"apps\":[{\"app\":\"Music\",\"upload\":40,\"download\":1100,\"upRate\":99999,\"downRate\":1,\"connections\":1},{\"app\":\"Browser\",\"upload\":101,\"download\":201,\"upRate\":0,\"downRate\":0,\"connections\":1}]}"))trafficField.SetValue(monitorSession,snapshot.RootElement.Clone());window.RefreshTrafficPreview!();if(!ReferenceEquals(table.Items[0],originalRow)||!ReferenceEquals(table.SelectedItem,originalRow))throw new Exception("Monitor rows or selection jump as traffic changes");if(Environment.GetEnvironmentVariable("WAYLINE_TEST_PREVIEWS") is {} previewDir){Directory.CreateDirectory(previewDir);monitorWindow.UpdateLayout();var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)monitorWindow.ActualWidth,(int)monitorWindow.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(monitorWindow);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using var image=File.Create(Path.Combine(previewDir,AppTheme.Dark?"monitor-dark.png":"monitor-light.png"));encoder.Save(image);}monitorWindow.Close();results.Add("PASS: traffic table keeps row identity, order and selection stable while rates change.");
                        _ = app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,new System.Action(()=>{var shortcuts=app.Windows.Cast<Window>().Single(w=>w.Title=="Keyboard shortcuts");shortcuts.UpdateLayout();var nodes=((IEnumerable<System.Windows.DependencyObject>)typeof(MainWindow).GetMethod("Descendants",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!.Invoke(null,[shortcuts])!).ToList();if(nodes.OfType<TextBox>().Count(b=>b.IsReadOnly)!=8||nodes.OfType<ComboBox>().Count()!=8)throw new Exception("Shortcut recording cards are incomplete");if(Environment.GetEnvironmentVariable("WAYLINE_TEST_PREVIEWS") is {} dir){var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)shortcuts.ActualWidth,(int)shortcuts.ActualHeight,96,96,PixelFormats.Pbgra32);bitmap.Render(shortcuts);var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));using var image=File.Create(Path.Combine(dir,AppTheme.Dark?"shortcuts-dark.png":"shortcuts-light.png"));encoder.Save(image);}shortcuts.Close();}));
                        typeof(MainWindow).GetMethod("ShowShortcuts",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[]);results.Add("PASS: shortcut editor exposes eight recording cards and explicit per-action scope.");
                        results.Add("PASS: live theme toggles preserve the hidden active process and keep connection fields read-only while allowing library imports.");
                        var firstProfile=profileData.First(p=>p.Id!=extraProfile.Id);
                        using var pendingStartup=new CancellationTokenSource();typeof(MainWindow).GetField("startupCancellation",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.SetValue(window,pendingStartup);
                        await window.ConnectFromTray(extraProfile.Id);
                        if(!pendingStartup.IsCancellationRequested)throw new Exception("Tray connect was silently blocked by startup cancellation state");
                        bool oldStillRunning=false;try{using var old=Process.GetProcessById(firstProbeId);oldStillRunning=!old.HasExited;}catch(ArgumentException){}
                        if(!oldStillRunning || extraProbes.Count!=1 || window.IsVisible || extraProfile.Id!=((Profile)typeof(MainWindow).GetField("current",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!).Id)throw new Exception("Concurrent tray Connect stopped the first session or failed to start the second.");
                        int beforeRouting=extraProbes.Count;var liveSessionField=typeof(MainWindow).GetField("sessions",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;var liveSessions=(System.Collections.IDictionary)liveSessionField.GetValue(window)!;object routedSession=liveSessions[extraProfile.Id]!;routedSession.GetType().GetField("CachedPassword")!.SetValue(routedSession,"ephemeral-routing-password");
                        extraProfile.DomainPolicy=new DomainPolicy{Mode="exclude",Rules=[new DomainRule{Domain="example.invalid"}]};
                        await (Task)typeof(MainWindow).GetMethod("RestartEditedProfile",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[extraProfile])!;
                        for(int wait=0;wait<100&&extraProbes.Count==beforeRouting;wait++)await Task.Delay(20);
                        if(extraProbes.Count!=beforeRouting+1||probeSession.HasExited||window.IsVisible||passwordInput.Password!="ephemeral-routing-password")throw new Exception("Connected routing restart lost credentials, affected another profile, or restored the window");
                        int beforeCancel=extraProbes.Count;var cancelledRouting=(Task)typeof(MainWindow).GetMethod("RestartEditedProfile",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[extraProfile])!;
                        await (Task)typeof(MainWindow).GetMethod("Stop", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [])!;await cancelledRouting;await Task.Delay(100);
                        if(extraProbes.Count!=beforeCancel)throw new Exception("Manual Disconnect revived a queued routing restart");
                        results.Add("PASS: connected routing restarts only its own child, preserves in-memory credentials and stays hidden; manual Disconnect cancels the queued restart.");

                        if(typeof(MainWindow).GetField("activeConnection",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window) is Task pending)await pending;
                        if(probeSession.HasExited)throw new Exception("Disconnecting second profile stopped first session");
                        var prefs=(DesktopPreferences)typeof(MainWindow).GetField("preferences",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                        var modeControl=(ComboBox)typeof(MainWindow).GetField("mode",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!;
                        firstProfile.Mode="vpn";extraProfile.Mode="vpn";modeControl.SelectedIndex=1;int beforeSwitch=extraProbes.Count;
                        prefs.VpnConflict="refuse";await (Task)typeof(MainWindow).GetMethod("Connect",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[false,true])!;
                        if(probeSession.HasExited||extraProbes.Count!=beforeSwitch||window.IsVisible)throw new Exception("Refuse changed the live VPN or restored window");
                        prefs.VpnConflict="ask";window.VpnSwitchPrompt=(_,_)=>false;await (Task)typeof(MainWindow).GetMethod("Connect",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[false,true])!;
                        if(probeSession.HasExited||extraProbes.Count!=beforeSwitch||window.IsVisible)throw new Exception("Cancelled switch interrupted existing VPN");
                        prefs.VpnConflict="switch";var replacement=(Task)typeof(MainWindow).GetMethod("Connect",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[false,true])!;
                        for(int wait=0;wait<100&&extraProbes.Count==beforeSwitch;wait++)await Task.Delay(20);
                        bool previousGone;try{using var previous=Process.GetProcessById(firstProbeId);previousGone=previous.HasExited;}catch(ArgumentException){previousGone=true;}
                        if(!previousGone||extraProbes.Count!=beforeSwitch+1||window.IsVisible)throw new Exception("Automatic VPN replacement did not clean up old engine before hidden connect");
                        await (Task)typeof(MainWindow).GetMethod("Stop",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[])!;await replacement;
                        prefs.VpnConflict="refuse";window.VpnSwitchPrompt=null;firstProfile.Mode="proxy";extraProfile.Mode="proxy";modeControl.SelectedIndex=0;
                        results.Add("PASS: live tray VPN conflict refusal and cancelled confirmation preserve the old engine; automatic replacement waits for teardown and stays hidden.");

                        ((ComboBox)typeof(MainWindow).GetField("profiles",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.GetValue(window)!).SelectedItem=firstProfile;
                        await (Task)typeof(MainWindow).GetMethod("Stop",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!.Invoke(window,[])!;
                        await trayTask;
                        if (window.IsVisible) throw new Exception("Disconnect restored the hidden tray window.");
                    } catch (Exception error) { trayFailure = error; }
                    finally { connectFrame.Continue = false; }
                }));
                System.Windows.Threading.Dispatcher.PushFrame(connectFrame);
                if (trayFailure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(trayFailure).Throw();
                window.SessionLauncher = null;
                ((Task)typeof(MainWindow).GetMethod("Connect", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [false, true])!).GetAwaiter().GetResult();
                if (window.IsVisible) throw new Exception("A tray connection error restored the hidden window.");
                foreach(var probe in extraProbes)probe.Dispose();
                extraProfile.MainVpnEnabled=true;
                window.ConnectFromTray(extraProfile.Id).GetAwaiter().GetResult();
                if (((Profile)typeof(MainWindow).GetField("current", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window)!).Id != extraProfile.Id)
                    throw new Exception("Tray profile picker did not select the requested saved profile.");
                // A missing password intentionally restores the window to request input.
                if (!window.IsVisible) throw new Exception("Missing credentials did not request user input.");
                window.HideToTray();
                results.Add("PASS: tray Connect launches a real child session and stays hidden through connection, errors and disconnect; two profiles remain connected concurrently and disconnect independently.");
                typeof(MainWindow).GetField("engine", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, session);
                bool closed = false; window.Closed += (_, _) => closed = true;
                window.Show();
                if (AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "System.Windows.Forms")) throw new Exception("Window startup loaded Windows Forms.");
                results.Add("PASS: the actual window and notification icon start without Windows Forms or shell association lookup.");
                if (!window.IsTrayAvailable)
                {
                    results.Add("SKIP: real Explorer notification area is unavailable in this Windows session; window lifecycle uses an isolated shell transport.");
                    (typeof(MainWindow).GetField("tray", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(window) as TrayIcon)?.Dispose();
                    var testTray = new TrayIcon(window.RestoreFromTray, () => { }, () => { }, () => { }, () => { }, () => true,
                        (uint operation, ref TrayIcon.NotifyData data) => true);
                    typeof(MainWindow).GetField("tray", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(window, testTray);
                }
                {
                    window.Close();
                    if (closed || window.IsVisible || session.HasExited) throw new Exception("Close-to-tray closed the application or kept the window visible.");
                    window.RestoreFromTray();
                    if (!window.IsVisible || window.WindowState != WindowState.Normal) throw new Exception("Tray restoration failed.");
                    window.WindowState = WindowState.Minimized;
                    if (window.IsVisible || session.HasExited) throw new Exception("Minimize-to-tray kept the window visible or stopped the session.");
                    window.MinimizeWithoutTray();
                    if (window.WindowState != WindowState.Minimized || !window.ShowInTaskbar || !window.IsVisible) throw new Exception("Missing tray recovery restored a normal window instead of a minimized taskbar entry.");
                    window.RestoreFromTray(); window.WindowState = WindowState.Maximized; window.HideToTray(); window.RestoreFromTray();
                    if (window.WindowState != WindowState.Maximized) throw new Exception("Tray restore lost the maximized window state.");
                    results.Add("PASS: actual WPF Close/Minimize preserve a running child session; tray restoration preserves maximized state.");
                }
                options.CloseToTray = false;
                var exitFrame = new System.Windows.Threading.DispatcherFrame();
                window.Closed += (_, _) => exitFrame.Continue = false;
                window.Close();
                System.Windows.Threading.Dispatcher.PushFrame(exitFrame);
                if (!closed || window.IsTrayAvailable || !session.HasExited) throw new Exception("Exit did not stop the session, close the window and dispose its notification icon.");
                results.Add("PASS: disabling Close-to-tray gracefully stops the owned child session, closes the WPF window and disposes its notification icon.");
            }
            finally
            {
                Environment.SetEnvironmentVariable("WAYLINE_DATA_DIR", previousData);
                if (Directory.Exists(testData)) { foreach (var file in Directory.GetFiles(testData)) File.Delete(file); Directory.Delete(testData); }
            }
            results.Add("DESKTOP LOGIC CHECKS FINISHED");
        }
        catch (Exception e) { results.Add("FAIL: " + e.ToString()); Environment.ExitCode = 1; }
        File.WriteAllLines(report, results);
    }
}
