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

    [HarmonyPrefix, HarmonyPatch(typeof(WeatherManager), nameof(WeatherManager.DrawAllWeather))]
    static bool DrawWeather(WeatherManager __instance) =>
        !Current.Game.GetComponent<Crossing>().DrawWeather(__instance);
}
