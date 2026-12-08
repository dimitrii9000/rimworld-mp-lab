// Example scenario "roads". It tests sync fixes for Roads of the Rim (Mlie.RoadsOfTheRim) that live in the sync-fix mod
// of a pack, not in this harness (SyncFixModHooks, RoadsOfTheRimFixes). Everything goes through reflection
// (RoadsOfTheRimMembers). Without Roads of the Rim or without that fix, the scenario logs "ROADS skipped: <reason>".
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using static MpLab.RoadsOfTheRimMembers;

namespace MpLab
{
    public static class LabScenarioRoads
    {
        enum Stage { MakeCaravan, AddSite, PickRoad, PlanLegs, ClickLegs, Finalise, AwaitWork, StopWork, WorkAgain, ConfirmWorkAgain, HostActionsDone }

        const int FirstStepTick = 600, StuckPathTicks = 600, ShortWaitTicks = 120, StageTimeoutTicks = 2000, LongStageTimeoutTicks = 3000, WaitLogTicks = 2500;
        const int LegBuiltIntervalTicks = 30, StateIntervalTicks = 500;
        const int CaravanMeals = 15, MaxCaravanWood = 480, MaxCaravanColonists = 3;
        // The caravan must stay movable, so the wood takes at most this part of the free mass.
        const float WoodMassShare = 0.85f;
        static Stage stage;
        static int stageTick;
        static readonly LabTickInterval waitLines = new LabTickInterval(WaitLogTicks);
        // A stage that waits longer than LongStageTimeoutTicks logs one warning per LongStageTimeoutTicks.
        static readonly LabTickInterval longStageWarnings = new LabTickInterval(LongStageTimeoutTicks);
        static List<int> legTiles;
        static int clickIndex;
        // The game, the site id and the site tile that the ROADSBUILT line builder saw last. The builder clears them in
        // a new game, because the old game of a rejoined client can tick between Rejoiner.DoRejoin and the load.
        static Game lastSiteGame;
        static int? lastSiteTile, lastSiteId;

        // The click order is L1, L2, L3, L2 (this cuts the plan back to L2), L2, L3. expectLegs holds the legs after each click.
        static readonly int[] clickPlan = { 0, 1, 2, 1, 1, 2 };
        static readonly int[] expectLegs = { 1, 2, 3, 1, 2, 3 };

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void RegisterSync()
        {
            Multiplayer.API.MP.RegisterSyncMethod(typeof(LabScenarioRoads), nameof(SyncedMakeCaravan));
            Multiplayer.API.MP.RegisterSyncMethod(typeof(LabScenarioRoads), nameof(SyncedStopCaravan));
        }

        static void Fail(string reason) => LabScenarios.Fail(LabScenarios.Roads, reason);

        public static void SkipWhenUnavailable()
        {
            string unavailableReason = Resolve();
            if (unavailableReason != null) LabScenarios.Skip(LabScenarios.Roads, unavailableReason);
        }

        // ---------------------------------------------------------------- synced setup (every peer)

