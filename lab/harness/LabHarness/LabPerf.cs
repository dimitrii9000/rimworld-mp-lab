// Writes the performance lines of every lab peer:
// - HITCH, STALL, PERFMIN and FRAMES for the frames and the simulation;
// - PERF for the timed save, load and state dump methods;
// - SLOW for the -labslow methods that LabProfiledMethods selects.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Multiplayer.Client;
using RimWorld;
using UnityEngine;
using Verse;

namespace MpLab
{
    public static class LabPerf
    {
        // A frame longer than this is a freeze of the whole picture for the player.
        const float HitchSeconds = 0.3f;
        // Multiplayer's timer that does not advance for this long is a stall of the simulation on this peer.
        const float StallSeconds = 0.4f;
        // A PERF line shows a timed save, load or state dump method from this time. A SLOW line shows a -labslow method from this time.
        const double PerfLineMilliseconds = 15, SlowCallMilliseconds = 100;
        const float StatsPeriodSeconds = 60f;
        // The real time of the last frame and of the start of the current minute. Null before the first frame.
        static float? lastFrame;
        static float minuteStart, worstFrame;
        static int frames, hitches;
        static float stalledTotal;
        // The Multiplayer timer at the last frame of a game. Null outside a game.
        static int? lastTimer;
        static float timerChangedAt;
        static bool stallOpen, stallSawFrozen, stallSawWaiting, stallSawLongEvent;
        static string stallLongEvent = "";

