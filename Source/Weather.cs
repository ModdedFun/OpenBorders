using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace OpenBorders;

internal sealed class Weather
{
    internal static void MatchInitialWeather(Map source, Map target)
    {
        var from = source.weatherManager;
        var to = target.weatherManager;
        if (source.weatherDecider.ForcedWeather != null || target.weatherDecider.ForcedWeather != null)
            return;
        bool Allowed(WeatherDef w) => !w.doToxicBuildup && w.letterDef == null
            && w.temperatureRange.Includes(target.mapTemperature.OutdoorTemp)
            && target.weatherDecider.WeatherCommonalities.Any(r => r.weather == w && r.commonality > 0);
        if (!Allowed(from.curWeather)) return;
        to.curWeather = from.curWeather;
        to.lastWeather = Allowed(from.lastWeather) ? from.lastWeather : from.curWeather;
        to.curWeatherAge = from.curWeatherAge;
        to.ResetSkyTargetLerpCache();
    }

    private readonly SkyColorSet colors;
    private readonly float started = Time.realtimeSinceStartup;
    private readonly Dictionary<SkyOverlay, float> outgoing = new();
    private readonly Dictionary<SkyOverlay, float> mixed = new();

    internal Weather(Map source)
    {
        colors = source.skyManager.CurSky.colors;
        AddOverlays(outgoing, source.weatherManager, 1f);
    }

    private static void AddOverlays(Dictionary<SkyOverlay, float> weights, WeatherManager weather, float amount)
    {
        float t = weather.TransitionLerpFactor;
        foreach (var overlay in weather.lastWeather.Worker.overlays)
            weights[overlay] = weights.GetValueOrDefault(overlay) + amount * (1f - t);
        foreach (var overlay in weather.curWeather.Worker.overlays)
            weights[overlay] = weights.GetValueOrDefault(overlay) + amount * t;
    }

    internal bool Draw(WeatherManager weather)
    {
        float t = (Time.realtimeSinceStartup - started) / 2.5f;
        if (t >= 1f) return false;
        t = t * t * (3f - 2f * t);
        Map map = weather.map;
        var sky = SkyColorSet.Lerp(colors, map.skyManager.CurSky.colors, t);
        MatBases.LightOverlay.color = sky.sky;
        Find.CameraColor.saturation = sky.saturation;
        weather.eventHandler.WeatherEventsDraw();
        mixed.Clear();
        foreach (var (overlay, weight) in outgoing)
            mixed[overlay] = weight * (1f - t);
        AddOverlays(mixed, weather, t);
        foreach (var (overlay, weight) in mixed)
        {
            if (weight <= 0f) continue;
            var color = overlay.ForcedOverlayColor ?? sky.overlay;
            color.a = weight;
            overlay.SetOverlayColor(color);
            overlay.DrawOverlay(map);
        }
        return true;
    }
}
