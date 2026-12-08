// Scenarios "events" and "eventsincludingmodded". Every -labeventsevery played ticks the host picks the next incident or quest from
// a seeded deck (System.Random, no game state) and calls a synced method. Every peer runs that method at the same tick
// with Multiplayer's seeded Rand, so the incident is the same everywhere. "eventsincludingmodded" adds every modded incident.
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace MpLab
{
    public static class LabScenarioEvents
    {
        const float PointsCap = 3000f;           // a raid on a late-game colony is otherwise huge
        const int ConditionTicksCap = 15000;     // toxic fallout, cold snap and others end after a quarter day

        static readonly string[] Incidents =
        {
            // Core
            "RaidEnemy", "RaidFriendly", "Infestation", "ToxicFallout", "ColdSnap", "HeatWave", "Flashstorm", "SolarFlare", "Eclipse", "Aurora",
            "PsychicDrone", "PsychicSoothe", "TraderCaravanArrival", "OrbitalTraderArrival", "VisitorGroup", "TravelerGroup",
            "WandererJoin", "WildManWandersIn", "StrangerInBlackJoin", "RefugeePodCrash", "ResourcePodCrash", "ShipChunkDrop", "MeteoriteImpact",
            "ManhunterPack", "HerdMigration", "ThrumboPasses", "FarmAnimalsWanderIn", "SelfTame", "AmbrosiaSprout", "ShortCircuit", "CropBlight",
            "Alphabeavers", "AnimalInsanitySingle", "Disease_Flu", "Disease_GutWorms", "PsychicEmanatorShipPartCrash", "DefoliatorShipPartCrash",
            "GiveQuest_Random",
            // Royalty
            "MechCluster", "CaravanArrivalTributeCollector", "ProblemCauser", "AnimaTreeSpawn", "WandererJoinAbasia", "Disease_BloodRot",
            // Ideology
            "GauranlenPodSpawn", "WanderersSkylantern", "GiveQuest_Beggars", "GiveQuest_ReliquaryPilgrims", "GiveQuest_WorkSite", "Infestation_Jelly",
            // Biotech
            "NoxiousHaze", "WastepackInfestation", "PoluxTreeSpawn", "RefugeePodCrash_Baby", "GiveQuest_AncientComplex_Mechanitor",
            // Anomaly
            "CreepJoinerJoin", "SmallShamblerSwarm", "ShamblerSwarm", "FleshbeastAttack", "SightstealerArrival", "GorehulkAssault", "ChimeraAssault",
            "Revenant", "BloodRain", "HarbingerTreeSpawn", "VoidCuriosity", "FrenziedAnimals", "MetalhorrorImplantation", "GiveQuest_DistressCall",
            // Odyssey
            "BioluminescentSpores", "BoomshroomSprout", "GillRot", "OrbitalDebris", "Drought", "GiveQuest_MechanoidSignal",
        };

        static readonly string[] Quests =
        {
            "OpportunitySite_ItemStash", "OpportunitySite_PeaceTalks", "TradeRequest", "ThreatReward_Raid_Joiner",
            "ThreatReward_Raid_MiscReward", "ThreatReward_MechPods_MiscReward", "ThreatReward_Manhunters_ItemPod", "Hospitality_Refugee", "Beggars",
        };

        // Game end and victory paths never go into the deck.
        static readonly string[] RunEndingWords = { "endgame", "gameended", "victory", "ascent", "shipescape", "archonexus" };
        static bool IsRunEnding(string defName) { defName = defName.ToLowerInvariant(); return RunEndingWords.Any(defName.Contains); }

        enum EventKind { Incident, Quest }

        readonly struct DeckEntry
        {
            public readonly EventKind Kind;
            public readonly string DefName;
            public DeckEntry(EventKind kind, string defName) { Kind = kind; DefName = defName; }
            public override string ToString() => (Kind == EventKind.Quest ? "Q:" : "I:") + DefName;
        }

        const int DefaultIntervalTicks = 6000;
        static int intervalTicks = DefaultIntervalTicks;
        static bool withModded;
        static List<DeckEntry> deck;
        static int deckPos, sent;
        static System.Random random;
        static LabTickInterval oneEventPerInterval;

        public static void Configure()
        {
            intervalTicks = LabArgs.GetInt("labeventsevery", DefaultIntervalTicks, 1, int.MaxValue);
            oneEventPerInterval = new LabTickInterval(intervalTicks);
            withModded = LabScenarios.IsActive(LabScenarios.EventsIncludingModded);
            random = new System.Random(GenText.StableStringHash(LabRunOptions.Seed + "|events"));
            LabHarness.LogEvent($"EVENTS configured every={intervalTicks} modded={withModded}");
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void RegisterSync()
        {
            Multiplayer.API.MP.RegisterSyncMethod(typeof(LabScenarioEvents), nameof(SyncedFireIncident));
            Multiplayer.API.MP.RegisterSyncMethod(typeof(LabScenarioEvents), nameof(SyncedGiveQuest));
        }

        static void BuildDeck(Map map)
        {
            deck = new List<DeckEntry>();
            foreach (var name in Incidents)
            {
                var def = DefDatabase<IncidentDef>.GetNamed(name, false);
                if (def != null && def.Worker != null && def.TargetAllowed(map)) deck.Add(new DeckEntry(EventKind.Incident, name));
            }
            if (withModded)
                foreach (var def in DefDatabase<IncidentDef>.AllDefsListForReading.Where(LabKit.IsModded).OrderBy(d => d.defName))
                    if (def.workerClass != null && def.TargetAllowed(map)) deck.Add(new DeckEntry(EventKind.Incident, def.defName));
            foreach (var name in Quests)
                if (DefDatabase<QuestScriptDef>.GetNamed(name, false) != null) deck.Add(new DeckEntry(EventKind.Quest, name));
            deck.RemoveAll(entry => IsRunEnding(entry.DefName));
            Shuffle();
            LabHarness.LogEvent($"EVENTS deck size={deck.Count} every={intervalTicks}: {string.Join(" ", deck)}");
        }

        static void Shuffle()
        {
            for (int i = deck.Count - 1; i > 0; i--) { int j = random.Next(i + 1); var swap = deck[i]; deck[i] = deck[j]; deck[j] = swap; }
            deckPos = 0;
        }

        public static void HostStep(Map map, int played)
        {
            // The first event comes after one interval.
            if (played < intervalTicks || !oneEventPerInterval.TryStartNext(played)) return;
            if (deck == null) BuildDeck(map);
            if (deck.Count == 0) return;
            if (deckPos >= deck.Count) Shuffle();
            var entry = deck[deckPos++];
            sent++;
            LabHarness.LogEvent($"EVENTS send #{sent} {entry} tick={Find.TickManager.TicksGame} played={played} map={map.uniqueID}");
            if (entry.Kind == EventKind.Quest) SyncedGiveQuest(map, entry.DefName, PointsCap);
            else SyncedFireIncident(map, entry.DefName, PointsCap, ConditionTicksCap);
        }
        // ---- synced: every peer runs these in the command context of the map ----------------------------------------
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void SyncedFireIncident(Map map, string defName, float pointsCap, int conditionTicksCap)
        {
            bool ok = false;
            string info = "";
            try
            {
                var def = DefDatabase<IncidentDef>.GetNamed(defName, false);
                if (def == null || map == null) { info = def == null ? "missing def" : "no map"; return; }
                var parms = StorytellerUtility.DefaultParmsNow(def.category, map);
                parms.forced = true;
                if (parms.points > pointsCap) parms.points = pointsCap;
                var before = new HashSet<GameCondition>(map.gameConditionManager.ActiveConditions);
                before.UnionWith(Find.World.gameConditionManager.ActiveConditions);
                ok = def.Worker.TryExecute(parms);
                int shortened = 0;
                foreach (var condition in map.gameConditionManager.ActiveConditions.Concat(Find.World.gameConditionManager.ActiveConditions).ToList())
                    if (!before.Contains(condition) && !condition.Permanent && condition.TicksLeft > conditionTicksCap) { condition.TicksLeft = conditionTicksCap; shortened++; }
                info = $"points={parms.points:F0}" + (shortened > 0 ? $" conditionsShortened={shortened}" : "");
            }
            catch (Exception ex) { info = $"exception {ex.GetType().Name}: {ex.Message}"; }
            finally { LabHarness.LogEvent($"EVENTS fired {defName} ok={ok} tick={Find.TickManager.TicksGame} {info} {BuildStateDigest(map)}"); }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void SyncedGiveQuest(Map map, string questDefName, float pointsCap)
        {
            bool ok = false;
            string info = "";
            try
            {
                var def = DefDatabase<QuestScriptDef>.GetNamed(questDefName, false);
                if (def == null || map == null) { info = def == null ? "missing def" : "no map"; return; }
                float points = Mathf.Min(StorytellerUtility.DefaultThreatPointsNow(map), pointsCap);
                if (!def.CanRun(points, map)) { info = $"canRun=false points={points:F0}"; return; }
                var quest = QuestUtility.GenerateQuestAndMakeAvailable(def, points);
                ok = quest != null;
                if (quest != null && !quest.hidden && def.sendAvailableLetter) QuestUtility.SendLetterQuestAvailable(quest);
                info = $"points={points:F0} quest={quest?.id}";
            }
            catch (Exception ex) { info = $"exception {ex.GetType().Name}: {ex.Message}"; }
            finally { LabHarness.LogEvent($"EVENTS fired Q:{questDefName} ok={ok} tick={Find.TickManager.TicksGame} {info} {BuildStateDigest(map)}"); }
        }

        static string BuildStateDigest(Map map) =>
            map == null ? "" : $"pawns={map.mapPawns.AllPawnsSpawnedCount} things={map.listerThings.AllThings.Count} quests={Find.QuestManager.QuestsListForReading.Count}";
    }
}
