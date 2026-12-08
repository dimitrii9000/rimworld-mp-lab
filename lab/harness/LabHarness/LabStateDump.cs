// Every N ticks each peer writes the game state that Multiplayer's random-state check does not cover.
// A diff of two peers finds the first tick and the thing that differ, before any random number differs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MpLab
{
    public static class LabStateDump
    {
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        static int interval;
        // The last dumped tick of the current rejoin session. A rejoined client resimulates ticks, so a tick can come again.
        static int? lastDumped;
        static int lastSession;
        static FieldInfo[] mentalBreakerFields;

        public static void Init()
        {
            interval = LabArgs.GetInt("labstatedump", 0, 0, int.MaxValue);
            if (interval > 0) LabHarness.LogEvent($"STATEDUMP every {interval} ticks");
        }

        public static void Apply(Harmony harmony)
        {
            if (interval <= 0) return;
            // A direct type reference binds to the Multiplayer assembly in use. TypeByName can return a stale copy.
            var mapTick = AccessTools.Method(typeof(Multiplayer.Client.AsyncTimeComp), nameof(Multiplayer.Client.AsyncTimeComp.Tick));
            if (mapTick == null) { LabHarness.LogEvent("STATEDUMP no AsyncTimeComp.Tick"); return; }
            harmony.Patch(mapTick, postfix: new HarmonyMethod(typeof(LabStateDump), nameof(TickPost)));
            LabMoodTrace.Apply(harmony);
        }

        // Multiplayer restores the global tick counter after AsyncTimeComp.Tick, so the map tick comes from the instance.
        public static void TickPost(Multiplayer.Client.AsyncTimeComp __instance)
        {
            if (__instance == null) return;
            Tick(__instance.mapTicks);
        }

        // LabPerf times this method in PERF lines.
        internal static void Tick(int tick)
        {
            if (interval <= 0 || Current.Game == null) return;
            if (LabHarness.HasSessionChanged(ref lastSession)) lastDumped = null;
            if (tick % interval != 0 || tick == lastDumped) return;
            lastDumped = tick;
            try
            {
                string dir = Path.Combine(LabHarness.RunDir, "state_" + LabHarness.Role);
                Directory.CreateDirectory(dir);
                var snapshot = new StringBuilder();
                foreach (Map map in Find.Maps) AppendMapLines(snapshot, map);
                // One file per session: <tick>_s<session>.txt. lab/tools/state_snapshot.py reads this name.
                File.WriteAllText(Path.Combine(dir, tick.ToString("D7") + "_s" + LabHarness.Session + ".txt"), snapshot.ToString());
            }
            catch (Exception e) { LabHarness.LogEvent("STATEDUMP failed " + e.Message); }
        }

        // lab/tools/state_snapshot.py describes the line format.
        static void AppendMapLines(StringBuilder snapshot, Map map)
        {
            // M<map id> <def of the world object that holds the map>. The lines after it belong to this map.
            snapshot.Append('M').Append(map.uniqueID).Append(' ').Append(map.Parent?.def?.defName ?? "-").Append('\n');
            var things = new List<Thing>(map.listerThings.AllThings);
            things.Sort((first, second) => first.thingIDNumber.CompareTo(second.thingIDNumber));
            foreach (Thing thing in things)
            {
                if (thing == null || thing.Destroyed || !thing.Spawned) continue;
                AppendThingLine(snapshot, thing);
            }
            AppendPowerNetLines(snapshot, map);
            AppendAreaLines(snapshot, map);
            AppendColonistBuildingOrderLine(snapshot, map);
            if (LabVehicles.Active) LabVehicles.AppendVehicleRegionLines(snapshot, map);
        }

        // T<id> <def> p=<x,z> n=<stack> hp=<hit points> [f=<forbidden> st=<in storage>] [o=<door open>] [pawn fields]
        static void AppendThingLine(StringBuilder snapshot, Thing thing)
        {
            snapshot.Append('T').Append(thing.thingIDNumber).Append(' ').Append(thing.def.defName)
              .Append(" p=").Append(thing.Position.x).Append(',').Append(thing.Position.z)
              .Append(" n=").Append(thing.stackCount)
              .Append(" hp=").Append(thing.HitPoints);
            if (thing.def.category == ThingCategory.Item)
            {
                snapshot.Append(" f=").Append(thing.IsForbidden(Faction.OfPlayer) ? 1 : 0)
                  .Append(" st=").Append(thing.IsInAnyStorage() ? 1 : 0);
            }
            else if (thing.def.category == ThingCategory.Building)
            {
                var forbiddable = (thing as ThingWithComps)?.GetComp<CompForbiddable>();
                if (forbiddable != null) snapshot.Append(" f=").Append(forbiddable.Forbidden ? 1 : 0);
                if (thing is Building_Door door) snapshot.Append(" o=").Append(door.Open ? 1 : 0);
            }
            if (thing is Pawn pawn) AppendPawnFields(snapshot, pawn);
            snapshot.Append('\n');
        }

        static void AppendPawnFields(StringBuilder snapshot, Pawn pawn)
        {
            var job = pawn.CurJob;
            var area = pawn.playerSettings?.AreaRestrictionInPawnCurrentMap;
            if (area != null) snapshot.Append(" ar=").Append(area.ID);
            snapshot.Append(" job=").Append(job?.def?.defName ?? "-")
              .Append(" a=").Append(job != null ? job.targetA.ToString() : "-")
              .Append(" b=").Append(job != null ? job.targetB.ToString() : "-")
              .Append(" toil=").Append(pawn.jobs?.curDriver?.CurToilIndex ?? -1)
              .Append(" left=").Append(pawn.jobs?.curDriver?.ticksLeftThisToil ?? -1)
              .Append(" inv=").Append(pawn.inventory?.innerContainer?.Count ?? 0)
              .Append(" carry=").Append(pawn.carryTracker?.CarriedThing?.thingIDNumber ?? -1);
            var mood = pawn.needs?.mood;
            if (mood == null) return;
            // Mood level, memory thoughts (count and summed offset) and the mental break counters.
            snapshot.Append(" md=").Append(mood.CurLevel.ToString("F5", Invariant));
            var memories = mood.thoughts?.memories?.Memories;
            if (memories != null)
            {
                float sum = 0f;
                foreach (var memory in memories)
                {
                    float offset = LabMoodTrace.ReadMoodOffset(memory);
                    if (!float.IsNaN(offset)) sum += offset;
                }
                snapshot.Append(" mem=").Append(memories.Count).Append('/').Append(sum.ToString("F3", Invariant));
            }
            var breaker = pawn.mindState?.mentalBreaker;
            if (breaker == null) return;
            if (mentalBreakerFields == null)
                mentalBreakerFields = new[] { "ticksBelowExtreme", "ticksBelowMajor", "ticksBelowMinor" }
                    .Select(fieldName => AccessTools.Field(typeof(Verse.AI.MentalBreaker), fieldName)).ToArray();
            snapshot.Append(" mb=");
            foreach (var field in mentalBreakerFields) snapshot.Append(field != null ? field.GetValue(breaker) : "?").Append(',');
        }

        // P<net#> c=<consumer id + on/off> b=<battery id:stored energy>, in list order. PowerNet picks random on/off in that order.
        static void AppendPowerNetLines(StringBuilder snapshot, Map map)
        {
            int netIndex = 0;
            foreach (var net in map.powerNetManager.AllNetsListForReading)
            {
                snapshot.Append('P').Append(netIndex++).Append(" c=");
                foreach (var comp in net.powerComps)
                    snapshot.Append(comp.parent.thingIDNumber).Append(comp.PowerOn ? "+" : "-").Append(',');
                snapshot.Append(" b=");
                foreach (var battery in net.batteryComps)
                    snapshot.Append(battery.parent.thingIDNumber).Append(':').Append(((int)(battery.StoredEnergy * 10)).ToString()).Append(',');
                snapshot.Append('\n');
            }
        }

        // A<id> <label> n=<cells> h=<hash of the cells, independent of their order>
        static void AppendAreaLines(StringBuilder snapshot, Map map)
        {
            foreach (Area area in map.areaManager.AllAreas)
            {
                int cells = 0; long hash = 0;
                foreach (IntVec3 cell in area.ActiveCells) { cells++; hash += (cell.x * 7919L + cell.z * 104729L) % 1000003L; }
                snapshot.Append('A').Append(area.ID).Append(' ').Append(area.Label).Append(" n=").Append(cells).Append(" h=").Append(hash).Append('\n');
            }
        }

        // The order of the colonist building list matters: WanderUtility shuffles it with the synced Rand.
        static void AppendColonistBuildingOrderLine(StringBuilder snapshot, Map map)
        {
            long hash = 17; int count = 0;
            foreach (Building building in map.listerBuildings.allBuildingsColonist) { hash = (hash * 31 + building.thingIDNumber) % 1000000007L; count++; }
            snapshot.Append("LBC n=").Append(count).Append(" orderHash=").Append(hash).Append('\n');
        }
    }
}
