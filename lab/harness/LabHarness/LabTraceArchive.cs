// Keeps the sync opinions of every peer for a while, so that a peer can answer a trace request or a dump request after a rejoin.
// Stock Multiplayer disposes the traces of every opinion that no client opinion waits for.
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Multiplayer.Client;
using Multiplayer.Common.Networking.Packet;
using Verse;

namespace MpLab
{
    public static class LabTraceArchive
    {
        const int Capacity = 400; // opinions
        // An opinion starts on the first traced timer after a multiple of this step.
        const int OpinionTimerStep = 30;

        // Prepatcher scans this type before Multiplayer.dll loads, so the fields hold object (docs/lab-reference.md).
        static readonly Dictionary<int, object> byTick = new Dictionary<int, object>();
        static readonly Queue<int> order = new Queue<int>();
        static int archived, served, missed;

        // The peer that detects a desync asks every lab peer for its archived opinion of that timer (dumpreq_<timer>.txt).
        static readonly LabRunFolderRequests dumpRequests = new LabRunFolderRequests("dumpreq");

        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(SyncCoordinator), nameof(SyncCoordinator.AddClientOpinionAndCheckDesync)),
                prefix: new HarmonyMethod(typeof(LabTraceArchive), nameof(AddPrefix)));
            harmony.Patch(AccessTools.Method(typeof(ClientSyncOpinion), nameof(ClientSyncOpinion.Clear)),
                prefix: new HarmonyMethod(typeof(LabTraceArchive), nameof(ClearPrefix)));
            harmony.Patch(AccessTools.Method(typeof(ClientPlayingState), nameof(ClientPlayingState.HandleTraces)),
                prefix: new HarmonyMethod(typeof(LabTraceArchive), nameof(TracesPrefix)),
                postfix: new HarmonyMethod(typeof(LabTraceArchive), nameof(TracesPostfix)));
        }

        /// <summary>Asks every lab peer to write its opinion dump of this timer.</summary>
        public static void RequestDump(int startTick) => dumpRequests.Post(startTick.ToString());

        /// <summary>Writes the opinion dump of each new dump request.</summary>
        public static void PollDumpRequests()
        {
            foreach (string name in dumpRequests.TakeNewRequests())
                if (int.TryParse(name, out int tick)) WriteOpinionDump(LabHarness.RunDir, tick, FindArchivedOpinion(tick));
        }

        // Returns the archived opinion that starts at this timer, or null. The timer where an opinion starts can differ by a few between
        // peers, so without an exact match it takes the closest opinion that starts up to OpinionTimerStep timers before.
        static ClientSyncOpinion FindArchivedOpinion(int tick)
        {
            lock (LabKeptOpinions.Lock)
            {
                var all = byTick.Concat(LabSessionComparison.ListOpinions()).ToList();
                object closest = null;
                int closestTick = int.MinValue;
                foreach (var pair in all)
                {
                    if (pair.Key == tick) return pair.Value as ClientSyncOpinion;
                    if (pair.Key <= tick && pair.Key > tick - OpinionTimerStep && pair.Key > closestTick) { closestTick = pair.Key; closest = pair.Value; }
                }
                return closest as ClientSyncOpinion;
            }
        }

        // Writes opdump_<role>_<tick>.txt: the opinion with all its traces, or a line that the peer has no such opinion.
        static void WriteOpinionDump(string runDir, int tick, ClientSyncOpinion opinion)
        {
            var dump = new System.Text.StringBuilder();
            if (opinion == null) dump.AppendLine($"no archived opinion for {tick}");
            else
            {
                dump.AppendLine($"opinion {tick} cmd={opinion.commandRandomStates.Count} world={opinion.worldRandomStates.Count} traces={opinion.desyncStackTraces.Count}");
                for (int i = 0; i < opinion.desyncStackTraces.Count; i++) dump.AppendLine(i + " " + opinion.desyncStackTraces[i]);
            }
            try { System.IO.File.WriteAllText(System.IO.Path.Combine(runDir, $"opdump_{LabHarness.Role}_{tick}.txt"), dump.ToString()); }
            catch (System.Exception e) { LabHarness.LogEvent($"OPDUMP {tick} write failed " + e.Message); return; }
            LabHarness.LogEvent($"OPDUMP {tick} written ({(opinion == null ? "missing" : opinion.desyncStackTraces.Count + " traces")})");
        }

        public static void AddPrefix(ClientSyncOpinion newOpinion)
        {
            if (newOpinion == null || !newOpinion.isLocalClientsOpinion) return;
            bool isClient = !LabHarness.IsHost && LabHarness.Role != LabHarness.ArbiterRole;
            if (isClient) LabSessionComparison.Compare(newOpinion);
            // Every role (host, client, arbiter) archives its live opinions, so any peer can dump the opinion of any tick
            // that a desync report names. On a client, the opinion of the latest session replaces an older one.
            lock (LabKeptOpinions.Lock)
            {
                if (byTick.TryGetValue(newOpinion.startTick, out var previousOpinion))
                {
                    if (!isClient || ReferenceEquals(previousOpinion, newOpinion)) return;
                    byTick[newOpinion.startTick] = newOpinion;
                    LabKeptOpinions.Hold(newOpinion);
                    LabKeptOpinions.Release(previousOpinion);
                    return;
                }
                byTick[newOpinion.startTick] = newOpinion;
                LabKeptOpinions.Hold(newOpinion);
                order.Enqueue(newOpinion.startTick);
                archived++;
                while (order.Count > Capacity)
                {
                    int oldestTick = order.Dequeue();
                    if (!byTick.TryGetValue(oldestTick, out var oldestOpinion)) continue;
                    byTick.Remove(oldestTick);
                    LabKeptOpinions.Release(oldestOpinion);
                }
            }
        }

        public static bool ClearPrefix(ClientSyncOpinion __instance)
        {
            lock (LabKeptOpinions.Lock) return !LabKeptOpinions.TryStopClear(__instance);
        }

        public static void TracesPrefix(ServerTracesPacket packet, ref ClientSyncOpinion __state)
        {
            __state = null;
            if (packet.mode != ServerTracesPacket.Mode.Request || Multiplayer.Client.Multiplayer.game == null) return;
            var list = Multiplayer.Client.Multiplayer.game.sync.knownClientOpinions;
            foreach (var liveOpinion in list) if (liveOpinion.startTick == packet.tick) { LabHarness.LogEvent($"TRACES request tick={packet.tick} answered from live list"); return; }
            lock (LabKeptOpinions.Lock)
            {
                if (byTick.TryGetValue(packet.tick, out var stored) && stored is ClientSyncOpinion archivedOpinion)
                {
                    list.Insert(0, archivedOpinion);
                    __state = archivedOpinion;
                    served++;
                    LabHarness.LogEvent($"TRACES request tick={packet.tick} answered from archive (traces={archivedOpinion.desyncStackTraces.Count}, archived={archived}, served={served})");
                }
                else
                {
                    missed++;
                    LabHarness.LogEvent($"TRACES request tick={packet.tick} NOT in archive (archive {(order.Count > 0 ? order.Peek() : -1)}..{(order.Count > 0 ? FindLastArchivedTick() : -1)}, missed={missed})");
                }
            }
        }

        public static void TracesPostfix(ref ClientSyncOpinion __state)
        {
            if (__state != null) Multiplayer.Client.Multiplayer.game?.sync.knownClientOpinions.Remove(__state);
        }

        static int FindLastArchivedTick()
        {
            int last = -1;
            foreach (int tick in order) last = tick;
            return last;
        }
    }
}
