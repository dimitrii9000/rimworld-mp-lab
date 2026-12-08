// Scenarios "threadedharmonypatch" and "threadedharmonypatchwithoutlockfix". Client 1 patches methods on a second thread
// while the game collects desync traces. Multiplayer's MpUtil.GetOriginalFromHarmonyReplacement reads the Harmony patch
// table without a lock, so this can throw or desync. "threadedharmonypatchwithoutlockfix" first removes the fix of the
// sync-fix mod (-labsyncfixharmonyid).
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Multiplayer.Client;

namespace MpLab
{
    public static class LabScenarioThreadedHarmonyPatch
    {
        const string PatchHarmonyId = LabHarness.HarmonyIdPrefix + ".race";
        const int PauseBetweenPatchesMs = 2, RoundsPerLogLine = 100;
        static bool racing;

        public static void StartRace(bool removeFix)
        {
            if (racing || !LabHarness.IsFirstClient) return;
            racing = true;
            if (removeFix) RemoveSyncFix();
            new Thread(PatchInLoop) { IsBackground = true }.Start();
        }

        static void RemoveSyncFix()
        {
            string fixOwner = SyncFixModHooks.HarmonyId;
            if (fixOwner == null) { LabHarness.LogEvent("RACE without lock fix: -labsyncfixharmonyid is not given. No fix is removed."); return; }
            var lookup = AccessTools.Method(typeof(MpUtil), nameof(MpUtil.GetOriginalFromHarmonyReplacement));
            new Harmony(PatchHarmonyId + ".unpatch").Unpatch(lookup, HarmonyPatchType.Prefix, fixOwner);
            LabHarness.LogEvent("RACE lock fix removed");
        }

        // Client 1 patches only these methods, because they never run. A patch on a tick or synced method of client 1 alone
        // gives a false desync (LabHarness.ApplyEveryPeerPatches).
        static class PatchTargets
        {
            static int Target0(int value) => value + 0;
            static int Target1(int value) => value + 1;
            static int Target2(int value) => value + 2;
            static int Target3(int value) => value + 3;
            static int Target4(int value) => value + 4;
            static int Target5(int value) => value + 5;
            static int Target6(int value) => value + 6;
            static int Target7(int value) => value + 7;
            static int Target8(int value) => value + 8;
            static int Target9(int value) => value + 9;
            static int Target10(int value) => value + 10;
            static int Target11(int value) => value + 11;
        }

        static void PatchInLoop()
        {
            var harmony = new Harmony(PatchHarmonyId);
            const BindingFlags all = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var targets = typeof(PatchTargets).GetMethods(all).ToList();
            var postfix = new HarmonyMethod(typeof(LabScenarioThreadedHarmonyPatch), nameof(DoNothing));
            int patched = 0;
            // Harmony can patch every target, so only the race with the main thread can throw here.
            try
            {
                for (int round = 1; ; round++)
                {
                    foreach (var method in targets) { harmony.Patch(method, postfix: postfix); patched++; Thread.Sleep(PauseBetweenPatchesMs); }
                    if (round % RoundsPerLogLine == 0) LabHarness.LogEvent("RACE patched " + patched);
                    harmony.UnpatchAll(PatchHarmonyId);
                }
            }
            catch (System.Exception e) { LabHarness.LogEvent("RACE stopped after " + patched + " patches: " + e); }
        }

        public static void DoNothing() { }
    }
}
