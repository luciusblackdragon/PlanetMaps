// =====================================================================================
// MapFiles.cs - saving and loading maps on your PC (no game code)
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   Maps are kept in your own Windows user folder:
//
//     %APPDATA%\SpaceEngineers2\PlanetMaps\planets\<planet id>\
//         fog.bin              where you've been (fog of war) and your trail
//         terrain\L_X_Y.bin    copies of terrain already asked from the game (a cache;
//                              safe to delete, it's just asked again)
//
//   "<planet id>" is a scrambled code made from the planet's game id and its world seed. It
//   contains no names, so nothing about you or your worlds is readable from folder names.
//
//   Other files here: fog.bin.tmp / L_X_Y.bin.tmp (a save in progress; a save writes to a
//   .tmp file first and then swaps it in, so a crash never leaves a half-written map) and
//   fog.bin.bad (a fog file that could not be read; kept, never deleted). settings.txt, in
//   the folder above, is handled by Settings.cs.
//
//   Files are only ever read back by this plugin, and every number in them is checked
//   (sizes, counts, ranges) before it's used, so a damaged or tampered file is simply
//   ignored - it can't crash the game or make the plugin use huge amounts of memory.
//   Nothing is ever sent anywhere.
// =====================================================================================
using System.IO.Compression;

namespace PlanetMaps;

internal static class MapFiles
{
    // Every file starts with a fixed number that says what it is; anything else is rejected.
    private const uint FogMagic = 0x31464D50;     // "PMF1"
    private const uint SeenMagic = 0x4E454553;   // "SEEN": marks the seen-by-eye tiles at the end of a fog file
    private const uint TileMagic = 0x32544D50;    // "PMT2"

    // Only one fog save at a time (the minute save and the exit save could otherwise collide).
    private static readonly object SaveLock = new();
    // Largest file we will even open (a real fog file is far smaller): bigger means damaged.
    private const long MaxFogFile = 64L * 1024 * 1024;
    private const long MaxTileFile = 1024 * 1024;

    /// <summary>Called with a short message (no names or positions) when something goes wrong.</summary>
    public static Action<string>? Problem;

    /// <summary>The plugin's folder under %APPDATA% (settings, maps and the log all live here).</summary>
    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SpaceEngineers2", "PlanetMaps");

    /// <summary>The folder of one planet. Keys are hex only, so they can't point anywhere else.</summary>
    public static string PlanetFolder(string key)
    {
        if (key.Length is < 8 or > 64 || !key.All(Uri.IsHexDigit))
            throw new ArgumentException("bad planet key");
        return Path.Combine(Root, "planets", key);
    }

    // Where one planet's fog file and one terrain tile live. Tile names are only numbers.
    private static string FogPath(PlanetMap map) => Path.Combine(PlanetFolder(map.Info.Key), "fog.bin");

    private static string TilePath(PlanetMap map, TileKey k) =>
        Path.Combine(PlanetFolder(map.Info.Key), "terrain", $"{k.Level}_{k.X}_{k.Y}.bin");

    // ---------------------------------------------------------------- fog + trail

    /// <summary>Writes fog and trail (to a temporary file first, so a crash mid-save can't lose the old one).</summary>
    public static void SaveFog(PlanetMap map)
    {
        lock (SaveLock)
            SaveFogLocked(map);
    }

