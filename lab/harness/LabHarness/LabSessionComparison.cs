// After a rejoin, a client compares the opinions of its previous session with the opinions of the ticks that it resimulates.
// The first mismatch of a session goes to selfdiff_timer<timer>.txt and a SELFDIFF MISMATCH line.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Multiplayer.Client;
using Multiplayer.Common.Networking.Packet;

namespace MpLab
{
    public static class LabSessionComparison
    {
        const int SessionCapacity = 900;
        // Prepatcher scans this type before Multiplayer.dll loads, so the fields hold object (docs/lab-reference.md).
        static Dictionary<int, object> previousSessionOpinions = new Dictionary<int, object>(), currentSessionOpinions = new Dictionary<int, object>();
        // The rejoin session (LabHarness.Session) whose opinions currentSessionOpinions holds.
        static int currentSession, comparedOpinions, reportedMismatches;

        /// <summary>Keeps the new opinion of this client and compares it with the opinion of the previous session at the same timer.</summary>
        internal static void Compare(ClientSyncOpinion opinion)
        {
            lock (LabKeptOpinions.Lock)
            {
                if (LabHarness.HasSessionChanged(ref currentSession)) StartSession(opinion.startTick);
                if (currentSessionOpinions.Count < SessionCapacity && !currentSessionOpinions.ContainsKey(opinion.startTick))
                {
                    currentSessionOpinions[opinion.startTick] = opinion;
                    LabKeptOpinions.Hold(opinion);
                }
                if (reportedMismatches >= 1 || !previousSessionOpinions.TryGetValue(opinion.startTick, out var stored) || !(stored is ClientSyncOpinion previousOpinion)) return;
                comparedOpinions++;
                string why = DescribeOpinionDifference(previousOpinion, opinion);
                if (why == null) return;
                reportedMismatches++;
                WriteMismatch(previousOpinion, opinion, why);
            }
        }

        /// <summary>Returns the opinions of both sessions by timer. Call it under LabKeptOpinions.Lock.</summary>
        internal static IEnumerable<KeyValuePair<int, object>> ListOpinions() => currentSessionOpinions.Concat(previousSessionOpinions);

        // A rejoin started a new session. The finished session becomes the reference for the resimulation.
        static void StartSession(int timer)
        {
            ReleasePreviousSession();
            previousSessionOpinions = currentSessionOpinions;
            currentSessionOpinions = new Dictionary<int, object>();
            reportedMismatches = 0;
            LabHarness.LogEvent($"SELFDIFF session {currentSession} started at timer {timer}. {previousSessionOpinions.Count} opinions of the previous session are kept.");
        }

        // The session before the finished one leaves the comparison.
        static void ReleasePreviousSession()
        {
            var released = previousSessionOpinions;
            previousSessionOpinions = new Dictionary<int, object>();
            foreach (var opinion in released.Values) LabKeptOpinions.Release(opinion);
        }

        static void WriteMismatch(ClientSyncOpinion previousOpinion, ClientSyncOpinion opinion, string why)
        {
            string file = Path.Combine(LabHarness.RunDir, $"selfdiff_timer{opinion.startTick}.txt");
            var report = new StringBuilder();
            report.AppendLine($"first mismatch after {comparedOpinions} compared opinions, session {currentSession}, timer {opinion.startTick}: {why}");
            report.AppendLine("==== PREVIOUS SESSION (reference) traces ====");
            for (int i = 0; i < previousOpinion.desyncStackTraces.Count; i++) report.AppendLine(i + " " + previousOpinion.desyncStackTraces[i]);
            report.AppendLine("==== RESIMULATION traces ====");
            for (int i = 0; i < opinion.desyncStackTraces.Count; i++) report.AppendLine(i + " " + opinion.desyncStackTraces[i]);
            // This runs inside a prefix of Multiplayer's opinion check, which must not throw.
            try { File.WriteAllText(file, report.ToString()); }
            catch (System.Exception e) { LabHarness.LogEvent("SELFDIFF write failed " + e.Message); }
            LabHarness.LogEvent($"SELFDIFF MISMATCH timer={opinion.startTick} after {comparedOpinions} ok: {why} -> {Path.GetFileName(file)}");
        }

        static string DescribeOpinionDifference(ClientSyncOpinion previousOpinion, ClientSyncOpinion opinion)
        {
            string difference = DescribeRandomStateDifference("cmd", previousOpinion.commandRandomStates, opinion.commandRandomStates)
                                ?? DescribeRandomStateDifference("world", previousOpinion.worldRandomStates, opinion.worldRandomStates);
            if (difference != null) return difference;
            foreach (var mapState in previousOpinion.mapStates)
            {
                // Prepatcher scans this type before Multiplayer.dll loads, so this method has no lambda over Multiplayer types (docs/lab-reference.md).
                MapRandomStateData otherMapState = null;
                for (int i = 0; i < opinion.mapStates.Count; i++) if (opinion.mapStates[i].mapId == mapState.mapId) { otherMapState = opinion.mapStates[i]; break; }
                if (otherMapState == null) return $"map {mapState.mapId} missing in the resimulation";
                difference = DescribeRandomStateDifference("map" + mapState.mapId, mapState.randomStates, otherMapState.randomStates);
                if (difference != null) return difference;
            }
            // Trace hashes are not compared. They include the call stack, which has an extra TickPatch.DoUpdate frame during catch-up.
            return null;
        }

        static string DescribeRandomStateDifference(string what, List<uint> first, List<uint> second)
        {
            int count = System.Math.Min(first.Count, second.Count);
            for (int i = 0; i < count; i++) if (first[i] != second[i]) return $"{what} random state differs at #{i}";
            return first.Count != second.Count ? $"{what} count {first.Count} vs {second.Count}" : null;
        }
    }
}
