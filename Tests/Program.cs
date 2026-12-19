using System;
using System.Collections.Generic;
using OpenBorders;

static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}

Check(Border.AngularDistance(359, 1) == 2, "north wrap");
Check(Border.AngularDistance(-90, 270) == 0, "west heading");
var slots = new HashSet<int>();
for (int i = 0; i <= 32; i++)
{
    int slot = Border.SlotOffset(i);
    Check(slots.Add(slot) && Math.Abs(slot) <= 16, "group spacing");
}

int corners = 0;
foreach (int x in new[] { -1, 1 })
foreach (int z in new[] { -1, 1 })
foreach (var (w, h) in new[] { (100, 100), (250, 250), (199, 125) })
foreach (var (a, b) in new[] { (100, 100), (250, 250), (137, 113) })
{
    int cx = x > 0 ? w : -1;
    int cz = z > 0 ? h : -1;
    Check(Border.Corner(cx, cz, w, h, 0) == (x, z), "diagonal click");
    Check(Border.Corner(cx, cz - z, w, h, 0) == default, "edge click");
    Check(Border.Corner(cx - 20 * x, cz - 20 * z, w, h, 20) == (x, z), "preload");
    Check(Border.Corner(cx - 21 * x, cz - 20 * z, w, h, 20) == default, "outside preload");
    var eastWest = Border.AtCorner(x, 0, w, h, a, b, (x, z));
    var northSouth = Border.AtCorner(0, z, w, h, b, a, (x, z));
    var diagonal = Border.AtCorner(x, z, w, h, 100, 100, (x, z));
    foreach (var side in new[] { eastWest, northSouth })
    {
        var next = diagonal.RelativeTo(side);
        var (sw, sh) = side.Vertical ? (a, b) : (b, a);
        Check(next == Border.AtCorner(next.X, next.Z, sw, sh, 100, 100,
            (x - 2 * side.X, z - 2 * side.Z)), "disconnected second leg");
        Check(next.RelativeTo(side.Reverse) == diagonal, "corner round trip");
        Check(side.RelativeTo(diagonal) == next.Reverse, "reverse edge");
    }
    corners++;
}

int cases = 0;
foreach (var (width, height) in new[] { (250, 250), (100, 100), (199, 125) })
foreach (var (otherWidth, otherHeight) in new[] { (100, 100), (250, 250), (137, 113) })
foreach (var (dx, dz) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
for (int i = 0; i < (dx != 0 ? height : width); i++)
{
    int x = dx == 0 ? i : dx == 1 ? width - 1 : 0;
    int z = dz == 0 ? i : dz == 1 ? height - 1 : 0;
    Check(Border.Side(x + dx, z + dz, width, height) == (dx, dz), "side mismatch");
    var border = Border.Join(dx, dz, width, height, otherWidth, otherHeight, i);
    int entryX = x + dx - border.OffsetX;
    int entryZ = z + dz - border.OffsetZ;
    int along = border.Vertical ? entryZ : entryX;
    Check(border.Entry(along, otherWidth, otherHeight) == (entryX, entryZ), "terrain and travel disagree");
    Check(entryX >= 0 && entryX < otherWidth && entryZ >= 0 && entryZ < otherHeight, "entry outside map");
    if (dx != 0) Check(entryX == (dx == 1 ? 0 : otherWidth - 1), "wrong east/west edge");
    else Check(entryZ == (dz == 1 ? 0 : otherHeight - 1), "wrong north/south edge");
    Check(border.Reverse.Reverse == border, "non-invertible transform");
    var back = border.Reverse;
    Check(entryX - dx - back.OffsetX == x && entryZ - dz - back.OffsetZ == z, "return mismatch");
    if (width == otherWidth && height == otherHeight)
        Check((dx == 0 ? entryX : entryZ) == i, "mirrored entry");
    cases++;
}

foreach (float slope in new[] { -1f, -0.5f, 0f, 0.4f, 1f })
foreach (int side in new[] { -1, 0, 1 })
foreach (int mouth in new[] { 10, 50, 90 })
{
    var downstream = new RiverCourse(100, mouth, 2, slope * 2, side == 0 ? 1 : 0, side, 14);
    var upstream = new RiverCourse(100, mouth, -2, -slope * 2, side == 0 ? 1 : 0, side, 14);
    Check(downstream.Offset(0) == 0, "river moved its mouth");
    Check(Math.Abs(downstream.Offset(0.01f) / 0.01f - slope) < 0.002f, "incoming flow changed direction");
    Check(mouth + downstream.Offset(100) == (side < 0 ? -14f : side > 0 ? 114f : 49.5f), "missed river exit");
    for (int d = -1; d <= 101; d++)
        Check(float.IsFinite(downstream.Offset(d)) && downstream.Offset(d) == upstream.Offset(d), "upstream bank mismatch");
}
Check(new RiverCourse(100, 30, 0, 0, 1, 0, 6).Slope == 0, "missing source flow");
int bends = 0;
foreach (float across in new[] { 0.5f, 4f, 32.5f, 98.5f })
foreach (float forward in new[] { 0.5f, 11f, 39.5f, 98.5f })
foreach (float entry in new[] { -1f, 0, 0.5f })
foreach (float exit in new[] { -1f, 0, 0.5f })
{
    var bend = new RiverBend(100, across, forward, entry, exit);
    var reverse = new RiverBend(100, forward, across, exit, entry);
    Check(bend.Point(0) == (across, 0) && bend.Point(bend.Length) == (0, forward), "misaligned mouths");
    if (across > 1 && forward > 1)
    {
        var (x0, z0) = bend.Point(0.01f);
        var (x1, z1) = bend.Point(bend.Length - 0.01f);
        Check(Math.Abs((x0 - across) / z0 - entry) < 0.02f, "changed upstream direction");
        Check(Math.Abs((z1 - forward) / x1 - exit) < 0.02f, "changed downstream direction");
    }
    for (float d = 0; d <= bend.Length; d += 0.25f)
    {
        var (x, z) = bend.Point(d);
        var (rz, rx) = reverse.Point(bend.Length - d);
        Check(x >= 0 && x <= 99 && z >= 0 && z <= 99, "channel left map");
        Check(Math.Abs(rx - x) + Math.Abs(rz - z) < 0.0001f, "reversing flow moved the bend");
        Check(Math.Abs(across - x + z - d) < 0.0001f, "flow disagrees with river projection");
    }
    bends++;
}
Console.WriteLine($"Passed {cases} crossings, {corners} corners, angle wrap, group spacing, 45 river courses and {bends} bends.");
