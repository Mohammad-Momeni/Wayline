using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
namespace Wayline;
internal static class ProfileLabelTemplate {
 internal static DataTemplate Create(){var label=new FrameworkElementFactory(typeof(TextBlock));label.SetBinding(TextBlock.TextProperty,new Binding(nameof(Profile.Name)));label.SetValue(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis);return new DataTemplate{VisualTree=label};}
}
