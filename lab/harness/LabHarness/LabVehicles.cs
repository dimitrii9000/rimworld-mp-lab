// The one place where the harness uses Vehicle Framework: the lab kit, the caravan scenario, the camera of -labmapupdate
// and the V lines of the state snapshot. Only called when SmashPhil.VehicleFramework is active.
// Prepatcher and Harmony read the signatures of every method of a class. Harmony does it when it patches a caller of this
// class, for example LabStateDump.Tick. So no method of LabVehicles has a Vehicle Framework type in its signature, and every
// such method lives in the nested class VehicleFrameworkCalls. No lambda and no LINQ over Vehicle Framework types here
// (docs/lab-reference.md). NoInlining keeps the Vehicle Framework types out of the methods that call these helpers.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using RimWorld;
using Vehicles;
using Verse;

namespace MpLab
{
    public static class LabVehicles
    {
        const int MaxWidth = 3, MaxLength = 5;
        const int MaxLoggedRegionIds = 3000;
        // The kit places the vehicles in a row above the map center.
        const int RowStartX = -20, RowStepX = 6, RowZ = 25, CellSearchRadius = 6;

        public static bool Active => ModsConfig.IsActive("smashphil.vehicleframework");

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool IsVehicleBuildDef(ThingDef def) => def is VehicleBuildDef;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static bool IsVehicle(Thing thing) => thing is VehiclePawn;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Spawn(Map map, int count)
        {
            var defs = VehicleFrameworkCalls.ListKitVehicleDefs();
            int spawned = 0;
            foreach (var def in defs)
            {
                if (spawned >= count) break;
                try
                {
                    VehiclePawn vehicle = VehicleSpawner.GenerateVehicle(def, Faction.OfPlayer);
                    var cell = CellFinder.RandomClosewalkCellNear(map.Center + new IntVec3(RowStartX + spawned * RowStepX, 0, RowZ), map, CellSearchRadius);
                    GenSpawn.Spawn(vehicle, cell, map, Rot4.North);
                    var fuel = vehicle.CompFueledTravel;
                    if (fuel != null) fuel.Refuel(fuel.FuelCapacity);
                    LabHarness.LogEvent($"KIT vehicle {def.defName}#{vehicle.thingIDNumber} fuel={(fuel != null ? fuel.Fuel : -1):F0} seats={vehicle.SeatsAvailable}");
                    spawned++;
                }
                catch (Exception e) { LabHarness.LogEvent($"KIT vehicle {def.defName} failed: {e.GetType().Name}: {e.Message}"); }
            }
        }

        sealed class ReferenceComparer : IEqualityComparer<object>
        {
            public new bool Equals(object first, object second) => ReferenceEquals(first, second);
            public int GetHashCode(object value) => RuntimeHelpers.GetHashCode(value);
        }

        // Vehicle Framework can rebuild its regions from the frame code, which desyncs. One V line per vehicle grid owner, after
        // the M line of its map:
        // V <ownerDef> next=<region maker nextId> dirty=<0|1> grid=<0|1> regions=<n> invalidCells=<n> rooms=<n> rh=<room-set hash>
        //   ph=<partition hash without region ids: compare it between the host and a client that joined later>
        //   gh=<hash of the region id of every cell: compare it between peers that built their regions together> ids=<valid region ids>
        /// <summary>Appends the V lines of one map to a state snapshot.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void AppendVehicleRegionLines(StringBuilder snapshot, Map map)
        {
            try
            {
                var system = map.GetComponent<VehiclePathingSystem>();
                if (system == null) return;
                foreach (VehicleDef owner in system.GridOwners.AllOwners) VehicleFrameworkCalls.AppendRegionLine(snapshot, map, system, owner);
            }
            catch (Exception e) { snapshot.Append("V ! ").Append((e.InnerException ?? e).Message).Append('\n'); }
        }

