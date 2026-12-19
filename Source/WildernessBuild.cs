using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;

namespace OpenBorders;

[HarmonyPatch]
internal sealed class WildernessBuild
{
    private enum Batch { CheckBudget, EndFrame }

    internal readonly Wilderness Parent;
    internal readonly Map Map;
    private readonly IEnumerator<Batch> batches;
    private readonly List<Section> sections = new();
    private readonly int seed;
    private ulong random;
    private IntVec3 start = IntVec3.Invalid;
    private readonly List<IntVec3> roots = new();
    private readonly Dictionary<string, object> data = new();
    private List<RockNoises.RockNoise> rocks;
    private bool pathsReady, roomsReady, collectingMeshes;
    private static WildernessBuild active;

    private static readonly Func<ulong> GetRandomState =
        AccessTools.PropertyGetter(typeof(Rand), "StateCompressed").CreateDelegate<Func<ulong>>();
    private static readonly Action<ulong> RestoreRandom =
        AccessTools.PropertySetter(typeof(Rand), "StateCompressed").CreateDelegate<Action<ulong>>();
    private static readonly AccessTools.FieldRef<Dictionary<string, object>> Data =
        AccessTools.StaticFieldRefAccess<Dictionary<string, object>>(AccessTools.Field(typeof(MapGenerator), "data"));

    internal WildernessBuild(PlanetTile tile, IntVec3 size, Routes[] sides)
    {
        Parent = Wilderness.Create(tile, size, sides);
        seed = Gen.HashCombineInt(Find.World.info.Seed, tile.GetHashCode());
        random = (uint)seed;
        Map = new Map
        {
            generatorDef = Parent.MapGeneratorDef,
            uniqueID = Find.UniqueIDsManager.GetNextMapID(),
            generationTick = GenTicks.TicksGame
        };
        Map.info.parent = Parent;
        Map.info.Size = size;
        Map.info.disableSunShadows = Map.generatorDef.disableShadows;
        batches = Generate();
    }

    internal bool Advance(bool finish)
    {
        long began = Stopwatch.GetTimestamp();
        var previousState = Current.ProgramState;
        var previousMap = MapGenerator.mapBeingGenerated;
        var previousData = Data();
        var previousRoots = MapGenerator.rootsToUnfog;
        var previousStart = MapGenerator.PlayerStartSpotValid ? MapGenerator.PlayerStartSpot : IntVec3.Invalid;
        var previousRocks = RockNoises.rockNoises;
        Rand.PushState();
        try
        {
            active = this;
            Current.ProgramState = ProgramState.MapInitializing;
            MapGenerator.mapBeingGenerated = Map;
            MapGenerator.rootsToUnfog = roots;
            MapGenerator.PlayerStartSpot = start;
            Data() = data;
            RockNoises.rockNoises = rocks;
            RestoreRandom(random);
            while (batches.MoveNext())
            {
                if (finish) continue;
                if (batches.Current == Batch.CheckBudget && Stopwatch.GetElapsedTime(began).TotalMilliseconds < 4)
                    continue;
                random = GetRandomState();
                rocks = RockNoises.rockNoises;
                if (MapGenerator.PlayerStartSpotValid) start = MapGenerator.PlayerStartSpot;
                return false;
            }
        }
        finally
        {
            active = null;
            RockNoises.rockNoises = previousRocks;
            Data() = previousData;
            MapGenerator.PlayerStartSpot = previousStart;
            MapGenerator.rootsToUnfog = previousRoots;
            MapGenerator.mapBeingGenerated = previousMap;
            Current.ProgramState = previousState;
            Rand.PopState();
        }
        return true;
    }

    internal void Publish()
    {
        var source = Parent.sides[0].source;
        Parent.sides = null;
        Parent.river = null;
        foreach (var thing in Map.listerThings.AllThings)
            Find.TickManager.RegisterAllTickabilityFor(thing);
        Weather.MatchInitialWeather(source, Map);
    }

