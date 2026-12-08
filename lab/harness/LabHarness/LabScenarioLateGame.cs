// Scenario "lategame": the host turns the new colony into a late-game colony before it hosts, so every peer receives the
// result through the join snapshot. Nothing here runs on clients or in a tick, so it needs no sync.
// Each part runs inside RunCounted, which logs and counts an exception. A missing def is skipped and counted in missingDefs.
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace MpLab
{
    public static class LabScenarioLateGame
    {
        static int ok, failed, missing;

        static void RunCounted(string what, Action action)
        {
            try { action(); ok++; }
            catch (Exception e) { failed++; LabHarness.LogEvent($"LATEGAME {what} failed: {e.GetType().Name}: {e.Message}"); }
        }

        static ThingDef FindThingDef(string defName)
        {
            var def = DefDatabase<ThingDef>.GetNamed(defName, false);
            if (def == null) missing++;
            return def;
        }

        public static void Setup(Map map)
        {
            ok = failed = missing = 0;
            Rand.PushState(GenText.StableStringHash(LabRunOptions.Seed + "|lategame"));
            try
            {
                RunCounted("research", FinishAllResearch);
                var colonists = map.mapPawns.FreeColonistsSpawned.OrderBy(p => p.thingIDNumber).ToList();
                IntVec3 anchor = colonists.Count > 0 ? colonists[0].Position : map.Center;
                RunCounted("gear", () => GiveLateGear(colonists, map, anchor));
                RunCounted("mechs", () => SpawnMechs(colonists, map));
                RunCounted("compound", () => BuildCompound(map, anchor));
                RunCounted("gravship", () => BuildGravshipPad(map, anchor));
                RunCounted("powernets", () => map.powerNetManager.UpdatePowerNetsAndConnections_First());
            }
            finally { Rand.PopState(); }
            LabHarness.LogEvent($"LATEGAME done ok={ok} failed={failed} missingDefs={missing} wealth={map.wealthWatcher.WealthTotal:F0}");
        }

        // ---- research ---------------------------------------------------------------------------------------------
        static void FinishAllResearch()
        {
            var all = DefDatabase<ResearchProjectDef>.AllDefsListForReading;
            int before = all.Count(p => p.IsFinished);
            var researchManager = Find.ResearchManager;
            // Do what the dev action "Finish all research" does. Every project gets its full cost as progress, and ReapplyAllMods runs.
            researchManager.DebugSetAllProjectsFinished();
            // A project that needs a techprint or an analysis stays unfinished. FinishProject finishes it without letters and dialogs.
            int extra = 0;
            foreach (var project in all.Where(p => !p.IsFinished).OrderBy(p => p.defName).ToList())
            {
                try { researchManager.FinishProject(project, doCompletionDialog: false, researcher: null, doCompletionLetter: false); extra++; }
                catch (Exception e) { LabHarness.LogEvent($"LATEGAME research {project.defName} failed: {e.GetType().Name}: {e.Message}"); }
            }
            // FinishProject recalculates the power of buildings after a recalculatePower project. Do it here once for all projects.
            foreach (var map in Find.Maps)
                foreach (var thing in map.listerThings.ThingsInGroup(ThingRequestGroup.PowerTrader))
                    thing.TryGetComp<CompPowerTrader>()?.SetUpPowerVars();
            LabHarness.LogEvent($"LATEGAME research finished {before}->{all.Count(p => p.IsFinished)}/{all.Count} (FinishProject fallback={extra})");
        }

        // ---- weapons / apparel ------------------------------------------------------------------------------------
        static readonly string[] Weapons = { "Gun_ChargeRifle", "Gun_ChargeLance", "Gun_ChargeBlasterHeavy", "Gun_Minigun", "MeleeWeapon_PlasmaSword", "MeleeWeapon_MonoSword", "Gun_ChargeRifle", "Gun_ChargeLance" };
        static readonly string[][] ArmorSets =
        {
            new[] { "Apparel_PowerArmor", "Apparel_PowerArmorHelmet" },               // marine
            new[] { "Apparel_ArmorCataphract", "Apparel_ArmorHelmetCataphract" },     // cataphract (Royalty)
        };
        static readonly string[] GroundItems =
        {
            "Gun_TripleRocket", "Gun_DoomsdayRocket", "Gun_ChargeRifle", "Gun_ChargeLance", "MeleeWeapon_Zeushammer", "MeleeWeapon_PlasmaSword",
            "Apparel_ArmorMarineGrenadier", "Apparel_ArmorCataphractPhoenix", "Apparel_PowerArmor", "Apparel_PowerArmorHelmet", "Apparel_ShieldBelt", "Apparel_Gunlink",
            "Mechlink", "ArchotechArm", "ArchotechEye", "ArchotechLeg", "Gravcore",
            "ComponentSpacer", "Plasteel", "Uranium", "Gold", "SignalChip", "PowerfocusChip", "NanostructuringChip", "Neutroamine", "Gravlite",
        };

        const int MaxGearedColonists = 8, GroundStackSize = 200;
        static readonly IntVec3 GroundItemOffset = new IntVec3(0, 0, -4);
        static int armedColonists, wornApparel;

        static void GiveLateGear(List<Pawn> colonists, Map map, IntVec3 anchor)
        {
            armedColonists = wornApparel = 0;
            for (int index = 0; index < colonists.Count && index < MaxGearedColonists; index++)
            {
                bool melee = ArmColonist(colonists[index], index);
                DressColonist(colonists[index], index, melee);
            }
            int placed = PlaceGroundItems(map, anchor);
            LabHarness.LogEvent($"LATEGAME gear armed={armedColonists} apparel={wornApparel} groundItems={placed}");
        }

        // Returns true when the colonist gets a melee weapon. DressColonist then adds a shield belt.
        static bool ArmColonist(Pawn colonist, int index)
        {
            if (colonist.WorkTagIsDisabled(WorkTags.Violent)) return false;
            var weaponDef = FindThingDef(Weapons[index % Weapons.Length]);
            if (weaponDef == null) return false;
            RunCounted("weapon " + weaponDef.defName, () =>
            {
                var weapon = (ThingWithComps)LabSpawn.MakeThingWithDefaultStuff(weaponDef);
                if (colonist.equipment.Primary != null) colonist.equipment.DestroyEquipment(colonist.equipment.Primary);
                colonist.equipment.AddEquipment(weapon);
                armedColonists++;
            });
            return weaponDef.IsMeleeWeapon;
        }

        static void DressColonist(Pawn colonist, int index, bool melee)
        {
            var armorSet = ArmorSets[index % ArmorSets.Length];
            if (armorSet.Any(defName => DefDatabase<ThingDef>.GetNamed(defName, false) == null)) armorSet = ArmorSets[0];
            var wear = armorSet.ToList();
            if (melee) wear.Add("Apparel_ShieldBelt");
            foreach (var defName in wear)
            {
                var apparelDef = FindThingDef(defName);
                if (apparelDef == null) continue;
                RunCounted("apparel " + defName, () =>
                {
                    var apparel = (Apparel)LabSpawn.MakeThingWithDefaultStuff(apparelDef);
                    if (ApparelUtility.HasPartsToWear(colonist, apparelDef) && apparel.PawnCanWear(colonist)) { colonist.apparel.Wear(apparel, dropReplacedApparel: true); wornApparel++; }
                    else apparel.Destroy();
                });
            }
        }

        // Returns the number of ground items that the game placed near the anchor.
        static int PlaceGroundItems(Map map, IntVec3 anchor)
        {
            int placed = 0;
            foreach (var defName in GroundItems)
            {
                var def = FindThingDef(defName);
                if (def == null || def.category != ThingCategory.Item) continue;
                RunCounted("item " + defName, () =>
                {
                    if (GenPlace.TryPlaceThing(LabSpawn.MakeStack(def, GroundStackSize), anchor + GroundItemOffset, map, ThingPlaceMode.Near)) placed++;
                });
            }
            return placed;
        }

        // ---- mechanitor + mechs (Biotech) -------------------------------------------------------------------------
        static readonly string[] MechKinds = { "Mech_Militor", "Mech_Lifter", "Mech_Constructoid", "Mech_Agrihand", "Mech_Paramedic", "Mech_Cleansweeper", "Mech_Scyther", "Mech_Pikeman", "Mech_Legionary" };

        static void SpawnMechs(List<Pawn> colonists, Map map)
        {
            if (!ModsConfig.BiotechActive) { LabHarness.LogEvent("LATEGAME mechs skipped (Biotech inactive)"); return; }
            var implant = DefDatabase<HediffDef>.GetNamed("MechlinkImplant", false);
            var bandwidthCost = DefDatabase<StatDef>.GetNamed("BandwidthCost", false);
            if (implant == null || bandwidthCost == null) { missing++; LabHarness.LogEvent("LATEGAME mechs skipped (no MechlinkImplant/BandwidthCost def)"); return; }
            var mechanitor = colonists.FirstOrDefault(p => p.mechanitor != null)
                          ?? colonists.FirstOrDefault(p => p.DevelopmentalStage.Adult() && p.health.hediffSet.GetBrain() != null);
            if (mechanitor == null) { LabHarness.LogEvent("LATEGAME mechs skipped (no adult colonist)"); return; }
            if (mechanitor.mechanitor == null)
            {
                mechanitor.health.AddHediff(implant, mechanitor.health.hediffSet.GetBrain());
                if (mechanitor.mechanitor == null) { failed++; LabHarness.LogEvent("LATEGAME mechlink added but no mechanitor tracker on " + mechanitor.LabelShort); return; }
            }
            int total = mechanitor.mechanitor.TotalBandwidth;
            float used = mechanitor.mechanitor.UsedBandwidth;
            var spawned = new List<string>();
            foreach (var kindName in MechKinds)
            {
                var kind = DefDatabase<PawnKindDef>.GetNamed(kindName, false);
                if (kind == null) { missing++; continue; }
                float cost = kind.race.GetStatValueAbstract(bandwidthCost);
                // A mech over the bandwidth is uncontrolled. Every mech here stays controlled.
                if (used + cost > total) continue;
                RunCounted("mech " + kindName, () =>
                {
                    var mech = PawnGenerator.GeneratePawn(new PawnGenerationRequest(kind, Faction.OfPlayer, PawnGenerationContext.NonPlayer, developmentalStages: DevelopmentalStage.Newborn));
                    GenSpawn.Spawn(mech, CellFinder.RandomClosewalkCellNear(mechanitor.Position, map, 6), map);
                    mechanitor.relations.AddDirectRelation(PawnRelationDefOf.Overseer, mech);
                    used += cost;
                    spawned.Add(kindName);
                });
            }
            LabHarness.LogEvent($"LATEGAME mechanitor={mechanitor.LabelShort}#{mechanitor.thingIDNumber} bandwidth={used}/{total} mechs={string.Join(",", spawned)}");
        }

        // ---- powered compound of late buildings ------------------------------------------------------------------
        static readonly string[] CompoundBuildings =
        {
            "VanometricPowerCell", "VanometricPowerCell", "VanometricPowerCell", "VanometricPowerCell",
            "Turret_Autocannon", "Turret_Autocannon", "Turret_Sniper", "Turret_RocketswarmLauncher",
            "HiTechResearchBench", "MultiAnalyzer", "InfiniteChemreactor",
            "MechGestator", "LargeMechGestator", "BasicRecharger", "BasicRecharger", "StandardRecharger", "MechBooster", "BandNode", "SubcoreEncoder",
            "GeneAssembler", "GrowthVat", "BiosculpterPod",
        };

        static void BuildCompound(Map map, IntVec3 anchor)
        {
            const int CompoundWidth = 40, CompoundHeight = 26, CompoundMargin = 1;
            if (!FindFreeRect(map, anchor, CompoundWidth, CompoundHeight, out var rect)) { failed++; LabHarness.LogEvent($"LATEGAME compound: no free {CompoundWidth}x{CompoundHeight} area"); return; }
            LabSpawn.ClearArea(map, rect, IsPlantOrFilth);
            var rows = new LabSpawn.RowPlacer(rect, CompoundMargin);
            int placed = 0, items = 0;
            foreach (var defName in CompoundBuildings)
            {
                var def = FindThingDef(defName);
                if (def == null) continue;
                if (def.category != ThingCategory.Building)
                {
                    RunCounted("compound item " + defName, () => items += GenPlace.TryPlaceThing(LabSpawn.MakeThingWithDefaultStuff(def), rect.CenterCell, map, ThingPlaceMode.Near) ? 1 : 0);
                    continue;
                }
                if (!rows.TryTakeNextPlace(def.size, out var cell)) { LabHarness.LogEvent("LATEGAME compound full at " + defName); break; }
                RunCounted("building " + defName, () => { LabSpawn.SpawnPlayerBuilding(def, null, cell, Rot4.North, map); placed++; });
            }
            // A conduit goes on every free cell. Every consumer and generator connects to a conduit, so the compound is one power net.
            int conduits = 0;
            foreach (var conduitCell in rect.Cells)
            {
                if (conduitCell.GetThingList(map).Any(thing => thing.def.category == ThingCategory.Building)) continue;
                // A cell where a conduit cannot go stays empty. The compound needs most cells, not every one.
                try { GenSpawn.Spawn(ThingMaker.MakeThing(ThingDefOf.PowerConduit), conduitCell, map); conduits++; } catch (Exception) { }
            }
            LabHarness.LogEvent($"LATEGAME compound at {rect.minX},{rect.minZ} {CompoundWidth}x{CompoundHeight} buildings={placed} items={items} conduits={conduits}");
        }

        // ---- Odyssey gravship pad: an engine and a console on substructure. It has no thrusters and no fuel, so it cannot launch.
        static void BuildGravshipPad(Map map, IntVec3 anchor)
        {
            if (!ModsConfig.OdysseyActive) { LabHarness.LogEvent("LATEGAME gravship skipped (Odyssey inactive)"); return; }
            var engine = FindThingDef("GravEngine");
            var console = FindThingDef("PilotConsole");
            var substructure = DefDatabase<TerrainDef>.GetNamed("Substructure", false);
            if (engine == null || substructure == null) { LabHarness.LogEvent("LATEGAME gravship skipped (no GravEngine/Substructure def)"); return; }
            const int PadSize = 11;
            if (!FindFreeRect(map, anchor, PadSize, PadSize, out var rect)) { failed++; LabHarness.LogEvent($"LATEGAME gravship: no free {PadSize}x{PadSize} area"); return; }
            LabSpawn.ClearArea(map, rect, IsPlantOrFilth);
            foreach (var cell in rect.Cells)
            {
                if (substructure.isFoundation) map.terrainGrid.SetFoundation(cell, substructure);
                else map.terrainGrid.SetTerrain(cell, substructure);
            }
            var center = rect.CenterCell;
            bool hasEngine = false, hasConsole = false;
            RunCounted("gravengine", () => { LabSpawn.SpawnPlayerBuilding(engine, null, center, Rot4.North, map); hasEngine = true; });
            if (console != null)
                RunCounted("pilotconsole", () => { LabSpawn.SpawnPlayerBuilding(console, null, center + new IntVec3(0, 0, 4), Rot4.North, map); hasConsole = true; });
            LabHarness.LogEvent($"LATEGAME gravship pad at {rect.minX},{rect.minZ} engine={hasEngine} console={hasConsole} (no thrusters/fuel: not launchable)");
        }

        // ---- placement helpers ------------------------------------------------------------------------------------
        static bool IsBlockedCell(Map map, IntVec3 cell)
        {
            if (cell.Fogged(map)) return true;
            var terrain = cell.GetTerrain(map);
            if (terrain == null || terrain.IsWater) return true;
            var roof = cell.GetRoof(map);
            if (roof != null && roof.isThickRoof) return true;
            var things = cell.GetThingList(map);
            for (int i = 0; i < things.Count; i++)
            {
                var thing = things[i];
                // Plants and filth get cleared. An item, a pawn or a building blocks the cell, for example the item area of the kit.
                if (thing is Pawn || thing.def.category == ThingCategory.Building || thing.def.category == ThingCategory.Item || thing is Blueprint || thing is Frame) return true;
            }
            return false;
        }

        // Returns the free width x height rectangle nearest to the anchor, 2 cells away from the map edge. It scans square rings around the anchor.
        static bool FindFreeRect(Map map, IntVec3 anchor, int width, int height, out CellRect rect)
        {
            int mapWidth = map.Size.x, mapHeight = map.Size.z, stride = mapWidth + 1;
            // blockedSums[(z + 1) * stride + x + 1] counts the blocked cells with coordinates up to x and z.
            var blockedSums = new int[(mapWidth + 1) * (mapHeight + 1)];
            for (int z = 0; z < mapHeight; z++)
                for (int x = 0; x < mapWidth; x++)
                {
                    int blocked = IsBlockedCell(map, new IntVec3(x, 0, z)) ? 1 : 0;
                    blockedSums[(z + 1) * stride + x + 1] = blocked + blockedSums[z * stride + x + 1] + blockedSums[(z + 1) * stride + x] - blockedSums[z * stride + x];
                }
            int maxRadius = Math.Max(mapWidth, mapHeight);
            for (int radius = 0; radius <= maxRadius; radius++)
                foreach (var offset in ListRingOffsets(radius))
                {
                    int minX = anchor.x + offset.x - width / 2, minZ = anchor.z + offset.z - height / 2;
                    if (minX < 2 || minZ < 2 || minX + width > mapWidth - 2 || minZ + height > mapHeight - 2) continue;
                    int blockedCells = blockedSums[(minZ + height) * stride + minX + width] - blockedSums[minZ * stride + minX + width]
                                       - blockedSums[(minZ + height) * stride + minX] + blockedSums[minZ * stride + minX];
                    if (blockedCells == 0) { rect = new CellRect(minX, minZ, width, height); return true; }
                }
            rect = default;
            return false;
        }

        // Returns the offsets of the square ring at this radius, row by row from the lowest z.
        static IEnumerable<IntVec3> ListRingOffsets(int radius)
        {
            for (int offsetZ = -radius; offsetZ <= radius; offsetZ++)
                for (int offsetX = -radius; offsetX <= radius; offsetX++)
                    if (Math.Max(Math.Abs(offsetX), Math.Abs(offsetZ)) == radius) yield return new IntVec3(offsetX, 0, offsetZ);
        }

        // FindFreeRect gives an area without items, pawns and buildings. Plants and filth go away.
        static bool IsPlantOrFilth(Thing thing) => thing is Plant || thing is Filth;
    }
}
