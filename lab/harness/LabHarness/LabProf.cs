// With -labprof, this class measures the self time of every method that LabProfiledMethods selects, split into "tick"
// (inside TickPatch.DoTick) and "frame" (the rest). The instrumentation adds its own cost, so compare methods with each
// other and take absolute times from a run without -labprof.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;
using Multiplayer.Client;
using RimWorld;
using Verse;

namespace MpLab
{
    public static class LabProf
    {
        const int MaxDepth = 512;
        // The sizes of the output: the listed patch failures, the rows of each report table and the mods in the PROF line.
        const int ListedPatchFailures = 30, ModsPerTable = 60, MethodsPerTable = 250, ModsInLogLine = 5;
        static readonly long[] startTimestamps = new long[MaxDepth], childTimestamps = new long[MaxDepth];
        static readonly int[] methodIdAtDepth = new int[MaxDepth];
        static int depth, mainThread, tickDepth;
        static readonly Dictionary<IntPtr, int> ids = new Dictionary<IntPtr, int>();
        static readonly List<MethodBase> methods = new List<MethodBase>();
        static long[] selfTick = new long[0], selfFrame = new long[0], callsTick = new long[0], callsFrame = new long[0];
        static long tickWall, tickWallStart;
        static bool armed, applied, enabled;
        const float DefaultDelaySeconds = 45f, DefaultWindowSeconds = 120f;
        // The real time of the first game frame after Start, or null before that frame. The -labprof delay counts from it.
        static float? armedAt;
        static float windowStart, delay = DefaultDelaySeconds, window = DefaultWindowSeconds;
        static int windowNumber, gameTicksAtStart, framesInWindow;
        static readonly Dictionary<Assembly, string> modNameByAssembly = new Dictionary<Assembly, string>();

        // The self time and the calls of one mod in one report window, summed over its instrumented methods.
        sealed class ModTotals
        {
            public double TickMs, FrameMs, TickCalls, FrameCalls;
        }

        /// <summary>Arms the profiler when the arguments have -labprof.</summary>
        public static void Start()
        {
            if (!LabArgs.Has("labprof")) return;
            armed = true;
            // The instrumentation adds frames to the call stacks that Multiplayer hashes for its desync traces.
            // So in a -labprof run the peers compare only the random states, not the trace hashes.
            try
            {
                var checkForDesync = AccessTools.Method(typeof(ClientSyncOpinion), nameof(ClientSyncOpinion.CheckForDesync));
                new Harmony(LabHarness.HarmonyIdPrefix + ".profdesync").Patch(checkForDesync, prefix: new HarmonyMethod(typeof(LabProf), nameof(NoTraceCompare)));
            }
            catch (Exception e) { LabHarness.LogEvent("PROF trace compare patch failed " + e.Message); }
            delay = LabArgs.GetFloat("labprofdelay", DefaultDelaySeconds, 0f, 1e6f);
            window = LabArgs.GetFloat("labprofwindow", DefaultWindowSeconds, 1f, 1e6f);
            LabHarness.LogEvent($"PROF armed: starts {delay:F0} s after the game runs, window {window:F0} s");
        }

        static void NoTraceCompare(ClientSyncOpinion __instance, ClientSyncOpinion other)
        {
            __instance.desyncStackTraceHashes.Clear();
            other.desyncStackTraceHashes.Clear();
        }

        public static void AdvanceProfilerWindow(float now)
        {
            if (!armed) return;
            if (!applied)
            {
                if (!armedAt.HasValue) armedAt = now;
                if (now - armedAt.Value < delay) return;
                applied = true;
                try { Apply(); } catch (Exception e) { LabHarness.LogEvent("PROF apply failed " + e); armed = false; return; }
                StartWindow(UnityEngine.Time.realtimeSinceStartup);
                return;
            }
            framesInWindow++;
            if (now - windowStart >= window)
            {
                try { Report(now); } catch (Exception e) { LabHarness.LogEvent("PROF report failed " + e); }
                StartWindow(now);
            }
        }

        static void StartWindow(float now)
        {
            Array.Clear(selfTick, 0, selfTick.Length); Array.Clear(selfFrame, 0, selfFrame.Length);
            Array.Clear(callsTick, 0, callsTick.Length); Array.Clear(callsFrame, 0, callsFrame.Length);
            tickWall = 0; framesInWindow = 0;
            windowStart = now;
            gameTicksAtStart = Find.TickManager.TicksGame;
            enabled = true;
        }

        // ---------------------------------------------------------------- instrumentation
        static void StartMeasure(out int __state, MethodBase __originalMethod)
        {
            if (!enabled || depth >= MaxDepth || Thread.CurrentThread.ManagedThreadId != mainThread || !ids.TryGetValue(__originalMethod.MethodHandle.Value, out int id))
            {
                __state = -1;
                return;
            }
            int level = depth++;
            methodIdAtDepth[level] = id;
            childTimestamps[level] = 0;
            startTimestamps[level] = Stopwatch.GetTimestamp();
            __state = level;
        }

