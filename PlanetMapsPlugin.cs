// =====================================================================================
// PlanetMapsPlugin.cs - the plugin's entry point and heartbeat
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   The game's plugin loader creates one PlanetMapsPlugin when the game starts. This file:
//     - starts a once-a-second timer;
//     - waits until the game engine is really running (the game starts twice, and only the
//       second process is the real one), then opens the log and switches the features on
//       (Game\Hooks.cs lists them);
//     - once a second, hands a small job to the game's own thread (so game data is only ever
//       touched there): refresh the world, then run the feature ticks;
//     - on shutdown, stops everything and saves the maps one last time.
//   It does no networking and never changes game files.
// =====================================================================================
using Keen.VRage.Core;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Library.Utils;
using SE2Core;

namespace PlanetMaps;

/// <summary>
/// SE2 prototype: PlanetMaps.
///
/// Planet Maps gives every planet and moon a map (terrain, fog of war, your trail and GPS
/// markers) that opens on a key press or from the terminal's Map section.
///
/// Layout (keeps game updates cheap - see the skill's "Surviving game updates"):
///   Game\      the ONLY code that touches the game: feature declarations + hooks (Game\Hooks.cs)
///              and reads/writes of game state. A game update means fixing this folder.
///   *.cs       the prototype's own logic, on plain data. No Keen.* namespaces except math.
///   SE2Core\   shared core, vendored from the skill (log, sessions, features, compat). Don't edit.
///
/// Load: SpaceEngineers2.exe "-plugins:C:\path\to\PlanetMaps.dll"
/// Log:  %APPDATA%\SpaceEngineers2\PlanetMaps\PlanetMaps*.log
/// </summary>
public class PlanetMapsPlugin : IPlugin, IDisposable
{
    private readonly Timer _timer;            // the once-a-second heartbeat (see Pump)
    private bool _installed;                // true once the log is open and the features are installed
    private int _tickQueued;                // 1 while a tick is waiting on the game's thread (so they never pile up)
    private volatile bool _disposed;

    public PlanetMapsPlugin(PluginHost host)
    {
        // Keep the constructor tiny. The game relaunches itself once at startup, so this runs in
        // a bootstrapper process too, long before the engine or Avalonia exist. Never patch,
        // bind ports or touch game/Avalonia types here.
        _timer = new Timer(_ => Pump(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1));
    }

    /// <summary>The heartbeat (runs on a thread-pool thread): installs once the engine is up, then queues the 1 Hz tick onto the game's thread. Never throws.</summary>
    private void Pump()
    {
        try
        {
            // Only the process that brings up the engine gets past this check.
            if (!_disposed && VRageCore.HasValue)
            {
                if (!_installed)
                {
                    _installed = true;
                    Log.Init("PlanetMaps");
                    DeleteOldLogs();
                    Log.Write($"Plugin loaded (v{typeof(PlanetMapsPlugin).Assembly.GetName().Version}).");
                    MapState.Log = Log.Write;
                    MapFiles.Problem = Log.Write;
                    Settings.Problem = Log.Write;
                    MapView.Log = Log.Write;
                    // Declares every feature, checks all its game hooks/members exist, then patches
                    // only the features that are complete. Logs one ON/OFF line per feature.
                    try { Feature.InstallAll(new HarmonyLib.Harmony("se2.PlanetMaps".ToLowerInvariant())); }
                    catch (Exception ex) { Log.Write($"Install failed: {ex}"); }
                }

                // Game state is only safe to touch on the engine thread: queue a 1 Hz tick there.
                if (Interlocked.CompareExchange(ref _tickQueued, 1, 0) == 0)
                {
                    Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() =>
                    {
                        Interlocked.Exchange(ref _tickQueued, 0);
                        if (_disposed)
                            return;
                        try { Sessions.Refresh(); }
                        catch (Exception ex) { Log.Write($"Session refresh failed: {ex.Message}"); }
                        global::PlanetMaps.Game.Hooks.Tick();
                    });
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Pump error: {ex.Message}");
        }
        if (_installed)
            Log.Flush();
    }

    /// <summary>Keeps only the 10 newest log files of this plugin (the one just opened counts as one).</summary>
    private static void DeleteOldLogs()
    {
        try
        {
            string? dir = Path.GetDirectoryName(Log.Path);
            if (dir == null)
                return;
            foreach (var f in new DirectoryInfo(dir).GetFiles("PlanetMaps_*.log")
                         .OrderByDescending(x => x.LastWriteTimeUtc).Skip(10))
                f.Delete();
        }
        catch (Exception ex)
        {
            Log.Write($"Could not delete old logs: {ex.Message}");
        }
    }

    /// <summary>Game is closing: stop the timer and the map key, then save fog and trails one last time.</summary>
    public void Dispose()
    {
        _disposed = true;
        global::PlanetMaps.Game.Tracker.Stopping = true;
        _timer.Dispose();
        // The game is closing: save the fog of war and trails one last time.
        try { if (_installed) { global::PlanetMaps.Game.MapKey.Unhook(); MapState.SaveAll(catchUp: true); Log.Write("Maps saved."); } }
        catch (Exception ex) { Log.Write($"Final save failed: {ex.Message}"); }
        Log.Close();
    }
}
