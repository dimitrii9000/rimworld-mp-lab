// Runs a lab instance from the main menu to its end, one step per frame (a postfix of Root.Update).
// The host builds or loads the game and starts the server. Then LabScenarioRunner runs the bots, or StepPlayMode records
// the session of a human player.
using System;
using System.IO;
using System.Text;
using Multiplayer.Client;
using RimWorld;
using UnityEngine;
using Verse;
using MP = Multiplayer.Client.Multiplayer;

namespace MpLab
{
    public static class LabRunLoop
    {
        const float StatusIntervalSeconds = 30f;

        static bool isGameQueued, syncPatchAuditDone, finished;
        static float startReal, lastStatus, lastTpsReal, lastFlush;
        static int lastTpsTick;
        // The real time of the last desync. It stays until the rejoin step of the bot run takes it.
        static float? pendingDesyncAt;

        /// <summary>Returns true after the host started its server or tried to.</summary>
        internal static bool IsHostStarted { get; set; }

        /// <summary>Returns the number of desyncs that this peer saw.</summary>
        internal static int Desyncs { get; private set; }

        internal static void RootUpdatePost()
        {
            float now = Time.realtimeSinceStartup;
            RunEveryPeerFrameWork(now);
            if (finished) return;
            try { Step(now); }
            catch (Exception e) { LabHarness.LogEvent("HARNESS EXCEPTION " + e); }
        }

        /// <summary>Answers the dump requests and flushes the mood trace once per status interval.</summary>
        internal static void RunEveryPeerFrameWork(float now)
        {
            try { LabTraceArchive.PollDumpRequests(); } catch (Exception e) { LabHarness.LogEvent("DUMP poll failed " + e.Message); }
            if (!HasStatusIntervalPassed(now, lastFlush)) return;
            lastFlush = now;
            // A killed process loses the mood lines that it did not flush. The runner kills a peer that still runs after its timeout.
            LabMoodTrace.Flush();
        }

        static void Step(float now)
        {
            if (startReal == 0) startReal = now;
            if (!LabRunOptions.IsPlayMode && now - startReal > LabRunOptions.TimeoutMinutes * 60f) { Finish(FinishReason.Timeout); return; }
            if (LongEventHandler.AnyEventNowOrWaiting) return;
            if (LabRunOptions.IsTextExport && Current.ProgramState == ProgramState.Entry) { ExportTexts(); return; }
            bool isHost = LabHarness.IsHost;
            if (isHost && !StepHostSetup()) return;
            if (Current.ProgramState != ProgramState.Playing || Find.Maps.NullOrEmpty()) return;
            if (isHost && !IsHostStarted && MP.Client == null) { StartServer(); return; }
            if (isHost && MP.Client != null && !syncPatchAuditDone) { syncPatchAuditDone = true; LabSyncPatchAudit.Run(); }
            if (LabRunOptions.IsPlayMode) StepPlayMode(now);
            else LabScenarioRunner.Step(now);
        }

        static void ExportTexts()
        {
            finished = true;
            LabTextExport.Run(LabHarness.RunDir);
            LabHarness.LogEvent("FINISH texts");
            Application.Quit();
        }

        // Returns true when the host has a game to host: a loaded Multiplayer save or a new colony.
        static bool StepHostSetup()
        {
            string loadFile = LabRunOptions.LoadFile;
            if (loadFile != null)
            {
                if (Current.ProgramState == ProgramState.Entry && !isGameQueued) { isGameQueued = true; IsHostStarted = false; LabHarness.LogEvent("LOAD " + loadFile); LabLoad.Load(loadFile); return false; }
                return IsHostStarted;
            }
            if (Current.ProgramState != ProgramState.Entry || isGameQueued) return true;
            isGameQueued = true;
            LabNewGame.Queue(LabRunOptions.Seed);
            return false;
        }

