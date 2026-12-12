using System.IO;
namespace Wayline;
internal static class BundledRuntime {
 internal static string ResolveXray(string path,string? bundledPath=null) {
  string bundled=bundledPath??Path.Combine(AppContext.BaseDirectory,"engine","xray.exe");
  // Only relocate Wayline's own packaged runtime. Preserve custom executables.
  string normalized=path.Replace('\\','/');
  bool packaged=System.Text.RegularExpressions.Regex.IsMatch(normalized,@"(?i)/Wayline(?:-[^/]+)?/engine/xray\.exe$");
  if(string.IsNullOrEmpty(path)||packaged){
   if(!File.Exists(bundled))throw new FileNotFoundException("Bundled Xray is missing. Extract the entire current release before connecting.",bundled);
   return bundled;
  }
  return path;
 }
 internal static string PersistXray(string path){
  if(string.IsNullOrEmpty(path))return "";
  string bundled=Path.Combine(AppContext.BaseDirectory,"engine","xray.exe");
  if(string.Equals(Path.GetFullPath(path),Path.GetFullPath(bundled),StringComparison.OrdinalIgnoreCase)||System.Text.RegularExpressions.Regex.IsMatch(path.Replace('\\','/'),@"(?i)/Wayline(?:-[^/]+)?/engine/xray\.exe$"))return "";
  return path;
 }
}
