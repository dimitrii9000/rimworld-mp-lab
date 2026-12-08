// Scenario "caravan": the host forms a caravan, trades at a near settlement and returns home, like a player.
// So the run tests the caravan forming session and the trade session of Multiplayer.
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.API;
using Multiplayer.Client;
using Multiplayer.Client.Persistent;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MpLab
{
    public static class LabScenarioCaravan
    {
        enum Stage { StartForming, SelectContents, Send, OrderTrade, SetTradeCounts, ExecuteTrade, OrderReturnHome, AwaitReturn, GoalReached }

        const int StartTick = 3000, StateIntervalTicks = 2500;
        // The new colony starts near a non-hostile settlement, so that the round trip ends quickly.
        const float PlanetCoverageNearSettlement = 0.5f, MinTilesToSettlement = 4f, MaxTilesToSettlement = 7f;
        const int StartTileCandidates = 400;
        const float SessionWaitSeconds = 30f, CountSyncSeconds = 4f, SeatConfirmSeconds = 20f;
        const int LeaveMapTicks = 60000, TravelTicks = 600000, TradeCloseTicks = 300;
        const int SilverToTake = 300, MedicineToTake = 5, MinMeals = 15;
        // A vehicle caravan travels slowly, so it takes 10 meals per pawn.
        const int MealsPerPawn = 10;
        /// <summary>The values of -labvehmode. Ui presses the seat dialog of Vehicle Framework (Auto-assign, Confirm).
        /// Auto skips it, to test the seat assignment at send.</summary>
        public enum SeatMode { Ui, Auto }

        static Stage stage;
        static int stageTick;
        static float stageReal;
        // The vehicle that the forming session selects. Null without Vehicle Framework or without a vehicle.
        static int? vehicleId;
        static bool vehicleSelectionLogged;
        // Only the host steps set and read this id. No synced code and no state line reads it, so it can stay a static field.
        static int? caravanId;
        static PlanetTile destinationTile;

        /// <summary>Returns true when the caravan is back home.</summary>
        public static bool IsGoalReached => stage == Stage.GoalReached;

        // Returns true for a settlement of a non-hostile faction that trades now.
        static bool IsFriendlyTradeSettlement(Settlement settlement) =>
            settlement.Faction != null && !settlement.Faction.IsPlayer && !settlement.Faction.def.permanentEnemy
            && !settlement.Faction.HostileTo(Faction.OfPlayer) && settlement.CanTradeNow;

        /// <summary>Asks for a world with more settlements and a start tile near a non-hostile settlement.</summary>
        public static void SetUpNewGame(LabNewGame.WorldOptions world)
        {
            world.PlanetCoverage = PlanetCoverageNearSettlement;
            world.Population = OverallPopulation.High;
            world.ChooseStartTile = ChooseStartTileNearSettlement;
        }

        static void ChooseStartTileNearSettlement()
        {
            var settlements = Find.WorldObjects.Settlements.Where(IsFriendlyTradeSettlement).OrderBy(s => s.ID);
            foreach (var settlement in settlements)
            {
                PlanetTile found = FindStartTileNear(settlement.Tile);
                if (!found.Valid) continue;
                Find.GameInitData.startingTile = found;
                LabHarness.LogEvent($"NEWGAME start tile near {settlement.LabelCap}");
                return;
            }
        }

        static PlanetTile FindStartTileNear(PlanetTile target)
        {
            for (int i = 0; i < StartTileCandidates; i++)
            {
                PlanetTile candidate = TileFinder.RandomSettlementTileFor(Faction.OfPlayer);
                if (!candidate.Valid) continue;
                float distance = Find.WorldGrid.ApproxDistanceInTiles(candidate, target);
                if (distance >= MinTilesToSettlement && distance <= MaxTilesToSettlement && TileFinder.IsValidTileForNewSettlement(candidate)) return candidate;
            }
            return PlanetTile.Invalid;
        }

        static float RealSecondsInStage => UnityEngine.Time.realtimeSinceStartup - stageReal;

        static void AdvanceStage(int played, string message)
        {
            stage++;
            stageTick = played;
            stageReal = UnityEngine.Time.realtimeSinceStartup;
            LabHarness.LogEvent($"CARAVAN stage->{stage} {message}");
        }

        static void Fail(string reason) => LabScenarios.Fail(LabScenarios.Caravan, reason);

        public static void ApplyTickPatches(Harmony harmony) => LabWorldTickLines.Add(harmony, "CARSTATE", StateIntervalTicks, BuildStateDigest);

        static IEnumerable<Caravan> PlayerCaravans => Find.WorldObjects.Caravans.Where(c => c.Faction == Faction.OfPlayer);

        static Caravan FindOurCaravan() => PlayerCaravans.FirstOrDefault(x => x.ID == caravanId);

        static MpTradeSession FindTradeSession() => Multiplayer.Client.Multiplayer.WorldComp.sessionManager.GetFirstOfType<MpTradeSession>();

        static CaravanFormingSession FindFormingSession(Map map) => map.MpComp().sessionManager.GetFirstOfType<CaravanFormingSession>();

        static bool IsMeal(ThingDef def) =>
            def.IsNutritionGivingIngestible && def.ingestible.HumanEdible
            && def.ingestible.preferability >= FoodPreferability.MealAwful && def.ingestible.preferability <= FoodPreferability.MealLavish;

        // The same path as the transfer dialogs: the watched SyncTradeableCount field.
        static void SetCount(ISessionWithTransferables session, Transferable transferable, int count)
        {
            SyncFieldUtil.FieldWatchPrefix();
            SyncFields.SyncTradeableCount.Watch(new MpTransferableReference(session, transferable));
            transferable.AdjustTo(transferable.ClampAmount(count));
            SyncFieldUtil.FieldWatchPostfix();
        }

        public static void HostStep(Map map, int played)
        {
            int ticksInStage = played - stageTick;
            switch (stage)
            {
                case Stage.StartForming: StartForming(map, played); return;
                case Stage.SelectContents: SelectCaravanContents(map, played); return;
                case Stage.Send: SendCaravan(map, played); return;
                case Stage.OrderTrade: OrderTrade(played, ticksInStage); return;
                case Stage.SetTradeCounts: SetTradeCounts(played, ticksInStage); return;
                case Stage.ExecuteTrade: ExecuteTrade(played); return;
                case Stage.OrderReturnHome: OrderReturnHome(map, played, ticksInStage); return;
                case Stage.AwaitReturn: AwaitReturn(played, ticksInStage); return;
                case Stage.GoalReached: return;
            }
        }

        static void StartForming(Map map, int played)
        {
            if (played < StartTick) return;
            DialogFormCaravanCtorPatch.StartFormingCaravan(Faction.OfPlayer, map);
            AdvanceStage(played, "StartFormingCaravan sent");
        }

        static void SelectCaravanContents(Map map, int played)
        {
            var session = FindFormingSession(map);
            if (session == null) { if (RealSecondsInStage > SessionWaitSeconds) Fail("no forming session"); return; }
            LabHarness.LogEvent($"CARAVAN forming session transferables={session.transferables?.Count ?? -1}");
            if (session.transferables == null || session.transferables.Count == 0) { Fail("empty forming session (menu would be empty)"); return; }
            var pawns = session.transferables.Where(tr => tr.AnyThing is Pawn p && p.IsColonist && !p.Downed).OrderBy(tr => tr.AnyThing.thingIDNumber).Take(2).ToList();
            foreach (var tr in pawns) SetCount(session, tr, 1);
            if (LabVehicles.Active) SelectVehicle(map, session);
            foreach (var tr in session.transferables.Where(tr => !(tr.AnyThing is Pawn)))
            {
                var def = tr.ThingDef;
                if (def == ThingDefOf.Silver) SetCount(session, tr, SilverToTake);
                else if (IsMeal(def)) SetCount(session, tr, Math.Max(MinMeals, MealsPerPawn * pawns.Count));
                else if (def.IsMedicine) SetCount(session, tr, MedicineToTake);
            }
            AdvanceStage(played, $"counts set pawns={string.Join(",", pawns.Select(p => p.AnyThing.LabelShort))}");
        }

        // Like a player: tick the vehicle card, press Auto-assign, press Confirm. This runs the real seat dialog code of
        // Vehicle Framework. The sync-fix mod syncs Confirm (SyncFixModHooks).
        static void SelectVehicle(Map map, CaravanFormingSession session)
        {
            var vehicle = PickVehicle(session);
            if (vehicle == null) { LabHarness.LogEvent("CARAVAN no vehicle transferable in session"); return; }
            vehicleId = vehicle.AnyThing.thingIDNumber;
            var seatMode = LabRunOptions.VehicleSeatMode;
            var seatDialog = SyncFixModHooks.FindMethod("VF.VfCaravanSync:UiAutoAssignAndConfirm");
            if (seatMode == SeatMode.Ui && seatDialog != null)
            {
                bool ok = false;
                try { ok = (bool)LabReflection.InvokeStatic(seatDialog, map, vehicle.AnyThing); }
                catch (Exception e) { LabHarness.LogEvent("CARAVAN UiAutoAssignAndConfirm threw " + e); }
                LabHarness.LogEvent($"CARAVAN including vehicle {vehicle.AnyThing.LabelShort} via seat dialog Auto-assign+Confirm ok={ok}");
                return;
            }
            SetCount(session, vehicle, 1);
            LabHarness.LogEvent($"CARAVAN including vehicle {vehicle.AnyThing.LabelShort} without seat assignment (mode={seatMode}, syncFixSeatDialog={seatDialog != null})");
        }

        static void SendCaravan(Map map, int played)
        {
            // The forming session pauses the map, so buffered count changes need real time to go out.
            if (RealSecondsInStage < CountSyncSeconds) return;
            var session = FindFormingSession(map);
            if (session == null) { Fail("session vanished"); return; }
            if (vehicleId.HasValue && !vehicleSelectionLogged)
            {
                var vehicle = session.transferables.FirstOrDefault(tr => tr.AnyThing != null && tr.AnyThing.thingIDNumber == vehicleId);
                if (vehicle != null && vehicle.CountToTransfer < 1 && LabRunOptions.VehicleSeatMode == SeatMode.Ui)
                {
                    if (RealSecondsInStage < SeatConfirmSeconds) return;
                    LabHarness.LogEvent("CARAVAN WARN vehicle not selected after the seat confirm. Setting its count only.");
                    SetCount(session, vehicle, 1);
                    return;
                }
                LabHarness.LogEvent($"CARAVAN vehicle selected={vehicle?.CountToTransfer} selectedPawns={string.Join(",", session.transferables.Where(tr => tr.AnyThing is Pawn && tr.CountToTransfer > 0).Select(tr => tr.AnyThing.LabelShort))}");
                vehicleSelectionLogged = true;
            }
            var home = map.Tile;
            var destination = Find.WorldObjects.Settlements.Where(IsFriendlyTradeSettlement)
                .OrderBy(settlement => Find.WorldGrid.ApproxDistanceInTiles(home, settlement.Tile)).ThenBy(settlement => settlement.ID).FirstOrDefault();
            if (destination == null) { Fail("no friendly settlement"); return; }
            destinationTile = destination.Tile;
            session.ChooseRoute(destination.Tile);
            session.TryFormAndSendCaravan();
            AdvanceStage(played, $"route to {destination.LabelCap} ({destination.Faction.Name}) dist={Find.WorldGrid.ApproxDistanceInTiles(home, destination.Tile):F1} + TryFormAndSendCaravan");
        }

        static void OrderTrade(int played, int ticksInStage)
        {
            var caravan = PlayerCaravans.OrderBy(x => x.ID).FirstOrDefault();
            if (caravan == null) { if (ticksInStage > LeaveMapTicks) Fail("caravan never left the map"); return; }
            caravanId = caravan.ID;
            var destination = Find.WorldObjects.SettlementAt(destinationTile);
            var options = destination.GetFloatMenuOptions(caravan).ToList();
            // The option label is the keyed text "TradeWith", so this works in every language.
            var tradeLabels = new[] { "TradeWith".Translate(destination.Label).Resolve().StripTags(), "TradeWith".Translate(destination.LabelCap).Resolve().StripTags() };
            var option = options.FirstOrDefault(o => o.action != null && !o.Disabled && o.Label != null && tradeLabels.Any(o.Label.StripTags().Contains));
            if (option == null) { Fail("no trade option: " + string.Join(" / ", options.Select(o => o.Label))); return; }
            option.action();
            AdvanceStage(played, $"caravan #{caravan.ID} pawns={caravan.PawnsListForReading.Count} ordered '{option.Label}'");
        }

        static void SetTradeCounts(int played, int ticksInStage)
        {
            var trade = FindTradeSession();
            var caravan = FindOurCaravan();
            if (caravan == null) { Fail("caravan lost on the way"); return; }
            if (trade == null) { if (ticksInStage > TravelTicks) Fail("never arrived/trade not opened"); return; }
            var tradeables = trade.deal.AllTradeables;
            LabHarness.LogEvent($"CARAVAN trade session open with {trade.trader.TraderName} tradeables={tradeables.Count}");
            var buy = tradeables.Where(x => x.CanAdjustBy(1).Accepted && x.ThingDef != ThingDefOf.Silver && x.CountHeldBy(Transactor.Trader) > 0)
                .OrderBy(x => x.ThingDef.BaseMarketValue).ThenBy(x => x.ThingDef.defName).FirstOrDefault();
            var sell = tradeables.Where(x => x.CountHeldBy(Transactor.Colony) > 1 && x.ThingDef != ThingDefOf.Silver && x.CanAdjustBy(-1).Accepted)
                .OrderBy(x => x.ThingDef.defName).FirstOrDefault();
            if (sell != null) SetCount(trade, sell, -1);
            if (buy != null) SetCount(trade, buy, 1);
            AdvanceStage(played, $"deal: sell 1 {sell?.ThingDef.defName} buy 1 {buy?.ThingDef.defName}");
        }

        static void ExecuteTrade(int played)
        {
            if (RealSecondsInStage < CountSyncSeconds) return;
            var trade = FindTradeSession();
            if (trade == null) { Fail("trade session vanished"); return; }
            trade.TryExecute();
            AdvanceStage(played, "TryExecute sent");
        }

        static void OrderReturnHome(Map map, int played, int ticksInStage)
        {
            if (RealSecondsInStage < CountSyncSeconds && ticksInStage < TradeCloseTicks) return;
            var caravan = FindOurCaravan();
            if (caravan == null) { Fail("caravan gone after trade"); return; }
            var leftover = FindTradeSession();
            if (leftover != null) LabHarness.LogEvent("CARAVAN note: trade session still open after TryExecute");
            var homeParent = Find.WorldObjects.MapParentAt(map.Tile);
            var option = homeParent.GetFloatMenuOptions(caravan).FirstOrDefault(o => o.action != null && !o.Disabled);
            if (option == null) { Fail("no option to return home: " + string.Join(" / ", homeParent.GetFloatMenuOptions(caravan).Select(o => o.Label))); return; }
            option.action();
            AdvanceStage(played, $"ordered home: '{option.Label}'");
        }

        static void AwaitReturn(int played, int ticksInStage)
        {
            if (FindOurCaravan() != null) { if (ticksInStage > TravelTicks) Fail("never returned"); return; }
            AdvanceStage(played, "caravan entered home map - round trip complete");
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static TransferableOneWay PickVehicle(CaravanFormingSession session) =>
            session.transferables.Where(tr => LabVehicles.IsVehicle(tr.AnyThing)).OrderBy(tr => tr.AnyThing.thingIDNumber).FirstOrDefault();

        static string BuildStateDigest()
        {
            var map = LabHarness.HomeMap;
            if (map == null) return null;
            var caravans = PlayerCaravans.OrderBy(c => c.ID).Select(c =>
                $"car#{c.ID} tile={c.Tile} moving={c.pather.Moving} dest={c.pather.Destination} pawns={c.PawnsListForReading.Count} silver={CaravanInventoryUtility.AllInventoryItems(c).Where(x => x.def == ThingDefOf.Silver).Sum(x => x.stackCount)} items={CaravanInventoryUtility.AllInventoryItems(c).Sum(x => x.stackCount)}");
            int forming = map.MpComp()?.sessionManager.AllSessions.Count(s => s is CaravanFormingSession) ?? -1;
            int trades = Multiplayer.Client.Multiplayer.WorldComp?.sessionManager.AllSessions.Count(s => s is MpTradeSession) ?? -1;
            int homeSilver = map.listerThings.ThingsOfDef(ThingDefOf.Silver).Sum(x => x.stackCount);
            return $"formingSessions={forming} tradeSessions={trades} homeColonists={map.mapPawns.FreeColonistsCount} homeSilver={homeSilver} | " + string.Join(" | ", caravans);
        }
    }
}
