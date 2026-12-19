using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace OpenBorders;

[StaticConstructorOnStartup]
internal static class Waves
{
    internal static readonly Type Ocean = FindLayer("RimWorldWaves.SectionLayer_Waves");
    internal static readonly Type River = FindLayer("RimWorldRivers.SectionLayer_Rivers");
    private static readonly Type Materials = Ocean?.Assembly.GetType("RimWorldWaves.WaveMaterials");
    private static readonly Action<Map> AnimateOcean = BindAnimation(Materials);
    internal static readonly Action<Map> AnimateRiver =
        BindAnimation(River?.Assembly.GetType("RimWorldRivers.RiverMaterials"));
    internal static readonly Action<Map> ShoreChanged;

    private static readonly Func<bool> glowing;
    private static readonly AccessTools.FieldRef<object, List<LayerSubMesh>> glow;
    private static readonly AccessTools.FieldRef<object, int> version;
    private static readonly Func<Map, int> shoreVersion;
    private static readonly Func<bool> takeRebuild;
    private static readonly Func<Map, int, int, float> waveDistance;

    private static Type FindLayer(string name) =>
        typeof(SectionLayer).AllSubclassesNonAbstract().FirstOrDefault(t => t.FullName == name);

    private static Action<Map> BindAnimation(Type materials)
    {
        var update = materials?.GetMethod("FrameUpdate", [typeof(Map)]);
        return update is { IsStatic: true } && update.ReturnType == typeof(void)
            ? update.CreateDelegate<Action<Map>>() : null;
    }

    static Waves()
    {
        if (Ocean == null) return;
        var api = Ocean.Assembly.GetType("RimWorldWaves.WavesApi");
        var register = api?.GetMethod("AddShoreBeyondMap");
        if (register == null) return;

        try
        {
            var field = Ocean.Assembly.GetType("RimWorldWaves.ShoreField");
            glowing = Materials?.GetProperty("Glowing")?.GetMethod.CreateDelegate<Func<bool>>();
            if (AccessTools.Field(Ocean, "glow") is { FieldType: var list } g && list == typeof(List<LayerSubMesh>))
                glow = AccessTools.FieldRefAccess<object, List<LayerSubMesh>>(g);
            shoreVersion = field?.GetMethod("VersionOf")?.CreateDelegate<Func<Map, int>>();
            takeRebuild = Materials?.GetMethod("TakeRebuild")?.CreateDelegate<Func<bool>>();
            if (AccessTools.Field(Ocean, "fieldVersion") is { FieldType: var number } v && number == typeof(int))
                version = AccessTools.FieldRefAccess<object, int>(v);

            var cell = Ocean.Assembly.GetType("RimWorldWaves.ShoreCell");
            var bind = AccessTools.Method(typeof(Waves), nameof(BindShore)).MakeGenericMethod(field, cell);
            waveDistance = (Func<Map, int, int, float>)bind.Invoke(null, [register]);
            ShoreChanged = api.GetMethod("ShoreBeyondMapChanged").CreateDelegate<Action<Map>>();

            var harmony = new Harmony("plexus.openborders");
            harmony.Patch(field.GetMethod("WaveDistance"), postfix: new HarmonyMethod(typeof(Waves), nameof(BlendCrests)));
            var build = AccessTools.Method(Ocean, "Build");
            var parameters = build?.GetParameters();
            var uv = parameters?.FirstOrDefault(p => p.Name == "uvAt")?.ParameterType;
            var patch = parameters?.FirstOrDefault(p => p.Name == "patch");
            if (uv == null || patch?.ParameterType != typeof(Func<float, float, float>))
                return;
            var align = AccessTools.Method(typeof(Waves), nameof(AlignTextures)).MakeGenericMethod(uv);
            harmony.Patch(build, prefix: new HarmonyMethod(align));
        }
        catch (Exception e)
        {
            Log.Warning($"Open Borders could not bind the Waves shoreline API. {e.GetBaseException().Message}");
        }
    }

