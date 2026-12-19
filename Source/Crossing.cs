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
using static OpenBorders.Neighborhood;

namespace OpenBorders;

public sealed class Crossing : GameComponent
{
    private readonly Neighborhood area = new();
    private int leg;
    private Weather transition;
    private TravelCamera follow;
    private bool resumeFollow;
    private (IntVec3 click, (Pawn pawn, Job job)[] selection)? pending;
    private List<Traveler> group = new();

    public Crossing(Game game) { }

    internal bool Contains(Map map) => area.IndexOf(map) >= 0;

    internal Map NeighborAt(Map map, ref IntVec3 cell)
    {
        foreach (var source in area.maps)
        {
            if (source.map != map) continue;
            var point = cell + source.border.Offset;
            foreach (var (other, border) in area.maps)
            {
                if (other == null || other.Disposed || other == map) continue;
                var position = point - border.Offset;
                if (!position.InBounds(other)) continue;
                cell = position;
                return other;
            }
        }
        return null;
    }

    public override void GameComponentUpdate()
    {
        if ((area.Build != null || pending != null) && Current.ProgramState == ProgramState.Playing
            && !LongEventHandler.ShouldWaitForEvent)
            AdvanceBuild(finish: false);
    }

    internal void AdvanceBuild(bool finish)
    {
        if (area.Build != null) area.Advance(finish);
        if (pending is not { } order) return;
        var selected = Find.Selector.SelectedPawns;
        if (selected.Count != order.selection.Length || Find.CurrentMap != area.Local) pending = null;
        for (int i = 0; pending != null && i < selected.Count; i++)
        {
            var (pawn, job) = order.selection[i];
            if (pawn != selected[i] || !CanTravel(pawn) || pawn.CurJob != job && pawn.CurJob?.playerForced == true)
                pending = null;
        }
        if (pending == null || area.Build != null || finish) return;
        pending = null;
        Order(order.click);
    }

    public override void ExposeData()
    {
        area.ExposeData();
        Scribe_Values.Look(ref leg, "leg");
        if (Scribe.mode == LoadSaveMode.Saving) resumeFollow = follow != null && group.Count != 0;
        Scribe_Values.Look(ref resumeFollow, "following");
        Scribe_Collections.Look(ref group, "travelers", LookMode.Deep);
        group ??= new();
        if (Scribe.mode == LoadSaveMode.PostLoadInit && group.Count > 0 && leg == 0)
            leg = area.maps[EastWest].map == null ? NorthSouth : EastWest;
    }

    public override void LoadedGame()
    {
        if (resumeFollow && group.Count != 0)
            follow = new TravelCamera(group, area, Destination);
    }

    private int Destination => group[0].next == null ? leg : Diagonal;

    private static bool CanTravel(Pawn pawn) => pawn.Map == Find.CurrentMap && Ready(pawn);

    private static bool Ready(Pawn pawn) => pawn.Spawned && pawn.Drafted
        && pawn.IsColonistPlayerControlled && !pawn.Downed && !pawn.InMentalState
        && pawn.carryTracker.CarriedThing == null;

    public override void GameComponentTick()
    {
        Map map = Find.CurrentMap;
        if (area.Local != map || Array.Exists(area.maps, link => link.map is { Disposed: true }))
        {
            follow = null;
            group.Clear();
            pending = null;
            area.Reset(map);
        }
        if (!WorldRendererUtility.DrawingMap || !Current.Game.PlayerHasControl)
            return;
        if (group.Count != 0)
        {
            CheckArrival();
            return;
        }

        if (area.Build != null || pending != null || Find.TickManager.TicksGame % 15 != 0
            || Find.Selector.NumSelected == 0 || !SupportsTravel(map))
            return;
        foreach (Pawn pawn in Find.Selector.SelectedPawns)
        {
            if (!CanTravel(pawn)) continue;
            var position = pawn.Position;
            if (!CellRect.WholeMap(map).IsOnEdge(position, PreloadDistance) || !Find.CameraDriver.CurrentViewRect.Contains(position))
                continue;
            var corner = Border.Corner(position.x, position.z, map.Size.x, map.Size.z, PreloadDistance);
            if (corner != default) area.ConnectCorner(corner);
            else area.Connect(position, Border.Side(position.x, position.z, map.Size.x, map.Size.z));
            return;
        }
    }