        public static void Apply(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Root), nameof(Root.Update)), postfix: new HarmonyMethod(typeof(LabPerf), nameof(FramePost)) { priority = Priority.Last });
            int timed = 0;
            timed += TimeMethod(harmony, typeof(SaveLoad), nameof(SaveLoad.SaveGameToDoc));
            timed += TimeMethod(harmony, typeof(SaveLoad), nameof(SaveLoad.CreateGameDataSnapshot));
            timed += TimeMethod(harmony, typeof(SaveLoad), nameof(SaveLoad.SaveAndReload));
            timed += TimeMethod(harmony, typeof(SaveLoad), nameof(SaveLoad.LoadInMainThread));
            timed += TimeMethod(harmony, typeof(Multiplayer.Client.Saving.SessionData), nameof(Multiplayer.Client.Saving.SessionData.WriteSessionData));
            timed += TimeMethod(harmony, typeof(Replay), nameof(Replay.WriteData));
            timed += TimeMethod(harmony, typeof(Autosaving), nameof(Autosaving.SaveGameToFile_Overwrite));
            timed += TimeMethod(harmony, typeof(LabStateDump), nameof(LabStateDump.Tick));
            LabHarness.LogEvent("PERF recorder on, timed methods=" + timed);
            try { ApplyFrameStats(harmony); } catch (Exception e) { LabHarness.LogEvent("FRAMES setup failed " + e.Message); }
            if (LabArgs.Has("labslow")) TimeSlowCalls(harmony);
        }

        // FRAMES line, once a minute: the frame time, split into simulation, map update, interface and engine.
        // In Multiplayer the frame time of the slowest player sets the game speed.
        static long simulationTimestamps, tickTimestamps, interfaceTimestamps, mapUpdateTimestamps, rootUpdateTimestamps;
        static int timerTicksInMinute;
        // The game tick at the start of the current minute. Null before the first minute of a game.
        static int? gameTicksAtMinute;

        static void ApplyFrameStats(Harmony harmony)
        {
            void PatchFrameTimer(MethodBase method, string name, string finalizer)
            {
                if (method == null) { LabHarness.LogEvent("FRAMES missing method for " + name); return; }
                harmony.Patch(method, prefix: new HarmonyMethod(typeof(LabPerf), nameof(StartTimer)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(LabPerf), finalizer) { priority = Priority.Last });
            }
            PatchFrameTimer(AccessTools.Method(typeof(TickPatch), nameof(TickPatch.DoUpdate)), "DoUpdate", nameof(AddSimulationTime));
            PatchFrameTimer(AccessTools.Method(typeof(TickPatch), nameof(TickPatch.DoTick)), "DoTick", nameof(AddTickTime));
            PatchFrameTimer(AccessTools.Method(typeof(UIRoot_Play), nameof(UIRoot_Play.UIRootOnGUI)), "UIRootOnGUI", nameof(AddInterfaceTime));
            PatchFrameTimer(AccessTools.Method(typeof(Map), nameof(Map.MapUpdate)), "MapUpdate", nameof(AddMapUpdateTime));
            PatchFrameTimer(AccessTools.Method(typeof(Root_Play), nameof(Root_Play.Update)), "Root_Play.Update", nameof(AddRootUpdateTime));
        }

        // Starts the one timer of the PERF, SLOW and FRAMES patches. Harmony gives a prefix and a postfix one __state only when both
        // are in one class, so every postfix and finalizer of this timer is in this class.
        static void StartTimer(out long __state) => __state = Stopwatch.GetTimestamp();
        static void AddSimulationTime(long __state) => simulationTimestamps += Stopwatch.GetTimestamp() - __state;
        static void AddTickTime(long __state) { tickTimestamps += Stopwatch.GetTimestamp() - __state; timerTicksInMinute++; }
        static void AddInterfaceTime(long __state) => interfaceTimestamps += Stopwatch.GetTimestamp() - __state;
        static void AddMapUpdateTime(long __state) => mapUpdateTimestamps += Stopwatch.GetTimestamp() - __state;
        static void AddRootUpdateTime(long __state) => rootUpdateTimestamps += Stopwatch.GetTimestamp() - __state;
        internal static double ToMilliseconds(long timestamps) => timestamps * 1000.0 / Stopwatch.Frequency;

        static void ResetFrameStats()
        {
            simulationTimestamps = tickTimestamps = interfaceTimestamps = mapUpdateTimestamps = rootUpdateTimestamps = 0;
            timerTicksInMinute = 0;
        }

        static void LogFrameStatsOfMinute(float seconds, int frameCount)
        {
            int gameTicks = Find.TickManager.TicksGame;
            int playedTicks = gameTicksAtMinute.HasValue ? gameTicks - gameTicksAtMinute.Value : 0;
            gameTicksAtMinute = gameTicks;
            if (frameCount > 0)
            {
                double count = frameCount;
                double frame = seconds * 1000.0 / count, update = ToMilliseconds(rootUpdateTimestamps) / count, simulation = ToMilliseconds(simulationTimestamps) / count;
                double mapUpdate = ToMilliseconds(mapUpdateTimestamps) / count, gui = ToMilliseconds(interfaceTimestamps) / count;
                LabHarness.LogEvent($"FRAMES fps={count / seconds:F1} frame={frame:F1}ms update={update:F1}ms(sim={simulation:F1} mapUpdate={mapUpdate:F1}) ongui={gui:F1}ms engine={frame - update - gui:F1}ms " +
                    $"timerTicks/frame={timerTicksInMinute / count:F2} gameTicks={playedTicks} tps={playedTicks / seconds:F0} ms/gameTick={(playedTicks > 0 ? ToMilliseconds(tickTimestamps) / playedTicks : 0):F2} " +
                    $"serverTPT={TickPatch.serverTimePerTick:F1}ms avgFrame={TickPatch.avgFrameTime:F1}ms behind={TickPatch.tickUntil - TickPatch.Timer}");
            }
            ResetFrameStats();
        }

        static int TimeMethod(Harmony harmony, Type type, string name)
        {
            var method = AccessTools.Method(type, name);
            if (method == null) { LabHarness.LogEvent("PERF missing " + type.Name + "." + name); return 0; }
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(LabPerf), nameof(StartTimer)), postfix: new HarmonyMethod(typeof(LabPerf), nameof(LogMethodTime)));
            return 1;
        }

        static void LogMethodTime(long __state, MethodBase __originalMethod)
        {
            double milliseconds = ToMilliseconds(Stopwatch.GetTimestamp() - __state);
            if (milliseconds < PerfLineMilliseconds) return;
            LabHarness.LogEvent($"PERF {__originalMethod.DeclaringType?.Name}.{__originalMethod.Name} ms={milliseconds:F0} tick={LabHarness.GameTickForLog} mem={GC.GetTotalMemory(false) >> 20}MB");
        }

        // Use -labslow to find the call that freezes the game once per game day.
        static void TimeSlowCalls(Harmony harmony)
        {
            var prefix = new HarmonyMethod(typeof(LabPerf), nameof(StartTimer));
            var postfix = new HarmonyMethod(typeof(LabPerf), nameof(LogSlowCall));
            int patched = 0;
            foreach (var method in LabProfiledMethods.ListMethodsForLabSlow())
            {
                if (!LabProfiledMethods.IsPatchable(method)) continue;
                try { harmony.Patch(method, prefix: prefix, postfix: postfix); patched++; }
                catch (Exception e) { LabHarness.LogEvent("SLOW patch failed " + method.DeclaringType?.FullName + "." + method.Name + " " + e.Message); }
            }
            LabHarness.LogEvent("SLOW profiler on, methods=" + patched);
        }

        static void LogSlowCall(long __state, MethodBase __originalMethod, object __instance)
        {
            double milliseconds = ToMilliseconds(Stopwatch.GetTimestamp() - __state);
            if (milliseconds < SlowCallMilliseconds) return;
            string extra = "";
            if (__instance is TickList tickList) extra = " list=" + Traverse.Create(tickList).Field("tickType").GetValue();
            long absoluteTick = Current.Game != null ? GenTicks.TicksAbs : -1;
            LabHarness.LogEvent($"SLOW {__originalMethod.DeclaringType?.FullName}.{__originalMethod.Name} ms={milliseconds:F0} tick={LabHarness.GameTickForLog} abs%60000={absoluteTick % GenDate.TicksPerDay}{extra}");
        }

        static void FramePost()
        {
            try { RecordFrame(); } catch (Exception e) { LabHarness.LogEvent("PERF frame error " + e.Message); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void RecordFrame()
        {
            float now = UnityEngine.Time.realtimeSinceStartup;
            if (!lastFrame.HasValue) { lastFrame = now; minuteStart = now; return; }
            float frameSeconds = now - lastFrame.Value;
            lastFrame = now;
            frames++;
            if (frameSeconds > worstFrame) worstFrame = frameSeconds;
            bool inGame = Current.ProgramState == ProgramState.Playing && Multiplayer.Client.Multiplayer.Client != null;
            string longEvent = ReadLongEventName();
            if (frameSeconds > HitchSeconds && inGame)
            {
                hitches++;
                LabHarness.LogEvent($"HITCH dt={frameSeconds:F2}s tick={Find.TickManager.TicksGame} timer={TickPatch.Timer} until={TickPatch.tickUntil} frozen={TickPatch.serverFrozen} event='{longEvent}' windows={DescribeOpenWindows()} mem={GC.GetTotalMemory(false) >> 20}MB");
            }
            if (inGame) TrackStall(now, longEvent);
            else { lastTimer = null; stallOpen = false; }
            if (inGame) LabProf.AdvanceProfilerWindow(now);
            if (now - minuteStart < StatsPeriodSeconds) return;
            if (inGame)
            {
                LabHarness.LogEvent($"PERFMIN frames={frames} fps={frames / (now - minuteStart):F0} worst={worstFrame:F2}s hitches={hitches} stalled={stalledTotal:F1}s tick={Find.TickManager.TicksGame} mem={GC.GetTotalMemory(false) >> 20}MB");
                LogFrameStatsOfMinute(now - minuteStart, frames);
            }
            else { ResetFrameStats(); gameTicksAtMinute = null; }
            minuteStart = now; frames = 0; hitches = 0; worstFrame = 0; stalledTotal = 0;
        }

        static void TrackStall(float now, string longEvent)
        {
            int timer = TickPatch.Timer;
            if (timer != lastTimer)
            {
                if (stallOpen)
                {
                    float length = now - timerChangedAt;
                    stalledTotal += length;
                    string why = (stallSawFrozen ? "server-freeze " : "") + (stallSawWaiting ? "waiting-for-server " : "") + (stallSawLongEvent ? "long-event:" + stallLongEvent + " " : "");
                    LabHarness.LogEvent($"STALL {length:F2}s timer={lastTimer}->{timer} tick={Find.TickManager.TicksGame} why={why.Trim()}");
                }
                stallOpen = false; stallSawFrozen = stallSawWaiting = stallSawLongEvent = false; stallLongEvent = "";
                lastTimer = timer; timerChangedAt = now;
                return;
            }
            if (now - timerChangedAt <= StallSeconds) return;
            stallOpen = true;
            if (TickPatch.serverFrozen) stallSawFrozen = true;
            if (TickPatch.tickUntil <= timer) stallSawWaiting = true;
            if (longEvent.Length > 0) { stallSawLongEvent = true; stallLongEvent = longEvent; }
        }

        static FieldInfo currentEventField, eventTextKeyField, eventTextField;

        // Returns the text key of the running long event, "" when none runs.
        static string ReadLongEventName()
        {
            if (currentEventField == null) currentEventField = AccessTools.Field(typeof(LongEventHandler), "currentEvent");
            object longEvent = currentEventField?.GetValue(null);
            if (longEvent == null) return "";
            if (eventTextKeyField == null) { eventTextKeyField = AccessTools.Field(longEvent.GetType(), "eventTextKey"); eventTextField = AccessTools.Field(longEvent.GetType(), "eventText"); }
            return (eventTextKeyField?.GetValue(longEvent) as string) ?? (eventTextField?.GetValue(longEvent) as string) ?? "?";
        }

        static string DescribeOpenWindows()
        {
            try
            {
                var windows = Find.WindowStack?.Windows;
                if (windows == null || windows.Count == 0) return "-";
                var names = new System.Text.StringBuilder();
                foreach (var window in windows) { if (window is ImmediateWindow) continue; if (names.Length > 0) names.Append(','); names.Append(window.GetType().Name); }
                return names.Length == 0 ? "-" : names.ToString();
            }
            catch (Exception) { return "?"; } // the window list can change during the read
        }
    }
}
