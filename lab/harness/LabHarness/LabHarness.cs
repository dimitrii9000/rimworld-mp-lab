// The lab harness: a test-only mod that drives automated Multiplayer desync tests.
// It acts only with "-lab", and on an arbiter that a lab host starts (MPLAB_ARGS holds -labout). Never ship it in a player modpack.
// The arguments are in docs/lab-reference.md.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Multiplayer.Client;
using UnityEngine;
using Verse;

namespace MpLab
{
    [StaticConstructorOnStartup]
    public static class LabHarness
    {
        // lab/tools/LabCommon.ps1 keeps a copy of this text. The runners wait in host_events.log for this text followed by True.
        public const string HostStartedMarker = "HOST programmatic=";

        // The role names. A client role is ClientRolePrefix + its number. The runners pass the same names (lab/tools/Run-*.ps1).
        internal const string HostRole = "host", ClientRolePrefix = "client", ArbiterRole = "arbiter";
        public const string FirstClientRole = ClientRolePrefix + "1";

        // Every Harmony id of the harness starts with this text. LabProf skips the patches of these ids.
        internal const string HarmonyIdPrefix = "mplab.harness";

        // Multiplayer keeps at most 30 unmatched opinions of one side (SyncCoordinator.MaxBacklog, a constant in its IL).
        // At lab speed one side can run more than 30 opinions ahead. Multiplayer then drops opinions before it compares them.
        const int MultiplayerOpinionBacklog = 30, LabOpinionBacklog = 60000;

        static readonly object eventLogLock = new object();
        static int commandLogFailures, rejoinSessions;

        public static int SentCommands;

        public static string RunDir { get; private set; }
        public static string Role { get; private set; }
        public static bool IsHost { get; private set; }
        public static bool IsFirstClient => Role == FirstClientRole;
        /// <summary>Returns the number of rejoins of this peer so far.</summary>
        public static int Session => rejoinSessions;

        /// <summary>Returns the same map on every peer, in the host step and in a line builder. HomeMap does not read
        /// Faction.OfPlayer, because Multiplayer changes it with multifaction.</summary>
        public static Map HomeMap => Find.Maps.Where(IsHomeMapCandidate).OrderBy(map => map.uniqueID).FirstOrDefault();

        static bool IsHomeMapCandidate(Map map) => map.Parent != null && map.Parent.def.canBePlayerHome && map.ParentFaction != null && map.ParentFaction.def.isPlayer;

        /// <summary>Returns the game tick for a log line, -1 outside a game.</summary>
        internal static int GameTickForLog => Current.Game != null ? Find.TickManager.TicksGame : -1;

        static string EventLogPath => Path.Combine(RunDir, Role + "_events.log");

        static LabHarness()
        {
            bool isArbiter = LabArgs.IsLabArbiter;
            if (!isArbiter && !LabArgs.IsLabInstance) return;
            Role = LabArgs.Role;
            RunDir = LabArgs.RunDir;
            IsHost = LabArgs.Has("labhost");
            LabRunOptions.Read();
            if (isArbiter) { LabArbiterRecorder.StartAllRecorders(); return; }
            CreateRunFolderAndEventLog();
            LogEvent($"START role={Role} host={IsHost} arbiter={LabRunOptions.HasArbiter} async={LabRunOptions.IsAsyncTime} mf={LabRunOptions.IsMultifaction} "
                + $"mapupdate={LabRunOptions.IsMapUpdateOn} ticks={LabRunOptions.RunTicks} speed={LabRunOptions.Speed} mods={LoadedModManager.RunningModsListForReading.Count}");
            foreach (string problem in LabArgs.Problems) LogEvent("ARGS " + problem);
            LabFuzz.Init(GenText.StableStringHash(Role + LabRunOptions.Seed));
            var harmony = new Harmony(HarmonyIdPrefix);
            var scenarioNames = LabArgs.GetNameList("labscenario");
            ApplyEveryPeerPatches(harmony, scenarioNames);
            ApplyInstancePatches(harmony);
            LabScenarios.Configure(scenarioNames);
        }

        /// <summary>Creates the run folder and an empty event log, and starts the error and warning counts.</summary>
        internal static void CreateRunFolderAndEventLog()
        {
            Directory.CreateDirectory(RunDir);
            File.WriteAllText(EventLogPath, "");
            LabLogRecorder.StartWritingToEventLog();
        }

        // A patched method is never inlined and can add a frame to the stacks of a desync trace.
        // So when one peer lacks a patch on a tick or synced method, the peers report a desync with equal random states.
        internal static void ApplyEveryPeerPatches(Harmony harmony, List<string> scenarioNames)
        {
            try { LabTraceArchive.Apply(harmony); LogEvent("TRACE archive active"); } catch (Exception e) { LogEvent("TRACE archive failed " + e); }
            try { LabStateDump.Init(); LabStateDump.Apply(harmony); } catch (Exception e) { LogEvent("STATEDUMP setup failed " + e); }
            // The CMD lines name the synced command that ran at each tick.
            harmony.Patch(AccessTools.Method(typeof(SyncUtil), nameof(SyncUtil.HandleCmd)), postfix: new HarmonyMethod(typeof(LabHarness), nameof(HandleCmdPost)));
            // The arbiter can also log a desync. While it catches up after the join, it compares its opinions with the last
            // opinions that the server sent with the world data (ServerLoadingState).
            harmony.Patch(AccessTools.Method(typeof(SyncCoordinator), nameof(SyncCoordinator.HandleDesync)), postfix: new HarmonyMethod(typeof(LabRunLoop), nameof(LabRunLoop.DesyncPost)));
            try { LabPerf.Apply(harmony); } catch (Exception e) { LogEvent("PERF setup failed " + e); }
            LabProf.Start();
            LabScenarios.ApplyTickPatches(harmony, scenarioNames);
            RegisterLabSync();
        }

