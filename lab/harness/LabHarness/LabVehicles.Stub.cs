// The build uses this file instead of LabVehicles.cs when it finds no Vehicle Framework DLLs (see LabHarness.csproj).
// Same members, no Vehicles types: the kit spawns no vehicles, the caravan scenario forms caravans without them, and the
// state snapshot has no V lines.
using System.Text;
using Verse;

namespace MpLab
{
    public static class LabVehicles
    {
        public static bool Active => false;

        public static bool IsVehicleBuildDef(ThingDef def) => false;

        public static bool IsVehicle(Thing thing) => false;

        public static void Spawn(Map map, int count) { }

        public static void AppendVehicleRegionLines(StringBuilder snapshot, Map map) { }
    }
}
