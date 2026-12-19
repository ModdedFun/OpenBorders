using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace OpenBorders;

public sealed class Crossing : GameComponent
{
    private Map local;
    private Map neighbor;
    private Border border;
    private Weather transition;
    private TravelCamera follow;
    private WildernessBuild build;
    private (IntVec3 click, (Pawn pawn, Job job)[] selection)? pending;
    private List<Traveler> group = new();
    internal Map Neighbor => neighbor;

    public Crossing(Game game) { }

    public override void GameComponentUpdate()
    {
        if (build != null && Current.ProgramState == ProgramState.Playing && !LongEventHandler.ShouldWaitForEvent)
            AdvanceBuild(finish: false);
    }

    internal void AdvanceBuild(bool finish)
    {
        if (build == null) return;
        if (pending is { } order)
        {
            var selected = Find.Selector.SelectedPawns;
            if (selected.Count != order.selection.Length) pending = null;
            for (int i = 0; pending != null && i < selected.Count; i++)
            {
                var (pawn, job) = order.selection[i];
                if (pawn != selected[i] || !CanTravel(pawn) || pawn.CurJob != job && pawn.CurJob?.playerForced == true)
                    pending = null;
            }
        }

        var work = build;
        try
        {
            if (!work.Advance(finish)) return;
        }
        catch
        {
            build = null;
            pending = null;
            work.Discard();
            throw;
        }
        build = null;
        var click = pending?.click;
        pending = null;
        var source = work.Publish();
        if (Find.CurrentMap != source) return;
        SetBorder(source, work.Map, work.Parent.entrance);
        if (click.HasValue) Order(click.Value);
    }

    public override void ExposeData()
    {
        Scribe_References.Look(ref local, "local");
        Scribe_References.Look(ref neighbor, "neighbor");
        var direction = border.Step;
        var offset = border.Offset;
        Scribe_Values.Look(ref direction, "direction");
        Scribe_Values.Look(ref offset, "offset");
        border = new(direction.x, direction.z, offset.x, offset.z);
        Scribe_Collections.Look(ref group, "travelers", LookMode.Deep);
        group ??= new();
    }

    private static bool SupportsTravel(Map map) => map != null && !map.Disposed && !map.IsPocketMap
        && (map.Parent is Wilderness || map.IsPlayerHome) && map.Tile.Valid
        && map.Tile.Layer == Find.WorldGrid.Surface;

    private static bool CanTravel(Pawn pawn) => pawn.Spawned && pawn.Map == Find.CurrentMap && pawn.Drafted
        && pawn.IsColonistPlayerControlled && !pawn.Downed && !pawn.InMentalState
        && pawn.carryTracker.CarriedThing == null;

    public override void GameComponentTick()
    {
        Map map = Find.CurrentMap;
        if (local != null && (local != map || neighbor == null || neighbor.Disposed))
        {
            follow = null;
            group.Clear();
            SetBorder(null, null, default);
        }
        if (!WorldRendererUtility.DrawingMap || !Current.Game.PlayerHasControl)
            return;
        if (group.Count != 0)
        {
            CheckArrival();
            return;
        }

        if (build != null || Find.TickManager.TicksGame % 15 != 0
            || Find.Selector.NumSelected == 0 || !SupportsTravel(map))
            return;
        foreach (Pawn pawn in Find.Selector.SelectedPawns)
        {
            if (!CanTravel(pawn)) continue;
            var position = pawn.Position;
            if (!CellRect.WholeMap(map).IsOnEdge(position, 20) || !Find.CameraDriver.CurrentViewRect.Contains(position))
                continue;
            var side = Border.Side(position.x, position.z, map.Size.x, map.Size.z);
            if (neighbor != null && side != (border.X, border.Z)
                && CellRect.WholeMap(map).IsOnEdge(position, Rot4.FromIntVec3(border.Step)))
                return;
            Connect(map, position, side);
            return;
        }
    }

    private bool Connect(Map map, IntVec3 point, (int x, int z) side)
    {
        if (local == map && neighbor is { Disposed: false } && side == (border.X, border.Z))
        {
            int along = border.Along(point - border.Offset);
            if (along >= 0 && along < border.Along(neighbor.Size)) return true;
        }

        PlanetTile tile = FindAdjacentTile(map, point, side);
        if (!tile.Valid || Find.World.Impassable(tile))
            return false;
        Map target = Current.Game.FindMap(tile);
        var size = target?.Size ?? new IntVec3(100, 1, 100);
        var join = Border.Join(side.x, side.z, map.Size.x, map.Size.z, size.x, size.z,
            side.x != 0 ? point.z : point.x);
        if (target == null)
        {
            if (Find.WorldObjects.AnyWorldObjectAt(tile) || tile.Tile.Landmark != null)
                return false;
            build = new WildernessBuild(map, tile, size, join);
            return true;
        }
        if (!SupportsTravel(target)) return false;

        SetBorder(map, target, join);
        return true;
    }

