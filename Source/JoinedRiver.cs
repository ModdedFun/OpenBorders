using System;
using System.Linq;
using System.Runtime.InteropServices;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace OpenBorders;

internal readonly record struct RiverMouth(Vector3 Center, Vector3 Inward, Vector3 Tangent,
    Vector3 Flow, int Width, int Sign)
{
    internal float SlopeToward(Vector3 across)
    {
        float inward = Vector3.Dot(Flow, Inward);
        return Math.Abs(inward) < 0.001f ? 0f : Math.Clamp(Vector3.Dot(Flow, across) / inward, -1f, 0.5f);
    }
}

internal sealed class JoinedRiver(TileMutatorDef def, Vector3 mouth, Vector3 inward, Vector3 tangent,
    RiverCourse course, int width, bool downstream) : TileMutatorWorker_River(def)
{
    private readonly float radius = width * 0.5f / MathF.Sqrt(1f + course.Slope * course.Slope);

    internal static TileMutatorWorker_River Create(PlanetTile tile, IntVec3 size, Routes[] sides)
    {
        var side = sides.FirstOrDefault(s => s.mouth.HasValue);
        if (side == null) return null;
        var mutator = tile.Tile.Mutators.FirstOrDefault(m => m.Worker?.GetType() == typeof(TileMutatorWorker_River));
        if (mutator == null) return null;
        var first = side.mouth.Value;
        if (sides.Length == 2 && sides[0].mouth.HasValue && sides[1].mouth is { } second)
        {
            if (first.Sign < second.Sign) (first, second) = (second, first);
            return new CornerRiver(mutator, size.x, first, second);
        }

        var next = ((SurfaceTile)tile.Tile).Rivers.First(r => r.neighbor != side.source.Tile);
        var exit = Vector3Utility.HorizontalVectorFromAngle(Find.WorldGrid.GetHeadingFromTo(tile, next.neighbor));
        var path = new RiverCourse(side.border.Along(size), Vector3.Dot(first.Center, first.Tangent),
            Vector3.Dot(first.Flow, first.Inward), Vector3.Dot(first.Flow, first.Tangent),
            Vector3.Dot(exit, first.Inward), Vector3.Dot(exit, first.Tangent), next.river.widthOnMap);
        return new JoinedRiver(mutator, first.Center, first.Inward, first.Tangent, path, first.Width, first.Sign >= 0);
    }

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

internal sealed class CornerRiver : TileMutatorWorker_River
{
    private const float Padding = 25f;
    private readonly RiverMouth start, end;
    private readonly Vector3 corner, axis;
    private readonly RiverBend bend;
    private readonly float startRadius, endRadius;

    internal CornerRiver(TileMutatorDef def, int size, RiverMouth start, RiverMouth end) : base(def)
    {
        this.start = start;
        this.end = end;
        axis = start.Inward - end.Inward;
        float across = Vector3.Dot(start.Center - end.Center, end.Inward);
        float forward = Vector3.Dot(end.Center - start.Center, start.Inward);
        corner = start.Center - end.Inward * across;
        float entrySlope = start.SlopeToward(end.Inward);
        float exitSlope = end.SlopeToward(start.Inward);
        bend = new RiverBend(size, across, forward, entrySlope, exitSlope);
        startRadius = 0.5f * start.Width / MathF.Sqrt(1 + entrySlope * entrySlope);
        endRadius = 0.5f * end.Width / MathF.Sqrt(1 + exitSlope * exitSlope);
    }

    protected override void GenerateRiverGraph(Map map)
    {
        // RimWorld projects each cell onto the node before calling GetDisplacedPoint.
        var origin = start.Center - axis * (Padding * 0.5f);
        map.waterInfo.riverGraph.Add(new RiverNode
        {
            start = origin,
            end = origin + axis * ((bend.Length + 2 * Padding) * 0.5f),
            width = Math.Max(start.Width, end.Width)
        });
    }

    protected override Vector2 GetDisplacedPoint(RiverNode node, float t)
    {
        var (x, z) = bend.Point(t * (bend.Length + 2 * Padding) - Padding);
        var center = corner + end.Inward * x + start.Inward * z;
        return new Vector2(center.x, center.z);
    }

    protected override float GetRiverWidthAt(RiverNode node, Vector2 cell)
    {
        float d = Vector3.Dot(new Vector3(cell.x, 0, cell.y) - start.Center, axis);
        float radius = Mathf.Lerp(startRadius, endRadius, d / bend.Length);
        float interior = Mathf.Clamp01(Math.Min(d, bend.Length - d) / 18f);
        return radius * (1f + 0.15f * interior * riverWidthNoise.GetValue(cell));
    }

    public override void GeneratePostFog(Map map)
    {
        int count = 2 * map.Area;
        var field = map.waterInfo.riverFlowMap = new(count);
        CollectionsMarshal.SetCount(field, count);
        var node = map.waterInfo.riverGraph[0];
        foreach (var cell in map.AllCells)
        {
            if (!map.terrainGrid.BaseTerrainAt(cell).IsRiver) continue;
            float t = GetTValue(node, new Vector2(cell.x, cell.z));
            var flow = (GetDisplacedPoint(node, t + 0.001f) - GetDisplacedPoint(node, t - 0.001f)).normalized * 2f;
            int index = 2 * (cell.x * map.Size.z + cell.z);
            field[index] = flow.x;
            field[index + 1] = flow.y;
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
            || map.Parent is not Wilderness { river: { } river }) return true;
        river.Init(map);
        river.GeneratePostTerrain(map);
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(nameof(TileMutatorWorker_River.GeneratePostFog))]
    static bool GenerateFlow(TileMutatorWorker_River __instance, Map map)
    {
        if (__instance.GetType() != typeof(TileMutatorWorker_River)
            || map.Parent is not Wilderness { river: { } river }) return true;
        river.GeneratePostFog(map);
        return false;
    }
}
