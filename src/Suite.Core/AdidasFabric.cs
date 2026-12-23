namespace Suite.Core;

/// <summary>
/// NHL 24's Adidas jersey fabric as a stamped kit's base colour alpha names it. The shader tiles a shared weave over the
/// jersey and picks the layer per texel as round(alpha / body) - 1, body being the sheet's most common zone value (NHL 24's
/// 36): layer 0 plain knit, 1 the shoulder-yoke perforation holes (alpha 73), 2 the underarm dimple mesh (alpha 108),
/// 3 and up ribs and twill. Fanatics jerseys have neither dot layer (owner, 2026-11-12). Only the yoke was kept out at
/// first, so NHL 27's underarm panel took NHL 24's underarm zone and the armpits drew the Adidas dimples (2026-12-23).
/// </summary>
public static class AdidasFabric
{
    /// <summary>True when <paramref name="value"/> draws weave layer 1 (yoke holes) or 2 (underarm dimple mesh).</summary>
    public static bool IsDotZone(int value, int body)
    {
        if (value >= 255 || body <= 0) return false;
        int layer = (int)Math.Round(value / (double)body, MidpointRounding.AwayFromZero) - 1;
        return layer is 1 or 2;
    }

    /// <summary>The sheet's plain body value: its most common alpha below 255.</summary>
    public static int Body(Rgba map)
    {
        var counts = new int[256];
        for (int i = 3; i < map.Pixels.Length; i += 4) counts[map.Pixels[i]]++;
        counts[255] = 0;
        return Array.IndexOf(counts, counts.Max());
    }

    /// <summary><paramref name="map"/> with every dot-layer pixel set to the plain body value; <paramref name="changed"/> counts them.</summary>
    public static Rgba WithoutDots(Rgba map, out int changed)
    {
        int body = Body(map);
        var px = (byte[])map.Pixels.Clone();
        changed = 0;
        for (int i = 3; i < px.Length; i += 4)
            if (IsDotZone(px[i], body)) { px[i] = (byte)body; changed++; }
        return new Rgba(map.Width, map.Height, px);
    }

    /// <summary>The share of the sheet (0-1) drawn with a dot layer.</summary>
    public static double DotShare(Rgba map)
    {
        int body = Body(map), dots = 0, n = map.Width * map.Height;
        for (int i = 3; i < map.Pixels.Length; i += 4) if (IsDotZone(map.Pixels[i], body)) dots++;
        return n == 0 ? 0 : dots / (double)n;
    }
}
