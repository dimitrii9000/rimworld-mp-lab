// Scenario "shuttle": the Royalty order "carry <animal> to shuttle" through the real float menu. Stock Multiplayer syncs
// only the job, not the "start loading" step, so on the other peers the hauler stands and goes back to work.
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace MpLab
{
    public static class LabScenarioShuttle
    {
        const int SpawnTick = 600, OrderTick = 1500, StateIntervalTicks = 250;

        enum Stage { Spawn, OrderCarry, HostActionsDone }

        static Stage stage;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void RegisterSync()
        {
            Multiplayer.API.MP.RegisterSyncMethod(typeof(LabScenarioShuttle), nameof(SyncedSpawn));
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void SyncedSpawn(Map map)
        {
            try
            {
                var colonists = map.mapPawns.FreeColonistsSpawned.OrderBy(p => p.thingIDNumber).ToList();
                IntVec3 center = colonists.Count > 0 ? colonists[0].Position : map.Center;
                IntVec3 cell = CellFinder.StandableCellNear(center + new IntVec3(6, 0, 0), map, 12, c => GenConstruct.CanPlaceBlueprintAt(ThingDefOf.Shuttle, c, Rot4.North, map).Accepted);
                var shuttle = LabSpawn.SpawnPlayerBuilding(ThingDefOf.Shuttle, null, cell, Rot4.North, map);
                shuttle.TryGetComp<CompShuttle>().acceptColonists = true;
                var kind = DefDatabase<PawnKindDef>.GetNamed("Dromedary", false) ?? PawnKindDefOf.Muffalo ?? DefDatabase<PawnKindDef>.AllDefsListForReading.First(k => k.RaceProps.Animal);
                var animal = LabSpawn.SpawnPlayerAnimal(kind, center + new IntVec3(-5, 0, 0), map, 10);
                var ids = LabScenarioIds.OfCurrentGame;
                ids.ShuttleId = shuttle.thingIDNumber; ids.ShuttleAnimalId = animal.thingIDNumber;
                LabHarness.LogEvent($"SHUTTLE spawned shuttle#{shuttle.thingIDNumber} at {shuttle.Position} animal#{animal.thingIDNumber} {animal.LabelShort} at {animal.Position}");
            }
            catch (Exception e) { LabHarness.LogEvent("SHUTTLE spawn failed " + e); }
        }

        public static void ApplyTickPatches(Harmony harmony) => LabWorldTickLines.Add(harmony, "SHUTTLESTATE", StateIntervalTicks, BuildStateDigest);

        public static void HostStep(Map map, int played)
        {
            switch (stage)
            {
                case Stage.Spawn: StepSpawn(map, played); return;
                case Stage.OrderCarry: StepOrderCarry(map, played); return;
                case Stage.HostActionsDone: return;
            }
        }

        static void StepSpawn(Map map, int played)
        {
            if (played < SpawnTick) return;
            stage = Stage.OrderCarry;
            LabHarness.LogEvent("SHUTTLE send spawn");
            SyncedSpawn(map);
        }

        static void StepOrderCarry(Map map, int played)
        {
            if (played < OrderTick || !LabScenarioIds.OfCurrentGame.ShuttleId.HasValue) return;
            stage = Stage.HostActionsDone;
            OrderCarryToShuttle(map);
        }

        static void Fail(string reason) => LabScenarios.Fail(LabScenarios.Shuttle, reason);

        static Thing FindShuttle(Map map)
        {
            int? shuttleId = LabScenarioIds.OfCurrentGame.ShuttleId;
            return map.listerThings.AllThings.FirstOrDefault(x => x.thingIDNumber == shuttleId);
        }

        static Pawn FindAnimal(Map map)
        {
            int? animalId = LabScenarioIds.OfCurrentGame.ShuttleAnimalId;
            return map.mapPawns.AllPawnsSpawned.FirstOrDefault(p => p.thingIDNumber == animalId);
        }

        static void OrderCarryToShuttle(Map map)
        {
            var shuttle = FindShuttle(map);
            var animal = FindAnimal(map);
            var hauler = map.mapPawns.FreeColonistsSpawned.Where(p => !p.Downed && !p.Drafted && !p.WorkTypeIsDisabled(WorkTypeDefOf.Hauling))
                .OrderBy(p => p.Position.DistanceToSquared(animal?.Position ?? p.Position)).FirstOrDefault();
            if (shuttle == null || animal == null || hauler == null) { Fail($"setup shuttle={shuttle != null} animal={animal != null} hauler={hauler != null}"); return; }
            var options = FloatMenuMakerMap.GetOptions(new List<Pawn> { hauler }, animal.DrawPos, out _);
            string wanted = "CarryToShuttle".Translate(animal).Resolve().StripTags();
            var option = options.FirstOrDefault(o => o.Label != null && o.Label.StripTags().Contains(wanted));
            LabHarness.LogEvent($"SHUTTLE menu for {hauler.LabelShort} on {animal.LabelShort}: {string.Join(" / ", options.Select(o => o.Label + (o.Disabled ? "(off)" : "")))}");
            if (option == null || option.Disabled) { Fail("option not found: " + wanted); return; }
            option.Chosen(true, null);
            LabHarness.LogEvent($"SHUTTLE ordered {hauler.LabelShort}#{hauler.thingIDNumber} to carry {animal.LabelShort}#{animal.thingIDNumber} (commands sent={LabHarness.SentCommands})");
        }

        static string BuildStateDigest()
        {
            var map = LabHarness.HomeMap;
            if (map == null) return null;
            var shuttle = FindShuttle(map);
            // Before the spawn, no peer writes a line. docs/lab-reference.md (Rules for scenario code) says why.
            if (shuttle == null) return null;
            int? animalId = LabScenarioIds.OfCurrentGame.ShuttleAnimalId;
            var comp = shuttle.TryGetComp<CompTransporter>();
            bool inside = comp != null && comp.innerContainer.Any(x => x.thingIDNumber == animalId);
            var animal = FindAnimal(map);
            var carrier = map.mapPawns.FreeColonistsSpawned.FirstOrDefault(p => p.carryTracker?.CarriedThing?.thingIDNumber == animalId);
            var haulers = map.mapPawns.FreeColonistsSpawned.Where(p => p.CurJobDef == JobDefOf.HaulToTransporter).Select(p => p.thingIDNumber).OrderBy(id => id);
            return $"loading={comp?.LoadingInProgressOrReadyToLaunch} inside={inside} animalSpawned={animal != null} carriedBy={carrier?.thingIDNumber} haulers={string.Join(",", haulers)} contents={comp?.innerContainer.Count}";
        }
    }
}
