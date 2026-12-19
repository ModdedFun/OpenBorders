using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace OpenBorders;

public sealed class Wilderness : MapParent
{
    internal IntVec3 waveOrigin;
    internal Routes[] sides;
    internal TileMutatorWorker_River river;
    internal BiomeDef[] edgeBiomes = [];
    private List<BiomeEdge> edges;
    private BiomeDef[] incomingCells;

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref waveOrigin, "waveOrigin");
        Scribe_Collections.Look(ref edges, "biomeEdges", LookMode.Deep);
        if (Scribe.mode != LoadSaveMode.LoadingVars) return;
        if (edges == null)
        {
            BiomeDef previous = null;
            Scribe_Defs.Look(ref previous, "incomingBiome");
            if (previous == null) return;
            var direction = IntVec3.Zero;
            Scribe_Values.Look(ref direction, "biomeDirection");
            edges = [new BiomeEdge { step = direction, biomes = [previous] }];
        }
        edgeBiomes = edges.SelectMany(edge => edge.biomes).Distinct().ToArray();
    }

    internal BiomeDef IncomingAt(Map map, IntVec3 cell)
    {
        if (edges == null) return null;
        incomingCells ??= JoinedBiome.BuildMask(map, edges);
        return incomingCells[map.cellIndices.CellToIndex(cell)];
    }

    internal static Wilderness Create(PlanetTile tile, IntVec3 size, Routes[] sides)
    {
        var parent = (Wilderness)WorldObjectMaker.MakeWorldObject(
            DefDatabase<WorldObjectDef>.GetNamed("OpenBorders_Wilderness"));
        parent.Tile = tile;
        parent.sides = sides;
        var first = sides[0];
        parent.waveOrigin = ((first.source.Parent as Wilderness)?.waveOrigin ?? IntVec3.Zero)
            + first.border.Offset;
        foreach (var side in sides) side.FindConnections(tile, size);
        parent.river = JoinedRiver.Create(tile, size, sides);

        bool mixed = tile.Tile.Biomes.Skip(1).Any();
        if (sides.Length == 2 || !mixed)
        {
            parent.edges = sides.Select(side => BiomeEdge.Sample(side, size, tile.Tile.PrimaryBiome)).ToList();
            parent.edgeBiomes = parent.edges.SelectMany(edge => edge.biomes).Distinct().ToArray();
            if (!mixed && parent.edgeBiomes.All(b => b == tile.Tile.PrimaryBiome))
            {
                parent.edges = null;
                parent.edgeBiomes = [];
            }
        }
        return parent;
    }

    public override bool ShouldRemoveMapNow(out bool alsoRemoveWorldObject)
    {
        Map map = Map;
        alsoRemoveWorldObject = sides == null && map != Find.CurrentMap
            && !Current.Game.GetComponent<Crossing>().Contains(map)
            && !map.mapPawns.AnyPawnBlockingMapRemoval
            && !TransporterUtility.IncomingTransporterPreventingMapRemoval(map)
            && !map.listerBuildings.allBuildingsColonist.Any();
        return alsoRemoveWorldObject;
    }
}
