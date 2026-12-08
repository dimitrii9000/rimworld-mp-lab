// The registry of the -labscenario names. A new scenario needs one Register line in the static constructor.
// -labscenario is a comma-separated list. Each name must equal a registered name.
// An exception in a start action, a new game setup, a host setup, a step or a host step fails a scenario. A call of Fail fails it too.
// Each failure logs "<TAG> FAIL <reason>" and stops the scenario.
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Verse;

namespace MpLab
{
    public static class LabScenarios
    {
        public const string Caravan = "caravan", Events = "events", EventsIncludingModded = "eventsincludingmodded", Shuttle = "shuttle",
            Roads = "roads", LateGame = "lategame", OpenMainTabs = "openmaintabs", BrowseWindowsWithGui = "browsewindowsgui",
            ThreadedHarmonyPatch = "threadedharmonypatch", ThreadedHarmonyPatchWithoutLockFix = "threadedharmonypatchwithoutlockfix",
            LifeLessonsPlayerActions = "lifelessonsplayeractions";

        // Skipped: the scenario stopped early without a failure, for example because its optional mod is not loaded.
        enum ScenarioState { Running, Skipped, Failed }

        sealed class Scenario
        {
            public string Name, LogTag;
            public Action Start;                         // once at startup, on the host and the clients
            public Action<LabNewGame.WorldOptions> NewGameSetup; // host only, before the world of a new colony is generated
            public Action<Map> HostSetup;                // host only, once before hosting. The join snapshot carries the result.
            public Action<int> Step;                     // (played ticks) every frame while the game is in sync, on the host and the clients
            public Action<Map, int> HostStep;            // (home map, played ticks) every frame while the game is in sync, on the host while it has a home map
            public Func<bool> IsGoalReached;             // the goal: the host ends the run when it is reached or when the scenario fails
            // Once at startup, on every peer, though the arbiter runs no scenario step (LabHarness.ApplyEveryPeerPatches says why).
            public Action<Harmony> TickPatches;
            public Action RegisterSync;                  // once at startup, on every peer, for every registered scenario
            public ScenarioState State;
        }

        // In registration order. RegisterSyncMethods registers the sync methods in this order.
        static readonly List<Scenario> registry = new List<Scenario>();
        static readonly List<Scenario> active = new List<Scenario>();

        // The Life Lessons scenario lives in MpLabHarness.LL.dll (lab/harness/LabHarnessLL/LabHarnessLL.csproj).
        static readonly LabOptionalModScenario lifeLessons = new LabOptionalModScenario(LifeLessonsPlayerActions, "MpLab.LabScenarioLL", "Life Lessons");

        static LabScenarios()
        {
            Register(Caravan, "CARAVAN", newGameSetup: LabScenarioCaravan.SetUpNewGame, hostStep: LabScenarioCaravan.HostStep, isGoalReached: () => LabScenarioCaravan.IsGoalReached,
                tickPatches: LabScenarioCaravan.ApplyTickPatches);
            Register(Events, "EVENTS", start: LabScenarioEvents.Configure, hostStep: LabScenarioEvents.HostStep, registerSync: LabScenarioEvents.RegisterSync);
            Register(EventsIncludingModded, "EVENTS", start: LabScenarioEvents.Configure, hostStep: LabScenarioEvents.HostStep, registerSync: LabScenarioEvents.RegisterSync);
            Register(Shuttle, "SHUTTLE", hostStep: LabScenarioShuttle.HostStep, tickPatches: LabScenarioShuttle.ApplyTickPatches, registerSync: LabScenarioShuttle.RegisterSync);
            Register(Roads, "ROADS", start: LabScenarioRoads.SkipWhenUnavailable, hostStep: LabScenarioRoads.HostStep, tickPatches: LabScenarioRoads.ApplyTickPatches,
                registerSync: LabScenarioRoads.RegisterSync);
            Register(LateGame, "LATEGAME", hostSetup: LabScenarioLateGame.Setup);
            Register(OpenMainTabs, "TAB", step: LabScenarioTabs.StepTabs);
            Register(BrowseWindowsWithGui, "GUI", step: LabScenarioTabs.StepGui);
            Register(ThreadedHarmonyPatch, "RACE", step: _ => LabScenarioThreadedHarmonyPatch.StartRace(removeFix: false));
            Register(ThreadedHarmonyPatchWithoutLockFix, "RACE", step: _ => LabScenarioThreadedHarmonyPatch.StartRace(removeFix: true));
            Register(LifeLessonsPlayerActions, "LLSCEN", start: lifeLessons.Start, hostStep: lifeLessons.HostStep, tickPatches: lifeLessons.ApplyTickPatches);
        }

        static void Register(string name, string logTag, Action start = null, Action<LabNewGame.WorldOptions> newGameSetup = null, Action<Map> hostSetup = null,
            Action<int> step = null, Action<Map, int> hostStep = null, Func<bool> isGoalReached = null, Action<Harmony> tickPatches = null, Action registerSync = null)
        {
            registry.Add(new Scenario
            {
                Name = name, LogTag = logTag, Start = start, NewGameSetup = newGameSetup, HostSetup = hostSetup, Step = step, HostStep = hostStep,
                IsGoalReached = isGoalReached, TickPatches = tickPatches, RegisterSync = registerSync,
            });
        }

