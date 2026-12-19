using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace OpenBorders;

[HarmonyPatch(typeof(CameraDriver), nameof(CameraDriver.Update))]
internal sealed class TravelCamera(List<Crossing.Traveler> party, Vector3 direction)
{
    private Vector3 position = Find.CameraDriver.MyCamera.transform.position;
    private Vector3 velocity;

    internal Vector3 MapOffset { get; set; }

    internal void Turn(Vector3 offset, Vector3 heading)
    {
        position -= offset;
        direction = heading;
    }

    // Round only the displayed position so slow movement accumulates.
    internal Vector3 DisplayPosition(float zoom)
    {
        float scale = Screen.height / (2f * zoom);
        return new Vector3(Mathf.Round(position.x * scale) / scale, position.y,
            Mathf.Round(position.z * scale) / scale) - MapOffset;
    }

    internal bool Update(Map map, float zoom)
    {
        bool approaching = MapOffset == Vector3.zero;
        bool arrived = !approaching;
        var center = Vector3.zero;
        var goal = Vector3.zero;
        foreach (var traveler in party)
        {
            var pawn = traveler.pawn;
            if (!pawn.Spawned || pawn.Map != map || !pawn.Drafted || pawn.Downed) return false;
            if (!approaching && pawn.Position != traveler.goal)
            {
                if (pawn.CurJobDef != JobDefOf.Goto || pawn.CurJob.targetA.Cell != traveler.goal) return false;
                arrived = false;
            }
            pawn.Drawer.tweener.PreDrawPosCalculation();
            center += pawn.Drawer.tweener.TweenedPos;
            if (!approaching) goal += traveler.goal.ToVector3Shifted();
        }
        center /= party.Count;
        float lead = approaching ? 1.5f : Mathf.Clamp(Vector3.Dot(goal / party.Count - center, direction), 0f, 1.5f);
        center += direction * lead;
        if (arrived)
        {
            center.x = Mathf.Clamp(center.x, 2f, map.Size.x - 2f);
            center.z = Mathf.Clamp(center.z, 2f, map.Size.z - 2f);
        }
        center += MapOffset;
        center.y = position.y;
        position = Vector3.SmoothDamp(position, center, ref velocity, 0.34f, zoom * 2f,
            Mathf.Min(Time.deltaTime, 0.05f));
        return !arrived || (center - position).sqrMagnitude > 0.0004f || velocity.sqrMagnitude > 0.01f;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "ApplyPositionToGameObject")]
    private static extern void Apply(CameraDriver camera);

    static void Postfix(CameraDriver __instance, ref Vector3 ___rootPos,
        Vector2 ___desiredDolly, CameraPanner ___panner)
    {
        if (Current.ProgramState != ProgramState.Playing || Find.CurrentMap == null
            || LongEventHandler.ShouldWaitForEvent)
            return;
        bool manual = ___desiredDolly != Vector2.zero || Input.GetMouseButton(2) || ___panner.Moving;
        if (!Current.Game.GetComponent<Crossing>().UpdateCamera(__instance, manual, ref ___rootPos)) return;
        Apply(__instance);
        Current.SubcameraDriver.UpdatePositions(__instance.MyCamera);
        Find.CurrentMap.rememberedCameraPos.rootPos = ___rootPos;
    }
}
