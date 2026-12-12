using System.Globalization;
using System.Net;
using System.Text.Json.Serialization;
namespace Wayline;
public sealed class DomainRule {
 public string Domain {get;set;}="";
 public bool Subdomains {get;set;}
 public bool Enabled {get;set;}=true;
 public bool Regex {get;set;}
 public static string Normalize(string value,bool regex){if(!regex)return Normalize(value);ValidateRegex(value);return value;}
 public static void ValidateRegex(string value){
  if(value.Length is <1 or >1024||value.Any(c=>c<32||c>126))throw new ArgumentException("Use a regex of 1–1024 ASCII characters; international names use xn--.");
  bool escaped=false;for(int i=0;i<value.Length;i++){char c=value[i];if(escaped){if(!@"\.^$|?*+(){}[]dDsSwWbB-".Contains(c))throw new ArgumentException("Unsupported regex escape; backreferences are not supported.");escaped=false;}else if(c=='\\')escaped=true;else if(c=='('&&i+1<value.Length&&value[i+1]=='?'&&!value[i..].StartsWith("(?:"))throw new ArgumentException("Lookarounds and inline flags are not supported.");}
  foreach(System.Text.RegularExpressions.Match repeat in System.Text.RegularExpressions.Regex.Matches(value,@"\{(\d+)(?:,(\d*))?\}"))foreach(var index in new[]{1,2})if(repeat.Groups[index].Success&&repeat.Groups[index].Value.Length>0&&(!int.TryParse(repeat.Groups[index].Value,out int count)||count>1000))throw new ArgumentException("Regex repetition counts must not exceed 1000.");
  _=new System.Text.RegularExpressions.Regex(@"\A(?:"+value+@")\z",System.Text.RegularExpressions.RegexOptions.IgnoreCase|System.Text.RegularExpressions.RegexOptions.CultureInvariant|System.Text.RegularExpressions.RegexOptions.NonBacktracking);
 }
 public static string Normalize(string value){value=value.Trim();if(IPAddress.TryParse(value,out var ip)&&!value.Contains('%'))return ip.MapToIPv6().IsIPv4MappedToIPv6?ip.MapToIPv4().ToString():ip.ToString();if(value.Contains('/')){var parts=value.Split('/');if(parts.Length!=2||!IPAddress.TryParse(parts[0],out var network)||parts[0].Contains('%')||!int.TryParse(parts[1],out int bits)||bits<0||bits>(network.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork?32:128))throw new ArgumentException("Invalid IPv4/IPv6 CIDR range.");return network+"/"+bits;}if(value.EndsWith('.'))value=value[..^1];if(value.Length==0||value.Contains('/')||value.Contains(':')||value.Contains('*')||IPAddress.TryParse(value,out _))throw new ArgumentException("Enter a domain without a URL, port or IP address.");value=new IdnMapping{UseStd3AsciiRules=true}.GetAscii(value).ToLowerInvariant();if(value.Length>253||value.Split('.').Any(p=>p.Length==0||p.Length>63||p.StartsWith('-')||p.EndsWith('-')))throw new ArgumentException("Invalid domain name.");return value;}
}
public sealed class DomainPolicy {
 public string Mode {get;set;}="all";
 List<DomainRule> rules=[];
 public List<DomainRule> Rules {get=>rules;set=>rules=value?.Where(r=>r!=null).ToList()??[];}
 [JsonIgnore] public bool Active=>(Mode=="include"||Mode=="exclude")&&Rules.Any(r=>r.Enabled);
 [JsonIgnore] public string Summary=>(Active?Mode=="include"?"Only listed":"Bypass listed":"Off")+$" · {Rules.Count(r=>r.Enabled)} enabled";
}
