// =====================================================================================
// MapRenderer.cs - turns the stored terrain into a picture (no game code)
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   Given where the map is centred and how far it is zoomed, this works out a colour for
//   every pixel:
//     - the height picks the base colour (greens low down, browns, greys, white peaks),
//       slightly tinted by biome, whitened where the biome is snowy;
//     - water is blue, darker where deeper;
//     - "hill shading" lights slopes as if from the north-west, so hills look 3-D;
//     - places you haven't been are darkened and greyed (fog of war);
//     - detail that hasn't been filled in yet is borrowed from a coarser level, so the
//       map never has holes - it just sharpens as more arrives.
//
//   It also tells MapState which tiles the current view needs. It runs on a background
//   thread, never the game's or the screen's.
// =====================================================================================
namespace PlanetMaps;

/// <summary>What part of the planet is on screen: centre (radians) and radians per pixel.</summary>
internal readonly record struct MapViewport(double CenterLat, double CenterLon, double RadPerPixel, int Width, int Height)
{
    public (double X, double Y) ToScreen(double lat, double lon)
    {
        double dLon = MapGeo.WrapLon(lon - CenterLon);
        return (Width / 2.0 + dLon / RadPerPixel, Height / 2.0 - (lat - CenterLat) / RadPerPixel);
    }

    public (double Lat, double Lon) ToMap(double x, double y) =>
        (CenterLat - (y - Height / 2.0) * RadPerPixel, MapGeo.WrapLon(CenterLon + (x - Width / 2.0) * RadPerPixel));
}

internal static class MapRenderer
{
    // Height colour stops, from sea level (0) to the highest possible ground (1).
    private static readonly (double T, double R, double G, double B)[] Stops =
    {
        (0.00, 78, 112, 66),
        (0.12, 122, 136, 78),
        (0.30, 150, 128, 88),
        (0.55, 128, 112, 100),
        (0.80, 170, 166, 160),
        (1.00, 236, 236, 240),
    };

    // Gentle per-biome tints (multipliers), picked by biome number.
    private static readonly (double R, double G, double B)[] Tints =
    {
        (1.00, 1.00, 1.00), (1.06, 1.00, 0.90), (0.94, 1.05, 0.94), (1.08, 0.96, 0.86),
        (0.96, 0.98, 1.06), (1.04, 1.04, 0.92), (0.92, 0.98, 1.00), (1.10, 1.00, 0.95),
    };

    /// <summary>Most detailed level whose cells are no bigger than a pixel.</summary>
    public static int LevelFor(PlanetMap map, double radPerPixel)
    {
        int level = 0;
        while (level < map.MaxLevel && 2 * Math.PI / MapGeo.CellsAround(level) > radPerPixel)
            level++;
        return level;
    }

    /// <summary>Asks for the tiles this view needs (plus the whole-planet level).</summary>
    public static void RequestTiles(PlanetMap map, in MapViewport v)
    {
        for (int x = 0; x < MapGeo.TilesAround(0); x++)
            MapState.Request(map, new TileKey(0, x, 0));

        int level = LevelFor(map, v.RadPerPixel);
        if (level == 0)
            return;
        var (top, left) = v.ToMap(0, 0);
        var (bottom, _) = v.ToMap(v.Width, v.Height);
        int y0 = MapGeo.Row(level, Math.Min(Math.PI / 2, top)) / MapGeo.TileSize;
        int y1 = MapGeo.Row(level, Math.Max(-Math.PI / 2, bottom)) / MapGeo.TileSize;
        int tilesAround = MapGeo.TilesAround(level);
        double tileAngle = 2 * Math.PI / tilesAround;
        int across = Math.Min(tilesAround, (int)Math.Ceiling(v.Width * v.RadPerPixel / tileAngle) + 1);
        int x0 = MapGeo.Column(level, left) / MapGeo.TileSize;
        int count = 0;
        for (int y = y0; y <= y1; y++)
            for (int dx = 0; dx <= across && count < 96; dx++, count++)
                MapState.Request(map, new TileKey(level, (x0 + dx) % tilesAround, y));
    }

