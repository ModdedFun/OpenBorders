using System;
using RimWorld.Planet;
using Verse;

namespace OpenBorders;

internal sealed class Neighborhood
{
    internal const int PreloadDistance = 20;

    // Bit 0 crosses the X edge, bit 1 the Z edge. Crossing flips that bit for every map.
    internal const int EastWest = 1, NorthSouth = 2, Diagonal = 3;
    internal readonly (Map map, Border border)[] maps = new (Map, Border)[4];
    internal Map Local => maps[0].map;
    internal WildernessBuild Build { get; private set; }
    private int loading;
    private Border placement;

    internal void ExposeData()
    {
        Scribe_References.Look(ref maps[0].map, "local");
        ExposeLink(EastWest, "neighbor", "direction", "offset");
        ExposeLink(NorthSouth, "verticalNeighbor", "verticalDirection", "verticalOffset");
        ExposeLink(Diagonal, "diagonal", "diagonalDirection", "diagonalOffset");
        if (Scribe.mode == LoadSaveMode.PostLoadInit && maps[EastWest].border.Z != 0)
            (maps[EastWest], maps[NorthSouth]) = (maps[NorthSouth], maps[EastWest]);
    }

    private void ExposeLink(int index, string name, string step, string origin)
    {
        ref var link = ref maps[index];
        Scribe_References.Look(ref link.map, name);
        var direction = link.border.Step;
        var offset = link.border.Offset;
        Scribe_Values.Look(ref direction, step);
        Scribe_Values.Look(ref offset, origin);
        link.border = new(direction.x, direction.z, offset.x, offset.z);
    }

    internal static bool SupportsTravel(Map map) => map != null && !map.Disposed && !map.IsPocketMap
        && (map.Parent is Wilderness || map.IsPlayerHome) && map.Tile.Valid
        && map.Tile.Layer == Find.WorldGrid.Surface;

    internal void Reset(Map map)
    {
        for (int i = 0; i < maps.Length; i++)
            if (maps[i].map != null) Set(i, null, default);
        maps[0] = (map, default);
    }

    private void Set(int index, Map map, Border border)
    {
        var old = maps[index];
        if (old == (map, border)) return;
        maps[index] = (map, border);
        if (Waves.ShoreChanged == null) return;
        if (old.map is { Disposed: false } && old.map != map) Waves.ShoreChanged(old.map);
        foreach (var link in maps)
            if (link.map is { Disposed: false }) Waves.ShoreChanged(link.map);
    }

    internal int IndexOf(Map map)
    {
        for (int i = 0; i < maps.Length; i++)
            if (maps[i].map == map) return i;
        return -1;
    }

    internal void MoveTo(int index)
    {
        var origin = maps[index].border;
        for (int i = 0; i < maps.Length; i++)
        {
            int other = i ^ index;
            if (i < other) (maps[i], maps[other]) = (maps[other], maps[i]);
            if (maps[i].map != null) maps[i].border = maps[i].border.RelativeTo(origin);
        }
    }

    internal void Advance(bool finish)
    {
        var work = Build;
        try
        {
            if (!work.Advance(finish)) return;
        }
        catch
        {
            Build = null;
            work.Discard();
            throw;
        }
        Build = null;
        work.Publish();
        Set(loading, work.Map, placement);
    }

    internal bool Connect(IntVec3 point, (int x, int z) side)
    {
        int index = side.x != 0 ? EastWest : NorthSouth;
        var (other, border) = maps[index];
        if (other != null && side == (border.X, border.Z))
        {
            int along = border.Along(point - border.Offset);
            if (along >= 0 && along < border.Along(other.Size)) return true;
        }

        var corner = Border.Corner(point.x, point.z, Local.Size.x, Local.Size.z, PreloadDistance);
        var tile = FindAdjacentTile(Local, point, side, PlanetTile.Invalid, corner != default);
        if (!TryTarget(tile, out var target, out var size)) return false;
        var join = corner != default
            ? Border.AtCorner(side.x, side.z, Local.Size.x, Local.Size.z, size.x, size.z, corner)
            : Border.Join(side.x, side.z, Local.Size.x, Local.Size.z, size.x, size.z,
                side.x != 0 ? point.z : point.x);
        Reset(Local);
        Attach(index, tile, target, size, join);
        return true;
    }

