using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace Wayline;

// Opt-in timings contain only phase names and durations, never profiles or credentials.
public static class StartupTrace
{
    static StartupTrace() { }
    static readonly Stopwatch clock = Stopwatch.StartNew();
    static readonly List<object> phases = [];
    static string? output;
    public static bool Enabled => output != null;
    public static void Start(string? path) { output = path; Mark("managed entry"); }
    public static void Mark(string phase)
    {
        if (Enabled) phases.Add(new { phase, milliseconds = Math.Round(clock.Elapsed.TotalMilliseconds, 2) });
    }
    public static void Finish()
    {
        if (output == null) return;
        File.WriteAllText(output, JsonSerializer.Serialize(phases, Store.Options));
        output = null;
    }
    public static void ProbeStartup(string path)
    {
        try { var state = WindowsStartup.ReadState(); File.WriteAllText(path, JsonSerializer.Serialize(new { state, milliseconds = clock.Elapsed.TotalMilliseconds })); }
        catch (Exception e) { File.WriteAllText(path, JsonSerializer.Serialize(new { exception = e.GetType().FullName, hresult = $"0x{e.HResult:X8}", milliseconds = clock.Elapsed.TotalMilliseconds })); Environment.ExitCode = 1; }
    }
}
