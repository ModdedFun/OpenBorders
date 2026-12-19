using System;

namespace OpenBorders;

// Offset locates the neighbor's origin in the current map.
internal readonly partial record struct Border(int X, int Z, int OffsetX, int OffsetZ)
{
    internal bool Vertical => X != 0;
    internal Border Reverse => new(-X, -Z, -OffsetX, -OffsetZ);

    internal (int x, int z) Entry(int along, int width, int height) =>
        (X < 0 ? width - 1 : X > 0 ? 0 : along,
         Z < 0 ? height - 1 : Z > 0 ? 0 : along);

    internal static (int x, int z) Side(int x, int z, int width, int height)
    {
        int dx = Math.Min(x, width - 1 - x);
        int dz = Math.Min(z, height - 1 - z);
        return dx < dz ? (x < width / 2 ? -1 : 1, 0) : (0, z < height / 2 ? -1 : 1);
    }

    internal static Border Join(int x, int z, int width, int height, int otherWidth, int otherHeight, int along)
    {
        int span = x != 0 ? height : width;
        int other = x != 0 ? otherHeight : otherWidth;
        int anchor = Math.Clamp(along, 0, span - 1);
        int shift = anchor - (int)((anchor + 0.5) * other / span);
        return x != 0
            ? new Border(x, z, x > 0 ? width : -otherWidth, shift)
            : new Border(x, z, shift, z > 0 ? height : -otherHeight);
    }

    internal static float AngularDistance(float a, float b) =>
        Math.Abs(MathF.IEEERemainder(a - b, 360f));

    internal static int SlotOffset(int i) => (i % 2 == 0 ? -i : i + 1) / 2;
}