    internal bool Order(IntVec3 click)
    {
        Map map = Find.CurrentMap;
        if (!Current.Game.PlayerHasControl || !SupportsTravel(map)) return false;
        var pawns = Find.Selector.SelectedPawns;
        if (pawns.Count == 0 || !pawns.All(CanTravel)) return false;

        if (area.Local != map) area.Reset(map);
        pending = null;
        group.Clear();
        var corner = Border.Corner(click.x, click.z, map.Size.x, map.Size.z, 0);
        var side = Border.Side(click.x, click.z, map.Size.x, map.Size.z);
        bool diagonal = corner != default;
        if (area.Build == null && !(diagonal ? area.ConnectCorner(corner) : area.Connect(click, side)))
            return Reject("OB_Blocked");
        if (area.Build != null)
        {
            follow = null;
            pending = (click, pawns.Select(pawn => (pawn, pawn.CurJob)).ToArray());
            return true;
        }

        leg = side.x != 0 ? EastWest : NorthSouth;
        if (!PlanGroup(click, diagonal))
        {
            if (!diagonal) return Reject("OB_NoPath");
            leg ^= Diagonal;
            if (!PlanGroup(click, true)) return Reject("OB_NoPath");
        }

        foreach (var traveler in group)
        {
            if (!traveler.pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.Goto, traveler.exit)))
                return Reject("OB_Interrupted");
            FleckMaker.Static(traveler.exit, map, FleckDefOf.FeedbackGoto);
        }
        follow = new TravelCamera(group, area, Destination);
        return true;
    }

    private bool PlanGroup(IntVec3 click, bool diagonal)
    {
        group.Clear();
        var (middle, first) = area.maps[leg];
        var (destination, last) = area.maps[diagonal ? Diagonal : leg];
        var goal = (click - last.Offset).ClampInsideMap(destination);
        var edge = click.ClampInsideMap(area.Local);
        foreach (var pawn in Find.Selector.SelectedPawns)
        {
            Traveler route = null;
            for (int i = 0; i <= 32 && route == null; i++)
            {
                var exit = edge + first.Tangent * Border.SlotOffset(i);
                var entry = exit - first.EntryToExit;
                if (!exit.InBounds(area.Local) || !exit.StandableBy(area.Local, pawn) || exit.Fogged(area.Local)
                    || !CanOccupy(middle, entry, pawn) || group.Exists(t => t.exit == exit)
                    || !pawn.CanReach(exit, PathEndMode.OnCell, Danger.Deadly))
                    continue;

                if (!diagonal)
                    route = FinishRoute(pawn, exit, entry, destination, goal, first, false);
                else
                {
                    var second = last.RelativeTo(first);
                    var turn = (edge - first.Offset).ClampInsideMap(middle);
                    for (int j = 0; j <= 16 && route == null; j++)
                    {
                        var via = turn + first.Step * j;
                        var arrival = via - second.EntryToExit;
                        if (!CanOccupy(destination, arrival, pawn) || group.Exists(t => t.goal == via)
                            || !CanContinue(middle, entry, via, pawn)) continue;
                        var next = FinishRoute(pawn, via, arrival, destination, goal, second, true);
                        if (next != null)
                            route = new Traveler { pawn = pawn, exit = exit, entry = entry, goal = via, next = next };
                    }
                }
            }
            if (route == null) return false;
            group.Add(route);
        }
        return true;
    }

    private Traveler FinishRoute(Pawn pawn, IntVec3 exit, IntVec3 entry, Map map, IntVec3 goal,
        Border border, bool diagonal)
    {
        for (int i = 0; i <= 16; i++)
        {
            var cell = goal + border.Tangent * Border.SlotOffset(i);
            if (!group.Exists(t => (diagonal ? t.next : t).goal == cell) && CanContinue(map, entry, cell, pawn))
                return new Traveler { pawn = pawn, exit = exit, entry = entry, goal = cell };
        }
        return null;
    }

    private static bool CanOccupy(Map map, IntVec3 cell, Pawn pawn) => cell.InBounds(map) && !cell.Fogged(map)
        && cell.StandableBy(map, pawn) && cell.GetFirstPawn(map) == null
        && !cell.ContainsStaticFire(map);

    // RimWorld rejects pawn-specific reachability until the pawn is spawned here.
    private static bool CanContinue(Map map, IntVec3 entry, IntVec3 goal, Pawn pawn) => CanOccupy(map, goal, pawn)
        && map.reachability.CanReach(entry, goal, PathEndMode.OnCell,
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
        // Keep one coordinate origin while travelers are on different maps.
        int destination = Destination;
        bool finished = true;
        for (int i = group.Count - 1; i >= 0; i--)
        {
            var route = group[i];
            var pawn = route.pawn;
            int current = pawn != null && Ready(pawn) ? area.IndexOf(pawn.Map) : -1;
            if (current == destination) continue;

            var step = current == 0 ? route : current == leg ? route.next : null;
            if (step == null || !step.IsFollowingOrder)
            {
                group.RemoveAt(i);
                Messages.Message("OB_Interrupted".Translate(), MessageTypeDefOf.RejectInput, historical: false);
                continue;
            }
            if (pawn.Position != step.exit)
            {
                finished = false;
                continue;
            }

            var (neighbor, border) = area.maps[current == 0 ? leg : destination];
            if (!CanOccupy(neighbor, step.entry, pawn) || !CanContinue(neighbor, step.entry, step.goal, pawn))
            {
                group.RemoveAt(i);
                Messages.Message("OB_BlockedPath".Translate(pawn.LabelShort), MessageTypeDefOf.RejectInput,
                    historical: false);
                continue;
            }
            Cross(step, neighbor, border.RelativeTo(area.maps[current].border));
            if (step.next != null) finished = false;
        }

        if (group.Count == 0) follow = null;
        else if (finished) EnterMap(destination);
    }

    private static void Cross(Traveler step, Map neighbor, Border border)
    {
        var pawn = step.pawn;
        var tweener = pawn.Drawer.tweener;
        tweener.PreDrawPosCalculation();
        var position = tweener.TweenedPos - border.Offset.ToVector3();
        bool fireAtWill = pawn.drafter.FireAtWill;
        pawn.GetLord()?.Notify_PawnLost(pawn, PawnLostCondition.ExitedMap);
        pawn.DeSpawnOrDeselect();
        GenSpawn.Spawn(pawn, step.entry, neighbor, Rot4.FromIntVec3(border.Step));
        pawn.drafter.Drafted = true;
        pawn.drafter.FireAtWill = fireAtWill;
        if (step.goal != step.entry)
            pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.Goto, step.goal));
        pawn.Drawer.tweener.ResetTweenedPosToRoot();
        TweenedPosition(pawn.Drawer.tweener) = position;
    }

    private void EnterMap(int destination)
    {
        var camera = Find.CameraDriver;
        var offset = area.maps[destination].border.Offset.ToVector3();
        float zoom = camera.RootSize;
        var position = (follow?.DisplayPosition(zoom) ?? camera.MyCamera.transform.position) - offset;
        transition = new Weather(area.Local);
        area.MoveTo(destination);
        Current.Game.CurrentMap = area.Local;
        foreach (var traveler in group)
            Find.Selector.Select(traveler.pawn, playSound: false);
        group = new();
        follow?.Rebase(offset);
        camera.SetRootPosAndSize(position, zoom);
        Current.SubcameraDriver.UpdatePositions(camera.MyCamera);
        LastViewFrame(null) = -1;
    }

    internal bool UpdateCamera(CameraDriver camera, bool manual, ref Vector3 root)
    {
        if (follow == null) return false;
        if (manual || area.Local != Find.CurrentMap || !WorldRendererUtility.DrawingMap
            || !follow.Update(area.Local, camera.RootSize))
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

    internal bool DrawNeighbor(Map map) => area.Local == map
        && map.DrawMapClippers && !WorldComponent_GravshipController.GravshipRenderInProgess
        && Panorama.Draw(map, area.maps);

    internal bool DrawWeather(WeatherManager weather)
    {
        if (transition == null) return false;
        if (weather.map == area.Local && transition.Draw(weather)) return true;
        transition = null;
        return false;
    }

    public sealed class Traveler : IExposable
    {
        public Pawn pawn;
        public IntVec3 exit, entry, goal;
        internal Traveler next;
        internal IntVec3 FinalGoal => (next ?? this).goal;

        internal bool IsFollowingOrder
        {
            get
            {
                if (pawn.jobs.jobQueue.Count != 0) return false;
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
            Scribe_Deep.Look(ref next, "next");
        }
    }
}
