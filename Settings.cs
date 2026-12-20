// =====================================================================================
// Settings.cs - the plugin's few settings, kept in a small text file
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   %APPDATA%\SpaceEngineers2\PlanetMaps\settings.txt holds lines like:
//
//     key=Keyboard::Insert     the key that opens/closes the map (change it in the map's
//                              settings, or here; any key name the game uses)
//     fog=on                   on = fog of war; off = show the whole planet clearly
//     reveal=300               sensing range without a scanner (on foot, or a ship with no
//                              ore detector switched on), in metres. With scanners, their
//                              own range is used.
//
//   The file is small, read once, and every value is checked: anything odd is ignored and
//   the default used instead.
// =====================================================================================
namespace PlanetMaps;

internal static class Settings
{
    /// <summary>The map key used when nothing valid is saved.</summary>
    public const string DefaultKey = "Keyboard::Insert";
    private const int MaxFileBytes = 4096;           // a bigger settings.txt is ignored (it should be a few dozen bytes)

    // Settings are read from several threads (game, screen); Lock guards the values below.
    private static readonly object Lock = new();
    private static bool _loaded;
    private static string _key = DefaultKey;
    private static bool _fog = true;
    private static int _reveal = 300;

    /// <summary>Called with a short message when the file can't be read or written.</summary>
    public static Action<string>? Problem;

    private static string FilePath => Path.Combine(MapFiles.Root, "settings.txt");

    // Reading any setting loads the file first (once).
    public static string Key { get { Load(); lock (Lock) return _key; } }
    public static bool Fog { get { Load(); lock (Lock) return _fog; } }
    public static int RevealMetres { get { Load(); lock (Lock) return _reveal; } }

    /// <summary>Raised (on whichever thread changed it) after a setting changes.</summary>
    public static event Action? Changed;

    // Changing a setting stores it, rewrites settings.txt and tells listeners. Reveal range is kept within 50 m to 5 km.
    public static void SetKey(string key) { Load(); lock (Lock) _key = key; Save(); }
    public static void SetFog(bool on) { Load(); lock (Lock) _fog = on; Save(); }
    public static void SetReveal(int metres) { Load(); lock (Lock) _reveal = Math.Clamp(metres, 50, 5000); Save(); }

    /// <summary>Reads settings.txt once. Unknown lines and bad values are skipped, so the defaults stay.</summary>
    private static void Load()
    {
        lock (Lock)
        {
            if (_loaded)
                return;
            _loaded = true;
            try
            {
                var info = new FileInfo(FilePath);
                if (!info.Exists || info.Length > MaxFileBytes)
                    return;
                foreach (string raw in File.ReadAllLines(FilePath))
                {
                    int eq = raw.IndexOf('=');
                    if (eq <= 0) continue;
                    string name = raw[..eq].Trim().ToLowerInvariant(), value = raw[(eq + 1)..].Trim();
                    switch (name)
                    {
                        case "key" when IsKeyName(value): _key = value; break;
                        case "fog": _fog = !value.Equals("off", StringComparison.OrdinalIgnoreCase); break;
                        case "reveal" when int.TryParse(value, out int m) && m is >= 50 and <= 5000: _reveal = m; break;
                    }
                }
            }
            catch (Exception ex)
            {
                Problem?.Invoke($"settings.txt unreadable, using defaults ({ex.GetType().Name}).");
            }
        }
    }

    /// <summary>A plausible game key name, e.g. "Keyboard::Insert" (letters, digits only after the "::").</summary>
    public static bool IsKeyName(string s) =>
        s.Length < 48 && (s.StartsWith("Keyboard::", StringComparison.Ordinal) || s.StartsWith("Mouse::", StringComparison.Ordinal))
        && s[(s.IndexOf("::", StringComparison.Ordinal) + 2)..] is { Length: > 0 } k && k.All(char.IsLetterOrDigit);

    /// <summary>Writes all three settings back to settings.txt (best effort: a failure is logged and the setting still applies for this session).</summary>
    private static void Save()
    {
        string text;
        lock (Lock)
            text = $"key={_key}\nfog={(_fog ? "on" : "off")}\nreveal={_reveal}\n";
        try
        {
            Directory.CreateDirectory(MapFiles.Root);
            File.WriteAllText(FilePath, text);
        }
        catch (Exception ex)
        {
            Problem?.Invoke($"settings.txt couldn't be saved ({ex.GetType().Name}).");
        }
        Changed?.Invoke();
    }
}
