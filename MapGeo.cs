// =====================================================================================
// MapGeo.cs - the maths of the map (no game code)
// -------------------------------------------------------------------------------------
// IN PLAIN ENGLISH
//   A planet is drawn as a flat "world map" (like an atlas page): left-right is longitude
//   (the full way round the planet), up-down is latitude (north pole to south pole).
//
//   The map is kept at several levels of detail. Level 0 is the whole planet in a
//   512 x 256 picture; each level up doubles the detail (level 1 = 1024 x 512, ...). Every
//   level is cut into square "tiles" of 256 x 256 cells, so only the parts you look at need
//   to exist in memory.
//
//   Directions here are in the planet's own frame: +Y points to the map's north pole. The
//   game's frame is right-handed, so east (standing on the planet facing north) is towards
//   -Z; longitude grows eastwards, as on a real map, so the map isn't drawn mirrored.
// =====================================================================================
namespace PlanetMaps;

internal static class MapGeo
{
    /// <summary>Cells along one side of a tile.</summary>
    public const int TileSize = 256;

    /// <summary>Level 0 is 512 cells round the planet and 256 from pole to pole.</summary>
    public const int BaseWidth = 512;

    /// <summary>Most detailed level ever used (8192 x 4096 tiles of 256 = 2 million cells round).</summary>
    public const int MaxLevelCap = 7;

    public static int CellsAround(int level) => BaseWidth << level;
    public static int CellsPoleToPole(int level) => (BaseWidth / 2) << level;
    public static int TilesAround(int level) => CellsAround(level) / TileSize;
    public static int TilesPoleToPole(int level) => CellsPoleToPole(level) / TileSize;

    /// <summary>Size of one cell at the equator, in metres, for a planet of this radius.</summary>
    public static double CellMetres(double radius, int level) => 2 * Math.PI * radius / CellsAround(level);

    /// <summary>The most detailed level worth having: cells of about <paramref name="metres"/> or more.</summary>
    public static int LevelForCellSize(double radius, double metres)
    {
        int level = 0;
        while (level < MaxLevelCap && CellMetres(radius, level + 1) >= metres)
            level++;
        return level;
    }

    /// <summary>Longitude (radians, -pi..pi) of the centre of column <paramref name="cx"/>.</summary>
    public static double Lon(int level, double cx) => -Math.PI + (cx + 0.5) / CellsAround(level) * 2 * Math.PI;

    /// <summary>Latitude (radians, +pi/2 at the top) of the centre of row <paramref name="cy"/>.</summary>
    public static double Lat(int level, double cy) => Math.PI / 2 - (cy + 0.5) / CellsPoleToPole(level) * Math.PI;

    /// <summary>The column a longitude falls in (wrapped round the planet).</summary>
    public static int Column(int level, double lon)
    {
        int w = CellsAround(level);
        int cx = (int)Math.Floor((lon + Math.PI) / (2 * Math.PI) * w);
        cx %= w;
        return cx < 0 ? cx + w : cx;
    }

    /// <summary>The row a latitude falls in (clamped to the poles).</summary>
    public static int Row(int level, double lat)
    {
        int h = CellsPoleToPole(level);
        int cy = (int)Math.Floor((Math.PI / 2 - lat) / Math.PI * h);
        return Math.Clamp(cy, 0, h - 1);
    }

    /// <summary>Puts a longitude back into -pi..pi.</summary>
    public static double WrapLon(double lon)
    {
        lon = (lon + Math.PI) % (2 * Math.PI);
        if (lon < 0) lon += 2 * Math.PI;
        return lon - Math.PI;
    }

    /// <summary>Unit direction (planet frame) for a latitude/longitude.</summary>
    public static (double X, double Y, double Z) Direction(double lat, double lon)
    {
        double c = Math.Cos(lat);
        return (c * Math.Cos(lon), Math.Sin(lat), -c * Math.Sin(lon));
    }

    /// <summary>Latitude/longitude of a point (planet frame). The centre gives (0, 0).</summary>
    public static (double Lat, double Lon) LatLon(double x, double y, double z)
    {
        double len = Math.Sqrt(x * x + y * y + z * z);
        if (len < 1e-9 || !double.IsFinite(len))
            return (0, 0);
        return (Math.Asin(Math.Clamp(y / len, -1, 1)), Math.Atan2(-z, x));
    }

    /// <summary>Angle between two directions on the planet, in radians.</summary>
    public static double Angle(double lat1, double lon1, double lat2, double lon2)
    {
        var a = Direction(lat1, lon1);
        var b = Direction(lat2, lon2);
        double dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        return Math.Acos(Math.Clamp(dot, -1, 1));
    }

    /// <summary>Compass heading (radians, 0 = map north, clockwise) to go from point 1 to point 2.</summary>
    public static double Heading(double lat1, double lon1, double lat2, double lon2)
    {
        double dLon = lon2 - lon1;
        double y = Math.Sin(dLon) * Math.Cos(lat2);
        double x = Math.Cos(lat1) * Math.Sin(lat2) - Math.Sin(lat1) * Math.Cos(lat2) * Math.Cos(dLon);
        return Math.Atan2(y, x);
    }

    /// <summary>Point a fraction <paramref name="t"/> of the way along the great circle from 1 to 2.</summary>
    public static (double Lat, double Lon) Between(double lat1, double lon1, double lat2, double lon2, double t)
    {
        var a = Direction(lat1, lon1);
        var b = Direction(lat2, lon2);
        double x = a.X + (b.X - a.X) * t, y = a.Y + (b.Y - a.Y) * t, z = a.Z + (b.Z - a.Z) * t;
        return LatLon(x, y, z);
    }
}

/// <summary>Which tile: its level of detail and its column/row of tiles.</summary>
internal readonly record struct TileKey(int Level, int X, int Y);
