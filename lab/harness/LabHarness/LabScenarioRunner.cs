// The bot run of a lab instance after the game starts: the speed votes, the scenario steps, the fuzz clicks, the rejoins,
// the status lines and the end conditions of the host.
using RimWorld;
using UnityEngine;
using Verse;
using Multiplayer.Client;
using Multiplayer.Common;
using MP = Multiplayer.Client.Multiplayer;

namespace MpLab
{
    public static class LabScenarioRunner
    {
        const float VoteIntervalSeconds = 3f;
        // Multiplayer writes the desync report about 5 s after the desync. The automatic rejoin waits longer.
        const float RejoinAfterDesyncSeconds = 12f;
        // A client without a server gets this much time to come back after a rejoin before it ends the run.
        const float DisconnectGraceSeconds = 180f;
        // No fuzz in the first played ticks, while the colonists take their first jobs.
        const int FuzzWarmupTicks = 600;
        // A client that is more timer ticks than this behind the server is catching up.
        const int CatchUpTimerTicks = 1000;

        static bool wasInGame;
        // The game tick at which the run started. Null until every peer plays.
        static int? startTick;
        static float lastVote, lastFuzz;
        // The real time of the last rejoin.
        static float? lastRejoinAt;
        static int forcedRejoins;

        /// <summary>Returns the ticks since every peer played, or null before that and without a game.</summary>
        internal static int? PlayedTicks => startTick.HasValue && Current.Game != null ? Find.TickManager.TicksGame - startTick.Value : (int?)null;

        internal static void Step(float now)
        {
            bool isHost = LabHarness.IsHost;
            if (MP.Client == null || MP.game == null)
            {
                if (!isHost && wasInGame && IsRejoinGraceOver(now)) LabRunLoop.Finish(FinishReason.Disconnected);
                return;
            }
            wasInGame = true;
            int tick = Find.TickManager.TicksGame;
            if (!startTick.HasValue && !TryStartRun(now, tick)) return;
            int played = PlayedTicks.Value;

            // Every instance votes for its own target speed.
            if (now - lastVote > VoteIntervalSeconds) { lastVote = now; VoteSpeed(LabRunOptions.Speed); }
            if (LabRunLoop.IsInSync()) LabScenarios.RunSteps(isHost, played);
            if (IsFuzzDue(now, played)) RunFuzz(now);
            if (StepRejoin(now, played)) return;
            if (LabRunLoop.IsStatusDue(now))
                LabRunLoop.LogStatus(now, tick, $"played={played}", $"colonists={PawnsFinder.AllMaps_FreeColonists.Count}");
            if (!isHost) return;
            if (played >= LabRunOptions.RunTicks) LabRunLoop.Finish(FinishReason.TicksDone);
            else if (LabScenarios.IsAnyScenarioFailed()) LabRunLoop.Finish(FinishReason.ScenarioFailed);
            else if (LabScenarios.IsAnyScenarioGoalReached()) LabRunLoop.Finish(FinishReason.ScenarioDone);
        }

        // Waits until every peer plays, not only connects. A slow client cannot catch up with a host that already runs at speed 4.
        static bool TryStartRun(float now, int tick)
        {
            if (LabHarness.IsHost && CountPlayingPlayers() < LabRunOptions.ExpectedPlayers)
            {
                if (now - lastVote > VoteIntervalSeconds) { lastVote = now; VoteSpeed(0); }
                return false;
            }
            startTick = tick;
            LabRunLoop.StartTpsMeasure(now, tick);
            LabHarness.LogEvent($"INGAME tick={tick} players={LabRunLoop.CountPlayers()}");
            return true;
        }

        static bool IsRejoinGraceOver(float now) => !lastRejoinAt.HasValue || now - lastRejoinAt.Value > DisconnectGraceSeconds;

        // No fuzz while a client catches up after a rejoin, because a player cannot click behind Multiplayer's "simulating" window.
        // A click on the old state that the client resimulates reaches the server many seconds late, for example a stale "force leave".
        static bool IsCatchingUp() => TickPatch.Simulating || TickPatch.tickUntil - TickPatch.Timer > CatchUpTimerTicks;

        static bool IsFuzzDue(float now, int played) =>
            LabRunOptions.FuzzEverySeconds > 0 && now - lastFuzz > LabRunOptions.FuzzEverySeconds && played > FuzzWarmupTicks && LabRunLoop.IsInSync() && !IsCatchingUp();

        static void RunFuzz(float now)
        {
            lastFuzz = now;
            Rand.PushState();
            try
            {
                if (LabHarness.IsHost) LabFuzz.CloseStaleSessions(LabScenarios.IsActive(LabScenarios.Caravan));
                LabFuzz.Step(LabRunOptions.IsFuzzModOnly);
            }
            finally { Rand.PopState(); }
        }

        // Returns true when this client reached its next forced rejoin mark. A desync after a forced rejoin means that save or load changes some state.
        static bool IsForcedRejoinDue(int played)
        {
            var marks = LabRunOptions.ForcedRejoinMarks;
            return !LabHarness.IsHost && forcedRejoins < marks.Count && !LabRunLoop.IsDesyncPending && played >= marks[forcedRejoins];
        }

        // Returns true when this client starts a rejoin now.
        static bool StepRejoin(float now, int played)
        {
            bool isDesyncRejoinDue = LabRunLoop.TakeDesyncOlderThan(now, RejoinAfterDesyncSeconds) && LabRunOptions.IsRejoinAfterDesync && !LabHarness.IsHost;
            if (isDesyncRejoinDue) { LabHarness.LogEvent("REJOIN requested"); lastRejoinAt = now; Rejoiner.DoRejoin(); return true; }
            if (!IsForcedRejoinDue(played)) return false;
            forcedRejoins++;
            LabHarness.LogEvent($"FORCED REJOIN #{forcedRejoins} at tick={Find.TickManager.TicksGame} played={played}");
            lastRejoinAt = now;
            // Do not reset startTick. It is a game tick, so it stays valid in the save that the client loads.
            Rejoiner.DoRejoin();
            return true;
        }

        // Prepatcher scans this type before Multiplayer.dll loads, so this method has no lambda over Multiplayer types (docs/lab-reference.md).
        static int CountPlayingPlayers()
        {
            var players = MP.session?.players;
            if (players == null) return 0;
            int count = 0;
            for (int i = 0; i < players.Count; i++) if (players[i].status == PlayerStatus.Playing) count++;
            return count;
        }

        static void VoteSpeed(int targetSpeed)
        {
            var vote = (TimeVote)Mathf.Clamp(targetSpeed, 0, 4);
            var connection = MP.Client;
            if (connection == null) return;
            connection.SendCommand(CommandType.TimeSpeedVote, ScheduledCommand.Global, (byte)vote, MP.AsyncWorldTime.TickableId);
            foreach (var map in Find.Maps)
                connection.SendCommand(CommandType.TimeSpeedVote, ScheduledCommand.Global, (byte)vote, map.uniqueID);
        }
    }
}
