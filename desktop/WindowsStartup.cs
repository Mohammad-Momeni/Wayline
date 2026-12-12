using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Wayline;

public readonly record struct StartupState(bool Enabled, bool Administrator);

public static class WindowsStartup
{
    const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public static string Executable => Path.Combine(AppContext.BaseDirectory, "Wayline.exe");
    public static string Command => "\"" + Executable + "\" --startup";
    public static string UserSid => WindowsIdentity.GetCurrent().User!.Value;
    public static bool IsAdministrator => new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
    static string TaskName(string sid) => "Wayline-Startup-" + new SecurityIdentifier(sid).Value;
    static dynamic Scheduler()
    {
        var type = Type.GetTypeFromProgID("Schedule.Service") ?? throw new InvalidOperationException("Windows Task Scheduler is unavailable.");
        dynamic service = Activator.CreateInstance(type)!;
        service.Connect();
        return service;
    }
    static dynamic? FindTask(dynamic service, string sid)
    {
        return FindTask(() => {
            dynamic folder = service.GetFolder(@"\");
            return (object)folder.GetTask(TaskName(sid));
        });
    }
    // COM interop maps these HRESULTs to FileNotFoundException/DirectoryNotFoundException
    // on some machines. An absent task is a normal disabled state; permission errors are not.
    internal static object? FindTask(Func<object> lookup)
    {
        try { return lookup(); }
        catch (Exception e) when (e.HResult == unchecked((int)0x80070002) || e.HResult == unchecked((int)0x80070003) || e.HResult == unchecked((int)0x8004130F)) { return null; }
    }
    public static StartupState ReadState()
    {
        dynamic service = Scheduler();
        dynamic? task = FindTask(service, UserSid);
        if (task is not null) return new((bool)task.Enabled, true);
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        return new(string.Equals(key?.GetValue("Wayline") as string, Command, StringComparison.OrdinalIgnoreCase), false);
    }
    // XML uses an interactive logon token: no account password is saved, and no service/session-0 UI is created.
    public static string TaskXml(string executable, string sid)
    {
        sid = new SecurityIdentifier(sid).Value;
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        XElement E(string name, object value) => new(ns + name, value);
        return new XElement(ns + "Task", new XAttribute("version", "1.2"),
            E("RegistrationInfo", E("Description", "Start Wayline at sign-in with administrator privileges.")),
            E("Triggers", E("LogonTrigger", new object[] { E("Enabled", "true"), E("UserId", sid), E("Delay", "PT5S") })),
            E("Principals", new XElement(ns + "Principal", new XAttribute("id", "User"), E("UserId", sid), E("LogonType", "InteractiveToken"), E("RunLevel", "HighestAvailable"))),
            E("Settings", new object[] { E("MultipleInstancesPolicy", "IgnoreNew"), E("DisallowStartIfOnBatteries", "false"), E("StopIfGoingOnBatteries", "false"), E("StartWhenAvailable", "true"), E("Enabled", "true"), E("ExecutionTimeLimit", "PT0S") }),
            new XElement(ns + "Actions", new XAttribute("Context", "User"), E("Exec", new object[] { E("Command", executable), E("Arguments", "--startup"), E("WorkingDirectory", Path.GetDirectoryName(executable)!) }))).ToString();
    }
    // Elevation only configures this executable's fixed startup entry for the same account.
    // Reject alternate-account UAC so credentials/profiles cannot silently switch users.
    public static bool HandleHelper(string[] args)
    {
        if (args.Length < 2 || args[1] != "--configure-startup") return false;
        Environment.ExitCode = 1;
        try
        {
            if (args.Length != 4 || args[3] != UserSid || !IsAdministrator) throw new InvalidOperationException("Approve UAC with the same Windows account that runs Wayline.");
            if (args[2] is not ("admin" or "normal" or "off")) throw new ArgumentException("Invalid startup action.");
            Apply(args[2] != "off", args[2] == "admin");
            Environment.ExitCode = 0;
        }
        catch (Exception e) { System.Windows.MessageBox.Show(e.Message, "Wayline startup", System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error); }
        return true;
    }
    public static async Task ConfigureAsync(bool enabled, bool administrator)
    {
        var previous = await Task.Run(ReadState);
        if (previous == new StartupState(enabled, enabled && administrator) && (!enabled || await Task.Run(RegistrationMatchesExecutable))) return;
        if ((administrator && enabled || previous.Administrator) && !IsAdministrator)
        {
            var psi = new ProcessStartInfo(Executable) { UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory };
            psi.ArgumentList.Add("--configure-startup"); psi.ArgumentList.Add(!enabled ? "off" : administrator ? "admin" : "normal"); psi.ArgumentList.Add(UserSid);
            using var helper = Process.Start(psi) ?? throw new InvalidOperationException("Could not open startup configuration.");
            await helper.WaitForExitAsync();
            if (helper.ExitCode != 0) throw new InvalidOperationException("Startup was not changed. Approve administrator access using your own Windows account.");
        }
        else await Task.Run(() => Apply(enabled, administrator));
        var actual = await Task.Run(ReadState);
        if (actual != new StartupState(enabled, enabled && administrator)) throw new InvalidOperationException("Windows did not save the requested startup registration.");
    }
    static bool RegistrationMatchesExecutable()
    {
        dynamic service = Scheduler();
        dynamic? task = FindTask(service, UserSid);
        if (task == null) return true; // A matching Run entry was already checked by ReadState.
        return TaskMatchesExecutable((string)task.Xml, Executable, UserSid);
    }
    internal static bool TaskMatchesExecutable(string taskXml, string executable, string sid)
    {
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var xml = XDocument.Parse(taskXml);
        var exec = xml.Descendants(ns + "Exec").SingleOrDefault();
        var principal = xml.Descendants(ns + "Principal").SingleOrDefault();
        var logon = xml.Descendants(ns + "LogonTrigger").SingleOrDefault();
        return string.Equals(exec?.Element(ns + "Command")?.Value, executable, StringComparison.OrdinalIgnoreCase)
            && exec?.Element(ns + "Arguments")?.Value == "--startup"
            && string.Equals(exec?.Element(ns + "WorkingDirectory")?.Value, Path.GetDirectoryName(executable), StringComparison.OrdinalIgnoreCase)
            && principal?.Element(ns + "UserId")?.Value == sid
            && principal?.Element(ns + "LogonType")?.Value == "InteractiveToken"
            && principal?.Element(ns + "RunLevel")?.Value == "HighestAvailable"
            && logon?.Element(ns + "UserId")?.Value == sid;
    }
    static void Apply(bool enabled, bool administrator)
    {
        dynamic service = Scheduler();
        using var key = Registry.CurrentUser.CreateSubKey(KeyPath);
        if (enabled && administrator)
        {
            // Register first; a cancelled/failed elevation never deletes a working login entry.
            dynamic folder = service.GetFolder(@"\");
            folder.RegisterTask(TaskName(UserSid), TaskXml(Executable, UserSid), 6, UserSid, null, 3, null);
            key.DeleteValue("Wayline", false);
        }
        else
        {
            dynamic? previous = FindTask(service, UserSid);
            if (previous != null) service.GetFolder(@"\").DeleteTask(TaskName(UserSid), 0);
            if (enabled) key.SetValue("Wayline", Command, RegistryValueKind.String);
            else key.DeleteValue("Wayline", false);
        }
        if (key.GetValue("Routeweave") is string legacy && legacy.Contains("Routeweave.exe", StringComparison.OrdinalIgnoreCase)) key.DeleteValue("Routeweave", false);
    }
}
