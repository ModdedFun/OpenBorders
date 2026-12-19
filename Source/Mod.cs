using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace OpenBorders;

[HarmonyPatch]
public sealed class OpenBordersMod : Mod
{
    public OpenBordersMod(ModContentPack content) : base(content)
    {
        new Harmony("plexus.openborders").PatchAll(typeof(OpenBordersMod).Assembly);
    }

    [HarmonyPrefix, HarmonyPatch(typeof(Selector), "HandleMapClicks")]
    static bool HandleBorderClick()
    {
        Event e = Event.current;
        if (e.type != EventType.MouseDown || e.button != 1 || e.shift)
            return true;
        IntVec3 click = UI.MouseCell();
        if (click.InBounds(Find.CurrentMap) || !Current.Game.GetComponent<Crossing>().Order(click))
            return true;
        e.Use();
        return false;
    }

    [HarmonyPrefix, HarmonyPatch(typeof(MapEdgeClipDrawer), nameof(MapEdgeClipDrawer.DrawClippers))]
    static bool DrawClippers(Map map) => !Current.Game.GetComponent<Crossing>().DrawNeighbor(map);

    [HarmonyTranspiler, HarmonyPatch(typeof(DynamicDrawManager), "ComputeCulledThings")]
    static IEnumerable<CodeInstruction> CullPawns(IEnumerable<CodeInstruction> instructions) =>
        instructions.MethodReplacer(AccessTools.PropertyGetter(typeof(Thing), nameof(Thing.DrawPos)),
            AccessTools.Method(typeof(OpenBordersMod), nameof(CullingPosition)));

    // A crossing sprite can still be on the previous map. Only the visibility test needs a local cell.
    static Vector3 CullingPosition(Thing pawn)
    {
        var position = pawn.DrawPos;
        var cell = position.ToIntVec3();
        var map = pawn.Map;
        if (cell.InBounds(map) || Current.Game.GetComponent<Crossing>().NeighborAt(map, ref cell) == null)
            return position;
        return pawn.Position.ToVector3Shifted();
    }

    [HarmonyPrefix, HarmonyPatch(typeof(WeatherManager), nameof(WeatherManager.DrawAllWeather))]
    static bool DrawWeather(WeatherManager __instance) =>
        !Current.Game.GetComponent<Crossing>().DrawWeather(__instance);
}
