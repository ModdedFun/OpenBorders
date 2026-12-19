using System;
using System.Runtime.InteropServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace OpenBorders;

internal sealed class JoinedRiver(TileMutatorDef def, Vector3 mouth, Vector3 inward, Vector3 tangent,
    RiverCourse course, int width, bool downstream) : TileMutatorWorker_River(def)
{
    private readonly float radius = width * 0.5f / MathF.Sqrt(1f + course.Slope * course.Slope);

    protected override void GenerateRiverGraph(Map map)
    {
        var start = mouth - inward * 25;
        var end = mouth + inward * (course.Size + 25);
        map.waterInfo.riverGraph.Add(new RiverNode
        {
            start = downstream ? start : end,
            end = downstream ? end : start,
            width = course.ExitWidth
        });
    }

    protected override Vector2 GetDisplacedPoint(RiverNode node, float t)
    {
        float depth = (downstream ? t : 1f - t) * (course.Size + 50) - 25;
        var straight = mouth + inward * depth;
        var center = new Vector2(straight.x, straight.z);
        var noise = base.GetDisplacedPoint(node, t) - center;
        float bend = Math.Clamp(depth / 24f, 0f, 1f);
        return center + course.Offset(depth) * new Vector2(tangent.x, tangent.z)
            + noise * (0.32f * bend * bend);
    }

    protected override float GetRiverWidthAt(RiverNode node, Vector2 cell)
    {
        float depth = (cell.x - mouth.x) * inward.x + (cell.y - mouth.z) * inward.z;
        return Mathf.Lerp(radius, base.GetRiverWidthAt(node, cell), depth / 20f);
    }

    // A wide channel can exceed the native flow lookup radius.
    public override void GeneratePostFog(Map map)
    {
        var node = map.waterInfo.riverGraph[0];
        int count = 2 * map.Size.x * map.Size.z;
        var field = map.waterInfo.riverFlowMap = new(count);
        CollectionsMarshal.SetCount(field, count);
        var edge = (mouth - tangent * Vector3.Dot(mouth, tangent)).ToIntVec3();
        Vector2 Sample(float d)
        {
            float t = (d + 25) / (course.Size + 50);
            return GetDisplacedPoint(node, downstream ? t : 1f - t);
        }
        var step = inward.ToIntVec3();
        var across = tangent.ToIntVec3();
        for (int d = 0; d < course.Size; d++)
        {
            var flow = (Sample(d + 1) - Sample(d - 1)) * (downstream ? 1f : -1f);
            var cell = edge + step * d;
            for (int i = 0; i < course.Size; i++, cell += across)
            {
                if (!map.terrainGrid.BaseTerrainAt(cell).IsRiver) continue;
                int index = 2 * (cell.x * map.Size.z + cell.z);
                field[index] = flow.x;
                field[index + 1] = flow.y;
            }
        }
    }
}

[HarmonyPatch(typeof(TileMutatorWorker_River))]
static class RiverGeneration
{
    [HarmonyPrefix, HarmonyPatch(nameof(TileMutatorWorker_River.GeneratePostTerrain))]
    static bool GenerateTerrain(TileMutatorWorker_River __instance, Map map)
    {
        if (__instance.GetType() != typeof(TileMutatorWorker_River)
            || map.Parent is not Wilderness { routes.river: { } river }) return true;
        river.Init(map);
        river.GeneratePostTerrain(map);
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(nameof(TileMutatorWorker_River.GeneratePostFog))]
    static bool GenerateFlow(TileMutatorWorker_River __instance, Map map)
    {
        if (__instance.GetType() != typeof(TileMutatorWorker_River)
            || map.Parent is not Wilderness { routes.river: { } river }) return true;
        river.GeneratePostFog(map);
        return false;
    }
}
