using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Wayline;

public sealed partial class MainWindow
{
    Button? themeButton;
    readonly CheckBox directDownload=new(){Content="Download directly (skip Wayline connection)",Margin=new Thickness(0,4,0,10)};
    readonly TabControl subscriptionTabs=new(){Margin=new Thickness(0,6,0,8)};
    int xrayPage;
    string selectedSubscription="*";
    bool syncingSubscriptions;
    void SyncSubscriptionTabs()
    {
        if(current==null)return;
        syncingSubscriptions=true;
        try{
            var groups=new List<(string id,string name)>{("*","All"),("","Manual")};
            groups.AddRange(current.Subscriptions.Select((s,i)=>(s.Id,string.IsNullOrWhiteSpace(s.Name)||s.Name=="Subscription"?$"Subscription {i+1}":s.Name)));
            if(!groups.Any(g=>g.id==selectedSubscription))selectedSubscription="*";
            var existing=subscriptionTabs.Items.Cast<TabItem>().Select(t=>(t.Tag?.ToString()??"",t.Header?.ToString()??"")).ToList();
            if(existing.SequenceEqual(groups)) {subscriptionTabs.SelectedIndex=groups.FindIndex(g=>g.id==selectedSubscription);return;}
            subscriptionTabs.Items.Clear();
            foreach(var group in groups){var tab=new TabItem{Header=group.name,Tag=group.id,Padding=new Thickness(12,7,12,7)};subscriptionTabs.Items.Add(tab);if(group.id==selectedSubscription)subscriptionTabs.SelectedItem=tab;}
        }finally{syncingSubscriptions=false;}
    }
    static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var seen=new HashSet<DependencyObject>();var queue=new Queue<DependencyObject>();queue.Enqueue(root);
        while(queue.TryDequeue(out var node))
        {
            if(!seen.Add(node))continue;yield return node;
            foreach(var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())queue.Enqueue(child);
            if(node is Visual)for(int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)queue.Enqueue(VisualTreeHelper.GetChild(node,i));
        }
    }
    void SetSessionLock(bool active)
    {
        editor.IsEnabled=true;sidebar.IsEnabled=true;xrayEditor.IsEnabled=true;
        chainEditor.IsEnabled=true;mainVpn.IsEnabled=!active;
        foreach(var box in Descendants(chainEditor).OfType<CheckBox>().Where(b=>Equals(b.Tag,"main-hop")))box.IsEnabled=!active;
        foreach(var node in Descendants(editor))
        {
            if(node is TextBox box)box.IsReadOnly=active;
            else if(node is PasswordBox or ComboBox or CheckBox) ((Control)node).IsEnabled=!active||Equals(((Control)node).Tag,"routing-ui");
            else if(node is Button button)button.IsEnabled=!active||Equals(button.Tag,"routing-ui");
        }
        foreach(var child in sidebar.Children.OfType<UIElement>())child.IsEnabled=!active || child==themeButton || child==profiles || child is FrameworkElement element && Equals(element.Tag,"live-tool");
        connect.IsEnabled=!active && !libraryImporting;disconnect.IsEnabled=active;
        SetLibraryLock(active);
    }
    void SetLibraryLock(bool active)
    {
        foreach(var node in Descendants(xrayLibrary))if(node is Button or CheckBox)((Control)node).IsEnabled=!active;
    }
    internal void ToggleThemeLive()
    {
        Brush[] Palette()=>[AppTheme.Background,AppTheme.Panel,AppTheme.Input,AppTheme.Text,AppTheme.Muted,AppTheme.Border,AppTheme.Accent,AppTheme.Highlight];
        var old=Palette();AppTheme.Toggle();var next=Palette();
        var colors=new Dictionary<Color,Brush>();for(int i=0;i<old.Length;i++)colors[((SolidColorBrush)old[i]).Color]=next[i];
        Application.Current.Resources=AppTheme.Resources();Resources.Clear();AddStyles();
        void Remap(DependencyObject node,DependencyProperty property)
        {
            if(node.GetValue(property) is SolidColorBrush brush && colors.TryGetValue(brush.Color,out var replacement))node.SetCurrentValue(property,replacement);
        }
        foreach(var node in Descendants(this))
        {
            if(node is Control){Remap(node,Control.BackgroundProperty);Remap(node,Control.ForegroundProperty);Remap(node,Control.BorderBrushProperty);}
            if(node is TextBlock)Remap(node,TextBlock.ForegroundProperty);
            if(node is Border){Remap(node,Border.BackgroundProperty);Remap(node,Border.BorderBrushProperty);}
            if(node is Panel)Remap(node,Panel.BackgroundProperty);
        }
        if(themeButton!=null)themeButton.Content=AppTheme.Dark?"☀ Light mode":"☾ Dark mode";
        tray?.ReloadTheme();RenderXrays();SetSessionLock(engine!=null);
    }
}
