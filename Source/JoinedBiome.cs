using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.Noise;

namespace OpenBorders;

internal sealed class BiomeEdge : IExposable
{
    internal IntVec3 step;
    internal List<BiomeDef> biomes;

    public void ExposeData()
    {
        Scribe_Values.Look(ref step, "step");
        Scribe_Collections.Look(ref biomes, "biomes", LookMode.Def);
    }

    internal static BiomeEdge Sample(Routes side, IntVec3 size, BiomeDef native)
    {
        var border = side.border;
        int length = border.Along(size);
        var samples = new List<BiomeDef>(length);
        for (int i = 0; i < length; i++)
        {
            var from = border.EntryCell(i, size) + border.EntryToExit;
            samples.Add(from.InBounds(side.source) ? side.source.BiomeAt(from) : native);
        }
        if (samples.All(b => b == samples[0])) samples = [samples[0]];
        return new BiomeEdge { step = border.Step, biomes = samples };
    }
}

[HarmonyPatch]
static class JoinedBiome
{
    internal static BiomeDef[] BuildMask(Map map, List<BiomeEdge> edges)
    {
        var patches = new Perlin(0.083, 2, 0.55, 4, map.Tile.tileId, QualityMode.Medium);
        var fringe = new Perlin(0.31, 2, 0.5, 2, map.Tile.tileId + 1, QualityMode.Medium);
        var cells = new BiomeDef[map.Area];
        foreach (var edge in edges)
        {
            var border = new Border(edge.step.x, edge.step.z, 0, 0);
            int length = border.Along(map.Size);
            for (int i = 0; i < length; i++)
            {
                var rim = border.EntryCell(i, map.Size);
                var biome = edge.biomes.Count == 1 ? edge.biomes[0] : edge.biomes[i];
                for (int d = 0; d < 30; d++)
                {
                    var cell = rim + edge.step * d;
                    if (d >= 3 && d >= 16 + 13 * patches.GetValue(cell) + 6 * fringe.GetValue(cell))
                        continue;
                    int index = map.cellIndices.CellToIndex(cell);
                    if (cells[index] != null)
                    {
                        var first = edges[0].step;
                        int distance = first.x + first.z > 0 ? i : length - 1 - i;
                        double jitter = Math.Clamp(patches.GetValue(cell), -0.8, 0.8);
                        if (d >= distance + Math.Min(distance, 5) * jitter) continue;
                    }
                    cells[index] = biome;
                }
            }
        }
        return cells;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(MapGenUtility), nameof(MapGenUtility.BiomeAt))]
    static void BiomeAt(Map map, IntVec3 c, ref BiomeDef __result)
    {
        if (map.Parent is Wilderness wild && c.InBounds(map))
            __result = wild.IncomingAt(map, c) ?? __result;
    }

    [HarmonyPostfix, HarmonyPatch(typeof(Map), nameof(Map.Biomes), MethodType.Getter)]
    static void Biomes(Map __instance, ref IEnumerable<BiomeDef> __result)
    {
        if (__instance.Parent is Wilderness { edgeBiomes.Length: > 0 } wild)
            __result = __result.Union(wild.edgeBiomes);
    }

    [HarmonyPostfix, HarmonyPatch(typeof(MapGenUtility), nameof(MapGenUtility.IsMixedBiome))]
    static void IsMixedBiome(Map map, ref bool __result)
    {
        if (map.Parent is Wilderness { edgeBiomes.Length: > 0 }) __result = true;
    }
}
