using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace Wayline;

internal static class TrayMenuTheme
{
    internal static void Apply(ContextMenu menu)
    {
        menu.Background = AppTheme.Panel; menu.Foreground = AppTheme.Text; menu.BorderBrush = AppTheme.Border;
        menu.FontFamily = new System.Windows.Media.FontFamily("Segoe UI"); menu.FontSize = 13;
        menu.Resources["TraySurface"] = AppTheme.Panel;
        menu.Resources["TrayInk"] = AppTheme.Text;
        menu.Resources["TrayMuted"] = AppTheme.Muted;
        menu.Resources["TrayBorder"] = AppTheme.Border;
        menu.Resources["TrayHighlight"] = AppTheme.Highlight;
        menu.Resources["TrayAccent"] = AppTheme.Accent;
        // Own the entire template: the system template paints an unthemed icon gutter.
        menu.Template = (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="ContextMenu">
              <Border Background="{TemplateBinding Background}" BorderBrush="{TemplateBinding BorderBrush}" BorderThickness="1" CornerRadius="9" Padding="5">
                <ScrollViewer VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" MaxHeight="620">
                  <ItemsPresenter/>
                </ScrollViewer>
              </Border>
            </ControlTemplate>
            """);
        var item = new Style(typeof(MenuItem));
        item.Setters.Add(new Setter(Control.BackgroundProperty, AppTheme.Panel));
        item.Setters.Add(new Setter(Control.ForegroundProperty, AppTheme.Text));
        item.Setters.Add(new Setter(Control.TemplateProperty, (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="MenuItem">
              <Grid>
                <Border x:Name="row" Background="{TemplateBinding Background}" CornerRadius="5" Padding="10,8" MinWidth="200">
                  <Grid>
                    <Grid.ColumnDefinitions><ColumnDefinition Width="20"/><ColumnDefinition Width="*"/><ColumnDefinition Width="20"/></Grid.ColumnDefinitions>
                    <TextBlock x:Name="check" Text="✓" Foreground="{DynamicResource TrayAccent}" Visibility="Hidden" VerticalAlignment="Center"/>
                    <ContentPresenter Grid.Column="1" ContentSource="Header" RecognizesAccessKey="False" VerticalAlignment="Center" TextElement.Foreground="{TemplateBinding Foreground}"/>
                    <TextBlock x:Name="arrow" Grid.Column="2" Text="›" FontSize="18" HorizontalAlignment="Right" VerticalAlignment="Center" Visibility="Hidden" Foreground="{TemplateBinding Foreground}"/>
                  </Grid>
                </Border>
                <Popup x:Name="PART_Popup" IsOpen="{Binding IsSubmenuOpen, RelativeSource={RelativeSource TemplatedParent}}" Placement="Right" PlacementTarget="{Binding ElementName=row}" AllowsTransparency="True" Focusable="False" PopupAnimation="None">
                  <Border Background="{DynamicResource TraySurface}" BorderBrush="{DynamicResource TrayBorder}" BorderThickness="1" CornerRadius="9" Padding="5">
                    <ScrollViewer VerticalScrollBarVisibility="Auto" HorizontalScrollBarVisibility="Disabled" MaxHeight="560"><ItemsPresenter/></ScrollViewer>
                  </Border>
                </Popup>
              </Grid>
              <ControlTemplate.Triggers>
                <Trigger Property="HasItems" Value="True"><Setter TargetName="arrow" Property="Visibility" Value="Visible"/></Trigger>
                <Trigger Property="IsChecked" Value="True"><Setter TargetName="check" Property="Visibility" Value="Visible"/></Trigger>
                <Trigger Property="IsHighlighted" Value="True"><Setter TargetName="row" Property="Background" Value="{DynamicResource TrayHighlight}"/></Trigger>
                <Trigger Property="IsEnabled" Value="False"><Setter Property="Foreground" Value="{DynamicResource TrayMuted}"/><Setter TargetName="row" Property="Opacity" Value="0.6"/></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """)));
        menu.Resources[typeof(MenuItem)] = item;
        var separator = new Style(typeof(Separator));
        separator.Setters.Add(new Setter(Control.TemplateProperty, (ControlTemplate)XamlReader.Parse("""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Separator">
              <Border Height="1" Background="{DynamicResource TrayBorder}" Margin="10,5"/>
            </ControlTemplate>
            """)));
        menu.Resources[typeof(Separator)] = separator;
    }
}

internal sealed record TrayProfile(string Id, string Name, bool Selected);

internal static class TrayProfileOrder
{
    internal static List<TrayProfile> Build(IEnumerable<Profile> profiles, DesktopPreferences preferences, string? selectedId)
    {
        var all = profiles.ToList();
        var priority = new[] { selectedId ?? "" }.Concat(preferences.RecentProfileIds ?? []).Distinct().ToList();
        return all.OrderBy(p => { int index = priority.IndexOf(p.Id); return index < 0 ? int.MaxValue : index; })
            .Select(p => new TrayProfile(p.Id, p.Name, p.Id == selectedId)).ToList();
    }
}
