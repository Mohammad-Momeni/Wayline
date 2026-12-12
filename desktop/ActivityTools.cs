using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
namespace Wayline;
public sealed partial class MainWindow {
 readonly TextBlock capabilitySummary=new(){TextWrapping=TextWrapping.Wrap,Foreground=AppTheme.Muted,FontSize=12};
 Border SidebarInfo(string title,UIElement body){var panel=new StackPanel();panel.Children.Add(new TextBlock{Text=title,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,8)});panel.Children.Add(body);return new Border{Child=panel,Padding=new Thickness(10),Margin=new Thickness(0,8,0,4),Background=AppTheme.Panel,BorderBrush=AppTheme.Border,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10)};}

 void InitializeActivityTools(){sidebar.Children.Add(Heading("Quick controls"));foreach(var tool in new[]{Action("Traffic monitor…",ShowTrafficMonitor),Action("Shortcuts…",ShowShortcuts)}){tool.Tag="live-tool";sidebar.Children.Add(tool);}sidebar.Children.Add(new Separator{Margin=new Thickness(0,8,0,8)});InitializeShortcuts();}
 readonly HashSet<string> routingRestarts=[];
 async Task RestartEditedProfile(Profile profile){if(!sessions.TryGetValue(profile.Id,out var session)||!connectionIntent.Allowed(profile.Id,session.RequestToken)||!routingRestarts.Add(profile.Id))return;try{var stopping=StopSession(session);long token=connectionIntent.Begin(profile.Id);await stopping;while(sessions.ContainsKey(profile.Id)){await Task.Delay(25);if(exitRequested)return;}if(exitRequested||current?.Id!=profile.Id||!connectionIntent.Allowed(profile.Id,token))return;password.Password=session.CachedPassword;foreach(var h in profile.Before.Concat(profile.After))if(session.ProxyPasswords.TryGetValue(h.Id,out var secret))h.Password=secret;_ = Connect(background:true);}catch(Exception e){Log("Routing restart: "+e.Message);tray?.Notify(e.Message);}finally{routingRestarts.Remove(profile.Id);}}
}
