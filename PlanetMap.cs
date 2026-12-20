// =====================================================================================
// PlanetMap.cs - everything the plugin knows about one planet (no game code)
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   For each planet there are three things:
//
//   TERRAIN   The whole planet's height and biome, asked from the game a little at a time
//             (the game can work these out anywhere, even far away). Kept in tiles at
//             several levels of detail, and saved to disk so it isn't asked for twice.
//
//   FOG       Which parts YOU have been near. Everything else is drawn darkened ("fog of
//             war"). This is the only part of the map that is really "yours".
//
//   TRAIL     A line of where you have been.
//
//   Several threads touch this at once (the game's thread fills it in, the map's drawing
//   thread reads it), so everything here is safe for that: tiles live in concurrent
//   dictionaries, and cells are only ever written once, from "unknown" to a value.
// =====================================================================================
using System.Collections.Concurrent;

namespace PlanetMaps;

/// <summary>Fixed facts about a planet, read from the game once.</summary>
/// <param name="Key">Private file-name-safe id (a hash, no names).</param>
/// <param name="Name">The planet's name as the game shows it (only shown on screen).</param>
/// <param name="BaseRadius">Radius of the lowest possible ground (metres); heights are measured from here.</param>
/// <param name="HeightRange">Highest possible ground above <paramref name="BaseRadius"/> (metres).</param>
/// <param name="SeaRadius">Radius of "sea level" (metres).</param>
/// <param name="OceanRadius">Radius of the water surface, or 0 if the planet has no oceans.</param>
/// <param name="SnowByBiome">How snowy each biome is (0..1), by biome number.</param>
internal sealed record PlanetInfo(string Key, string Name, double BaseRadius, double HeightRange,
    double SeaRadius, double OceanRadius, float[] SnowByBiome)
{
    /// <summary>The biome number the game uses for open ocean.</summary>
    public const byte OceanBiome = 200;
}

/// <summary>One square of terrain: heights and biomes for 256 x 256 cells.</summary>
internal sealed class TerrainTile
{
    public const int Cells = MapGeo.TileSize * MapGeo.TileSize;

    /// <summary>0 = not asked yet; otherwise 1 + height scaled to 1..65535 (see <see cref="PlanetMap.DecodeHeight"/>).</summary>
    public readonly ushort[] Height = new ushort[Cells];
    public readonly byte[] Biome = new byte[Cells];

    /// <summary>How many cells (in reading order) have been filled so far.</summary>
    public int Filled;
    public bool Done => Filled >= Cells;

    /// <summary>When the map last needed this tile (for dropping unused tiles from memory).</summary>
    public long LastUsed;
}

internal sealed class PlanetMap
{
    public readonly PlanetInfo Info;

    /// <summary>Most detailed terrain level for this planet (cells of about 25 m).</summary>
    public readonly int MaxLevel;

    /// <summary>Level the fog of war is kept at (cells of about 50 m).</summary>
    public readonly int FogLevel;

    public readonly ConcurrentDictionary<TileKey, TerrainTile> Terrain = new();

    /// <summary>Fog tiles: one bit per cell, 1 = you've been near. Same tiling as the terrain at <see cref="FogLevel"/>.</summary>
    public readonly ConcurrentDictionary<(int X, int Y), byte[]> Fog = new();

    /// <summary>
    /// "Seen" tiles: one bit per cell, 1 = you have seen this ground by eye (from the air or
    /// on foot), though your sensors never reached it. Same layout as <see cref="Fog"/>, which
    /// holds the ground your sensors DID reach ("scanned"). Scanned ground counts as seen too.
    /// </summary>
    public readonly ConcurrentDictionary<(int X, int Y), byte[]> Seen = new();

    /// <summary>Your trail, oldest first: (latitude, longitude) in radians.</summary>
    // (guarded by _trailLock: the game's thread adds points, the screen and saver read them)
    private readonly List<(float Lat, float Lon)> _trail = new();
    private readonly object _trailLock = new();
    public const int MaxTrailPoints = 50_000;

    /// <summary>Tiles the map wants filled in, with when they were last wanted (most recent first).</summary>
    public readonly ConcurrentDictionary<TileKey, long> Wanted = new();

    /// <summary>Set when the fog or trail has changed since the last save.</summary>
    public volatile bool FogDirty;

    public PlanetMap(PlanetInfo info)
    {
        Info = info;
        MaxLevel = MapGeo.LevelForCellSize(info.BaseRadius, 25);
        FogLevel = Math.Min(MaxLevel, MapGeo.LevelForCellSize(info.BaseRadius, 50));
    }

