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