    private void SetBorder(Map map, Map target, Border join)
    {
        if (local != map) Waves.ShoreChanged?.Invoke(local);
        if (neighbor != target) Waves.ShoreChanged?.Invoke(neighbor);
        local = map;
        neighbor = target;
        border = join;
        Waves.ShoreChanged?.Invoke(local);
        Waves.ShoreChanged?.Invoke(neighbor);
    }

    internal (Map map, Border border) NeighborOf(Map map) => map == local ? (neighbor, border)
        : map == neighbor ? (local, border.Reverse) : default;

    private static PlanetTile FindAdjacentTile(Map map, IntVec3 point, (int x, int z) side)
    {
        var size = map.Size;
        float x = side.x != 0 ? side.x : Math.Clamp((2f * point.x + 1) / size.x - 1, -1, 1);
        float z = side.z != 0 ? side.z : Math.Clamp((2f * point.z + 1) / size.z - 1, -1, 1);
        float bearing = MathF.Atan2(x, z) * (180f / MathF.PI);
        var grid = Find.WorldGrid;
        var direction = new Border(side.x, side.z, 0, 0);
        var rim = direction.Reverse.EntryCell(direction.Along(point), size);
        bool nearRoad = false, nearRiver = false;
        for (int j = -4; j <= 4; j++)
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

    internal bool Order(IntVec3 click)
    {
        Map map = Find.CurrentMap;
        if (!Current.Game.PlayerHasControl || !SupportsTravel(map)) return false;
        var pawns = Find.Selector.SelectedPawns;
        if (pawns.Count == 0 || !pawns.All(CanTravel)) return false;

        var side = Border.Side(click.x, click.z, map.Size.x, map.Size.z);
        if (build == null && !Connect(map, click, side))
            return Reject("OB_Blocked");
        group.Clear();
        if (build != null)
        {
            follow = null;
            pending = (click, pawns.Select(pawn => (pawn, pawn.CurJob)).ToArray());
            return true;
        }

        // ClampInsideMap mutates its receiver.
        var goal = (click - border.Offset).ClampInsideMap(neighbor);
        var edge = click.ClampInsideMap(map);
        foreach (var pawn in pawns)
        {
            var traveler = PlanRoute(pawn, edge, goal);
            if (traveler == null) return Reject("OB_NoPath");
            group.Add(traveler);
        }

        foreach (var traveler in group)
        {
            if (!traveler.pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.Goto, traveler.exit)))
                return Reject("OB_Interrupted");
            FleckMaker.Static(traveler.exit, map, FleckDefOf.FeedbackGoto);
        }
        follow = new TravelCamera(group, border.Step.ToVector3());
        return true;
    }

    private Traveler PlanRoute(Pawn pawn, IntVec3 edge, IntVec3 goal)
    {
        var tangent = border.Tangent;
        for (int i = 0; i <= 32; i++)
        {
            var exit = edge + tangent * Border.SlotOffset(i);
            var entry = exit - border.EntryToExit;
            if (!exit.InBounds(local) || !exit.StandableBy(local, pawn) || exit.Fogged(local)
                || !CanOccupy(entry, pawn) || group.Exists(other => other.exit == exit)
                || !pawn.CanReach(exit, PathEndMode.OnCell, Danger.Deadly))
                continue;

            for (int j = 0; j <= 16; j++)
            {
                var destination = goal + tangent * Border.SlotOffset(j);
                if (!group.Exists(other => other.goal == destination) && CanContinue(entry, destination, pawn))
                    return new Traveler { pawn = pawn, exit = exit, entry = entry, goal = destination };
            }
        }
        return null;
    }

    private bool CanOccupy(IntVec3 cell, Pawn pawn) => cell.InBounds(neighbor) && !cell.Fogged(neighbor)
        && cell.StandableBy(neighbor, pawn) && cell.GetFirstPawn(neighbor) == null
        && !cell.ContainsStaticFire(neighbor);

    // RimWorld rejects pawn-specific reachability until the pawn is spawned here.
    private bool CanContinue(IntVec3 entry, IntVec3 goal, Pawn pawn) => CanOccupy(goal, pawn)
        && neighbor.reachability.CanReach(entry, goal, PathEndMode.OnCell,
            TraverseMode.NoPassClosedDoors, Danger.Deadly);

    private bool Reject(string key)
    {
        follow = null;
        group.Clear();
        Messages.Message(key.Translate(), MessageTypeDefOf.RejectInput, historical: false);
        return true;
    }

    private void CheckArrival()
    {
        if (!group.TrueForAll(t => t.IsFollowingOrder))
        {
            Reject("OB_Interrupted");
            return;
        }
        if (group.Exists(t => t.pawn.Position != t.exit)) return;
        foreach (var traveler in group)
        {
            var pawn = traveler.pawn;
            if (CanOccupy(traveler.entry, pawn) && CanContinue(traveler.entry, traveler.goal, pawn)) continue;
            Reject("OB_NoPath");
            return;
        }

        Cross();
    }

    private void Cross()
    {
        var camera = Find.CameraDriver;
        var offset = border.Offset.ToVector3();
        float zoom = camera.RootSize;
        var position = (follow?.DisplayPosition(zoom) ?? camera.MyCamera.transform.position) - offset;
        var party = group;
        var facing = Rot4.FromIntVec3(border.Step);
        group = new();
        foreach (var traveler in party)
        {
            var pawn = traveler.pawn;
            var tweener = pawn.Drawer.tweener;
            tweener.PreDrawPosCalculation();
            traveler.lastDrawPos = tweener.TweenedPos - offset;

            bool fireAtWill = pawn.drafter.FireAtWill;
            pawn.GetLord()?.Notify_PawnLost(pawn, PawnLostCondition.ExitedMap);
            pawn.DeSpawnOrDeselect();
            GenSpawn.Spawn(pawn, traveler.entry, neighbor, facing);
            pawn.drafter.Drafted = true;
            pawn.drafter.FireAtWill = fireAtWill;
        }

        transition = new Weather(local);
        (local, neighbor) = (neighbor, local);
        border = border.Reverse;
        Current.Game.CurrentMap = local;
        foreach (var traveler in party)
        {
            var pawn = traveler.pawn;
            Find.Selector.Select(pawn, playSound: false);
            if (traveler.goal != traveler.entry)
                pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.Goto, traveler.goal));
            pawn.Drawer.tweener.ResetTweenedPosToRoot();
            TweenedPosition(pawn.Drawer.tweener) = traveler.lastDrawPos;
        }

        if (follow != null) follow.MapOffset = offset;
        camera.SetRootPosAndSize(position, zoom);
        Current.SubcameraDriver.UpdatePositions(camera.MyCamera);
        LastViewFrame(null) = -1;
    }

    internal bool UpdateCamera(CameraDriver camera, bool manual, ref Vector3 root)
    {
        if (follow == null) return false;
        if (manual || local != Find.CurrentMap || !WorldRendererUtility.DrawingMap
            || !follow.Update(local, camera.RootSize))
        {
            follow = null;
            return false;
        }
        var display = follow.DisplayPosition(camera.RootSize);
        root.x = display.x;
        root.z = display.z;
        LastViewFrame(null) = -1;
        return true;
    }

    [UnsafeAccessor(UnsafeAccessorKind.StaticField, Name = "lastViewRectGetFrame")]
    private static extern ref int LastViewFrame(CameraDriver driver);
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "tweenedPos")]
    private static extern ref Vector3 TweenedPosition(PawnTweener tweener);

    public override void GameComponentOnGUI()
    {
        if (Event.current.type != EventType.Repaint || !WorldRendererUtility.DrawingMap
            || Find.Selector.NumSelected == 0 || !SupportsTravel(Find.CurrentMap)
            || UI.MouseCell().InBounds(Find.CurrentMap) || Find.WindowStack.MouseObscuredNow)
            return;
        var selected = Find.Selector.SelectedPawns;
        if (selected.Count > 0 && selected.All(CanTravel))
            GenUI.DrawMouseAttachment(null, "OB_Hint".Translate(), drawTextBackground: true,
                textBgColor: new Color(0.08f, 0.09f, 0.1f, 0.85f));
    }

    internal bool DrawNeighbor(Map map) => local == map && neighbor is { Disposed: false }
        && map.DrawMapClippers && !WorldComponent_GravshipController.GravshipRenderInProgess
        && Panorama.Draw(map, neighbor, border);

    internal bool DrawWeather(WeatherManager weather)
    {
        if (transition == null) return false;
        if (weather.map == local && transition.Draw(weather)) return true;
        transition = null;
        return false;
    }

    public sealed class Traveler : IExposable
    {
        public Pawn pawn;
        public IntVec3 exit, entry, goal;
        internal Vector3 lastDrawPos;

        internal bool IsFollowingOrder
        {
            get
            {
                if (pawn == null || !CanTravel(pawn) || pawn.jobs.jobQueue.Count != 0) return false;
                return pawn.CurJobDef == JobDefOf.Goto
                    ? pawn.CurJob.targetA.Cell == exit
                    : pawn.Position == exit && pawn.CurJob?.playerForced != true;
            }
        }

        public void ExposeData()
        {
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_Values.Look(ref exit, "exit");
            Scribe_Values.Look(ref entry, "entry");
            Scribe_Values.Look(ref goal, "goal");
        }
    }
}