    private static void SaveFogLocked(PlanetMap map)
    {
        try
        {
            map.FogDirty = false;
            string path = FogPath(map);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temp = path + ".tmp";
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write))
            using (var w = new BinaryWriter(file))
            {
                w.Write(FogMagic);
                w.Write(map.FogLevel);
                var tiles = map.Fog.ToArray();
                w.Write(tiles.Length);
                foreach (var (pos, bits) in tiles)
                {
                    byte[] copy;
                    lock (bits) copy = (byte[])bits.Clone();
                    byte[] packed = Deflate(copy);
                    w.Write(pos.X);
                    w.Write(pos.Y);
                    w.Write(packed.Length);
                    w.Write(packed);
                }
                var trail = map.Trail();
                w.Write(trail.Length);
                foreach (var (lat, lon) in trail)
                {
                    w.Write(lat);
                    w.Write(lon);
                }
                // Added in 0.2.0, after everything older versions read: the "seen by eye" tiles.
                w.Write(SeenMagic);
                var seen = map.Seen.ToArray();
                w.Write(seen.Length);
                foreach (var (pos, bits) in seen)
                {
                    byte[] copy;
                    lock (bits) copy = (byte[])bits.Clone();
                    byte[] packed = Deflate(copy);
                    w.Write(pos.X);
                    w.Write(pos.Y);
                    w.Write(packed.Length);
                    w.Write(packed);
                }
            }
            File.Move(temp, path, true);
        }
        catch (Exception ex)
        {
            map.FogDirty = true;
            Problem?.Invoke($"Map save failed ({ex.GetType().Name}).");
        }
    }

    /// <summary>
    /// Reads a planet's saved fog and trail into <paramref name="map"/>. Every size, count and
    /// range is checked first; a damaged file is renamed to fog.bin.bad and ignored. Called
    /// once per planet, on the game's thread, the first time the planet is seen.
    /// </summary>
    public static void LoadFog(PlanetMap map)
    {
        string path = FogPath(map);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return;
            if (info.Length > MaxFogFile)
                throw new InvalidDataException("too big");
            using var r = new BinaryReader(File.OpenRead(path));
            if (r.ReadUInt32() != FogMagic)
                throw new InvalidDataException("not a map file");
            if (r.ReadInt32() != map.FogLevel)
                throw new InvalidDataException("different detail level");
            int tx = MapGeo.TilesAround(map.FogLevel), ty = MapGeo.TilesPoleToPole(map.FogLevel);
            int count = r.ReadInt32();
            if (count < 0 || count > tx * ty)
                throw new InvalidDataException("bad tile count");
            var loaded = new List<((int, int), byte[])>(count);
            for (int i = 0; i < count; i++)
            {
                int x = r.ReadInt32(), y = r.ReadInt32(), len = r.ReadInt32();
                if (x < 0 || x >= tx || y < 0 || y >= ty || len < 0 || len > 64 * 1024)
                    throw new InvalidDataException("bad tile");
                loaded.Add(((x, y), Inflate(r.ReadBytes(len), TerrainTile.Cells / 8)));
            }
            int points = r.ReadInt32();
            if (points < 0 || points > PlanetMap.MaxTrailPoints)
                throw new InvalidDataException("bad trail");
            var trail = new List<(float, float)>(points);
            for (int i = 0; i < points; i++)
            {
                float lat = r.ReadSingle(), lon = r.ReadSingle();
                if (float.IsFinite(lat) && float.IsFinite(lon) && Math.Abs(lat) <= 1.6f && Math.Abs(lon) <= 3.2f)
                    trail.Add((lat, lon));
            }
            // The "seen by eye" tiles, if this file has them (files from before 0.2.0 end here).
            var seen = new List<((int, int), byte[])>();
            if (r.BaseStream.Position + 8 <= r.BaseStream.Length && r.ReadUInt32() == SeenMagic)
            {
                int seenCount = r.ReadInt32();
                if (seenCount < 0 || seenCount > tx * ty)
                    throw new InvalidDataException("bad seen-tile count");
                for (int i = 0; i < seenCount; i++)
                {
                    int x = r.ReadInt32(), y = r.ReadInt32(), len = r.ReadInt32();
                    if (x < 0 || x >= tx || y < 0 || y >= ty || len < 0 || len > 64 * 1024)
                        throw new InvalidDataException("bad seen tile");
                    seen.Add(((x, y), Inflate(r.ReadBytes(len), TerrainTile.Cells / 8)));
                }
            }
            foreach (var (pos, bits) in loaded)
                map.Fog[pos] = bits;
            foreach (var (pos, bits) in seen)
                map.Seen[pos] = bits;
            map.LoadTrail(trail);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
            // Really damaged: set it aside (never deleted) and start a fresh one.
            Problem?.Invoke($"A saved map couldn't be read and was set aside as fog.bin.bad ({ex.GetType().Name}: {ex.Message}).");
            try { File.Move(path, path + ".bad", true); } catch { }
        }
        catch (Exception ex)
        {
            // Probably only busy or locked for a moment: leave the file alone.
            Problem?.Invoke($"A saved map couldn't be opened just now ({ex.GetType().Name}); it was left as it is.");
        }
    }

    // ---------------------------------------------------------------- terrain cache

    /// <summary>Caches one finished terrain tile on disk (compressed, via a .tmp file). Runs on a background thread; failure only costs re-asking the game.</summary>
    public static void SaveTile(PlanetMap map, TileKey key, TerrainTile tile)
    {
        try
        {
            string path = TilePath(map, key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var raw = new byte[TerrainTile.Cells * 3];
            Buffer.BlockCopy(tile.Height, 0, raw, 0, TerrainTile.Cells * 2);
            Buffer.BlockCopy(tile.Biome, 0, raw, TerrainTile.Cells * 2, TerrainTile.Cells);
            byte[] packed = Deflate(raw);
            string temp = path + ".tmp";
            using (var w = new BinaryWriter(new FileStream(temp, FileMode.Create, FileAccess.Write)))
            {
                w.Write(TileMagic);
                w.Write(key.Level);
                w.Write(key.X);
                w.Write(key.Y);
                w.Write(map.Info.BaseRadius);
                w.Write(map.Info.HeightRange);
                w.Write(packed.Length);
                w.Write(packed);
            }
            File.Move(temp, path, true);
        }
        catch (Exception ex)
        {
            Problem?.Invoke($"Terrain cache write failed ({ex.GetType().Name}).");
        }
    }

    /// <summary>A finished tile from the cache, or null if there isn't one (or it's damaged).</summary>
    public static TerrainTile? LoadTile(PlanetMap map, TileKey key)
    {
        string path = TilePath(map, key);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
                return null;
            if (info.Length > MaxTileFile)
                throw new InvalidDataException("too big");
            using var r = new BinaryReader(File.OpenRead(path));
            if (r.ReadUInt32() != TileMagic || r.ReadInt32() != key.Level || r.ReadInt32() != key.X || r.ReadInt32() != key.Y)
                throw new InvalidDataException("wrong tile");
            // Heights are stored scaled to the planet's height range: a different planet shape
            // (a game update or mod) makes the cached tile useless, so it's worked out again.
            double baseRadius = r.ReadDouble(), heightRange = r.ReadDouble();
            if (Math.Abs(baseRadius - map.Info.BaseRadius) > 0.5 || Math.Abs(heightRange - map.Info.HeightRange) > 0.5)
                throw new InvalidDataException("planet changed");
            int len = r.ReadInt32();
            if (len < 0 || len > MaxTileFile)
                throw new InvalidDataException("bad length");
            byte[] raw = Inflate(r.ReadBytes(len), TerrainTile.Cells * 3);
            var tile = new TerrainTile();
            Buffer.BlockCopy(raw, 0, tile.Height, 0, TerrainTile.Cells * 2);
            Buffer.BlockCopy(raw, TerrainTile.Cells * 2, tile.Biome, 0, TerrainTile.Cells);
            if (tile.Height.Any(h => h == 0))
                throw new InvalidDataException("incomplete");
            tile.Filled = TerrainTile.Cells;
            return tile;
        }
        catch
        {
            try { File.Delete(path); } catch { } // only a cache: it's simply asked again
            return null;
        }
    }

    // ---------------------------------------------------------------- compression

    /// <summary>Compresses bytes (fast, small result).</summary>
    private static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var z = new DeflateStream(output, CompressionLevel.Fastest))
            z.Write(data, 0, data.Length);
        return output.ToArray();
    }

    /// <summary>Unpacks exactly <paramref name="size"/> bytes - never more (protects against "zip bombs").</summary>
    private static byte[] Inflate(byte[] packed, int size)
    {
        var result = new byte[size];
        using var z = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
        int done = 0;
        while (done < size)
        {
            int n = z.Read(result, done, size - done);
            if (n <= 0)
                throw new InvalidDataException("short data");
            done += n;
        }
        if (z.ReadByte() != -1)
            throw new InvalidDataException("too much data");
        return result;
    }
}