    // ---------------------------------------------------------------- heights

    /// <summary>Squeezes a height in metres into 1..65535 (0 is kept for "not asked yet").</summary>
    public ushort EncodeHeight(double metres)
    {
        double f = Info.HeightRange > 0 ? metres / Info.HeightRange : 0;
        return (ushort)(1 + Math.Clamp(Math.Round(f * 65534), 0, 65534));
    }

    /// <summary>The reverse of <see cref="EncodeHeight"/>: metres above the lowest ground.</summary>
    public double DecodeHeight(ushort value) => (value - 1) / 65534.0 * Info.HeightRange;

    /// <summary>Height of sea level above the lowest ground (metres).</summary>
    public double SeaHeight => Info.SeaRadius - Info.BaseRadius;

    /// <summary>Height of the water surface above the lowest ground, or -infinity without oceans.</summary>
    public double OceanHeight => Info.OceanRadius > 0 ? Info.OceanRadius - Info.BaseRadius : double.NegativeInfinity;

    // ---------------------------------------------------------------- terrain

    /// <summary>
    /// Height and biome at a cell of a level, or false if that cell hasn't been asked yet.
    /// <paramref name="tileCache"/> speeds up many lookups in the same tile.
    /// </summary>
    public bool TryCell(int level, int cx, int cy, ref TerrainTile? tileCache, ref TileKey cacheKey, out ushort height, out byte biome)
    {
        int w = MapGeo.CellsAround(level);
        cx %= w; if (cx < 0) cx += w;
        cy = Math.Clamp(cy, 0, MapGeo.CellsPoleToPole(level) - 1);
        var key = new TileKey(level, cx / MapGeo.TileSize, cy / MapGeo.TileSize);
        if (tileCache == null || key != cacheKey)
        {
            Terrain.TryGetValue(key, out tileCache);
            cacheKey = key;
        }
        if (tileCache != null)
        {
            int i = (cy % MapGeo.TileSize) * MapGeo.TileSize + cx % MapGeo.TileSize;
            height = tileCache.Height[i];
            biome = tileCache.Biome[i];
            if (height != 0)
                return true;
        }
        height = 0;
        biome = 0;
        return false;
    }

    /// <summary>Asks for a tile to be filled in (the most recently asked are filled first).</summary>
    public void Want(TileKey key, long now)
    {
        if (Terrain.TryGetValue(key, out var t) && t.Done)
        {
            t.LastUsed = now;
            return;
        }
        Wanted[key] = now;
    }

    // ---------------------------------------------------------------- fog of war

    private static int FogIndex(int cx, int cy) => (cy % MapGeo.TileSize) * MapGeo.TileSize + cx % MapGeo.TileSize;

    /// <summary>Has this spot been scanned (within your sensor range at some time)?</summary>
    public bool IsRevealed(double lat, double lon) => Has(Fog, lat, lon);

    /// <summary>
    /// How well you know this spot: 0 = undiscovered, 1 = seen by eye only, 2 = scanned.
    /// </summary>
    public int Known(double lat, double lon) => Has(Fog, lat, lon) ? 2 : Has(Seen, lat, lon) ? 1 : 0;

    private bool Has(ConcurrentDictionary<(int X, int Y), byte[]> layer, double lat, double lon)
    {
        int cx = MapGeo.Column(FogLevel, lon), cy = MapGeo.Row(FogLevel, lat);
        if (!layer.TryGetValue((cx / MapGeo.TileSize, cy / MapGeo.TileSize), out var bits))
            return false;
        int i = FogIndex(cx, cy);
        return (bits[i >> 3] & (1 << (i & 7))) != 0;
    }

    /// <summary>
    /// Uncovers the map along the path from one point to another, in two bands: the ground
    /// within <paramref name="scanMetres"/> of the path becomes "scanned", and the ground within
    /// <paramref name="seenMetres"/> becomes "seen". No gaps are left between updates.
    /// Cheap enough for a large radius: each row of cells is worked out with one formula and
    /// filled as a run, not cell by cell. Call it off the game's thread (the tracker does).
    /// </summary>
    public void RevealPath(double lat1, double lon1, double lat2, double lon2, double scanMetres, double seenMetres)
    {
        Uncover(Fog, lat1, lon1, lat2, lon2, scanMetres);
        if (seenMetres > scanMetres)
            Uncover(Seen, lat1, lon1, lat2, lon2, seenMetres);
        FogDirty = true;
    }