        // The host starts the Multiplayer server from the single player game. The join snapshot carries the kit to the clients.
        static void StartServer()
        {
            IsHostStarted = true;
            if (LabRunOptions.HasKit)
            {
                try { LabKit.Spawn(LabHarness.HomeMap, LabRunOptions.KitColonists); }
                catch (Exception e) { LabHarness.LogEvent("KIT exception " + e); }
            }
            LabScenarios.RunHostSetup(LabHarness.HomeMap);
            bool ok = HostWindow.HostProgrammatically(LabLoad.BuildServerSettings());
            LabHarness.LogHostStarted(ok, "");
        }

        static void StepPlayMode(float now)
        {
            if (MP.Client == null || MP.game == null) return;
            if (LabHarness.IsHost) LabPlay.PollHost();
            if (!IsStatusDue(now)) return;
            LogStatus(now, Find.TickManager.TicksGame, $"timer={TickPatch.Timer}", $"maps={Find.Maps.Count}");
        }

        internal static bool IsStatusDue(float now) => HasStatusIntervalPassed(now, lastStatus);

        static bool HasStatusIntervalPassed(float now, float since) => now - since > StatusIntervalSeconds;

        /// <summary>Logs "STATUS tick=... position tps=... players=... desyncs=... errors=... warnings=... extra".</summary>
        internal static void LogStatus(float now, int tick, string position, string extra)
        {
            lastStatus = now;
            float tps = (tick - lastTpsTick) / Mathf.Max(0.001f, now - lastTpsReal);
            StartTpsMeasure(now, tick);
            LabHarness.LogEvent($"STATUS tick={tick} {position} tps={tps:F0} players={CountPlayers()} desyncs={Desyncs} errors={LabLogRecorder.Errors} warnings={LabLogRecorder.Warnings} {extra}");
        }

        internal static void StartTpsMeasure(float now, int tick)
        {
            lastTpsTick = tick;
            lastTpsReal = now;
        }

        internal static int CountPlayers() => MP.session?.players?.Count ?? 0;

        internal static bool IsInSync() => !pendingDesyncAt.HasValue && !MP.session.desynced;

        internal static bool IsDesyncPending => pendingDesyncAt.HasValue;

        /// <summary>Returns true, and forgets the desync, when the last desync is older than the given real seconds.</summary>
        internal static bool TakeDesyncOlderThan(float now, float seconds)
        {
            if (!pendingDesyncAt.HasValue || now - pendingDesyncAt.Value <= seconds) return false;
            pendingDesyncAt = null;
            return true;
        }

        internal static void DesyncPost(ClientSyncOpinion oldOpinion, string desyncMessage)
        {
            Desyncs++;
            pendingDesyncAt = Time.realtimeSinceStartup;
            LabHarness.LogEvent($"DESYNC #{Desyncs} tick={Find.TickManager?.TicksGame} timer={TickPatch.Timer} opinion={oldOpinion?.startTick} msg={desyncMessage}");
            // The mood trace of the ticks before the desync must be on disk before the peer rejoins or quits.
            LabMoodTrace.Flush();
            if (oldOpinion != null) LabTraceArchive.RequestDump(oldOpinion.startTick);
            if (LabRunOptions.IsPlayMode) LabPlay.RequestReplay(LabHarness.Role + Desyncs);
        }

        /// <summary>Writes <role>_summary.txt and quits the game. Only the first call acts.</summary>
        internal static void Finish(string reason)
        {
            if (finished) return;
            finished = true;
            var summary = new StringBuilder();
            summary.AppendLine($"role={LabHarness.Role}");
            summary.AppendLine($"reason={reason}");
            summary.AppendLine($"played_ticks={LabScenarioRunner.PlayedTicks ?? -1}");
            summary.AppendLine($"desyncs={Desyncs}");
            summary.AppendLine($"errors={LabLogRecorder.Errors}");
            summary.AppendLine($"unique_errors={LabLogRecorder.UniqueErrors}");
            summary.AppendLine($"warnings={LabLogRecorder.Warnings}");
            summary.AppendLine($"real_seconds={Time.realtimeSinceStartup - startReal:F0}");
            File.WriteAllText(Path.Combine(LabHarness.RunDir, LabHarness.Role + "_summary.txt"), summary.ToString());
            LabHarness.LogEvent("FINISH " + reason);
            Application.Quit();
        }
    }
}
