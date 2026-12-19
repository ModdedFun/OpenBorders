using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace OpenBorders;

public sealed class Wilderness : MapParent
{
    internal Border entrance;
    internal IntVec3 waveOrigin;
    internal Map source;
    internal Map secondSource;
    internal Border secondEntrance;
    internal Routes routes;
    internal BiomeDef incoming;
    private bool[] incomingCells;

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref waveOrigin, "waveOrigin");
        Scribe_Defs.Look(ref incoming, "incomingBiome");
        if (incoming == null) return;
        var direction = entrance.Step;
        Scribe_Values.Look(ref direction, "biomeDirection");
        if (Scribe.mode == LoadSaveMode.LoadingVars)
            entrance = new Border(direction.x, direction.z, 0, 0);
    }

    internal bool UsesIncomingBiome(Map map, IntVec3 cell)
    {
        incomingCells ??= JoinedBiome.BuildMask(map, entrance);
        return incomingCells[map.cellIndices.CellToIndex(cell)];
    }

    internal static Wilderness Create(Map origin, PlanetTile tile, IntVec3 size, Border entrance)
    {
        var parent = (Wilderness)WorldObjectMaker.MakeWorldObject(
            DefDatabase<WorldObjectDef>.GetNamed("OpenBorders_Wilderness"));
        parent.Tile = tile;
        parent.entrance = entrance;
        parent.waveOrigin = ((origin.Parent as Wilderness)?.waveOrigin ?? IntVec3.Zero)
            + entrance.Offset;
        parent.source = origin;
        if (origin.Biome != tile.Tile.PrimaryBiome && !tile.Tile.Biomes.Skip(1).Any())
            parent.incoming = origin.Biome;
        parent.routes = Routes.FindConnections(origin, tile, entrance, size);
        return parent;
    }

    public override bool ShouldRemoveMapNow(out bool alsoRemoveWorldObject)
    {
        Map map = Map;
        alsoRemoveWorldObject = source == null && map != Find.CurrentMap
            && !Current.Game.GetComponent<Crossing>().Contains(map)
            && !map.mapPawns.AnyPawnBlockingMapRemoval
            && !TransporterUtility.IncomingTransporterPreventingMapRemoval(map)
            && !map.listerBuildings.allBuildingsColonist.Any();
        return alsoRemoveWorldObject;
    }
}