    private void Uncover(ConcurrentDictionary<(int X, int Y), byte[]> layer, double lat1, double lon1, double lat2, double lon2, double radiusMetres)
    {
        double r = Info.BaseRadius;
        if (r <= 0 || radiusMetres <= 0)
            return;
        double radius = Math.Min(radiusMetres / r, Math.PI / 2);      // as an angle
        double length = MapGeo.Angle(lat1, lon1, lat2, lon2);
        int steps = Math.Clamp((int)Math.Ceiling(length / (radius * 0.5)), 1, 400);
        for (int s = 0; s <= steps; s++)
        {
            var (lat, lon) = s == 0 ? (lat1, lon1) : s == steps ? (lat2, lon2) : MapGeo.Between(lat1, lon1, lat2, lon2, (double)s / steps);
            RevealDisc(layer, lat, lon, radius);
        }
    }

    private void RevealDisc(ConcurrentDictionary<(int X, int Y), byte[]> layer, double lat0, double lon0, double radius)
    {
        int level = FogLevel;
        int w = MapGeo.CellsAround(level), h = MapGeo.CellsPoleToPole(level);
        double cellAngle = Math.PI / h;                    // cells are square in angle
        double cosR = Math.Cos(radius), sin0 = Math.Sin(lat0), cos0 = Math.Cos(lat0);
        int rows = (int)Math.Ceiling(radius / cellAngle) + 1;
        int cy0 = MapGeo.Row(level, lat0);
        SetRun(layer, cy0, MapGeo.Column(level, lon0), 1, w);     // always the spot you're over, however small the circle

        for (int cy = Math.Max(0, cy0 - rows); cy <= Math.Min(h - 1, cy0 + rows); cy++)
        {
            double lat = MapGeo.Lat(level, cy);
            // Spherical cosine rule: how far east/west of the centre this row is still inside.
            double denom = Math.Cos(lat) * cos0;
            double c = denom < 1e-12 ? (Math.Sin(lat) * sin0 >= cosR ? -2 : 2) : (cosR - Math.Sin(lat) * sin0) / denom;
            if (c > 1) continue;                            // the circle doesn't reach this row
            double half = c < -1 ? Math.PI : Math.Acos(c);
            int count = Math.Min(w, (int)Math.Ceiling(2 * half / cellAngle) + 1);
            int start = MapGeo.Column(level, lon0 - half);
            SetRun(layer, cy, start, count, w);
        }
    }

    /// <summary>Marks <paramref name="count"/> cells of a row in a layer, from column <paramref name="start"/> (wrapping round).</summary>
    private static void SetRun(ConcurrentDictionary<(int X, int Y), byte[]> layer, int cy, int start, int count, int w)
    {
        int ty = cy / MapGeo.TileSize, rowInTile = cy % MapGeo.TileSize;
        int done = 0;
        while (done < count)
        {
            int cx = (start + done) % w;
            if (cx < 0) cx += w;
            int inTile = Math.Min(count - done, MapGeo.TileSize - cx % MapGeo.TileSize);
            var bits = layer.GetOrAdd((cx / MapGeo.TileSize, ty), _ => new byte[TerrainTile.Cells / 8]);
            int i = rowInTile * MapGeo.TileSize + cx % MapGeo.TileSize, end = i + inTile;
            lock (bits)
            {
                // Whole bytes at a time where possible (the "seen" circle can be hundreds of cells wide).
                for (; i < end && (i & 7) != 0; i++) bits[i >> 3] |= (byte)(1 << (i & 7));
                for (; i + 8 <= end; i += 8) bits[i >> 3] = 0xFF;
                for (; i < end; i++) bits[i >> 3] |= (byte)(1 << (i & 7));
            }
            done += inTile;
        }
    }

    // ---------------------------------------------------------------- trail

    /// <summary>Adds a point to the trail; when it is full (50,000 points) the oldest tenth is forgotten.</summary>
    public void AddTrailPoint(double lat, double lon)
    {
        lock (_trailLock)
        {
            if (_trail.Count >= MaxTrailPoints)
                _trail.RemoveRange(0, MaxTrailPoints / 10); // forget the oldest tenth
            _trail.Add(((float)lat, (float)lon));
        }
        FogDirty = true;
    }

    /// <summary>A copy of the trail, safe to read on any thread.</summary>
    public (float Lat, float Lon)[] Trail()
    {
        lock (_trailLock)
            return _trail.ToArray();
    }

    public void ClearTrail()
    {
        lock (_trailLock)
            _trail.Clear();
        FogDirty = true;
    }

    internal void LoadTrail(IEnumerable<(float Lat, float Lon)> points)
    {
        lock (_trailLock)
        {
            _trail.Clear();
            _trail.AddRange(points.Take(MaxTrailPoints));
        }
    }
}
