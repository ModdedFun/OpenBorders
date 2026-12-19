using System;
using System.Linq;
using Verse;
using Verse.Noise;

namespace OpenBorders;

internal sealed class JoinedStone(ModuleBase local, ThingDef stone, ThingDef[] edge,
    Border border, int origin, ModuleBase variation) : ModuleBase(0)
{
    internal static void ExtendRockNoise(Map map, Border border, ThingDef[] edge)
    {
        if (!edge.Any(s => s != null)) return;
        var start = border.EntryCell(0, map.Size);
        int origin = start.x * border.X + start.z * border.Z;
        var variation = new Perlin(0.055, 2, 0.5, 3, map.Tile.tileId, QualityMode.Medium);
        foreach (var stone in edge.Where(s => s != null).Distinct())
        {
            var field = RockNoises.rockNoises.Find(n => n.rockDef == stone);
            if (field == null)
            {
                field = new RockNoises.RockNoise { rockDef = stone };
                RockNoises.rockNoises.Add(field);
            }
            field.noise = new JoinedStone(field.noise, stone, edge, border, origin, variation);
        }
    }

    public override double GetValue(double x, double y, double z)
    {
        double depth = x * border.X + z * border.Z - origin;
        double native = local?.GetValue(x, y, z) ?? float.MinValue;
        if (depth < 0 || depth >= 16) return native;

        double along = border.Vertical ? z : x;
        double bend = variation.GetValue(x, y, z);
        int i = (int)Math.Round(along + bend * depth * 0.4);
        if ((uint)i >= edge.Length || edge[i] != stone) return native;
        if (depth == 0) return float.MaxValue;
        return Math.Max(native, 1.5 - depth * 0.2 + bend * 0.65);
    }
}
