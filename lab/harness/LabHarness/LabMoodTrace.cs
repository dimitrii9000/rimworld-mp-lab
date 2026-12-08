// With -labstatedump, every peer writes mood_<role>.txt: a line per Need_Mood interval of every pawn, and the full
// thought list when the thoughts of a pawn change. Each line holds the rejoin session (LabHarness.Session).
// A diff of two peers, or of two sessions of one peer, finds the thought that differs. lab/tools/mood_trace.py
// describes the line format.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;

namespace MpLab
{
    public static class LabMoodTrace
    {
        const int MaxLoggedErrors = 3;
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        static FieldInfo cachedSituational;
        static StreamWriter output;
        static int loggedErrors;
        // The rejoin session of the fingerprints in lastFingerprint. Each session writes the thought list of every pawn again.
        static int fingerprintSession;
        static readonly Dictionary<int, int> lastFingerprint = new Dictionary<int, int>();
        static readonly StringBuilder thoughtList = new StringBuilder();

        public static void Apply(Harmony harmony)
        {
            try
            {
                var needInterval = AccessTools.DeclaredMethod(typeof(Need_Mood), nameof(Need_Mood.NeedInterval));
                cachedSituational = AccessTools.Field(typeof(SituationalThoughtHandler), "cachedThoughts");
                if (needInterval != null) harmony.Patch(needInterval, postfix: new HarmonyMethod(typeof(LabMoodTrace), nameof(MoodIntervalPost)));
                LabHarness.LogEvent("STATEDUMP mood trace " + (needInterval != null && cachedSituational != null ? "on" : "partial"));
            }
            catch (Exception e) { LabHarness.LogEvent("STATEDUMP mood trace failed " + e.Message); }
        }

        public static void MoodIntervalPost(Need_Mood __instance, Pawn ___pawn)
        {
            try
            {
                var pawn = ___pawn;
                if (pawn == null || __instance.thoughts == null) return;
                if (output == null)
                {
                    output = new StreamWriter(Path.Combine(LabHarness.RunDir, "mood_" + LabHarness.Role + ".txt"), true, new UTF8Encoding(false), 1 << 16);
                    output.AutoFlush = false;
                    // A clean quit, for example a closed window, flushes the lines that are still in the buffer.
                    UnityEngine.Application.quitting += Flush;
                }
                if (LabHarness.HasSessionChanged(ref fingerprintSession)) lastFingerprint.Clear();
                string list = BuildThoughtList(__instance);
                // The peers compare this number, also a Mac with a Windows PC. string.GetHashCode differs between runtimes.
                int fingerprint = GenText.StableStringHash(list);
                int tick = Find.TickManager.TicksGame;
                output.Write('s'); output.Write(fingerprintSession); output.Write(' ');
                output.Write(tick); output.Write(' '); output.Write(pawn.thingIDNumber); output.Write(' ');
                output.Write(__instance.CurInstantLevel.ToString("F5", Invariant)); output.Write(' ');
                output.Write(__instance.CurLevel.ToString("F5", Invariant)); output.Write(' '); output.Write(fingerprint); output.Write('\n');
                if (!lastFingerprint.TryGetValue(pawn.thingIDNumber, out int previous) || previous != fingerprint)
                {
                    lastFingerprint[pawn.thingIDNumber] = fingerprint;
                    output.Write("L s"); output.Write(fingerprintSession); output.Write(' '); output.Write(tick); output.Write(' '); output.Write(pawn.thingIDNumber); output.Write(' '); output.Write(list); output.Write('\n');
                }
            }
            catch (Exception e)
            {
                if (loggedErrors++ < MaxLoggedErrors) LabHarness.LogEvent("MOODTRACE error " + e.GetType().Name + ": " + e.Message + " | " + (e.StackTrace ?? "").Replace("\n", " | "));
            }
        }

        public static void Flush()
        {
            try { output?.Flush(); }
            catch (Exception e) { LabHarness.LogEvent("MOODTRACE flush failed " + e.Message); }
        }

        // The list holds the mood offset of each thought, because the same thoughts can give another offset.
        static string BuildThoughtList(Need_Mood mood)
        {
            thoughtList.Length = 0;
            var memories = mood.thoughts.memories?.Memories;
            if (memories != null)
                foreach (var thought in memories) AppendThought('M', thought);
            if (cachedSituational?.GetValue(mood.thoughts.situational) is System.Collections.IList situational)
                foreach (var item in situational) if (item is Thought thought) AppendThought('S', thought);
            return thoughtList.ToString();
        }

        static void AppendThought(char kind, Thought thought) =>
            thoughtList.Append(kind).Append(thought.def.defName).Append(':').Append(thought.CurStageIndex).Append('=').Append(ReadMoodOffset(thought).ToString("F2", Invariant)).Append(',');

        /// <summary>Returns the mood offset of a thought, or NaN when the thought throws. NaN then shows in the trace line.</summary>
        public static float ReadMoodOffset(Thought thought)
        {
            try { return thought.MoodOffset(); }
            catch (Exception) { return float.NaN; }
        }
    }
}
