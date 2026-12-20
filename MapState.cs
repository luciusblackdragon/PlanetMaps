// =====================================================================================
// MapState.cs - what the plugin knows right now, shared between threads (no game code)
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   The game side (Game\) fills this in: which planets exist, where you are, your GPS
//   markers. The map screen reads it. This file also:
//     - fills in terrain a little at a time when the game side hands it a way to ask the
//       game for one point ("FillStep"), always stopping within a small time budget so the
//       game never stutters;
//     - loads terrain already saved on disk (on a background thread, never the game's);
//     - notes your route while the map is closed, and clears the fog along it only when the
//       map is opened (or the world closes);
//     - saves the fog of war every minute and when the game closes;
//     - keeps memory use bounded by dropping terrain tiles not looked at recently (they are
//       on disk and come back instantly).
// =====================================================================================
using System.Collections.Concurrent;
using System.Diagnostics;

namespace PlanetMaps;

/// <summary>Where you are on a planet.</summary>
internal sealed record PlayerSpot(string PlanetKey, double Lat, double Lon, double AltitudeMetres, double Heading);

/// <summary>One of your GPS markers, placed on a planet.</summary>
internal sealed record MapMarker(string PlanetKey, double Lat, double Lon, string Name, byte R, byte G, byte B, bool Waypoint);

/// <summary>A "put a GPS marker here" request from the map screen.</summary>
internal sealed record MarkRequest(string PlanetKey, double Lat, double Lon, string Name);

internal static class MapState
{
    // Most terrain tiles kept in memory per planet; older unused ones are dropped (see TrimMemory).
    private const int MaxTilesInMemory = 320;      // ~60 MB
    // How long a request for a tile stays alive unless the map asks again.
    private static readonly TimeSpan WantedFor = TimeSpan.FromSeconds(15);

    /// <summary>Every planet in the current world that has a map, by its private key.</summary>
    public static readonly ConcurrentDictionary<string, PlanetMap> Planets = new();

    // The latest player position and GPS markers, replaced whole (never edited in place),
    // so the game's thread can write and the screen can read without locks.
    private static volatile PlayerSpot? _player;
    private static volatile MapMarker[] _markers = Array.Empty<MapMarker>();

    public static PlayerSpot? Player { get => _player; set => _player = value; }
    public static MapMarker[] Markers { get => _markers; set => _markers = value ?? Array.Empty<MapMarker>(); }

    /// <summary>"Add a GPS marker" clicks waiting for the game's thread to carry them out.</summary>
    public static readonly ConcurrentQueue<MarkRequest> MarkRequests = new();

    private static int _openViews;
    /// <summary>Is a map screen open? Terrain is only worked out while one is.</summary>
    public static bool ViewOpen => Volatile.Read(ref _openViews) > 0;
    public static void ViewOpened() { Interlocked.Increment(ref _openViews); CatchUpLater(); }
    public static void ViewClosed() { if (Interlocked.Decrement(ref _openViews) < 0) Interlocked.Exchange(ref _openViews, 0); }

    private static readonly object RevealLock = new();

    /// <summary>
    /// Where you went while the map was closed: just the route (start, end and how far your
    /// sensors reached), noted in a list. Nothing is worked out or drawn until the map is
    /// opened (or the world closes and the fog is saved), so a closed map costs nothing.
    /// </summary>
    private static readonly ConcurrentQueue<(PlanetMap Map, double Lat1, double Lon1, double Lat2, double Lon2, double Scan, double Seen)> Route = new();
    private const int MaxRouteLegs = 3_600;        // about an hour of flying: catch up then, so it never piles up
    private static int _catchingUp;

    /// <summary>Clears fog along a path: straight away (in the background) if the map is open, otherwise later.</summary>
    public static void RevealLater(PlanetMap map, double lat1, double lon1, double lat2, double lon2, double scanMetres, double seenMetres)
    {
        Route.Enqueue((map, lat1, lon1, lat2, lon2, scanMetres, seenMetres));
        if (ViewOpen || Route.Count > MaxRouteLegs)
            CatchUpLater();
    }

    /// <summary>Works through the noted route on a background thread (one at a time).</summary>
    public static void CatchUpLater()
    {
        if (Route.IsEmpty || Interlocked.Exchange(ref _catchingUp, 1) == 1)
            return;
        System.Threading.Tasks.Task.Run(() =>
        {
            try { CatchUp(); }
            catch (Exception ex) { Log?.Invoke($"Fog update failed: {ex.GetType().Name}"); }
            finally { Interlocked.Exchange(ref _catchingUp, 0); }
        });
    }

    /// <summary>Clears the fog along everything in the noted route, now, on this thread.</summary>
    private static void CatchUp()
    {
        int n = 0;
        lock (RevealLock)
            while (Route.TryDequeue(out var leg))
            {
                leg.Map.RevealPath(leg.Lat1, leg.Lon1, leg.Lat2, leg.Lon2, leg.Scan, leg.Seen);
                n++;
            }
        if (n > 0) Changed();
    }

    private static long _version;
    /// <summary>Goes up whenever something on the map may have changed (the screen redraws then).</summary>
    public static long Version => Interlocked.Read(ref _version);
    public static void Changed() => Interlocked.Increment(ref _version);

    /// <summary>Short messages for the log (no names or positions).</summary>
    public static Action<string>? Log;

    // Tiles currently being read from disk, so the same tile isn't read twice at once.
    private static readonly ConcurrentDictionary<(string, TileKey), bool> Loading = new();
    private static readonly Stopwatch Clock = Stopwatch.StartNew();
    /// <summary>Milliseconds since the plugin started (a steady clock for "last used" times).</summary>
    public static long Now => Clock.ElapsedMilliseconds;

