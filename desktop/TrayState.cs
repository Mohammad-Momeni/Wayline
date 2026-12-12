using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Wayline;
public sealed partial class TrayIcon{
 readonly Dictionary<string,IntPtr> stateIcons=[];
 static string StateKey(string text){text=text.ToLowerInvariant();if(text.Contains("disconnect")||text.Contains("no active"))return "off";if(text.Contains("not verified")||text.Contains("error")||text.Contains("failed"))return "warning";if(text.Contains("route responding"))return "ready";return "working";}
 IntPtr StateIcon(string text){string key=StateKey(text);if(stateIcons.TryGetValue(key,out var icon))return icon;var drawing=new DrawingVisual();using(var dc=drawing.RenderOpen()){dc.DrawImage(Imaging.CreateBitmapSourceFromHIcon(baseImage,Int32Rect.Empty,BitmapSizeOptions.FromWidthAndHeight(32,32)),new Rect(0,0,32,32));var color=key=="ready"?Color.FromRgb(62,216,167):key=="warning"?Color.FromRgb(255,131,85):key=="working"?Color.FromRgb(255,202,82):Color.FromRgb(130,143,158);dc.DrawEllipse(new SolidColorBrush(color),new Pen(new SolidColorBrush(Color.FromRgb(15,23,34)),2),new Point(25,25),6,6);}var bitmap=new RenderTargetBitmap(32,32,96,96,PixelFormats.Pbgra32);bitmap.Render(drawing);var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bitmap));using var stream=new MemoryStream();encoder.Save(stream);var bytes=stream.ToArray();icon=CreateIconFromResourceEx(bytes,(uint)bytes.Length,true,0x00030000,32,32,0);if(icon==IntPtr.Zero)return baseImage;stateIcons[key]=icon;return icon;}
 [DllImport("user32.dll",SetLastError=true)]static extern IntPtr CreateIconFromResourceEx(byte[] data,uint size,bool icon,uint version,int width,int height,uint flags);
}