        // A synced command must not throw, so this method logs its own failures. The host step then fails on the missing caravan.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void SyncedMakeCaravan()
        {
            try
            {
                var map = LabHarness.HomeMap;
                if (map == null) { LabHarness.LogEvent("ROADS caravan not created: no home map"); return; }
                var builders = map.mapPawns.FreeColonistsSpawned
                    .Where(p => !p.Downed && !p.Drafted && p.health.State == PawnHealthState.Mobile && !p.WorkTypeIsDisabled(WorkTypeDefOf.Construction) && !p.InMentalState)
                    .OrderBy(p => p.thingIDNumber).ToList();
                int take = Math.Min(MaxCaravanColonists, Math.Max(1, map.mapPawns.FreeColonistsSpawnedCount - 1));
                var pawns = builders.Take(take).ToList();
                if (pawns.Count == 0) { LabHarness.LogEvent("ROADS caravan not created: no colonist can do construction"); return; }
                var kind = DefDatabase<PawnKindDef>.GetNamed("Muffalo", false) ?? DefDatabase<PawnKindDef>.AllDefsListForReading.Where(k => k.RaceProps.packAnimal).OrderBy(k => k.defName).FirstOrDefault();
                if (kind != null) pawns.Add(LabSpawn.SpawnPlayerAnimal(kind, pawns[0].Position, map, 8));
                foreach (var pawn in pawns) pawn.jobs?.StopAll();
                // The caravan forms on the home tile with no destination, so the game starts no path.
                // The site is built on that tile, with legs to its neighbors.
                Caravan caravan = CaravanExitMapUtility.ExitMapAndCreateCaravan(pawns, Faction.OfPlayer, map.Tile, map.Tile, PlanetTile.Invalid, false);
                if (caravan == null) { LabHarness.LogEvent("ROADS caravan not created by the game"); return; }
                if (caravan.pather.Moving) caravan.pather.StopDead();
                float mealMass = ThingDefOf.MealSurvivalPack.GetStatValueAbstract(StatDefOf.Mass);
                float woodMass = Math.Max(0.01f, ThingDefOf.WoodLog.GetStatValueAbstract(StatDefOf.Mass));
                float capacity = caravan.MassCapacity, used = caravan.MassUsage;
                float free = capacity - used - CaravanMeals * mealMass;
                int wood = Math.Max(0, Math.Min(MaxCaravanWood, (int)(free * WoodMassShare / woodMass)));
                GiveToCaravan(caravan, ThingDefOf.MealSurvivalPack, CaravanMeals);
                GiveToCaravan(caravan, ThingDefOf.WoodLog, wood);
                LabScenarioIds.OfCurrentGame.RoadsCaravanId = caravan.ID;
                LabHarness.LogEvent($"ROADS caravan #{caravan.ID} on tile {caravan.Tile.tileId} (home {map.Tile.tileId}): {string.Join(", ", caravan.PawnsListForReading.Select(p => p.LabelShort + "#" + p.thingIDNumber))} wood={CountCaravanItems(caravan, ThingDefOf.WoodLog)} meals={CaravanMeals} mass {used:F1}+goods/{capacity:F1} moving={caravan.pather.Moving}");
            }
            catch (Exception e) { LabHarness.LogEvent("ROADS caravan creation failed " + e); }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void SyncedStopCaravan(int id)
        {
            var caravan = Find.WorldObjects.Caravans.FirstOrDefault(x => x.ID == id);
            if (caravan == null) return;
            caravan.pather.StopDead();
            LabHarness.LogEvent($"ROADS caravan #{id} stopped on tile {caravan.Tile.tileId} (immobilizedByMass={caravan.ImmobilizedByMass})");
        }

        static void GiveToCaravan(Caravan caravan, ThingDef def, int count)
        {
            foreach (var stack in LabSpawn.MakeStacks(def, count)) CaravanInventoryUtility.GiveThing(caravan, stack);
        }

        static int CountCaravanItems(Caravan caravan, ThingDef def) => CaravanInventoryUtility.AllInventoryItems(caravan).Where(x => x.def == def).Sum(x => x.stackCount);

        static Caravan TheCaravan
        {
            get
            {
                int? caravanId = LabScenarioIds.OfCurrentGame.RoadsCaravanId;
                return Find.WorldObjects.Caravans.FirstOrDefault(c => c.ID == caravanId);
            }
        }

        // ---------------------------------------------------------------- host steps (interface context)

        static bool IsRoadBuildableTile(int tile)
        {
            var grid = Find.WorldGrid;
            if (tile < 0 || tile >= grid.TilesCount) return false;
            if (!(grid[tile] is SurfaceTile surface)) return false;
            if (surface.hilliness == Hilliness.Impassable || surface.PrimaryBiome == null || !surface.PrimaryBiome.allowRoads || surface.PrimaryBiome.impassable) return false;
            return !Find.WorldObjects.AnyWorldObjectAt(tile);
        }

        static bool HasRoadBetween(int first, int second)
        {
            var grid = Find.WorldGrid;
            var firstRoads = (grid[first] as SurfaceTile)?.potentialRoads;
            var secondRoads = (grid[second] as SurfaceTile)?.potentialRoads;
            return (firstRoads != null && firstRoads.Any(link => link.neighbor.tileId == second)) || (secondRoads != null && secondRoads.Any(link => link.neighbor.tileId == first));
        }

        static List<int> ListNeighbourTiles(int tile)
        {
            var list = new List<PlanetTile>();
            Find.WorldGrid.GetTileNeighbors(tile, list);
            return list.Select(x => x.tileId).OrderBy(x => x).ToList();
        }

        // Returns the first neighbor tile of the tile that matches, or null.
        static int? FindNeighbourTile(int tile, Func<int, bool> match) => ListNeighbourTiles(tile).Where(match).Cast<int?>().FirstOrDefault();

        static void AdvanceStage(int played, string message)
        {
            stage++; stageTick = played;
            LabHarness.LogEvent($"ROADS stage->{stage} {message} (commands sent={LabHarness.SentCommands})");
        }

        static void EndHostActions(string warning)
        {
            LabHarness.LogEvent("ROADS WARN " + warning);
            stage = Stage.HostActionsDone;
        }

        static Command FindGizmo(Caravan caravan, string key)
        {
            string label = key.Translate();
            return caravan.GetGizmos().OfType<Command>().FirstOrDefault(gizmo => gizmo.defaultLabel == label);
        }

        static bool IsCaravanReadyToWork(Caravan caravan, int played)
        {
            if (!caravan.pather.MovingNow && !caravan.NightResting && !caravan.AllOwnersDowned && !caravan.AllOwnersHaveMentalBreak) return true;
            if (waitLines.TryStartNext(played))
                LabHarness.LogEvent($"ROADS waiting: caravan moving={caravan.pather.MovingNow} resting={caravan.NightResting} tile={caravan.Tile}");
            return false;
        }

        public static void HostStep(Map map, int played)
        {
            int since = played - stageTick;
            bool isWaiting = stage != Stage.MakeCaravan && stage != Stage.HostActionsDone && since >= LongStageTimeoutTicks;
            if (isWaiting && longStageWarnings.TryStartNext(played))
                LabHarness.LogEvent($"ROADS WARN stage {stage} waiting {since} ticks: {BuildStateDigest()}");
            switch (stage)
            {
                case Stage.MakeCaravan: StepMakeCaravan(map, played); return;
                case Stage.AddSite: StepAddSite(played, since); return;
                case Stage.PickRoad: StepPickRoad(played, since); return;
                case Stage.PlanLegs: StepPlanLegs(played, since); return;
                case Stage.ClickLegs: StepClickLegs(played, since); return;
                case Stage.Finalise: StepFinalise(played, since); return;
                case Stage.AwaitWork: StepAwaitWork(played, since); return;
                case Stage.StopWork: StepStopWork(played, since); return;
                case Stage.WorkAgain: StepWorkAgain(played, since); return;
                case Stage.ConfirmWorkAgain: StepConfirmWorkAgain(played, since); return;
                case Stage.HostActionsDone: return;
            }
        }

        static void StepMakeCaravan(Map map, int played)
        {
            if (played < FirstStepTick) return;
            // The caravan stays on the home tile. The legs need a chain of road-capable neighbors from there.
            int? hint = FindNeighbourTile(map.Tile.tileId, tile => IsRoadBuildableTile(tile) && ListNeighbourTiles(tile).Count(IsRoadBuildableTile) >= 2);
            if (!hint.HasValue) { Fail("no road-capable neighbor chain from home tile " + map.Tile); return; }
            SyncedMakeCaravan();
            AdvanceStage(played, $"SyncedMakeCaravan sent (caravan stays on home tile {map.Tile.tileId}, first leg candidate {hint.Value})");
        }

        static void StepAddSite(int played, int since)
        {
            var caravan = TheCaravan;
            if (caravan == null) { if (since > LongStageTimeoutTicks) Fail("caravan never appeared"); return; }
            if (since < ShortWaitTicks) return;
            if (caravan.pather.Moving && !caravan.pather.MovingNow && since > StuckPathTicks)
            {
                // The caravan has a path that it cannot walk, for example because of its mass. Stop it, and build where it stands.
                LabHarness.LogEvent($"ROADS WARN caravan has a path but does not move (immobilizedByMass={caravan.ImmobilizedByMass}). Building on tile {caravan.Tile.tileId}.");
                SyncedStopCaravan(caravan.ID);
                stageTick = played;
                return;
            }
            if (!IsCaravanReadyToWork(caravan, played)) return;
            var gizmo = FindGizmo(caravan, "RoadsOfTheRimAddConstructionSite") as Command_Action;
            if (gizmo == null) { Fail("no 'Add construction site' gizmo: " + string.Join(" / ", caravan.GetGizmos().OfType<Command>().Select(x => x.defaultLabel))); return; }
            if (gizmo.Disabled)
            {
                if (waitLines.TryStartNext(played)) LabHarness.LogEvent("ROADS add-site gizmo disabled: " + gizmo.disabledReason);
                return;
            }
            gizmo.action();
            AdvanceStage(played, $"clicked 'Add construction site' on caravan #{caravan.ID} at tile {caravan.Tile}");
        }

        // No step starts the world targeter, because the game stops it every frame while the host shows the map.
        // The StopTargeting prefix of Roads of the Rim would then delete the site, which has no legs yet.
        // StepClickLegs calls ActionOnTile instead, the method that the targeter calls.
        static void StepPickRoad(int played, int since)
        {
            var site = TheSite;
            if (site == null) { if (since > StageTimeoutTicks) Fail("site never created"); return; }
            if (since < ShortWaitTicks) return;
            var menu = Find.WindowStack.Windows.FirstOrDefault(window => constructionMenuType.IsInstanceOfType(window));
            if (menu == null)
            {
                LabHarness.LogEvent("ROADS WARN the road type window is not open on the host. Setting the road through SyncedSetRoadDef.");
                LabReflection.InvokeStatic(syncedSetRoadDefMethod, site, roadDef);
                AdvanceStage(played, $"road set directly: {roadDef.defName} on site #{site.ID}");
                return;
            }
            // SetRoadDefFromMenu of the sync-fix mod does the click on a road type in this menu. It sends the choice through SyncedSetRoadDef.
            LabReflection.InvokeStatic(setRoadDefFromMenuMethod, site, roadDef);
            // Roads of the Rim deletes a site without a road when this menu closes. The sync-fix mod must keep the site that the host picked.
            Find.WindowStack.TryRemove(menu, false);
            AdvanceStage(played, $"road picked in window: {roadDef.defName} on site #{site.ID}, window closed");
        }

        static void StepPlanLegs(int played, int since)
        {
            var site = TheSite;
            if (site == null) { Fail("site vanished after the road type window closed"); return; }
            if (roadDefField.GetValue(site) == null) { if (since > StageTimeoutTicks) Fail("roadDef never arrived"); return; }
            // A chain of 3 road-capable tiles without a road, chosen by tile id.
            legTiles = new List<int>();
            int previous = site.Tile.tileId;
            var used = new HashSet<int> { previous };
            for (int i = 0; i < clickPlan.Max() + 1; i++)
            {
                int? next = FindNeighbourTile(previous, tile => !used.Contains(tile) && IsRoadBuildableTile(tile) && !HasRoadBetween(previous, tile));
                if (!next.HasValue) break;
                legTiles.Add(next.Value); used.Add(next.Value); previous = next.Value;
            }
            if (legTiles.Count < clickPlan.Max() + 1) { Fail("found only " + legTiles.Count + " leg tiles from " + site.Tile); return; }
            clickIndex = 0;
            AdvanceStage(played, $"roadDef arrived, legs planned {site.Tile.tileId} -> {string.Join(" -> ", legTiles)}");
        }

        static void StepClickLegs(int played, int since)
        {
            if (since < ShortWaitTicks) return;
            var site = TheSite;
            if (site == null) { Fail("site vanished while planning"); return; }
            if (clickIndex > 0 && CountLegs() != expectLegs[clickIndex - 1])
            {
                // The previous click is not executed yet.
                if (since < StageTimeoutTicks) return;
                LabHarness.LogEvent($"ROADS WARN legs={CountLegs()} after click {clickIndex}, expected {expectLegs[clickIndex - 1]}");
            }
            if (clickIndex >= clickPlan.Length) { AdvanceStage(played, $"planning clicks done, legs={CountLegs()}"); return; }
            int tile = legTiles[clickPlan[clickIndex]];
            bool modEndsTargeting = (bool)LabReflection.InvokeStatic(actionOnTileMethod, site, tile);
            clickIndex++;
            stageTick = played;
            LabHarness.LogEvent($"ROADS click {clickIndex}/{clickPlan.Length} tile {tile} -> keepTargeting={!modEndsTargeting} (commands sent={LabHarness.SentCommands})");
        }

        static void StepFinalise(int played, int since)
        {
            var caravan = TheCaravan;
            // Finalize only when the caravan can start to work now.
            if (since < ShortWaitTicks || caravan == null || !IsCaravanReadyToWork(caravan, played)) return;
            var site = TheSite;
            if (site == null) { Fail("site vanished before finalise"); return; }
            // Set the local planning state that the road button leaves, then end the targeting like a right click.
            // The mod prefix calls FinaliseConstructionSite, and the sync-fix prefix turns it into SyncedFinalise(site, caravan).
            object state = buildingStateProperty.GetValue(null, null);
            currentlyTargetingProperty.SetValue(state, site, null);
            stateCaravanProperty.SetValue(state, caravan, null);
            Find.WorldTargeter.StopTargeting();
            AdvanceStage(played, $"StopTargeting with {CountLegs()} legs; local CurrentlyTargeting now={(currentlyTargetingProperty.GetValue(state, null) == null ? "null" : "set")}");
        }

        static void StepAwaitWork(int played, int since)
        {
            var caravan = TheCaravan;
            if (caravan == null) { Fail("caravan gone"); return; }
            if (!IsCaravanWorking(caravan)) { if (since > LongStageTimeoutTicks) Fail("caravan did not start working after finalise"); return; }
            AdvanceStage(played, "caravan is working");
        }

        static void StepStopWork(int played, int since)
        {
            var caravan = TheCaravan;
            if (caravan == null || since < StageTimeoutTicks || !IsCaravanReadyToWork(caravan, played) || !IsCaravanWorking(caravan)) return;
            var gizmo = FindGizmo(caravan, "RoadsOfTheRimStopWorkingOnSite") as Command_Action;
            if (gizmo == null) { EndHostActions("no 'Stop working' gizmo"); return; }
            gizmo.action();
            AdvanceStage(played, "clicked 'Stop working'");
        }

        static void StepWorkAgain(int played, int since)
        {
            var caravan = TheCaravan;
            if (caravan == null || since < 2 * ShortWaitTicks || !IsCaravanReadyToWork(caravan, played)) return;
            if (IsCaravanWorking(caravan)) { if (since > StageTimeoutTicks) EndHostActions("still working after 'Stop working'"); return; }
            var gizmo = FindGizmo(caravan, "RoadsOfTheRimWorkOnSite") as Command_Action;
            if (gizmo == null || gizmo.Disabled) { if (since > LongStageTimeoutTicks) EndHostActions("'Work on site' gizmo missing or disabled: " + gizmo?.disabledReason); return; }
            gizmo.action();
            AdvanceStage(played, "clicked 'Work on site'");
        }

        static void StepConfirmWorkAgain(int played, int since)
        {
            if (IsCaravanWorking(TheCaravan)) { AdvanceStage(played, "working again; host actions done"); return; }
            if (since > LongStageTimeoutTicks) EndHostActions("not working again after 'Work on site'");
        }

        // ---------------------------------------------------------------- every peer, in the world tick

        public static void ApplyTickPatches(Harmony harmony)
        {
            if (Resolve() != null) return;
            LabWorldTickLines.Add(harmony, "ROADSBUILT", LegBuiltIntervalTicks, DescribeLegBuiltSinceLastCheck);
            LabWorldTickLines.Add(harmony, "ROADSSTATE", StateIntervalTicks, BuildStateDigest);
        }

        // The site moves to the next leg when the caravan finishes one. Returns the text of that move, else null.
        static string DescribeLegBuiltSinceLastCheck()
        {
            if (lastSiteGame != Current.Game) { lastSiteGame = Current.Game; lastSiteId = null; lastSiteTile = null; }
            var site = TheSite;
            int? siteTile = site?.Tile.tileId;
            bool isLegBuilt = lastSiteId.HasValue && lastSiteTile.HasValue && (site == null || site.ID == lastSiteId) && siteTile != lastSiteTile;
            string text = isLegBuilt ? $"site {lastSiteTile} -> {(site == null ? "finished" : siteTile.ToString())} legs={CountLegs()} builtLinks={CountBuiltRoadLinks()}" : null;
            if (site != null) lastSiteId = site.ID;
            lastSiteTile = siteTile;
            return text;
        }

        static string BuildStateDigest()
        {
            string siteText = BuildSiteDigest();
            var caravan = TheCaravan;
            string caravanText = caravan == null ? "caravan=none"
                : $"caravan#{caravan.ID} tile={caravan.Tile.tileId} moving={caravan.pather.MovingNow} path={caravan.pather.Moving} immobile={caravan.ImmobilizedByMass} mass={caravan.MassUsage:F0}/{caravan.MassCapacity:F0} resting={caravan.NightResting} working={IsCaravanWorking(caravan)} pawns={caravan.PawnsListForReading.Count} wood={CountCaravanItems(caravan, ThingDefOf.WoodLog)} meals={CountCaravanItems(caravan, ThingDefOf.MealSurvivalPack)}";
            return $"{siteText} legs={CountLegs()} {caravanText} builtLinks={CountBuiltRoadLinks()}";
        }
    }
}
