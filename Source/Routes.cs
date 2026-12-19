using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace OpenBorders;

internal sealed class Routes(Map sourceMap, Border entrance)
{
    internal readonly Map source = sourceMap;
    internal readonly Border border = entrance;
    internal IntVec3 road = IntVec3.Invalid;
    internal float roadAngle = float.NaN;
    internal RiverMouth? mouth;

    internal void FindConnections(PlanetTile tile, IntVec3 size)
    {
        var grid = Find.WorldGrid;
        bool hasRoad = grid.GetRoadDef(tile, source.Tile) != null;
        var link = grid.GetRiverDef(tile, source.Tile);
        if (!hasRoad && link == null) return;

        int length = border.Along(size);
        var inward = border.Step.ToVector3();
        var heading = grid.GetHeadingFromTo(source.Tile, tile);
        var surface = (SurfaceTile)tile.Tile;
        int riverSign = Math.Sign(((SurfaceTile)source.TileInfo).riverDist - surface.riverDist);

        bool Matches(int along, bool water)
        {
            var c = border.EntryCell(along, size) + border.EntryToExit;
            if (!c.InBounds(source)) return false;
            if (water) return source.terrainGrid.BaseTerrainAt(c).IsRiver;
            return source.roadInfo.roadEdgeTiles.Contains(c) && !c.GetTerrain(source).IsWater;
        }

        (int first, int width) BestRun(bool water)
        {
            (int first, int width) best = default;
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < length;)
            {
                while (i < length && !Matches(i, water)) i++;
                if (i == length) break;
                int first = i++;
                while (i < length && Matches(i, water)) i++;
                int width = i - first;
                var cell = border.EntryCell(first + width / 2, size) + border.EntryToExit;
                float score = Math.Min(width, 10) - Border.AngularDistance((cell - source.Center).AngleFlat, heading);
                if (water)
                {
                    var flow = source.waterInfo.GetWaterMovement(cell.ToVector3Shifted());
                    if (Vector3.Dot(flow, inward) * riverSign < -0.05f) continue;
                }
                if (score <= bestScore) continue;
                best = (first, width);
                bestScore = score;
            }
            return best;
        }

        if (hasRoad)
        {
            var (first, width) = BestRun(water: false);
            if (width > 0) road = border.EntryCell(first + width / 2, size);
        }
        if (link == null || surface.Rivers.Count != 2) return;

        var (start, span) = BestRun(water: true);
        if (span < 2) return;
        var tangent = border.Tangent.ToVector3();
        var center = border.EntryCell(start, size).ToVector3() + tangent * ((span - 1) * 0.5f);
        var middle = border.EntryCell(start + span / 2, size) + border.EntryToExit;
        var movement = source.waterInfo.GetWaterMovement(middle.ToVector3Shifted());
        if (!float.IsFinite(movement.sqrMagnitude)) movement = Vector3.zero;
        if (riverSign == 0) riverSign = Math.Sign(Vector3.Dot(movement, inward));
        mouth = new RiverMouth(center, inward, tangent, movement, span, riverSign);
    }
}

[HarmonyPatch(typeof(GenStep_Roads))]
static class JoinedRoad
{
    // RimWorld adjusts intersection angles but keeps world neighbor order.
    [HarmonyPostfix, HarmonyPatch("CalculateNeededRoads")]
    static void CaptureHeading(Map map, IList __result)
    {
        if (map.Parent is not Wilderness { sides: { } sides } || __result.Count == 0) return;
        var neighbors = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(map.Tile, neighbors);
        int index = 0;
        foreach (var tile in neighbors)
        {
            if (Find.WorldGrid.GetRoadDef(map.Tile, tile) == null) continue;
            var road = __result[index++];
            foreach (var side in sides)
                if (tile == side.source.Tile && side.road.IsValid)
                    side.roadAngle = (float)road.GetType().GetField("angle").GetValue(road);
        }
    }

    [HarmonyPrefix, HarmonyPatch("FindRoadExitCell")]
    static bool ChooseExit(Map map, float angle, IntVec3 crossroads, ref IntVec3 __result)
    {
        if (map.Parent is not Wilderness { sides: { } sides }) return true;
        foreach (var side in sides)
        {
            if (angle != side.roadAngle) continue;
            var exit = side.road;
            if (exit == crossroads || !exit.Walkable(map) || exit.GetTerrain(map).IsWater
                || !map.reachability.CanReach(crossroads, exit, PathEndMode.OnCell,
                    TraverseParms.For(TraverseMode.PassAllDestroyableThings)))
            {
                side.road = IntVec3.Invalid;
                return true;
            }
            __result = exit;
            return false;
        }
        return true;
    }

    // Vanilla samples round(0.95 * count), past the end of short corner paths.
    [HarmonyPrefix, HarmonyPatch("RefineEndcap")]
    static bool KeepExit(Map map, List<IntVec3> input, ref List<IntVec3> __result)
    {
        if (map.Parent is not Wilderness { sides: { } sides }) return true;
        if (input.Count > 10 && !Array.Exists(sides, side => side.road == input[^1])) return true;
        __result = new List<IntVec3>(input);
        return false;
    }

    [HarmonyPostfix, HarmonyPatch(nameof(GenStep_Roads.Generate))]
    static void MatchPaving(Map map)
    {
        if (map.Parent is not Wilderness { sides: { } sides }) return;
        foreach (var side in sides)
        {
            if (!side.road.IsValid || !map.roadInfo.roadEdgeTiles.Contains(side.road)) continue;
            foreach (var exit in side.source.roadInfo.roadEdgeTiles)
            {
                var entry = exit - side.border.EntryToExit;
                if (!entry.InBounds(map) || !entry.OnEdge(map) || entry.DistanceToSquared(side.road) > 100)
                    continue;
                var paving = exit.GetTerrain(side.source);
                var terrain = entry.GetTerrain(map);
                if (!paving.IsRoad || paving.bridge || terrain.IsWater || terrain.bridge || entry.GetEdifice(map) != null)
                    continue;
                if (terrain != paving) map.terrainGrid.SetTerrain(entry, paving);
                if (!map.roadInfo.roadEdgeTiles.Contains(entry)) map.roadInfo.roadEdgeTiles.Add(entry);
            }
        }
    }
}
