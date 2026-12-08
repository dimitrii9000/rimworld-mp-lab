// The spawn steps that the kit and the scenarios share: clear an area, place buildings in rows, make things from the
// default stuff and in stacks, spawn a building or an animal of the player.
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;

namespace MpLab
{
    public static class LabSpawn
    {
        // The free cells between two buildings of a row and between two rows.
        const int RowGap = 2;

        /// <summary>Places buildings left to right in rows inside an area, with RowGap free cells between them.</summary>
        public sealed class RowPlacer
        {
            readonly CellRect area;
            readonly int margin;
            int x, z, rowHeight;

            /// <summary>Starts the first row at margin cells from the lower left corner of the area.</summary>
            public RowPlacer(CellRect area, int margin)
            {
                this.area = area;
                this.margin = margin;
                x = area.minX + margin;
                z = area.minZ + margin;
            }

            /// <summary>Returns false when the area has no room for a building of this size. Else gives its center cell.</summary>
            public bool TryTakeNextPlace(IntVec2 size, out IntVec3 center)
            {
                if (x + size.x + 1 > area.maxX) { x = area.minX + margin; z += rowHeight + RowGap; rowHeight = 0; }
                center = new IntVec3(x + (size.x - 1) / 2, 0, z + (size.z - 1) / 2);
                if (z + size.z + 1 > area.maxZ) return false;
                x += size.x + RowGap;
                rowHeight = Math.Max(rowHeight, size.z);
                return true;
            }
        }

        /// <summary>Destroys the matching things in the area, lays soil where a heavy building cannot stand, and removes the roof.</summary>
        public static void ClearArea(Map map, CellRect area, Func<Thing, bool> isClearable)
        {
            foreach (var cell in area)
            {
                foreach (var thing in cell.GetThingList(map).ToList())
                    if (isClearable(thing)) thing.Destroy();
                var terrain = cell.GetTerrain(map);
                if (!terrain.affordances.Contains(TerrainAffordanceDefOf.Heavy) || terrain.IsWater) map.terrainGrid.SetTerrain(cell, TerrainDefOf.Soil);
                map.roofGrid.SetRoof(cell, null);
            }
        }

        /// <summary>Returns the default stuff of a def that is made from stuff, else null.</summary>
        public static ThingDef FindDefaultStuff(ThingDef def) => def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null;

        /// <summary>Returns a new thing of the def, made from the default stuff when the def needs stuff.</summary>
        public static Thing MakeThingWithDefaultStuff(ThingDef def) => ThingMaker.MakeThing(def, FindDefaultStuff(def));

        /// <summary>Returns one new stack of the def: the count, at most the stack limit, at least 1.</summary>
        public static Thing MakeStack(ThingDef def, int count)
        {
            var thing = MakeThingWithDefaultStuff(def);
            thing.stackCount = Math.Max(1, Math.Min(count, def.stackLimit));
            return thing;
        }

        /// <summary>Returns new full stacks of the def and one rest stack, with this total count.</summary>
        public static List<Thing> MakeStacks(ThingDef def, int count)
        {
            var stacks = new List<Thing>();
            for (int left = count; left > 0; left -= stacks[stacks.Count - 1].stackCount) stacks.Add(MakeStack(def, left));
            return stacks;
        }

        /// <summary>Spawns a building of the player. A null stuff, or a def without stuff, takes the default stuff.
        /// The building replaces what stands on its cells.</summary>
        public static Thing SpawnPlayerBuilding(ThingDef def, ThingDef stuff, IntVec3 cell, Rot4 rotation, Map map)
        {
            var building = ThingMaker.MakeThing(def, def.MadeFromStuff && stuff != null ? stuff : FindDefaultStuff(def));
            if (building.def.CanHaveFaction) building.SetFaction(Faction.OfPlayer);
            return GenSpawn.Spawn(building, cell, map, rotation, WipeMode.Vanish);
        }

        /// <summary>Spawns a new animal of the player on a standable cell near the given cell.</summary>
        public static Pawn SpawnPlayerAnimal(PawnKindDef kind, IntVec3 near, Map map, int radius)
        {
            var animal = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, Faction.OfPlayer));
            GenSpawn.Spawn(animal, CellFinder.StandableCellNear(near, map, radius), map);
            return animal;
        }
    }
}