        // The arbiter does not take these patches. They patch frame code, interface code and methods that call no
        // synced random number.
        static void ApplyInstancePatches(Harmony harmony)
        {
            bool isMapUpdateOn = LabRunOptions.IsMapUpdateOn;
            if (Application.isBatchMode)
            {
                try { LabHeadless.Apply(harmony, isMapUpdateOn); }
                catch (Exception e) { LogEvent("HEADLESS patch failure " + e); }
            }
            if (isMapUpdateOn)
            {
                try { LabMapUpdate.Apply(harmony, Role, IsHost); }
                catch (Exception e) { LogEvent("MAPUPDATE setup failed " + e); }
            }
            harmony.Patch(AccessTools.Method(typeof(Root), nameof(Root.Update)), postfix: new HarmonyMethod(typeof(LabRunLoop), nameof(LabRunLoop.RootUpdatePost)));
            // A lab instance never opens a URL or a folder on the desktop of the user.
            harmony.Patch(AccessTools.Method(typeof(Application), nameof(Application.OpenURL)), prefix: new HarmonyMethod(typeof(LabHarness), nameof(BlockPrefix)));
            var shellOpenDirectory = AccessTools.TypeByName("Verse.ShellOpenDirectory");
            var openDirectory = shellOpenDirectory != null ? AccessTools.Method(shellOpenDirectory, "Execute") : null;
            if (openDirectory != null) harmony.Patch(openDirectory, prefix: new HarmonyMethod(typeof(LabHarness), nameof(BlockPrefix)));
            // LabTraceArchive patches this method on every peer, so this transpiler adds no frame to a desync trace.
            // A peer that gets no opinions of another peer (ServerPlayingState.HandleDesyncCheck) never drops its own, so its list
            // would grow to LabOpinionBacklog.
            bool hasOpinionsOfAnotherPeer = !IsHost || LabRunOptions.HasArbiter;
            if (hasOpinionsOfAnotherPeer)
                harmony.Patch(AccessTools.Method(typeof(SyncCoordinator), nameof(SyncCoordinator.AddClientOpinionAndCheckDesync)), transpiler: new HarmonyMethod(typeof(LabHarness), nameof(BacklogTranspiler)));
            // Every rejoin starts a new state dump session, whoever starts it: the harness or the player.
            harmony.Patch(AccessTools.Method(typeof(Rejoiner), nameof(Rejoiner.DoRejoin)), prefix: new HarmonyMethod(typeof(LabHarness), nameof(RejoinPre)));
            // A fuzz click that changes the game but sends no command is an unsynced gizmo.
            int counted = 0;
            foreach (var method in typeof(Multiplayer.Client.Extensions).GetMethods(BindingFlags.Public | BindingFlags.Static))
                if (method.Name == nameof(Multiplayer.Client.Extensions.SendCommand)) { harmony.Patch(method, postfix: new HarmonyMethod(typeof(LabHarness), nameof(SendCommandPost))); counted++; }
            LogEvent($"FUZZ send-command counter on {counted} overloads");
            if (!LabRunOptions.IsPlayMode) return;
            try { LabPlay.Apply(harmony, !Application.isBatchMode); LogEvent("PLAY recording active"); }
            catch (Exception e) { LogEvent("PLAY setup failed " + e); }
        }

        // Multiplayer numbers the sync handlers in registration order, so every peer registers all lab sync methods at
        // startup, whatever the scenario.
        static void RegisterLabSync()
        {
            try
            {
                LabScenarios.RegisterSyncMethods();
                LabSyncHelpers.RegisterSync();
                LogEvent("SYNC lab sync methods registered");
            }
            catch (Exception e) { LogEvent("SYNC lab sync registration failed " + e); }
        }

        public static void LogEvent(string text)
        {
            var line = $"{DateTime.Now:HH:mm:ss} [{Role}] {text}";
            lock (eventLogLock) LabLogRecorder.AppendToFile(EventLogPath, line + "\n");
        }

        internal static void LogHostStarted(bool ok, string details) => LogEvent(HostStartedMarker + ok + " port=" + LabRunOptions.Port + details);

        /// <summary>Returns true when a rejoin started a session after the session that the caller saw last. It then stores the current session for the caller.</summary>
        internal static bool HasSessionChanged(ref int seenSession)
        {
            if (seenSession == rejoinSessions) return false;
            seenSession = rejoinSessions;
            return true;
        }

        static void SendCommandPost() => SentCommands++;

        static IEnumerable<CodeInstruction> BacklogTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var instruction in instructions)
            {
                bool isBacklogLimit = (instruction.opcode == OpCodes.Ldc_I4_S || instruction.opcode == OpCodes.Ldc_I4)
                                      && Convert.ToInt32(instruction.operand) == MultiplayerOpinionBacklog;
                if (isBacklogLimit) { instruction.opcode = OpCodes.Ldc_I4; instruction.operand = LabOpinionBacklog; }
                yield return instruction;
            }
        }

        static bool BlockPrefix() { LogEvent("BLOCKED url/folder open"); return false; }

        static void HandleCmdPost(SyncHandler __result)
        {
            if (__result == null) return;
            // An exception here would stop the synced command itself, so the postfix only logs it once.
            try { LogEvent($"CMD tick={Find.TickManager?.TicksGame} timer={TickPatch.Timer} handler={__result}"); }
            catch (Exception e) { if (commandLogFailures++ == 0) LogEvent("CMD log failed " + e.Message); }
        }

        static void RejoinPre()
        {
            rejoinSessions++;
            LogEvent($"REJOIN session={rejoinSessions}");
        }
    }
}