        static class VehicleFrameworkCalls
        {
            // Returns the land vehicles that can form a caravan and fit the kit area, cheapest first.
            internal static List<VehicleDef> ListKitVehicleDefs()
            {
                var defs = new List<VehicleDef>();
                foreach (var def in DefDatabase<VehicleDef>.AllDefsListForReading)
                    if (def.type == VehicleType.Land && def.canCaravan && def.size.x <= MaxWidth && def.size.z <= MaxLength)
                        defs.Add(def);
                // Insertion sort without a delegate, see the file header.
                for (int next = 1; next < defs.Count; next++)
                {
                    var key = defs[next];
                    int index = next - 1;
                    while (index >= 0 && CompareDefs(defs[index], key) > 0) { defs[index + 1] = defs[index]; index--; }
                    defs[index + 1] = key;
                }
                return defs;
            }

            static int CompareDefs(VehicleDef first, VehicleDef second)
            {
                int comparison = first.BaseMarketValue.CompareTo(second.BaseMarketValue);
                return comparison != 0 ? comparison : string.CompareOrdinal(first.defName, second.defName);
            }

            internal static void AppendRegionLine(StringBuilder snapshot, Map map, VehiclePathingSystem system, VehicleDef owner)
            {
                var data = system[owner];
                VehicleRegion[] cells = data?.VehicleRegionGrid?.DirectGrid;
                var ids = new List<int>();
                var regionIds = new Dictionary<object, int>(new ReferenceComparer());
                // A client that joins later builds its regions from scratch, so its raw ids can differ from the host's.
                // The partition hash numbers each region by its first cell in scan order instead.
                var partitionNumbers = new Dictionary<object, int>(new ReferenceComparer());
                var rooms = new HashSet<int>();
                int gridHash = 17, partitionHash = 17, invalidCells = 0;
                for (int i = 0; cells != null && i < cells.Length; i++)
                {
                    VehicleRegion region = cells[i];
                    int id = region == null ? 0 : ReadRegionId(region, regionIds, ids, rooms);
                    if (id < 0) invalidCells++;
                    gridHash = unchecked(gridHash * 31 + id);
                    int number = 0;
                    if (region != null && !partitionNumbers.TryGetValue(region, out number)) { number = partitionNumbers.Count + 1; partitionNumbers[region] = number; }
                    partitionHash = unchecked(partitionHash * 31 + (id < 0 ? -number : number));
                }
                ids.Sort();
                var roomList = new List<int>(rooms);
                roomList.Sort();
                int roomHash = 17;
                foreach (int room in roomList) roomHash = unchecked(roomHash * 31 + room);
                var maker = data?.VehicleRegionMaker;
                var dirtyer = data?.VehicleRegionDirtyer;
                snapshot.Append("V ").Append(owner.defName)
                  .Append(" next=").Append(maker != null ? maker.nextId.ToString() : "-")
                  .Append(" dirty=").Append(dirtyer != null ? (dirtyer.AnyDirty ? "1" : "0") : "-")
                  .Append(" grid=").Append(cells != null ? 1 : 0)
                  .Append(" regions=").Append(ids.Count)
                  .Append(" invalidCells=").Append(invalidCells)
                  .Append(" rooms=").Append(roomList.Count)
                  .Append(" rh=").Append(roomHash)
                  .Append(" ph=").Append(partitionHash)
                  .Append(" gh=").Append(gridHash)
                  .Append(" ids=");
                for (int i = 0; i < ids.Count && i < MaxLoggedRegionIds; i++) snapshot.Append(ids[i]).Append(',');
                if (ids.Count > MaxLoggedRegionIds) snapshot.Append("...");
                snapshot.Append('\n');
            }

            // Returns the region id, negative for an invalid region. The first read of a valid region adds its id and room.
            static int ReadRegionId(VehicleRegion region, Dictionary<object, int> regionIds, List<int> ids, HashSet<int> rooms)
            {
                if (regionIds.TryGetValue(region, out int id)) return id;
                id = region.Id;
                if (!region.valid) id = -id;
                else
                {
                    ids.Add(id);
                    if (region.room != null) rooms.Add(region.room.id);
                }
                regionIds[region] = id;
                return id;
            }
        }
    }
}