    internal bool ConnectCorner((int x, int z) corner)
    {
        if (maps[Diagonal].map != null && maps[Diagonal].border.Step == new IntVec3(corner.x, 0, corner.z))
            return true;

        Set(Diagonal, null, default);
        for (int i = EastWest; i <= NorthSouth; i++)
        {
            var (map, border) = maps[i];
            if (map == null) continue;
            if (i == EastWest ? border.X != corner.x : border.Z != corner.z)
                Set(i, null, default);
            else
                Set(i, map, Place(border.X, border.Z, map.Size));
        }

        for (int i = EastWest; i <= NorthSouth; i++)
        {
            if (maps[i].map != null) continue;
            var exclude = maps[i ^ Diagonal].map?.Tile ?? PlanetTile.Invalid;
            (int x, int z) side = i == EastWest ? (corner.x, 0) : (0, corner.z);
            var tile = FindAdjacentTile(Local, default, side, exclude, true);
            if (!TryTarget(tile, out var target, out var size)) continue;
            Attach(i, tile, target, size, Place(side.x, side.z, size));
            if (Build != null) return true;
        }

        var a = maps[EastWest].map;
        var b = maps[NorthSouth].map;
        if (a == null || b == null) return false;
        var grid = Find.WorldGrid;
        float heading = MathF.Atan2(corner.x, corner.z) * (180f / MathF.PI);
        float best = 60f;
        PlanetTile shared = PlanetTile.Invalid;
        for (int i = 0; i < grid.GetTileNeighborCount(a.Tile); i++)
        {
            var candidate = grid.GetTileNeighbor(a.Tile, i);
            if (candidate == Local.Tile || !grid.IsNeighbor(b.Tile, candidate)) continue;
            float angle = Border.AngularDistance(heading, grid.GetHeadingFromTo(Local.Tile, candidate));
            if (angle >= best) continue;
            best = angle;
            shared = candidate;
        }
        if (!TryTarget(shared, out var diagonal, out var dimensions)) return false;
        Attach(Diagonal, shared, diagonal, dimensions, Place(corner.x, corner.z, dimensions));
        return true;

        Border Place(int x, int z, IntVec3 size) =>
            Border.AtCorner(x, z, Local.Size.x, Local.Size.z, size.x, size.z, corner);
    }

    private static bool TryTarget(PlanetTile tile, out Map target, out IntVec3 size)
    {
        target = tile.Valid ? Current.Game.FindMap(tile) : null;
        size = target?.Size ?? new IntVec3(100, 1, 100);
        if (!tile.Valid || Find.World.Impassable(tile)) return false;
        return target != null ? SupportsTravel(target)
            : !Find.WorldObjects.AnyWorldObjectAt(tile) && tile.Tile.Landmark == null;
    }

    private void Attach(int index, PlanetTile tile, Map target, IntVec3 size, Border border)
    {
        if (target != null)
        {
            Set(index, target, border);
            return;
        }
        loading = index;
        placement = border;
        var source = maps[index == Diagonal ? EastWest : 0];
        var first = new Routes(source.map, border.RelativeTo(source.border));
        Routes[] sides;
        if (index == Diagonal)
        {
            var second = maps[NorthSouth];
            sides = [first, new Routes(second.map, border.RelativeTo(second.border))];
        }
        else sides = [first];
        Build = new WildernessBuild(tile, size, sides);
    }

    private static PlanetTile FindAdjacentTile(Map map, IntVec3 point, (int x, int z) side,
        PlanetTile exclude, bool cardinal)
    {
        var size = map.Size;
        float x = cardinal || side.x != 0 ? side.x : Math.Clamp((2f * point.x + 1) / size.x - 1, -1, 1);
        float z = cardinal || side.z != 0 ? side.z : Math.Clamp((2f * point.z + 1) / size.z - 1, -1, 1);
        float bearing = MathF.Atan2(x, z) * (180f / MathF.PI);
        var grid = Find.WorldGrid;
        var direction = new Border(side.x, side.z, 0, 0);
        var rim = direction.Reverse.EntryCell(direction.Along(point), size);
        bool nearRoad = false, nearRiver = false;
        for (int j = -4; !cardinal && j <= 4; j++)
        {
            var cell = rim + direction.Tangent * j;
            if (!cell.InBounds(map)) continue;
            nearRoad |= map.roadInfo.roadEdgeTiles.Contains(cell);
            nearRiver |= map.terrainGrid.BaseTerrainAt(cell).IsRiver;
        }
        PlanetTile best = PlanetTile.Invalid;
        const float maxAngle = 60f;
        float bestScore = maxAngle;
        int count = grid.GetTileNeighborCount(map.Tile);
        for (int i = 0; i < count; i++)
        {
            PlanetTile tile = grid.GetTileNeighbor(map.Tile, i);
            if (tile == exclude) continue;
            float angle = Border.AngularDistance(bearing, grid.GetHeadingFromTo(map.Tile, tile));
            if (angle >= maxAngle) continue;
            bool matches = nearRoad ? grid.GetRoadDef(map.Tile, tile) != null
                : nearRiver && grid.GetRiverDef(map.Tile, tile) != null;
            float score = matches ? angle - maxAngle : angle;
            if (score >= bestScore) continue;
            best = tile;
            bestScore = score;
        }
        return best;
    }
}
