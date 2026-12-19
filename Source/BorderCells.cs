using Verse;

namespace OpenBorders;

internal readonly partial record struct Border
{
    internal IntVec3 Step => new(X, 0, Z);
    internal IntVec3 Tangent => Vertical ? IntVec3.North : IntVec3.East;
    internal IntVec3 Offset => new(OffsetX, 0, OffsetZ);
    internal IntVec3 EntryToExit => Offset - Step;
    internal int Along(IntVec3 cell) => Vertical ? cell.z : cell.x;

    internal IntVec3 EntryCell(int along, IntVec3 size)
    {
        var (x, z) = Entry(along, size.x, size.z);
        return new IntVec3(x, 0, z);
    }
}
