using System;
using RimWorld;
using Verse;

namespace OpenBorders;

public sealed class JoinTerrain : GenStep
{
    public bool relief;
    public override int SeedPart => relief ? 17183941 : 17183942;

    public override void Generate(Map map, GenStepParams parms)
    {
        var wilderness = (Wilderness)map.Parent;
        Join(map, wilderness.source, wilderness.entrance, wilderness.routes);
        if (wilderness.secondSource != null)
            Join(map, wilderness.secondSource, wilderness.secondEntrance, null);
    }

    private void Join(Map map, Map source, Border border, Routes routes)
    {
        int length = border.Along(map.Size);
        var elevation = MapGenerator.Elevation;
        var caves = MapGenerator.Caves;
        var stones = relief ? new ThingDef[length] : null;

        for (int i = 0; i < length; i++)
        {
            var edge = border.EntryCell(i, map.Size);
            var from = edge + border.EntryToExit;
            if (!from.InBounds(source)) continue;

            var wall = from.GetEdifice(source)?.def;
            bool rock = wall?.building?.isNaturalRock == true;
            if (relief && rock && !wall.building.isResourceRock && wall.building.naturalTerrain != null)
                stones[i] = wall;
            float phase = i + map.Tile.tileId % 197;
            int depth = 4 + (int)MathF.Round(1.45f * MathF.Sin(phase * 0.39f) + 0.8f * MathF.Sin(phase * 0.91f));
            if (relief)
            {
                for (int j = 0; j < depth; j++)
                {
                    var cell = edge + border.Step * j;
                    float original = elevation[cell];
                    float rim = rock ? 0.82f : Math.Min(0.52f, original);
                    // The rock, thin roof and thick roof thresholds are 0.7, 0.728 and 0.798.
                    if (rock && j == 0)
                    {
                        var roof = from.GetRoof(source);
                        rim = roof == RoofDefOf.RoofRockThick ? 0.82f : roof == RoofDefOf.RoofRockThin ? 0.76f : 0.715f;
                    }
                    float t = (float)j / depth;
                    elevation[cell] = rim + (original - rim) * t * t;
                    if (rock && j < 2) caves[cell] = 0;
                }
                continue;
            }

            var terrain = source.terrainGrid.BaseTerrainAt(from);
            if (rock || !terrain.natural || terrain.temporary || terrain.layerable
                || terrain.isFoundation || terrain.IsFlood || terrain.dontRender)
                continue;
            if (terrain.IsRiver && routes?.river != null)
            {
                var river = edge.GetTerrain(map);
                if (river.IsRiver && river != terrain && edge.GetEdifice(map) == null)
                    map.terrainGrid.SetTerrain(edge, terrain);
                continue;
            }
            if (terrain.IsRiver)
                terrain = terrain.passability == Traversability.Impassable
                    ? TerrainDefOf.WaterDeep : TerrainDefOf.WaterShallow;

            for (int j = 0; j < depth; j++)
            {
                var cell = edge + border.Step * j;
                var native = cell.GetTerrain(map);
                if (!native.natural || native.IsRiver || native.IsOcean || native.temporary || native == terrain)
                    continue;
                if (cell.GetEdifice(map) == null) map.terrainGrid.SetTerrain(cell, terrain);
            }
        }
        if (relief) JoinedStone.ExtendRockNoise(map, border, stones);
    }
}
