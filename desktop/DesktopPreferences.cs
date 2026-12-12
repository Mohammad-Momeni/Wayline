using System.IO;
using System.Text.Json;

namespace Wayline;

// These are local application preferences, deliberately separate from exported VPN profiles.
public sealed class DesktopPreferences
{
    List<ShortcutBinding> shortcuts=[new(){Action="Disconnect selected",Gesture="Ctrl+Shift+D"},new(){Action="Traffic monitor",Gesture="Ctrl+Shift+M"},new(){Action="Logs",Gesture="Ctrl+Shift+L"}];
    public List<ShortcutBinding> Shortcuts{get=>shortcuts;set=>shortcuts=value?.Where(v=>v!=null).ToList()??[];}
    public bool MonitorTraffic{get;set;}=true;
    public bool CloseToTray { get; set; } = true;
    public bool MinimizeToTray { get; set; }
    public bool StartMinimized { get; set; }
    public string VpnConflict { get; set; } = "refuse";
    public bool AutoConnect { get; set; }
    public List<string> RecentProfileIds { get; set; } = [];
    public string LastProfileId { get; set; } = "";
    public static string FilePath => Path.Combine(Store.DirectoryPath, "desktop-settings.json");
    public static DesktopPreferences Load()
    {
        if (!File.Exists(FilePath)) return new();
        try { return JsonSerializer.Deserialize<DesktopPreferences>(File.ReadAllText(FilePath), Store.Options) ?? new(); }
        catch (JsonException) { return new(); }
    }
    public void Save()
    {
        Directory.CreateDirectory(Store.DirectoryPath);
        string temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Store.Options));
        File.Move(temp, FilePath, true);
    }
    public void RecordConnection(string id)
    {
        RecentProfileIds = new[] { id }.Concat(RecentProfileIds ?? []).Where(x => !string.IsNullOrEmpty(x)).Distinct().Take(20).ToList();
        Save();
    }
    public static string? AutoConnectProblem(Profile? profile, string password)
    {
        if (profile == null) return "Select and save a VPN profile first.";
        if (profile.MainVpnEnabled && (string.IsNullOrWhiteSpace(profile.Gateway) || string.IsNullOrWhiteSpace(profile.Username))) return "Save a gateway and username in the selected profile.";
        if (profile.MainVpnEnabled && (!profile.RememberPassword || string.IsNullOrEmpty(password))) return "Save the VPN password for this Windows account first.";
        foreach (var hop in profile.Before.Concat(profile.After).Where(h => h.Enabled && h.Type != "xray"))
            if (hop.Username.Length > 0 && (!hop.RememberPassword || hop.Password.Length == 0)) return "Save the password for each enabled authenticated proxy hop.";
        return null;
    }
}
