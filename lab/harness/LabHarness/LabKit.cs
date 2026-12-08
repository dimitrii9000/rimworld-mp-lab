// -labkit: the host spawns a test kit before it hosts, so every client receives the kit through the join snapshot.
// The kit holds one of every modded building that fits, a stack of every modded item, resources and extra colonists.
using System;
using System.Linq;
using RimWorld;
using Verse;

namespace MpLab
{
    public static class LabKit
    {
        const int KitRandomSeed = 12345;
        const int WorkAreaRadius = 80, ItemAreaRadius = 22, ItemAreaOffsetZ = -30;
        const int MaxBuildingSize = 5, ItemStackSize = 10, KitVehicles = 3, BuildingAreaMargin = 2;
        static readonly IntVec3 ResourceOffset = new IntVec3(-25, 0, -25);

        public static void Spawn(Map map, int extraColonists)
        {
            var counts = new KitCounts();
            Rand.PushState(KitRandomSeed);
            try
            {
                var center = map.Center;
                var area = CellRect.CenteredOn(center, WorkAreaRadius).ClipInsideMap(map);
                LabSpawn.ClearArea(map, area, IsClearableForKit);
                SpawnBuildings(map, area, counts);
                SpawnItems(map, CellRect.CenteredOn(center + new IntVec3(0, 0, ItemAreaOffsetZ), ItemAreaRadius).ClipInsideMap(map), counts);
                SpawnResources(map, center + ResourceOffset);
                for (int i = 0; i < extraColonists; i++)
                {
                    var pawn = PawnGenerator.GeneratePawn(PawnKindDefOf.Colonist, Faction.OfPlayer);
                    GenSpawn.Spawn(pawn, CellFinder.RandomClosewalkCellNear(center, map, 10), map);
                }
            }
            finally { Rand.PopState(); }
            if (LabVehicles.Active) { try { LabVehicles.Spawn(map, KitVehicles); } catch (Exception e) { LabHarness.LogEvent("KIT vehicles failed: " + e.Message); } }
            try { map.powerNetManager.UpdatePowerNetsAndConnections_First(); } catch (Exception e) { LabHarness.LogEvent("KIT powernet settle failed: " + e.Message); }
            LabHarness.LogEvent($"KIT spawned buildings={counts.Buildings} skipped={counts.Skipped} items={counts.Items} failed={counts.Failed} colonists+={extraColonists}");
        }

        sealed class KitCounts { public int Buildings, Items, Failed, Skipped; }

        /// <summary>Returns true for a def of a mod, not of Core or a DLC.</summary>
        internal static bool IsModded(Def def) => def.modContentPack != null && !def.modContentPack.IsOfficialMod;

        static bool IsKitBuildingDef(ThingDef def) =>
            IsModded(def) && def.category == ThingCategory.Building && def.BuildableByPlayer && !def.IsFrame && !def.IsBlueprint
            && def.size.x <= MaxBuildingSize && def.size.z <= MaxBuildingSize && def.designationCategory != null && !IsVehicleDef(def);

        static bool IsKitItemDef(ThingDef def) =>
            IsModded(def) && def.category == ThingCategory.Item && !def.IsCorpse && def.EverHaulable && !typeof(MinifiedThing).IsAssignableFrom(def.thingClass);

        static bool IsClearableForKit(Thing thing) =>
            thing is Plant || thing is Filth || thing.def.category == ThingCategory.Item
            || thing.def.category == ThingCategory.Building && thing.def.building != null && thing.def.building.isNaturalRock;

        static bool IsVehicleDef(ThingDef def) => LabVehicles.Active && LabVehicles.IsVehicleBuildDef(def);

        // A place worker that draws (for example a radius ring) throws without graphics. Such a building counts as placeable.
        static bool IsPlaceableBlueprint(ThingDef def, IntVec3 cell, Map map)
        {
            try { return GenConstruct.CanPlaceBlueprintAt(def, cell, Rot4.North, map, false, null, null, LabSpawn.FindDefaultStuff(def)).Accepted; }
            catch (Exception) { return true; }
        }

        // A per-seed order makes each map cover a different part of the pack. An alphabetical order fills the area with the first defs only.
        static int HashKitOrder(string defName) => GenText.StableStringHash(LabRunOptions.Seed + "|" + defName);

        static void SpawnBuildings(Map map, CellRect area, KitCounts counts)
        {
            var defs = DefDatabase<ThingDef>.AllDefsListForReading.Where(IsKitBuildingDef)
                .OrderBy(d => HashKitOrder(d.defName)).ThenBy(d => d.defName).ToList();
            LabHarness.LogEvent($"KIT building candidates={defs.Count} order=seed:{LabRunOptions.Seed}");
            var rows = new LabSpawn.RowPlacer(area, BuildingAreaMargin);
            foreach (var def in defs)
            {
                if (!rows.TryTakeNextPlace(def.size, out var cell)) break;
                var occupied = GenAdj.OccupiedRect(cell, Rot4.North, def.size);
                if (!occupied.InBounds(map) || occupied.Cells.Any(c => c.GetEdifice(map) != null) || !IsPlaceableBlueprint(def, cell, map)) { counts.Skipped++; continue; }
                try
                {
                    LabSpawn.SpawnPlayerBuilding(def, null, cell, Rot4.North, map);
                    counts.Buildings++;
                }
                catch (Exception e) { counts.Failed++; LabHarness.LogEvent($"KIT building {def.defName} failed: {e.GetType().Name}: {e.Message}"); }
            }
        }

        // The item area needs one cell per modded item. The KIT line logs both counts.
        static void SpawnItems(Map map, CellRect itemArea, KitCounts counts)
        {
            var defs = DefDatabase<ThingDef>.AllDefsListForReading.Where(IsKitItemDef)
                .OrderBy(d => HashKitOrder(d.defName)).ThenBy(d => d.defName).ToList();
            LabHarness.LogEvent($"KIT item candidates={defs.Count} cells={itemArea.Area}");
            var cells = itemArea.Cells.ToList();
            int cellIndex = 0;
            foreach (var def in defs)
            {
                if (cellIndex >= cells.Count) break;
                try
                {
                    GenPlace.TryPlaceThing(LabSpawn.MakeStack(def, ItemStackSize), cells[cellIndex++], map, ThingPlaceMode.Near);
                    counts.Items++;
                }
                catch (Exception e) { counts.Failed++; LabHarness.LogEvent($"KIT item {def.defName} failed: {e.GetType().Name}: {e.Message}"); }
            }
        }

        // Basic resources, so that the colonists can build and craft.
        static void SpawnResources(Map map, IntVec3 cell)
        {
            var resources = new[] { (ThingDefOf.Steel, 3000), (ThingDefOf.WoodLog, 3000), (ThingDefOf.ComponentIndustrial, 100), (ThingDefOf.MealSimple, 200), (ThingDefOf.MedicineIndustrial, 60), (ThingDefOf.Silver, 3000), (ThingDefOf.Plasteel, 500) };
            foreach (var (def, total) in resources)
                foreach (var stack in LabSpawn.MakeStacks(def, total))
                    GenPlace.TryPlaceThing(stack, cell, map, ThingPlaceMode.Near);
        }
    }
}
