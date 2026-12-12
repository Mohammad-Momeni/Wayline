using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Wayline;

public sealed class AppPickerDialog : Window
{
    public List<string> Paths {get;private set;}=[];
    readonly HashSet<string> selected;
    readonly SortedDictionary<string,string> apps=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,ImageSource?> icons=new(StringComparer.OrdinalIgnoreCase);
    readonly StackPanel rows=new();
    readonly TextBox search=new(){Padding=new Thickness(12,9,12,9)};
    readonly TextBlock summary=new(){Margin=new Thickness(0,10,0,10),Foreground=AppTheme.Muted};
    readonly CheckBox selectedOnly=new(){Content="Selected apps only",Margin=new Thickness(0,8,0,4)};
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)] struct ShellFileInfo {public IntPtr icon;public int index;public uint attributes;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string display;[MarshalAs(UnmanagedType.ByValTStr,SizeConst=80)] public string type;}
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SHGetFileInfo(string path,uint attributes,out ShellFileInfo info,uint size,uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);

    public AppPickerDialog(IEnumerable<string> current, bool discover=true)
    {
        selected=new(current,StringComparer.OrdinalIgnoreCase);
        Title="Select applications";Width=760;Height=680;MinWidth=550;MinHeight=460;
        Background=AppTheme.Background;Foreground=AppTheme.Text;FontFamily=new FontFamily("Segoe UI");FontSize=14;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        foreach(string path in selected)Add(path);
        if(discover)foreach(var process in Process.GetProcesses()){using(process)try{if(process.MainModule?.FileName is {} path)Add(path);}catch{}}
        var root=new DockPanel{Margin=new Thickness(24)};Content=root;
        var top=new StackPanel();top.Children.Add(new TextBlock{Text="Choose applications",FontSize=24,FontWeight=FontWeights.SemiBold});
        top.Children.Add(new TextBlock{Text="Search running apps, or browse to add an application. Include helper processes that make network connections.",Foreground=AppTheme.Muted,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,18)});
        top.Children.Add(new TextBlock{Text="Search apps or executable paths",Foreground=AppTheme.Muted,Margin=new Thickness(0,0,0,6)});top.Children.Add(search);top.Children.Add(selectedOnly);top.Children.Add(summary);DockPanel.SetDock(top,Dock.Top);root.Children.Add(top);
        var bottom=new StackPanel();var utilities=new UniformGrid{Columns=2,Margin=new Thickness(0,14,0,10)};
        var browse=Button("Browse applications...",()=>{var picker=new OpenFileDialog{Filter="Applications|*.exe|All files|*.*",Multiselect=true};if(picker.ShowDialog(this)==true){foreach(string path in picker.FileNames){Add(path);selected.Add(path);}Render();}});
        var clear=Button("Clear selection",()=>{selected.Clear();Render();});utilities.Children.Add(browse);utilities.Children.Add(clear);bottom.Children.Add(utilities);
        var actions=new UniformGrid{Columns=2};actions.Children.Add(Button("Cancel",()=>DialogResult=false));var apply=Button("Apply selection",()=>{Paths=selected.Order(StringComparer.OrdinalIgnoreCase).ToList();DialogResult=true;});apply.Background=AppTheme.Accent;apply.Foreground=AppTheme.Background;apply.FontWeight=FontWeights.SemiBold;apply.IsDefault=true;actions.Children.Add(apply);bottom.Children.Add(actions);DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
        root.Children.Add(new ScrollViewer{Content=rows,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled});
        search.TextChanged+=(_,_)=>Render();selectedOnly.Checked+=(_,_)=>Render();selectedOnly.Unchecked+=(_,_)=>Render();Render();
    }
    Button Button(string title,Action click){var button=new Button{Content=title,Padding=new Thickness(12,10,12,10),Margin=new Thickness(4),HorizontalContentAlignment=HorizontalAlignment.Center};button.Click+=(_,_)=>click();return button;}
    void Add(string path){if(apps.ContainsKey(path))return;string label=System.IO.Path.GetFileNameWithoutExtension(path);try{label=FileVersionInfo.GetVersionInfo(path).FileDescription??label;}catch{}apps[path]=label;}
    ImageSource? GetAppIcon(string path)
    {
        if(icons.TryGetValue(path,out var cached))return cached;
        ImageSource? result=null;
        try{if(SHGetFileInfo(path,0,out var info,(uint)Marshal.SizeOf<ShellFileInfo>(),0x100|1)!=IntPtr.Zero&&info.icon!=IntPtr.Zero){try{var bitmap=Imaging.CreateBitmapSourceFromHIcon(info.icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());bitmap.Freeze();result=bitmap;}finally{DestroyIcon(info.icon);}}}catch{}
        icons[path]=result;return result;
    }
    void Render()
    {
        rows.Children.Clear();int shown=0;
        foreach(var item in apps.OrderBy(x=>x.Value,StringComparer.CurrentCultureIgnoreCase))
        {
            if(selectedOnly.IsChecked==true&&!selected.Contains(item.Key))continue;
            if(!item.Key.Contains(search.Text,StringComparison.OrdinalIgnoreCase)&&!item.Value.Contains(search.Text,StringComparison.OrdinalIgnoreCase))continue;
            shown++;var labels=new StackPanel{Margin=new Thickness(12,0,4,0)};labels.Children.Add(new TextBlock{Text=item.Value,FontSize=15,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});labels.Children.Add(new TextBlock{Text=item.Key,TextWrapping=TextWrapping.Wrap,FontSize=11,Foreground=AppTheme.Muted,Margin=new Thickness(0,4,0,0)});
            var content=new DockPanel();var icon=new Image{Source=GetAppIcon(item.Key),Width=32,Height=32,VerticalAlignment=VerticalAlignment.Center};DockPanel.SetDock(icon,Dock.Left);content.Children.Add(icon);content.Children.Add(labels);
            var check=new CheckBox{Content=content,IsChecked=selected.Contains(item.Key),HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center,Padding=new Thickness(8)};
            var card=new Border{Child=check,Background=AppTheme.Panel,BorderBrush=selected.Contains(item.Key)?AppTheme.Accent:AppTheme.Border,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(10),Padding=new Thickness(12),Margin=new Thickness(0,0,0,8)};
            check.Click+=(_,_)=>{if(check.IsChecked==true)selected.Add(item.Key);else selected.Remove(item.Key);card.BorderBrush=selected.Contains(item.Key)?AppTheme.Accent:AppTheme.Border;summary.Text=$"{selected.Count} selected | {shown} shown";if(selectedOnly.IsChecked==true)Render();};rows.Children.Add(card);
        }
        if(shown==0)rows.Children.Add(new TextBlock{Text="No matching applications. Clear the search or browse to add one.",TextWrapping=TextWrapping.Wrap,Foreground=AppTheme.Muted,Margin=new Thickness(8,24,8,24)});
        summary.Text=$"{selected.Count} selected | {shown} shown";
    }
}