        static Scenario FindRegistered(string name) => registry.FirstOrDefault(scenario => scenario.Name == name);

        // Two names with one sync action register it once.
        public static void RegisterSyncMethods()
        {
            foreach (var registerSync in registry.Select(scenario => scenario.RegisterSync).Where(action => action != null).Distinct())
                registerSync();
        }

        public static void ApplyTickPatches(Harmony harmony, List<string> names)
        {
            foreach (string name in names.Distinct())
            {
                var scenario = FindRegistered(name);
                if (scenario?.TickPatches == null) continue;
                try { scenario.TickPatches(harmony); }
                catch (Exception e) { LabHarness.LogEvent($"{scenario.LogTag} tick patch failed {e.Message}"); }
            }
        }

        /// <summary>Activates the named scenarios and runs their start actions. Logs every unknown name.</summary>
        public static void Configure(List<string> names)
        {
            foreach (string name in names.Distinct())
            {
                var scenario = FindRegistered(name);
                if (scenario == null)
                {
                    LabHarness.LogEvent($"SCENARIO unknown name '{name}'. Known names: {string.Join(", ", registry.Select(s => s.Name))}");
                    continue;
                }
                active.Add(scenario);
            }
            if (active.Count > 0) LabHarness.LogEvent("SCENARIO active: " + string.Join(",", active.Select(s => s.Name)));
            foreach (var scenario in active)
            {
                if (scenario.Start == null) continue;
                try { scenario.Start(); }
                catch (Exception e) { Fail(scenario, "start failed " + e); }
            }
        }

        /// <summary>Returns true when the scenario was given in -labscenario and still runs.</summary>
        public static bool IsActive(string name) => active.Any(s => s.Name == name && s.State == ScenarioState.Running);

        /// <summary>Stops a scenario without a failure. The run and the other scenarios go on.</summary>
        public static void Skip(string name, string reason)
        {
            foreach (var scenario in active)
                if (scenario.Name == name) Skip(scenario, reason);
        }

        /// <summary>Marks a scenario as failed and stops it.</summary>
        public static void Fail(string name, string reason)
        {
            foreach (var scenario in active)
                if (scenario.Name == name) Fail(scenario, reason);
        }

        static void Skip(Scenario scenario, string reason)
        {
            if (scenario.State != ScenarioState.Running) return;
            scenario.State = ScenarioState.Skipped;
            LabHarness.LogEvent($"{scenario.LogTag} skipped: {reason}");
        }

        static void Fail(Scenario scenario, string reason)
        {
            if (scenario.State != ScenarioState.Running) return;
            scenario.State = ScenarioState.Failed;
            LabHarness.LogEvent($"{scenario.LogTag} FAIL {reason}");
        }

        /// <summary>Lets every active scenario change the world options of a new colony before the host generates the world.</summary>
        public static void RunNewGameSetup(LabNewGame.WorldOptions world)
        {
            foreach (var scenario in active)
            {
                if (scenario.NewGameSetup == null || scenario.State != ScenarioState.Running) continue;
                try { scenario.NewGameSetup(world); }
                catch (Exception e) { Fail(scenario, "new game setup exception " + e); }
            }
        }

        /// <summary>Runs the host setup of every active scenario before the host starts the server.</summary>
        public static void RunHostSetup(Map map)
        {
            foreach (var scenario in active)
            {
                if (scenario.HostSetup == null || scenario.State != ScenarioState.Running) continue;
                try { scenario.HostSetup(map); }
                catch (Exception e) { Fail(scenario, "host setup exception " + e); }
            }
        }

        public static void RunSteps(bool isHost, int playedTicks)
        {
            var homeMap = isHost ? LabHarness.HomeMap : null;
            foreach (var scenario in active)
            {
                if (scenario.State != ScenarioState.Running) continue;
                // Scenario steps run like interface code, so they must not change the synced random sequence.
                Rand.PushState();
                try
                {
                    scenario.Step?.Invoke(playedTicks);
                    if (homeMap != null) scenario.HostStep?.Invoke(homeMap, playedTicks);
                }
                catch (Exception e) { Fail(scenario, "exception " + e); }
                finally { Rand.PopState(); }
            }
        }

        /// <summary>Returns true when a running scenario with a goal has reached it.</summary>
        public static bool IsAnyScenarioGoalReached()
        {
            foreach (var scenario in active)
                if (scenario.IsGoalReached != null && scenario.State == ScenarioState.Running && scenario.IsGoalReached()) return true;
            return false;
        }

        /// <summary>Returns true when a scenario with a goal failed. Such a scenario can never reach its goal.</summary>
        public static bool IsAnyScenarioFailed() => active.Any(s => s.IsGoalReached != null && s.State == ScenarioState.Failed);
    }
}