    private static void BlendCrests(Map ___map, int x, int z, ref float __result)
    {
        const int width = 6;
        if (__result <= 1f) return;
        var size = ___map.Size;
        if (x >= width && x <= size.x - width && z >= width && z <= size.z - width) return;
        if (Current.Game == null) return;
        var (other, border) = Current.Game.GetComponent<Crossing>().NeighborOf(___map);
        if (other == null || other.Disposed) return;
        int depth = (border.X, border.Z) switch
        {
            (1, 0) => size.x - x,
            (-1, 0) => x,
            (0, 1) => size.z - z,
            _ => z
        };
        if (Math.Abs(depth) >= width) return;
        var step = border.Step;
        var edge = new IntVec3(x, 0, z) + step * depth;
        var here = edge - step * width;
        var there = edge + step * width - border.Offset;
        if (!there.InBounds(other) || !here.InBounds(___map)) return;

        // Sample at the strip limit to avoid re-entering this blend.
        float near = waveDistance(___map, here.x, here.z);
        float far = waveDistance(other, there.x, there.z);
        float weight = Mathf.Clamp01((Math.Min(__result, Math.Min(near, far)) - 1f) / 2f);
        float crest = Mathf.Lerp(near, far, (width - depth) / (2f * width));
        __result = Mathf.Lerp(__result, crest, weight);
    }

    private static void AlignTextures<T>(Map ___map, ref T uvAt, ref Func<float, float, float> patch)
        where T : Delegate
    {
        if (___map.Parent is not Wilderness w || w.waveOrigin == IntVec3.Zero) return;
        var origin = w.waveOrigin;
        var sample = uvAt.Method.CreateDelegate<Func<float, float, float, Vector3>>(uvAt.Target);
        var shifted = (float x, float z, float d) => sample(x + origin.x, z + origin.z, d);
        uvAt = shifted.Method.CreateDelegate<T>(shifted.Target);
        if (patch?.Method.DeclaringType == Ocean && patch.Method.IsStatic)
        {
            var noise = patch;
            patch = (x, z) => noise(x + origin.x, z + origin.z);
        }
    }

    internal static void UpdateOceanLayer(SectionLayer layer, Map map)
    {
        AnimateOcean?.Invoke(map);
        if (version != null && shoreVersion != null && takeRebuild != null &&
            version(layer) != shoreVersion(map) && takeRebuild())
            layer.Regenerate();
        if (glow != null && glowing != null)
        {
            bool hidden = !glowing();
            foreach (var mesh in glow(layer)) mesh.disabled = hidden;
        }
    }

    // The corner API calls back into us. Read the underlying cell instead.
    private static Func<Map, int, int, float> BindShore<TField, TCell>(MethodInfo register) where TField : class
    {
        var field = typeof(TField);
        var getField = field.GetMethod("For").CreateDelegate<Func<Map, TField>>();
        var distance = field.GetMethod("WaveDistance").CreateDelegate<Func<TField, int, int, float>>();
        var width = AccessTools.FieldRefAccess<TField, int>("sizeX");
        var minZ = AccessTools.FieldRefAccess<TField, int>("minZ");
        var kind = AccessTools.FieldRefAccess<TField, byte[]>("kind");
        var depth = AccessTools.FieldRefAccess<TField, float[]>("signedDistance");
        var reach = AccessTools.FieldRefAccess<TField, float[]>("reach");
        var calm = AccessTools.FieldRefAccess<TField, float[]>("calm");
        var covered = AccessTools.FieldRefAccess<TField, bool[]>("covered");
        var frozen = AccessTools.FieldRefAccess<TField, bool[]>("frozen");
        var blocked = AccessTools.FieldRefAccess<TField, bool[]>("blocked");
        var clearance = AccessTools.FieldRefAccess<TField, float[]>("clearance");

        var ctor = typeof(TCell).GetConstructors().Single();
        var args = ctor.GetParameters().Select(p => Expression.Parameter(p.ParameterType)).ToArray();
        var createCell = Expression.Lambda<Func<float, float, float, float, bool, bool, bool, float, TCell>>(
            Expression.New(ctor, args), args).Compile();

        bool ReadShore(Map map, int x, int z, out TCell cell)
        {
            cell = default;
            if (Current.Game == null) return false;
            var (other, border) = Current.Game.GetComponent<Crossing>().NeighborOf(map);
            if (other == null || other.Disposed) return false;
            var position = new IntVec3(x, 0, z) - border.Offset;
            if (!position.InBounds(other)) return false;

            var shore = getField(other);
            int i = position.x + (position.z - minZ(shore)) * width(shore);
            if ((uint)i < kind(shore).Length)
                cell = createCell(depth(shore)[i], kind(shore)[i] * 0.5f, reach(shore)[i], calm(shore)[i],
                    covered(shore)[i], frozen(shore)[i], blocked(shore)[i], clearance(shore)[i]);
            return true;
        }

        var callback = register.GetParameters()[0].ParameterType;
        var provider = ReadShore;
        register.Invoke(null, [provider.Method.CreateDelegate(callback, provider.Target)]);
        return (map, x, z) => distance(getField(map), x, z);
    }
}
