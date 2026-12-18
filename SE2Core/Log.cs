// SE2Core - shared prototype core. VENDORED into each plugin's SE2Core\ folder.
// The original lives in the prototype-engineers skill (core\) and changes only with a skill update;
// scripts\update-core.ps1 then refreshes every project. Do not edit either copy.
//
// IN PLAIN ENGLISH
//   Writes the plugin's log file - a plain text diary of what the plugin did (features
//   ON/OFF, errors), used for troubleshooting. It is stored only on your PC, in
//   %APPDATA%\SpaceEngineers2\ImprovedGPSMarkers\, and is never sent anywhere.
//   PRIVACY: any mention of your Windows user folder or app-data folders (which contain
//   your Windows user name) is replaced with %USERPROFILE%, %APPDATA% or %LOCALAPPDATA%
//   before a line is written, so a log can be shared without revealing who you are.
//   (Local change: this privacy filter is specific to ImprovedGPSMarkers; keep it if the
//   core is ever refreshed from the prototype-engineers skill.)
using System.Collections.Concurrent;

namespace SE2Core;

/// <summary>
/// Thread-safe file log. Any thread may call <see cref="Write"/>; lines are queued and written by
/// <see cref="Flush"/> (the plugin's pump calls it), so game threads never wait on disk.
/// Output: %APPDATA%\SpaceEngineers2\&lt;Short&gt;\&lt;Short&gt;_&lt;time&gt;_&lt;pid&gt;.log - one file per process
/// (the game starts twice, so the newest file is the real game).
/// Never AllocConsole: a console window on the game's D3D12 present path can black-screen it.
/// </summary>
internal static class Log
{
    private static readonly ConcurrentQueue<string> Queue = new();
    private static readonly object WriterLock = new();
    private static StreamWriter? _writer;

    public static string Short { get; private set; } = "Plugin";
    public static string? Path { get; private set; }

    public static void Init(string shortName)
    {
        Short = shortName;
        try
        {
            string dir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers2", shortName);
            Directory.CreateDirectory(dir);
            Path = System.IO.Path.Combine(dir, $"{shortName}_{DateTime.Now:yyyyMMdd_HHmmss}_{Environment.ProcessId}.log");
            lock (WriterLock)
                _writer = new StreamWriter(Path, append: false) { AutoFlush = true };
        }
        catch
        {
            _writer = null; // logging is best-effort; never take down the game
        }
    }

    /// <summary>Queue a line. Prefixed with [Short] automatically.</summary>
    public static void Write(string message) => Queue.Enqueue($"{DateTime.Now:HH:mm:ss.fff} [{Short}] {Scrub(message)}");

    // Personal folders whose paths contain the Windows user name, and the placeholder each is
    // replaced with. Looked up once. The app-data folders come first because they can be moved
    // somewhere outside the user folder.
    private static readonly (string Path, string Placeholder)[] PrivateFolders = SafeFolders();

    private static (string, string)[] SafeFolders()
    {
        var list = new List<(string, string)>();
        void Add(Environment.SpecialFolder f, string placeholder)
        {
            try
            {
                string p = Environment.GetFolderPath(f).TrimEnd('\\', '/');
                if (p.Length >= 4) list.Add((p, placeholder));
            }
            catch { }
        }
        Add(Environment.SpecialFolder.ApplicationData, "%APPDATA%");
        Add(Environment.SpecialFolder.LocalApplicationData, "%LOCALAPPDATA%");
        Add(Environment.SpecialFolder.UserProfile, "%USERPROFILE%");
        return list.ToArray();
    }

    /// <summary>PRIVACY: replaces personal folder paths (which contain the user name) with placeholders.</summary>
    private static string Scrub(string message)
    {
        if (string.IsNullOrEmpty(message))
            return message;
        foreach (var (path, placeholder) in PrivateFolders)
        {
            message = message.Replace(path, placeholder, StringComparison.OrdinalIgnoreCase);
            message = message.Replace(path.Replace('\\', '/'), placeholder, StringComparison.OrdinalIgnoreCase);
        }
        return message;
    }

    public static void Flush()
    {
        lock (WriterLock)
        {
            while (Queue.TryDequeue(out var line))
            {
                try { _writer?.WriteLine(line); }
                catch { }
            }
        }
    }

    public static void Close()
    {
        Flush();
        lock (WriterLock)
        {
            try { _writer?.Dispose(); } catch { }
            _writer = null;
        }
    }
}
