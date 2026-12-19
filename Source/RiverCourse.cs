using System;

namespace OpenBorders;

internal readonly struct RiverCourse(int size, float mouth, float inward, float along,
    float forward, float side, float exitWidth)
{
    internal readonly int Size = size;
    internal readonly float ExitWidth = exitWidth;
    internal readonly float Slope = float.IsFinite(along / inward) ? Math.Clamp(along / inward, -1f, 1f) : 0f;
    private readonly float shift = (forward >= Math.Abs(side)
        ? (size - 1) * (0.5f + 0.42f * side / forward)
        : side > 0 ? size + exitWidth : -exitWidth) - mouth;

    internal float Offset(float depth)
    {
        float progress = Math.Clamp(depth / Size, 0f, 1f);
        float entry = Math.Clamp(1f - depth / 24f, 0f, 1f);
        return shift * progress * progress * (3f - 2f * progress) + Slope * depth * entry * entry;
    }
}

// Distance along the diagonal increases by one for each cell inward at either end.
internal readonly struct RiverBend(int size, float across, float forward, float entrySlope, float exitSlope)
{
    internal readonly float Length = across + forward;
    private readonly float radius = Math.Min(across, forward) * 0.8f;

    internal (float x, float z) Point(float distance)
    {
        float turn = distance - forward;
        float cut = Math.Max(0, turn);
        if (Math.Abs(turn) < radius)
            cut = (turn + radius) * (turn + radius) / (4 * radius);
        float shift = Deflection(distance, entrySlope, across)
            + Deflection(Length - distance, exitSlope, forward);
        return (across - cut + shift, distance - cut + shift);
    }

    private float Deflection(float depth, float slope, float mouth)
    {
        float room = slope > 0 ? size - 1 - mouth : Math.Min(across, forward);
        float reach = Math.Min(24f, Math.Min(Length * 0.5f, 4 * room));
        float t = Math.Clamp(1 - depth / reach, 0f, 1f);
        return depth * (slope / (1 - slope)) * t * t;
    }
}