    /// <summary>Draws the view into a new R,G,B,A pixel array (Width*Height*4 bytes).</summary>
    public static byte[] Render(PlanetMap map, in MapViewport v, bool fog)
    {
        var px = new byte[v.Width * v.Height * 4];
        int wantLevel = LevelFor(map, v.RadPerPixel);
        double sea = map.SeaHeight, ocean = map.OceanHeight;
        double landSpan = Math.Max(1, map.Info.HeightRange - sea);
        var snow = map.Info.SnowByBiome;

        TerrainTile? cache = null, cacheN = null, cacheE = null;
        TileKey key = default, keyN = default, keyE = default;

        for (int y = 0; y < v.Height; y++)
        {
            double lat = v.CenterLat - (y - v.Height / 2.0) * v.RadPerPixel;
            int row = y * v.Width * 4;
            if (lat > Math.PI / 2 || lat < -Math.PI / 2)
            {
                for (int x = 0; x < v.Width; x++)
                    Put(px, row + x * 4, 8, 10, 14);
                continue;
            }
            double cosLat = Math.Max(0.02, Math.Cos(lat));

            for (int x = 0; x < v.Width; x++)
            {
                double lon = MapGeo.WrapLon(v.CenterLon + (x - v.Width / 2.0) * v.RadPerPixel);
                int i = row + x * 4;

                // Best level that has this spot.
                int level = wantLevel, cx = 0, cy = 0;
                ushort hv = 0;
                byte biome = 0;
                bool found = false;
                for (; level >= 0; level--)
                {
                    cx = MapGeo.Column(level, lon);
                    cy = MapGeo.Row(level, lat);
                    if (map.TryCell(level, cx, cy, ref cache, ref key, out hv, out biome)) { found = true; break; }
                }
                if (!found)
                {
                    Put(px, i, 22, 26, 32);
                    continue;
                }

                double h = map.DecodeHeight(hv);
                double r, g, b;
                if (h < ocean || (biome == PlanetInfo.OceanBiome && ocean > double.NegativeInfinity))
                {
                    double depth = Math.Clamp((ocean - h) / 1500.0, 0, 1);
                    r = 46 - 30 * depth; g = 98 - 56 * depth; b = 156 - 60 * depth;
                }
                else
                {
                    double t = Math.Clamp((h - sea) / landSpan, 0, 1);
                    (r, g, b) = Gradient(t);
                    if (h < sea) { double d = Math.Clamp((sea - h) / 800.0, 0, 1) * 0.25; r *= 1 - d; g *= 1 - d; b *= 1 - d; }
                    var tint = Tints[biome % Tints.Length];
                    r *= tint.R; g *= tint.G; b *= tint.B;
                    float s = biome < snow.Length ? Math.Clamp(snow[biome], 0, 1) * 0.8f : 0;
                    r += (240 - r) * s; g += (242 - g) * s; b += (248 - b) * s;

                    // Hill shading from the neighbours east and north at the same level.
                    double hE = map.TryCell(level, cx + 1, cy, ref cacheE, ref keyE, out var ve, out _) ? map.DecodeHeight(ve) : h;
                    double hN = map.TryCell(level, cx, cy - 1, ref cacheN, ref keyN, out var vn, out _) ? map.DecodeHeight(vn) : h;
                    double cell = MapGeo.CellMetres(map.Info.BaseRadius, level);
                    double dzx = (hE - h) / (cell * cosLat) * 2.5, dzy = (hN - h) / cell * 2.5;
                    double shade = (0.7 * dzx - 0.7 * dzy + 0.7) / Math.Sqrt(dzx * dzx + dzy * dzy + 1) / 0.7;
                    shade = Math.Clamp(shade, 0.35, 1.45);
                    r *= shade; g *= shade; b *= shade;
                }

                if (fog && !map.IsRevealed(lat, lon))
                {
                    double grey = (0.3 * r + 0.59 * g + 0.11 * b) * 0.42;
                    r = grey * 0.85; g = grey * 0.92; b = grey * 1.12;
                }
                Put(px, i, r, g, b);
            }
        }
        return px;
    }

    private static (double R, double G, double B) Gradient(double t)
    {
        for (int i = 1; i < Stops.Length; i++)
        {
            if (t > Stops[i].T) continue;
            var a = Stops[i - 1];
            var c = Stops[i];
            double f = (t - a.T) / (c.T - a.T);
            return (a.R + (c.R - a.R) * f, a.G + (c.G - a.G) * f, a.B + (c.B - a.B) * f);
        }
        var last = Stops[^1];
        return (last.R, last.G, last.B);
    }

    private static void Put(byte[] px, int i, double r, double g, double b)
    {
        px[i] = (byte)Math.Clamp(r, 0, 255);
        px[i + 1] = (byte)Math.Clamp(g, 0, 255);
        px[i + 2] = (byte)Math.Clamp(b, 0, 255);
        px[i + 3] = 255;
    }
}