        static void EndMeasure(int __state)
        {
            if (__state < 0) return;
            long now = Stopwatch.GetTimestamp();
            int level = __state;
            long elapsed = now - startTimestamps[level];
            int id = methodIdAtDepth[level];
            if (tickDepth > 0) { selfTick[id] += elapsed - childTimestamps[level]; callsTick[id]++; }
            else { selfFrame[id] += elapsed - childTimestamps[level]; callsFrame[id]++; }
            depth = level;
            if (level > 0) childTimestamps[level - 1] += elapsed;
        }

        static void StartTickMeasure() { if (tickDepth++ == 0) tickWallStart = Stopwatch.GetTimestamp(); }
        static void EndTickMeasure() { if (--tickDepth == 0) tickWall += Stopwatch.GetTimestamp() - tickWallStart; }

        // ---------------------------------------------------------------- instrumentation setup
        static void Apply()
        {
            mainThread = Thread.CurrentThread.ManagedThreadId;
            var stopwatch = Stopwatch.StartNew();
            foreach (var mod in LoadedModManager.RunningModsListForReading)
                foreach (var assembly in mod.assemblies.loadedAssemblies)
                    if (!modNameByAssembly.ContainsKey(assembly)) modNameByAssembly[assembly] = mod.Name;
            modNameByAssembly[typeof(Thing).Assembly] = "Core (RimWorld)";
            var set = LabProfiledMethods.ListMethodsForLabProf();
            LabHarness.LogEvent($"PROF selected {set.Count} methods in {stopwatch.ElapsedMilliseconds} ms");
            Instrument(set, stopwatch);
        }

        static void Instrument(HashSet<MethodBase> set, Stopwatch stopwatch)
        {
            var harmony = new Harmony(LabHarness.HarmonyIdPrefix + ".prof");
            var measurePrefix = new HarmonyMethod(typeof(LabProf), nameof(StartMeasure)) { priority = Priority.First };
            var measureFinalizer = new HarmonyMethod(typeof(LabProf), nameof(EndMeasure)) { priority = Priority.Last };
            int ok = 0, failed = 0;
            var failures = new StringBuilder();
            foreach (var method in set)
            {
                if (!LabProfiledMethods.IsPatchable(method)) continue;
                try
                {
                    ids[method.MethodHandle.Value] = methods.Count;
                    methods.Add(method);
                    harmony.Patch(method, prefix: measurePrefix, finalizer: measureFinalizer);
                    ok++;
                }
                catch (Exception e)
                {
                    failed++;
                    if (failed <= ListedPatchFailures) failures.Append($"\n  {method.DeclaringType?.FullName}.{method.Name}: {e.GetType().Name} {e.Message}");
                }
            }
            int methodCount = methods.Count;
            selfTick = new long[methodCount]; selfFrame = new long[methodCount]; callsTick = new long[methodCount]; callsFrame = new long[methodCount];
            var doTick = AccessTools.Method(typeof(TickPatch), nameof(TickPatch.DoTick));
            harmony.Patch(doTick, prefix: new HarmonyMethod(typeof(LabProf), nameof(StartTickMeasure)) { priority = Priority.First },
                finalizer: new HarmonyMethod(typeof(LabProf), nameof(EndTickMeasure)) { priority = Priority.Last });
            LabHarness.LogEvent($"PROF instrumented {ok} methods, {failed} failed, in {stopwatch.Elapsed.TotalSeconds:F0} s{failures}");
        }

        // ---------------------------------------------------------------- report
        static string FindModName(MethodBase method)
        {
            var assembly = method.DeclaringType?.Assembly;
            if (assembly == null) return "?";
            return modNameByAssembly.TryGetValue(assembly, out var name) ? name : assembly.GetName().Name;
        }

        static string FormatMethodName(MethodBase method)
        {
            string typeName = method.DeclaringType == null ? "?" : method.DeclaringType.FullName;
            int parameterCount = method.GetParameters().Length;
            return typeName + "." + method.Name + (parameterCount > 0 ? "(" + parameterCount + ")" : "");
        }

