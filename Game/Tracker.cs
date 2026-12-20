// =====================================================================================
// Game\Tracker.cs - watches where you are and asks the game about planet terrain
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   Once a second (piggy-backing on the game's own "draw the GPS markers" step, which
//   already knows who the local player is) this:
//     - notes every planet in the world, so each gets a map;
//     - works out where you are on the nearest planet and notes the route from where you
//       were a second ago (and how far your sensors reach). While the map is CLOSED that's
//       all: the note is tiny. The fog of war along the route is only cleared when you open
//       the map (or when the world closes, so it can be saved) - nothing is redrawn or
//       worked out in the background while you're flying;
//     - adds to your trail;
//     - while the map is open: copies your GPS markers (name, colour, position) for it;
//     - carries out "add a GPS marker here" requests from the map screen.
//
//   Separately, while the map is open, every game frame it asks the game for terrain points
//   for the map - for under a millisecond, so the game never stutters - until the parts of
//   the map you're looking at are filled in.
//
//   Nothing here changes the game; it only reads (and adds markers when you ask).
// =====================================================================================
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Keen.Game2.Client.GameSystems.GPS;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.GPS;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Keen.VRage.Voxels.Components;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Water.Components;
using SE2Core;

namespace PlanetMaps.Game;

internal static class Tracker
{
    /// <summary>Further than this above a planet's highest ground, you're "in space", not over it.</summary>
    private const double OverPlanetMetres = 40_000;
    /// <summary>A GPS marker more than this above the ground under it isn't "on" the planet (it's in the sky or space).</summary>
    private const double MarkerAboveGroundMetres = 1_000;
    /// <summary>
    /// Most time spent asking the game for terrain each frame - and only while the map is open
    /// (terrain isn't needed otherwise). Small, so flying with the map open stays smooth.
    /// </summary>
    private const double SampleBudgetMs = 0.75;
    private static long _nextMarkers;            // next time (ms) to re-read the GPS markers

    private static Feature _feature = null!;       // the "Mapping" feature: everything here runs inside its Run(), so an error switches only it off

    // Private fields of the game's GPS marker renderer, found by name when the feature is checked.
    private static FieldInfo? _players, _playerData, _config;
    private static FieldInfo? _waterHeights;       // PlanetaryWaterComponent._biomeToWaterHeight (optional)

    private static Session? _session;             // the world we are tracking (a new one means: save and start afresh)
    private static long _nextTrack;               // next time (ms) for the once-a-second step
    // Where you were a second ago (for the route), and the last trail point added.
    private static (string Key, double Lat, double Lon)? _last;
    private static (double Lat, double Lon)? _lastTrail;

    /// <summary>Planets in this world, by map key: the game's planet and its position.</summary>
    private static readonly Dictionary<string, PlanetTrackerSessionComponent.Planet> Live = new();
    private static readonly object LiveLock = new();

    private static int _loopRunning;               // 1 while the terrain loop is queued (set with Interlocked)
    private static long _sampled, _sampleTicks, _nextStats;
    private static bool _loggedPlayer, _loggedMarkers, _loggedSampling;

    /// <summary>Tells the plugin which game method to hook (after the GPS markers are drawn) and which game members must exist.</summary>
    public static void Declare(Feature f)
    {
        _feature = f;
        f.Postfix(typeof(GPSMarkerRenderSessionComponent), "DrawHUDMarkers", typeof(Tracker), nameof(DrawPostfix));
        _players = f.NeedField(typeof(GPSMarkerRenderSessionComponent), "_players");
        _playerData = f.NeedField(typeof(GPSMarkerRenderSessionComponent), "_playerData");
        _config = f.NeedField(typeof(GPSMarkerRenderSessionComponent), "_configuration");
        _waterHeights = Bind.Field(typeof(PlanetaryWaterComponent), "_biomeToWaterHeight", out _);
    }

    // ---------------------------------------------------------------- once a second

    private static void DrawPostfix(GPSMarkerRenderSessionComponent __instance)
    {
        // This runs every frame: check the clock first, so the other 59 frames a second cost nothing.
        long now = Environment.TickCount64;
        if (now < _nextTrack)
            return;
        _nextTrack = now + 1000;
        _feature.Run(() => Track(__instance, now));
    }

    /// <summary>The once-a-second step, on the game's thread: notices world changes, planets, your position, markers and marker requests.</summary>
    private static void Track(GPSMarkerRenderSessionComponent __instance, long now)
    {
        Sessions.Refresh();
        if (Sessions.Client is not { } session)
            return;
        if (!ReferenceEquals(session, _session))
        {
            // A different world (or the first one): save the old maps and start afresh.
            if (_session != null) Log.Write("World changed - maps saved.");
            MapState.Reset();
            lock (LiveLock) Live.Clear();
            _session = session;
            _last = null;
            _lastTrail = null;
        }

        if (_players!.GetValue(__instance) is not ClientPlayersSessionComponent players || players.LocalPlayerController is not { } controller)
            return;
        var tracker = session.TryGet<PlanetTrackerSessionComponent>();
        if (tracker == null)
            return;

        NotePlanets(tracker);
        TrackPlayer(tracker, controller);
        // GPS markers are only needed on the map: read them while it's open (once a second).
        if (MapState.ViewOpen && now >= _nextMarkers)
        {
            _nextMarkers = now + 1000;
            ReadMarkers(__instance, players, tracker);
        }
        DoMarkRequests(__instance, session);
        StartLoop();
    }

    /// <summary>Makes sure every planet in the world has a map.</summary>
    private static void NotePlanets(PlanetTrackerSessionComponent tracker)
    {
        foreach (var planet in tracker.Planets)
        {
            if (planet.Lifetime.IsInvalidOrExpired)
                continue;
            var c = planet.Component;
            string key = KeyFor(c);
            lock (LiveLock)
            {
                if (Live.ContainsKey(key)) { Live[key] = planet; continue; }
                Live[key] = planet;
            }
            MapState.Planet(ReadInfo(key, c));
        }
    }

    /// <summary>A private id for a planet: a scramble of its game id and seed (no names).</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<VoxelPlanetComponent, string> Keys = new();

    private static string KeyFor(VoxelPlanetComponent c) => Keys.GetValue(c, MakeKey);

    private static string MakeKey(VoxelPlanetComponent c)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{c.Id:N}:{c.Seed}"));
        return Convert.ToHexString(hash, 0, 10).ToLowerInvariant();
    }

    /// <summary>Reads a planet's fixed facts from the game (radii, ocean, snow per biome). Optional parts fall back to "none" if the game changed.</summary>
    private static PlanetInfo ReadInfo(string key, VoxelPlanetComponent c)
    {
        double inner = c.AtmosphereRadius;           // the game's name; it's the lowest possible ground
        double range = Math.Max(1, c.RadiusWithMaxHills - inner);

        double ocean = 0;
        try
        {
            if (c.Entity.TryGet<PlanetaryWaterComponent>() is { } water
                && _waterHeights?.GetValue(water) is Dictionary<byte, float> heights && heights.ContainsKey(PlanetInfo.OceanBiome))
                ocean = water.OceanLevelRadius;
        }
        catch { }

        var snow = new float[256];
        try
        {
            if (c.Entity.TryGet<PlanetBiomeMapComponent>()?.Definition?.BiomeMap is { } biomes)
                for (int k = 0; k < 256; k++)
                    snow[k] = biomes.TryGetBiomeForKey((byte)k)?.SnowAmount ?? 0;
        }
        catch { }

        string name = "Planet";
        try { name = string.IsNullOrWhiteSpace(c.Name) ? name : c.Name; } catch { }
        return new PlanetInfo(key, name, inner, range, c.ZeroGroundRadius, ocean, snow);
    }

    private const double SeenAtLeastMetres = 1_500, SeenAtMostMetres = 12_000;

    /// <summary>Where you are; uncovers the map along your path since last time.</summary>
    private static void TrackPlayer(PlanetTrackerSessionComponent tracker, PlayerControllerComponent controller)
    {
        Vector3D pos = GPSMarkerHelpers.GetAnchorPosition(controller);
        if (tracker.TryGetClosestPlanet(pos) is not { } found || found.Planet.Lifetime.IsInvalidOrExpired)
        {
            MapState.Player = null;
            _last = null;
            return;
        }
        var planet = found.Planet;
        var c = planet.Component;
        string key = KeyFor(c);
        if (!MapState.Planets.TryGetValue(key, out var map))
            return;

        var local = WorldTransform.TransformInv(pos, planet.Transform);
        double dist = local.Length();
        var (lat, lon) = MapGeo.LatLon(local.X, local.Y, local.Z);
        if (dist - c.RadiusWithMaxHills > OverPlanetMetres)
        {
            MapState.Player = null;
            _last = null;
            return;
        }

        // Height above the ground right below you (one cheap question to the game).
        double ground = map.Info.BaseRadius;
        try { ground += c.QueryMaterialAndBiome(Point(map, lat, lon), 2, false).SampledHeight; } catch { }
        double altitude = Math.Max(0, dist - ground);

        double heading = MapState.Player?.Heading ?? 0;
        if (_last is { } prev && prev.Key == key && MapGeo.Angle(prev.Lat, prev.Lon, lat, lon) * map.Info.BaseRadius > 1)
            heading = MapGeo.Heading(prev.Lat, prev.Lon, lat, lon);
        // Only hand over a new position when it changed (the open map redraws its shapes when it does).
        var spot = new PlayerSpot(key, lat, lon, altitude, heading);
        if (spot != MapState.Player)
            MapState.Player = spot;

        // Uncovering the map, in two bands round you:
        //   SCANNED - what your sensors reach: the ore detectors (scanners) on the ship you
        //     are flying, or the fallback setting without any. It is a sphere round you, so
        //     the ground it reaches gets narrower the higher you are, and is nothing once you
        //     are higher than the range.
        //   SEEN - what you can see by eye: out to the horizon, which is further the higher
        //     you are. Never less than 1.5 km (you can see that far standing on a hill) and
        //     never more than 12 km (beyond that it is haze).
        double range = SensorRange(controller);
        double scan = altitude < range ? Math.Sqrt(range * range - altitude * altitude) : 0;
        double eyeHeight = Math.Max(2, altitude);
        double horizon = Math.Sqrt(2 * map.Info.BaseRadius * eyeHeight + eyeHeight * eyeHeight);
        double seen = Math.Clamp(horizon, SeenAtLeastMetres, SeenAtMostMetres);
        if (_last is { } p && p.Key == key && MapGeo.Angle(p.Lat, p.Lon, lat, lon) * map.Info.BaseRadius < 30_000)
            MapState.RevealLater(map, p.Lat, p.Lon, lat, lon, scan, seen);
        else
            MapState.RevealLater(map, lat, lon, lat, lon, scan, seen);    // first time, or after a jump: just here
        _last = (key, lat, lon);

        if (_lastTrail is not { } t || MapGeo.Angle(t.Lat, t.Lon, lat, lon) * map.Info.BaseRadius > 40)
        {
            map.AddTrailPoint(lat, lon);
            _lastTrail = (lat, lon);
        }

        if (!_loggedPlayer) { _loggedPlayer = true; Log.Write("Tracking the player over a planet (fog of war clearing)."); }

        // While the map is open, keep the area round you detailed, so it's sharp where you are.
        if (!MapState.ViewOpen)
            return;
        int level = Math.Min(map.MaxLevel, map.FogLevel);
        MapState.Request(map, new TileKey(level, MapGeo.Column(level, lon) / MapGeo.TileSize, MapGeo.Row(level, lat) / MapGeo.TileSize));

    }

    // Sensor range of what you're controlling, re-read every 15 seconds (blocks rarely change; a big ship takes a moment to look through).
    private static object? _rangeFor;
    private static double _range;
    private static long _nextRange;
    private static bool _loggedRange;

    /// <summary>
    /// How far you can sense: the longest range of any switched-on ore detector (scanner) on
    /// the ship you're controlling, or the fallback setting on foot / without one.
    /// </summary>
    private static double SensorRange(PlayerControllerComponent controller)
    {
        var top = controller.GetTopObservableEntity();
        long now = Environment.TickCount64;
        if (ReferenceEquals(top, _rangeFor) && now < _nextRange)
            return _range > 0 ? _range : Settings.RevealMetres;
        _rangeFor = top;
        _nextRange = now + 15000;
        double best = 0;
        int count = 0;
        try
        {
            if (top?.TryGet<CubeBlockComponent>()?.Grid is { GridClosing: false } grid)
                grid.VisitAllBlocksWithComponent<OreDetectorComponent>(d =>
                {
                    // Counts only if switched on and powered.
                    var power = d.Entity.TryGet<PowerableBlockComponent>();
                    bool on = power == null || (power.Enabled && power.Supplied);
                    if (on && float.IsFinite(d.Range) && d.Range > best) best = Math.Min(d.Range, 50_000);
                    count++;
                }, true);                    // include rotor/piston/hinge parts of the same ship
        }
        catch { best = 0; }
        _range = best;
        if (!_loggedRange) { _loggedRange = true; Log.Write($"Sensor range read ({count} scanner(s) on the controlled ship)."); }
        return _range > 0 ? _range : Settings.RevealMetres;
    }

    /// <summary>A point on the planet (its own frame) in the direction of a latitude/longitude.</summary>
    private static Vector3 Point(PlanetMap map, double lat, double lon)
    {
        var d = MapGeo.Direction(lat, lon);
        double r = map.Info.BaseRadius;
        return new Vector3((float)(d.X * r), (float)(d.Y * r), (float)(d.Z * r));
    }

    /// <summary>Copies your GPS markers for the map screen.</summary>
    private static void ReadMarkers(GPSMarkerRenderSessionComponent render, ClientPlayersSessionComponent players, PlanetTrackerSessionComponent tracker)
    {
        if (_playerData!.GetValue(render) is not IPerPlayerDataClient data || !data.IsReplicated)
            return;
        var markers = data.GetPerPlayerData<GPSMarkersData>(players.LocalPlayerIdentity)?.GPSMarkers;
        if (markers == null)
            return;
        var list = new List<MapMarker>();
        foreach (var m in markers)
        {
            if (m == null || m.Hidden)
                continue;
            if (tracker.TryGetClosestPlanet(m.Position) is not { } found || found.Planet.Lifetime.IsInvalidOrExpired)
                continue;
            var c = found.Planet.Component;
            var local = WorldTransform.TransformInv(m.Position, found.Planet.Transform);
            double dist = local.Length();
            // Only markers actually on the planet: no higher than its highest mountains plus a
            // little, and no more than a little above the ground right under them. Markers out
            // in space or in orbit are left off the map.
            if (dist - c.RadiusWithMaxHills > MarkerAboveGroundMetres)
                continue;
            var (lat, lon) = MapGeo.LatLon(local.X, local.Y, local.Z);
            string key = KeyFor(c);
            if (MapState.Planets.TryGetValue(key, out var map))
            {
                double ground = map.Info.BaseRadius;
                try { ground += c.QueryMaterialAndBiome(Point(map, lat, lon), 2, false).SampledHeight; } catch { }
                if (dist - ground > MarkerAboveGroundMetres)
                    continue;
            }
            string desc = m.Description ?? "";
            bool waypoint = desc.Contains("[igm", StringComparison.Ordinal) && desc.Contains("wp=1", StringComparison.Ordinal);
            string name = m.Name ?? "";
            list.Add(new MapMarker(key, lat, lon, name.Length > 48 ? name[..48] : name, m.Color.R, m.Color.G, m.Color.B, waypoint));
            if (list.Count >= 500) break;
        }
        // Only hand over a new list if something changed (the map redraws its shapes when it does).
        if (!list.SequenceEqual(MapState.Markers))
            MapState.Markers = list.ToArray();
        if (!_loggedMarkers) { _loggedMarkers = true; Log.Write($"GPS markers read for the map ({list.Count} on planets)."); }
    }

    /// <summary>"Add a GPS marker here" from the map screen.</summary>
    private static void DoMarkRequests(GPSMarkerRenderSessionComponent render, Session session)
    {
        while (MapState.MarkRequests.TryDequeue(out var req))
        {
            PlanetTrackerSessionComponent.Planet? planet;
            lock (LiveLock) Live.TryGetValue(req.PlanetKey, out planet);
            if (planet == null || planet.Lifetime.IsInvalidOrExpired || !MapState.Planets.TryGetValue(req.PlanetKey, out var found))
                continue;
            var map = found;
            if (_config!.GetValue(render) is not GPSMarkersConfiguration config)
                continue;
            double h = 0;
            try { h = planet.Component.QueryMaterialAndBiome(Point(map, req.Lat, req.Lon), 0, true).SampledHeight; } catch { }
            var d = MapGeo.Direction(req.Lat, req.Lon);
            double r = map.Info.BaseRadius + h + 3;       // just above the ground
            var world = WorldTransform.Transform(new Vector3D(d.X * r, d.Y * r, d.Z * r), planet.Transform);
            _ = GPSMarkersData.AddMarker(session, GPSMarkerParams.PlayerPlaced(req.Name, world, config));
            Log.Write("Added a GPS marker from the map.");
        }
    }

    // ---------------------------------------------------------------- every frame: terrain

    private static void StartLoop()
    {
        if (Volatile.Read(ref _loopRunning) != 0 || Stopping || !MapState.ViewOpen || MapState.Planets.Values.All(p => p.Wanted.IsEmpty))
            return;
        if (Interlocked.Exchange(ref _loopRunning, 1) != 0)
            return;                                   // started by another thread a moment ago
        Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(SampleFrame);
    }

    /// <summary>Set when the plugin is closing: the terrain loop stops at once.</summary>
    public static volatile bool Stopping;

    /// <summary>
    /// One frame's worth of terrain questions. It queues itself for the next frame only while
    /// there is still terrain to fill in and a world is loaded; otherwise it stops, and the
    /// once-a-second step starts it again when needed. (A loop that never stops would keep the
    /// game from shutting down cleanly.)
    /// </summary>
    private static void SampleFrame()
    {
        bool more = false;
        if (!Stopping && _feature.On && Sessions.Client != null && MapState.ViewOpen)
        {
            _feature.Run(() =>
            {
                // Most urgent planet first: the one you're on, then any with outstanding requests.
                string? here = MapState.Player?.PlanetKey;
                var map = here != null && MapState.Planets.TryGetValue(here, out var m) && !m.Wanted.IsEmpty
                    ? m : MapState.Planets.Values.FirstOrDefault(p => !p.Wanted.IsEmpty);
                if (map == null)
                    return;
                PlanetTrackerSessionComponent.Planet? planet;
                lock (LiveLock) Live.TryGetValue(map.Info.Key, out planet);
                if (planet == null || planet.Lifetime.IsInvalidOrExpired)
                    return;
                var c = planet.Component;
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                int n = MapState.FillStep(map, (lat, lon) =>
                {
                    var q = c.QueryMaterialAndBiome(Point(map, lat, lon), 2, false);
                    return (q.SampledHeight, q.BiomeKey);
                }, SampleBudgetMs);
                _sampled += n;
                _sampleTicks += System.Diagnostics.Stopwatch.GetTimestamp() - start;
                if (n > 0) MapState.Changed();
                if (n > 0 && !_loggedSampling) { _loggedSampling = true; Log.Write("Terrain sampling running."); }
                more = n > 0;
            });
        }
        if (!more)
        {
            Interlocked.Exchange(ref _loopRunning, 0);
            return;
        }
        try { Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(SampleFrame); }
        catch { Interlocked.Exchange(ref _loopRunning, 0); }
    }

    /// <summary>
    /// Once a second from the plugin (game thread): saves and forgets the maps after leaving a
    /// world, and once a minute logs the terrain speed, trims memory and saves.
    /// </summary>
    public static void Tick() => _feature.Run(() =>
    {
        StartLoop();    // in case the map was opened while the per-frame drawing step wasn't running
        if (Sessions.Client == null && !MapState.Planets.IsEmpty)
        {
            MapState.Reset();
            lock (LiveLock) Live.Clear();
            _session = null;
            Log.Write("Left the world - maps saved.");
            return;
        }
        long now = Environment.TickCount64;
        if (now < _nextStats)
            return;
        if (_sampled > 0)
        {
            double us = _sampleTicks * 1e6 / System.Diagnostics.Stopwatch.Frequency / _sampled;
            Log.Write($"Terrain: {_sampled} points in the last minute, {us:0.0} microseconds each.");
        }
        _sampled = 0;
        _sampleTicks = 0;
        _nextStats = now + 60_000;
        MapState.TrimMemory();
        // Once a minute, in the background: work the last minute's route into the fog (a few
        // dozen short legs - tiny) and save it, so nothing is lost if the game crashes.
        System.Threading.Tasks.Task.Run(() => MapState.SaveAll(catchUp: true));
    });
}
