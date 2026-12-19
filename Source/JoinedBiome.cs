using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.Noise;

namespace OpenBorders;

[HarmonyPatch]
static class JoinedBiome
{
    internal static bool[] BuildMask(Map map, Border border)
    {
        var patches = new Perlin(0.083, 2, 0.55, 4, map.Tile.tileId, QualityMode.Medium);
        var fringe = new Perlin(0.31, 2, 0.5, 2, map.Tile.tileId + 1, QualityMode.Medium);
        var cells = new bool[map.Area];
        int length = border.Along(map.Size);
        for (int i = 0; i < length; i++)
        {
            var edge = border.EntryCell(i, map.Size);
            for (int d = 0; d < 30; d++)
            {
                var cell = edge + border.Step * d;
                cells[map.cellIndices.CellToIndex(cell)] = d < 3 ||
                    d < 16 + 13 * patches.GetValue(cell) + 6 * fringe.GetValue(cell);
            }
        }
        return cells;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(MapGenUtility), nameof(MapGenUtility.BiomeAt))]
    static void BiomeAt(Map map, IntVec3 c, ref BiomeDef __result)
    {
        if (map.Parent is Wilderness { incoming: not null } wild && c.InBounds(map) && wild.UsesIncomingBiome(map, c))
            __result = wild.incoming;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Map), nameof(Map.Biomes), MethodType.Getter)]
    static void Biomes(Map __instance, ref IEnumerable<BiomeDef> __result)
    {
        if (__instance.Parent is Wilderness { incoming: not null } wild)
            __result = __result.Append(wild.incoming);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(MapGenUtility), nameof(MapGenUtility.IsMixedBiome))]
    static void IsMixedBiome(Map map, ref bool __result)
    {
        if (map.Parent is Wilderness { incoming: not null }) __result = true;
    }
}
