using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace OpenBorders;

[StaticConstructorOnStartup]
internal static class Panorama
{
    private static readonly Type WaterDepthLayer = typeof(SectionLayer).Assembly.GetType("Verse.SectionLayer_Watergen");
    private static readonly Type SunShadows = typeof(SectionLayer).Assembly.GetType("Verse.SectionLayer_SunShadows");
    private static readonly MaterialPropertyBlock water = new();

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "layers")]
    private static extern ref List<SectionLayer> Layers(Section section);

    internal static bool Draw(Map map, (Map map, Border border)[] maps)
    {
        var view = Find.CameraDriver.CurrentViewRect.ExpandedBy(2);
        Span<CellRect> bounds = stackalloc CellRect[4];
        bounds[0] = CellRect.WholeMap(map);
        int count = 1;
        for (int i = 1; i < maps.Length; i++)
        {
            var (other, border) = maps[i];
            if (other == null || other.Disposed) continue;
            var rect = CellRect.WholeMap(other).MovedBy(border.Offset);
            if (!rect.Overlaps(view)) continue;
            bounds[count++] = rect;
            var visible = view.MovedBy(-border.OffsetX, -border.OffsetZ).ClipInsideMap(other);
            DrawMap(map, other, border.Offset, visible);
            for (int j = 0; j < i; j++)
            {
                var (source, origin) = maps[j];
                if (source == null || source.Disposed || (i ^ j) == Neighborhood.Diagonal) continue;
                BlendEdge(source, other, border.RelativeTo(origin), visible, origin.Offset);
            }
            water.Clear();
        }
        if (count == 1) return false;
        MaskOutsideMaps(map, view, bounds[..count]);
        return true;
    }

    private static void DrawMap(Map map, Map other, IntVec3 offset, CellRect visible)
    {
        var translation = offset.ToVector3();
        var matrix = Matrix4x4.Translate(translation);
        // SetTextures updates global shaders even for an off-screen map.
        var info = other.waterInfo;
        if (info.riverFlowTexture == null && info.riverFlowMap is { Count: > 0 })
        {
            try { info.SetTextures(); }
            finally { map.waterInfo.SetTextures(); }
        }
        water.Clear();
        water.SetVector(ShaderPropertyIDs.MapSize, new Vector4(other.Size.x, other.Size.z));
        if (info.riverFlowTexture != null)
            water.SetTexture(ShaderPropertyIDs.WaterOffsetTex, info.riverFlowTexture);

        var casters = visible.ExpandedBy(15).ClipInsideMap(other);
        for (int x = casters.minX / Section.Size; x <= casters.maxX / Section.Size; x++)
        for (int z = casters.minZ / Section.Size; z <= casters.maxZ / Section.Size; z++)
        {
            Section section = other.mapDrawer.SectionAt(new IntVec3(x * Section.Size, 0, z * Section.Size));
            section.TryUpdate(casters);
            bool onScreen = section.Bounds.Overlaps(visible);
            foreach (var layer in Layers(section))
            {
                var type = layer.GetType();
                bool shadow = layer is SectionLayer_EdgeShadows || type == SunShadows;
                if (!shadow && !onScreen) continue;
                if (layer.subMeshes.Count == 0 || !layer.Visible) continue;
                bool drawLayer = shadow || type == Waves.Ocean || type == Waves.River
                    || layer is SectionLayer_Terrain or SectionLayer_TerrainScatter
                    or SectionLayer_ThingsGeneral or SectionLayer_Snow or SectionLayer_Sand or SectionLayer_FogOfWar
                    or SectionLayer_LightingOverlay or SectionLayer_IndoorMask or SectionLayer_BridgeProps;
                if (type == Waves.Ocean) Waves.UpdateOceanLayer(layer, other);
                if (type == Waves.River) Waves.AnimateRiver?.Invoke(other);

                bool depth = type == WaterDepthLayer;
                bool checkWater = !drawLayer || layer is SectionLayer_Terrain;
                foreach (var part in layer.subMeshes)
                {
                    if (!part.finalized || part.disabled) continue;
                    int pass = depth ? SubcameraDefOf.WaterDepth.LayerId : part.renderLayer;
                    if (pass == SubcameraDefOf.WaterDepth.LayerId || checkWater && UsesWaterTextures(part.material))
                        Graphics.DrawMesh(part.mesh, matrix, part.material, pass, null, 0, water);
                    else if (drawLayer)
                        Graphics.DrawMesh(part.mesh, matrix, part.material, pass);
                }
            }
        }

        foreach (var pawn in other.mapPawns.AllPawnsSpawned)
        {
            if (visible.Contains(pawn.Position) && !pawn.Position.Fogged(other))
                pawn.Drawer.renderer.RenderPawnAt(pawn.DrawPos + translation);
        }
    }

    private static bool UsesWaterTextures(Material material) => material.HasProperty(ShaderPropertyIDs.WaterOutputTex)
        || material.HasProperty(ShaderPropertyIDs.WaterOffsetTex)
        || material.HasProperty(ShaderPropertyIDs.WaterReflectionTex);

    private static void MaskOutsideMaps(Map map, CellRect view, ReadOnlySpan<CellRect> bounds)
    {
        if (view.IsEmpty) return;
        while (!bounds.IsEmpty)
        {
            var rect = bounds[0];
            bounds = bounds[1..];
            if (!rect.Overlaps(view)) continue;
            var strip = view;
            strip.maxZ = rect.minZ - 1;
            MaskOutsideMaps(map, strip, bounds);
            strip = view;
            strip.minZ = rect.maxZ + 1;
            MaskOutsideMaps(map, strip, bounds);
            view.minZ = Math.Max(view.minZ, rect.minZ);
            view.maxZ = Math.Min(view.maxZ, rect.maxZ);
            strip = view;
            strip.maxX = rect.minX - 1;
            MaskOutsideMaps(map, strip, bounds);
            view.minX = rect.maxX + 1;
            MaskOutsideMaps(map, view, bounds);
            return;
        }
        var center = new Vector3((view.minX + view.maxX + 1) * 0.5f, AltitudeLayer.WorldClipper.AltitudeFor(),
            (view.minZ + view.maxZ + 1) * 0.5f);
        var scale = new Vector3(view.Width, 1, view.Height);
        var matrix = Matrix4x4.TRS(center, Quaternion.identity, scale);
        Graphics.DrawMesh(MeshPool.plane10, matrix, map.MapEdgeMaterial, 0);
    }

    private static readonly Color32 opaque = new(255, 255, 255, 255);
    private static readonly Color32 transparent = new(255, 255, 255, 0);
    private static readonly Mesh feather = new()
    {
        vertices = [new(-0.5f, 0, 0), new(-0.5f, 0, 0.55f), new(0.5f, 0, 0.55f), new(0.5f, 0, 0)],
        colors32 = [opaque, transparent, transparent, opaque],
        triangles = [0, 1, 2, 0, 2, 3]
    };

    private static readonly Mesh[] fogEdges = [FogEdge(false, false), FogEdge(true, false),
        FogEdge(false, true), FogEdge(true, true)];

    private static Mesh FogEdge(bool left, bool right) => new()
    {
        vertices = [new(-0.5f, 0, 0), new(-0.5f, 0, 0.5f), new(0.5f, 0, 0.5f), new(0.5f, 0, 0),
                    new(left ? -1f : -0.5f, 0, 0), new(right ? 1f : 0.5f, 0, 0)],
        colors32 = [opaque, transparent, transparent, opaque,
                    transparent, transparent],
        triangles = [0, 1, 2, 0, 2, 3, 4, 1, 0, 3, 2, 5]
    };

    private static void BlendEdge(Map map, Map other, Border border, CellRect visible, IntVec3 origin)
    {
        var step = border.Step;
        int start = border.Vertical ? visible.minZ : visible.minX;
        int end = border.Vertical ? visible.maxZ : visible.maxX;
        for (int i = start; i <= end; i++)
        {
            var entry = border.EntryCell(i, other.Size);
            var exit = entry + border.EntryToExit;
            if (!exit.InBounds(map)) continue;
            var center = (exit + origin).ToVector3Shifted() + step.ToVector3() * 0.5f;
            bool fogHere = exit.Fogged(map), fogThere = entry.Fogged(other);
            if (fogHere || fogThere)
            {
                if (fogHere != fogThere && DebugViewSettings.drawFog)
                {
                    var normal = fogHere ? step : step * -1;
                    var right = new IntVec3(normal.z, 0, -normal.x);
                    bool Exposed(IntVec3 d) => (exit + d).InBounds(map) && (entry + d).InBounds(other)
                        && !(exit + d).Fogged(map) && !(entry + d).Fogged(other);
                    int caps = (Exposed(right * -1) ? 1 : 0) | (Exposed(right) ? 2 : 0);
                    center.y = AltitudeLayer.FogOfWar.AltitudeFor();
                    Graphics.DrawMesh(fogEdges[caps], center, Rot4.FromIntVec3(normal).AsQuat, MatBases.FogOfWar, 0);
                }
                continue;
            }
            var first = exit.GetTerrain(map);
            var second = entry.GetTerrain(other);
            if (first == second || first.renderPrecedence == second.renderPrecedence) continue;
            bool outward = first.renderPrecedence > second.renderPrecedence;
            var terrain = outward ? first : second;
            if (terrain.dontRender || terrain.edgeType == TerrainDef.TerrainEdgeType.Hard) continue;
            var rotation = Rot4.FromIntVec3(outward ? step : step * -1).AsQuat;
            if (outward && terrain.IsWater)
                Graphics.DrawMesh(feather, center, rotation, terrain.DrawMatSingle, 0, null, 0, water);
            else
                Graphics.DrawMesh(feather, center, rotation, terrain.DrawMatSingle, 0);
        }
    }
}

// Vanilla extends corner fillers into the area hidden by its map clipper.
[HarmonyPatch(typeof(Graphic_LinkedCornerFiller), nameof(Graphic_LinkedCornerFiller.Print))]
static class RockCorners
{
    static void Prefix(Graphic_LinkedCornerFiller __instance, SectionLayer layer, Thing thing,
        out (List<Vector3> verts, int start) __state)
    {
        __state = default;
        if (thing.def.building?.isNaturalRock != true || !thing.Map.DrawMapClippers
            || !thing.Position.OnEdge(thing.Map))
            return;
        var verts = layer.GetSubMesh(__instance.MatSingleFor(thing)).verts;
        __state = (verts, verts.Count);
    }

    static void Postfix(Thing thing, (List<Vector3> verts, int start) __state)
    {
        var (verts, start) = __state;
        if (verts == null) return;
        var size = thing.Map.Size;
        for (int i = start; i < verts.Count; i++)
        {
            var v = verts[i];
            verts[i] = new Vector3(Math.Clamp(v.x, 0, size.x), v.y, Math.Clamp(v.z, 0, size.z));
        }
    }
}