    // ---------------------------------------------------------------- planets

    /// <summary>Gets the map for a planet, creating it (and loading its saved fog) the first time.</summary>
    public static PlanetMap Planet(PlanetInfo info)
    {
        if (Planets.TryGetValue(info.Key, out var existing))
            return existing;
        var map = new PlanetMap(info);
        if (!Planets.TryAdd(info.Key, map))
            return Planets[info.Key];
        MapFiles.LoadFog(map);
        Changed();
        Log?.Invoke($"Planet map ready (terrain detail levels 0-{map.MaxLevel}, fog level {map.FogLevel}, {map.Fog.Count} fog tiles, {map.Trail().Length} trail points loaded).");
        return map;
    }

    // ---------------------------------------------------------------- terrain requests

    /// <summary>
    /// The map wants this tile. If it's in memory, nothing to do. Otherwise try the disk cache
    /// in the background; if it isn't there, it's queued for asking the game.
    /// </summary>
    public static void Request(PlanetMap map, TileKey key)
    {
        long now = Now;
        if (map.Terrain.TryGetValue(key, out var t))
        {
            t.LastUsed = now;
            if (!t.Done) map.Want(key, now);
            return;
        }
        if (map.Wanted.ContainsKey(key))
        {
            map.Want(key, now);
            return;
        }
        if (!Loading.TryAdd((map.Info.Key, key), true))
            return;
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                var tile = MapFiles.LoadTile(map, key);
                if (tile != null)
                {
                    tile.LastUsed = Now;
                    map.Terrain.TryAdd(key, tile);
                    Changed();
                }
                else
                    map.Want(key, Now);
            }
            finally { Loading.TryRemove((map.Info.Key, key), out _); }
        });
    }

    /// <summary>
    /// Asks the game for terrain for up to <paramref name="budgetMs"/> milliseconds, newest
    /// requests first. Runs on the game's thread; <paramref name="sample"/> asks the game for
    /// (height above the lowest ground in metres, biome) at a latitude/longitude.
    /// Returns how many points were asked.
    /// </summary>
    public static int FillStep(PlanetMap map, Func<double, double, (double Height, byte Biome)> sample, double budgetMs)
    {
        long start = Stopwatch.GetTimestamp();
        long budget = (long)(budgetMs * Stopwatch.Frequency / 1000);
        long now = Now;
        int asked = 0;

        while (Stopwatch.GetTimestamp() - start < budget)
        {
            // The most recently wanted tile; forget wishes nobody has repeated for a while.
            TileKey? best = null;
            long bestTime = long.MinValue;
            foreach (var (key, when) in map.Wanted)
            {
                if (now - when > WantedFor.TotalMilliseconds && key.Level > 0)
                {
                    map.Wanted.TryRemove(key, out _);
                    continue;
                }
                // Level 0 (the whole planet) first if it's not done, so there's always a full map.
                long score = key.Level == 0 ? long.MaxValue : when;
                if (score > bestTime) { bestTime = score; best = key; }
            }
            if (best is not { } k)
                break;

            var tile = map.Terrain.GetOrAdd(k, _ => new TerrainTile());
            tile.LastUsed = now;
            int level = k.Level;
            int baseX = k.X * MapGeo.TileSize, baseY = k.Y * MapGeo.TileSize;
            while (!tile.Done && Stopwatch.GetTimestamp() - start < budget)
            {
                for (int n = 0; n < 32 && !tile.Done; n++)
                {
                    int i = tile.Filled;
                    int cx = baseX + i % MapGeo.TileSize, cy = baseY + i / MapGeo.TileSize;
                    var (h, b) = sample(MapGeo.Lat(level, cy), MapGeo.Lon(level, cx));
                    tile.Biome[i] = b;
                    tile.Height[i] = map.EncodeHeight(double.IsFinite(h) ? h : 0);
                    tile.Filled = i + 1;
                    asked++;
                }
            }
            if (tile.Done)
            {
                map.Wanted.TryRemove(k, out _);
                System.Threading.Tasks.Task.Run(() => MapFiles.SaveTile(map, k, tile));
            }
        }
        return asked;
    }

    /// <summary>Drops terrain tiles that haven't been looked at for a while (they're saved on disk).</summary>
    public static void TrimMemory()
    {
        foreach (var map in Planets.Values)
        {
            int over = map.Terrain.Count - MaxTilesInMemory;
            if (over <= 0)
                continue;
            foreach (var (key, _) in map.Terrain.Where(p => p.Value.Done && p.Key.Level > 0)
                         .OrderBy(p => p.Value.LastUsed).Take(over).ToList())
                map.Terrain.TryRemove(key, out _);
        }
    }

    // ---------------------------------------------------------------- saving

    /// <summary>Saves the fog and trail of every planet that changed.</summary>
    public static void SaveAll() => SaveAll(catchUp: false);

    /// <summary>
    /// Saves the fog and trail of every planet that changed. With <paramref name="catchUp"/>
    /// (leaving the world or closing the game), the route noted while the map was closed is
    /// worked through first, so none of it is lost.
    /// </summary>
    public static void SaveAll(bool catchUp)
    {
        if (catchUp)
            CatchUp();
        lock (RevealLock) { }   // let a fog update that's under way finish first
        foreach (var map in Planets.Values)
            if (map.FogDirty)
                MapFiles.SaveFog(map);
    }

    /// <summary>Leaving a world: save everything and forget it.</summary>
    public static void Reset()
    {
        SaveAll(catchUp: true);
        Planets.Clear();
        Player = null;
        Markers = Array.Empty<MapMarker>();
        while (MarkRequests.TryDequeue(out _)) { }
    }
}