    internal void Discard()
    {
        batches.Dispose();
        ReleaseGrids();
        if (Map.mapDrawer?.GlobalLayers == null) Map.mapDrawer = null;
        if (Parent.Spawned) Find.WorldObjects.Remove(Parent);
        else Map.Dispose();
    }

    private void ReleaseGrids()
    {
        foreach (var value in data.Values)
            if (value is IDisposable resource) resource.Dispose();
        data.Clear();
        foreach (var biome in Parent.edgeBiomes)
        {
            if (biome == Map.Biome) continue;
            foreach (var patch in biome.terrainPatchMakers) patch.Cleanup();
        }
    }

    [HarmonyPatch]
    static class MapChanges
    {
        static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.Method(typeof(Game), nameof(Game.DeinitAndRemoveMap)),
            AccessTools.Method(typeof(Game), nameof(Game.Dispose)),
            AccessTools.PropertySetter(typeof(Game), nameof(Game.CurrentMap))
        ];

        static void Prefix(Game __instance)
        {
            if (active == null) __instance.GetComponent<Crossing>()?.AdvanceBuild(finish: true);
        }
    }

    // Complete ID allocation before RimWorld saves its counters.
    [HarmonyPrefix, HarmonyPatch(typeof(GameDataSaveLoader), nameof(GameDataSaveLoader.SaveGame))]
    static void BeforeSave() => Current.Game.GetComponent<Crossing>().AdvanceBuild(finish: true);

    [HarmonyPatch]
    static class PauseIncompleteMaps
    {
        static IEnumerable<MethodBase> TargetMethods() =>
        [
            AccessTools.Method(typeof(Map), nameof(Map.MapPreTick)),
            AccessTools.Method(typeof(Map), nameof(Map.MapPostTick)),
            AccessTools.Method(typeof(Map), nameof(Map.MapUpdate))
        ];

        static bool Prefix(Map __instance) => __instance.Parent is not Wilderness { sides: not null };
    }

    [HarmonyPrefix, HarmonyPatch(typeof(TickManager), nameof(TickManager.RegisterAllTickabilityFor))]
    static bool AllowRegistration(Thing t) => t.Map?.Parent is not Wilderness { sides: not null };

    [HarmonyPrefix, HarmonyPatch(typeof(TickManager), nameof(TickManager.DeRegisterAllTickabilityFor))]
    static bool AllowDeregistration(Thing t) => AllowRegistration(t);

    // FinalizeInit must skip each full-map scan exactly once.
    [HarmonyPrefix, HarmonyPatch(typeof(Pathing), nameof(Pathing.RecalculateAllPerceivedPathCosts))]
    static bool RecalculatePaths(Pathing __instance)
    {
        if (active == null || !active.pathsReady || __instance != active.Map.pathing) return true;
        active.pathsReady = false;
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(RegionAndRoomUpdater), nameof(RegionAndRoomUpdater.RebuildAllRegionsAndRooms))]
    static bool RebuildRooms(RegionAndRoomUpdater __instance)
    {
        if (active == null || !active.roomsReady || __instance != active.Map.regionAndRoomUpdater) return true;
        active.roomsReady = false;
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Section), nameof(Section.RegenerateAllLayers))]
    static bool DeferSectionMesh(Section __instance)
    {
        if (active == null || __instance.map != active.Map || !active.collectingMeshes) return true;
        active.sections.Add(__instance);
        return false;
    }

    private IEnumerator<Batch> Generate()
    {
        Map.events = new MapEvents(Map);
        Map.ConstructComponents();
        foreach (var mutator in Map.TileInfo.Mutators) mutator.Worker?.Init(Map);
        Find.WorldObjects.Add(Parent);
        Current.Game.AddMap(Map);
        Map.areaManager.AddStartingAreas();
        Map.weatherDecider.StartInitialWeather();
        ulong afterSetup = GetRandomState();
        var steps = GenerationSteps();
        Rand.Seed = seed;
        RockNoises.Init(Map);
        yield return Batch.CheckBudget;

        var occurrences = new Dictionary<int, int>();
        foreach (var definition in steps)
        {
            var step = definition.genStep;
            int part = step.SeedPart;
            int index = occurrences.GetValueOrDefault(part);
            occurrences[part] = index + 1;
            Rand.Seed = Gen.HashCombineInt(seed, part + index);
            var type = step.GetType();
            bool canSplit = (type == typeof(GenStep_Terrain) || type == typeof(GenStep_Plants))
                && Harmony.GetPatchInfo(AccessTools.Method(type, nameof(GenStep.Generate))) == null;
            if (canSplit && step is GenStep_Terrain)
            {
                var unsupported = new List<IntVec3>();
                int count = 0;
                using var scope = Map.pathing.DisableIncrementalScope();
                foreach (var cell in Map.AllCells)
                {
                    var terrain = MapGenUtility.GetNaturalTerrainAt(cell, Map);
                    if (!terrain.supportsRock && cell.GetEdifice(Map) is { } rock)
                    {
                        unsupported.Add(rock.Position);
                        rock.Destroy();
                    }
                    Map.terrainGrid.SetTerrain(cell, terrain);
                    if (++count % 512 == 0) yield return Batch.CheckBudget;
                }
                RoofCollapseCellsFinder.RemoveBulkCollapsingRoofs(unsupported, Map);
                foreach (var patch in Map.Biome.terrainPatchMakers) patch.Cleanup();
            }
            else if (canSplit)
            {
                var spawner = Map.wildPlantSpawner;
                float density = spawner.CurrentPlantDensityFactor;
                float desired = spawner.CurrentWholeMapNumDesiredPlants;
                int count = 0;
                foreach (var cell in Map.cellsInRandomOrder.GetAll())
                {
                    if (!Rand.Chance(0.001f))
                        spawner.CheckSpawnWildPlantAt(cell, density, desired, setRandomGrowth: true);
                    if (++count % 128 == 0) yield return Batch.CheckBudget;
                }
            }
            else
                step.Generate(Map, default);
            yield return Batch.CheckBudget;
        }
        RockNoises.Reset();
        RestoreRandom(afterSetup);
        Find.Scenario.PostMapGenerate(Map);
        yield return Batch.EndFrame;
        Map.pathing.RecalculateAllPerceivedPathCosts();
        yield return Batch.EndFrame;
        Map.regionAndRoomUpdater.Enabled = true;
        Map.regionAndRoomUpdater.RebuildAllRegionsAndRooms();
        yield return Batch.EndFrame;
        pathsReady = roomsReady = true;
        collectingMeshes = true;
        Map.FinalizeInit();
        collectingMeshes = false;
        yield return Batch.EndFrame;
        foreach (var section in sections)
        {
            section.RegenerateAllLayers();
            yield return Batch.CheckBudget;
        }
        MapComponentUtility.MapGenerated(Map);
        Parent.PostMapGenerate();
        foreach (var step in steps) step.genStep.PostMapInitialized(Map, default);
        ReleaseGrids();
    }

    private List<GenStepDef> GenerationSteps()
    {
        var excluded = Find.Scenario.AllParts.OfType<ScenPart_DisableMapGen>().Select(p => p.def.genStep).ToHashSet();
        var steps = Map.generatorDef.genSteps.Concat(Map.Biome.extraGenSteps).Except(excluded)
            .Concat(Map.TileInfo.Mutators.SelectMany(m => m.extraGenSteps))
            .Except(Map.Biome.preventGenSteps).Except(Map.TileInfo.Mutators.SelectMany(m => m.preventGenSteps))
            .Append(DefDatabase<GenStepDef>.GetNamed("OpenBorders_Relief"))
            .Append(DefDatabase<GenStepDef>.GetNamed("OpenBorders_Ground"))
            .OrderBy(d => d.order).ThenBy(d => d.index).ToList();
        steps.RemoveAll(a => steps.Any(b => b.preventsGenSteps?.Contains(a) == true));
        return steps;
    }
}