        static void Report(float now)
        {
            enabled = false;
            float seconds = now - windowStart;
            int gameTicks = Find.TickManager.TicksGame - gameTicksAtStart;
            double tickMs = LabPerf.ToMilliseconds(tickWall), frameWallMs = seconds * 1000.0;
            // The divisors are at least 1, so an empty window reports zeros, not infinities.
            int gameTicksForAverage = Math.Max(1, gameTicks), framesForAverage = Math.Max(1, framesInWindow);
            double outsideSimulationMs = frameWallMs - tickMs;
            double simulationMsForShare = Math.Max(1, tickMs), outsideSimulationMsForShare = Math.Max(1, outsideSimulationMs);
            double sumTick = 0, sumFrame = 0;
            for (int i = 0; i < methods.Count; i++) { sumTick += LabPerf.ToMilliseconds(selfTick[i]); sumFrame += LabPerf.ToMilliseconds(selfFrame[i]); }
            windowNumber++;
            var report = new StringBuilder();
            report.AppendLine($"window {windowNumber}: {seconds:F0} s real, {framesInWindow} frames ({framesInWindow / seconds:F1} fps), {gameTicks} game ticks ({gameTicks / seconds:F0} tps)");
            report.AppendLine($"simulation (TickPatch.DoTick) {tickMs:F0} ms = {tickMs / gameTicksForAverage:F3} ms per game tick; instrumented self time inside it {sumTick:F0} ms");
            report.AppendLine($"outside simulation: {outsideSimulationMs:F0} ms = {outsideSimulationMs / framesForAverage:F2} ms per frame; instrumented self time {sumFrame:F0} ms");
            report.AppendLine("(us/tick = self microseconds per game tick; ms/frame = self milliseconds per frame; calls per game tick / per frame)");
            report.AppendLine();

            var mods = new Dictionary<string, ModTotals>();
            for (int i = 0; i < methods.Count; i++)
            {
                if (selfTick[i] == 0 && selfFrame[i] == 0) continue;
                string mod = FindModName(methods[i]);
                if (!mods.TryGetValue(mod, out var totals)) mods[mod] = totals = new ModTotals();
                totals.TickMs += LabPerf.ToMilliseconds(selfTick[i]); totals.FrameMs += LabPerf.ToMilliseconds(selfFrame[i]);
                totals.TickCalls += callsTick[i]; totals.FrameCalls += callsFrame[i];
            }
            report.AppendLine("=== BY MOD: SIMULATION (tick) self time");
            foreach (var modTotals in mods.OrderByDescending(entry => entry.Value.TickMs).Take(ModsPerTable))
                report.AppendLine($"{modTotals.Value.TickMs * 1000.0 / gameTicksForAverage,9:F1} us/tick {100.0 * modTotals.Value.TickMs / simulationMsForShare,5:F1}%  calls/tick {modTotals.Value.TickCalls / gameTicksForAverage,8:F1}  {modTotals.Key}");
            report.AppendLine();
            report.AppendLine("=== BY MOD: FRAME (drawing/UI) self time");
            foreach (var modTotals in mods.OrderByDescending(entry => entry.Value.FrameMs).Take(ModsPerTable))
                report.AppendLine($"{modTotals.Value.FrameMs / framesForAverage,9:F3} ms/frame {100.0 * modTotals.Value.FrameMs / outsideSimulationMsForShare,5:F1}%  calls/frame {modTotals.Value.FrameCalls / framesForAverage,8:F1}  {modTotals.Key}");
            report.AppendLine();
            var order = Enumerable.Range(0, methods.Count).ToArray();
            report.AppendLine("=== METHODS: SIMULATION (tick) self time");
            foreach (int i in order.OrderByDescending(i => selfTick[i]).Take(MethodsPerTable))
            {
                if (selfTick[i] == 0) break;
                double selfMs = LabPerf.ToMilliseconds(selfTick[i]);
                report.AppendLine($"{selfMs * 1000.0 / gameTicksForAverage,9:F1} us/tick {100.0 * selfMs / simulationMsForShare,5:F1}%  calls/tick {(double)callsTick[i] / gameTicksForAverage,8:F2}  [{FindModName(methods[i])}] {FormatMethodName(methods[i])}");
            }
            report.AppendLine();
            report.AppendLine("=== METHODS: FRAME (drawing/UI) self time");
            foreach (int i in order.OrderByDescending(i => selfFrame[i]).Take(MethodsPerTable))
            {
                if (selfFrame[i] == 0) break;
                double selfMs = LabPerf.ToMilliseconds(selfFrame[i]);
                report.AppendLine($"{selfMs / framesForAverage,9:F3} ms/frame {100.0 * selfMs / outsideSimulationMsForShare,5:F1}%  calls/frame {(double)callsFrame[i] / framesForAverage,8:F1}  [{FindModName(methods[i])}] {FormatMethodName(methods[i])}");
            }
            File.WriteAllText(Path.Combine(LabHarness.RunDir, $"prof_{LabHarness.Role}_{windowNumber}.txt"), report.ToString());
            string topTick = string.Join("; ", mods.OrderByDescending(entry => entry.Value.TickMs).Take(ModsInLogLine).Select(entry => $"{entry.Key} {entry.Value.TickMs * 1000.0 / gameTicksForAverage:F0}us"));
            LabHarness.LogEvent($"PROF window {windowNumber}: {gameTicks / seconds:F0} tps, {framesInWindow / seconds:F1} fps, {tickMs / gameTicksForAverage:F3} ms/tick; top sim: {topTick}");
        }
    }
}
