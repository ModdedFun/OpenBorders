using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;

namespace OpenBorders;

internal sealed class Routes
{
    internal IntVec3 road = IntVec3.Invalid;
    internal float roadAngle = float.NaN;
    internal JoinedRiver river;

    internal static Routes FindConnections(Map source, PlanetTile tile, Border border, IntVec3 size)
    {
        var grid = Find.WorldGrid;
        bool hasRoad = grid.GetRoadDef(tile, source.Tile) != null;
        var link = grid.GetRiverDef(tile, source.Tile);
        if (!hasRoad && link == null) return null;

        var routes = new Routes();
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
            if (width > 0) routes.road = border.EntryCell(first + width / 2, size);
        }
        if (link == null || surface.Rivers.Count != 2) return routes;

        var (start, span) = BestRun(water: true);
        if (span < 2) return routes;
        var mutator = surface.Mutators.FirstOrDefault(m => m.Worker?.GetType() == typeof(TileMutatorWorker_River));
        if (mutator == null) return routes;

        var next = surface.Rivers.First(r => r.neighbor != source.Tile);
        var exit = Vector3Utility.HorizontalVectorFromAngle(grid.GetHeadingFromTo(tile, next.neighbor));
        var tangent = border.Tangent.ToVector3();
        var mouth = border.EntryCell(start, size).ToVector3() + tangent * ((span - 1) * 0.5f);
        var middle = border.EntryCell(start + span / 2, size) + border.EntryToExit;
        var flow = source.waterInfo.GetWaterMovement(middle.ToVector3Shifted());
        var course = new RiverCourse(length, Vector3.Dot(mouth, tangent),
            Vector3.Dot(flow, inward), Vector3.Dot(flow, tangent),
            Vector3.Dot(exit, inward), Vector3.Dot(exit, tangent), next.river.widthOnMap);
        routes.river = new JoinedRiver(mutator, mouth, inward, tangent, course, span, riverSign >= 0);
        return routes;
    }
}

[HarmonyPatch(typeof(GenStep_Roads))]
static class JoinedRoad
{
    // RimWorld adjusts intersection angles but keeps world neighbor order.
    [HarmonyPostfix, HarmonyPatch("CalculateNeededRoads")]
    static void CaptureHeading(Map map, IList __result)
    {
        if (map.Parent is not Wilderness { routes: { } routes } wild || !routes.road.IsValid) return;
        var neighbors = new List<PlanetTile>();
        Find.WorldGrid.GetTileNeighbors(map.Tile, neighbors);
        int index = 0;
        foreach (var tile in neighbors)
        {
            if (Find.WorldGrid.GetRoadDef(map.Tile, tile) == null) continue;
            if (tile == wild.source.Tile)
            {
                var road = __result[index];
                routes.roadAngle = (float)road.GetType().GetField("angle").GetValue(road);
                return;
            }
            index++;
        }
    }

    [HarmonyPrefix, HarmonyPatch("FindRoadExitCell")]
    static bool ChooseExit(Map map, float angle, IntVec3 crossroads, ref IntVec3 __result)
    {
        if (map.Parent is not Wilderness { routes: { } routes } || angle != routes.roadAngle)
            return true;
        if (!routes.road.Walkable(map) || routes.road.GetTerrain(map).IsWater
            || !map.reachability.CanReach(crossroads, routes.road, PathEndMode.OnCell,
                TraverseParms.For(TraverseMode.PassAllDestroyableThings)))
        {
            routes.road = IntVec3.Invalid;
            return true;
        }
        __result = routes.road;
        return false;
    }

    [HarmonyPostfix, HarmonyPatch(nameof(GenStep_Roads.Generate))]
    static void MatchPaving(Map map)
    {
        if (map.Parent is not Wilderness { routes: { } routes } wild
            || !map.roadInfo.roadEdgeTiles.Contains(routes.road)) return;
        var offset = wild.entrance.EntryToExit;
        var origin = wild.source;
        foreach (var exit in origin.roadInfo.roadEdgeTiles)
        {
            var entry = exit - offset;
            if (!entry.InBounds(map) || !entry.OnEdge(map) || entry.DistanceToSquared(routes.road) > 100) continue;
            var paving = exit.GetTerrain(origin);
            var terrain = entry.GetTerrain(map);
            if (!paving.IsRoad || paving.bridge || terrain.IsWater || terrain.bridge || entry.GetEdifice(map) != null)
                continue;
            if (terrain != paving) map.terrainGrid.SetTerrain(entry, paving);
            if (!map.roadInfo.roadEdgeTiles.Contains(entry)) map.roadInfo.roadEdgeTiles.Add(entry);
        }
    }
}
