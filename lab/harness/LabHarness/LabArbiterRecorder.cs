// The arbiter of a lab host only records. It sends no command and runs no scenario step.
using System;
using HarmonyLib;
using Multiplayer.Client;
using UnityEngine;
using Verse;

namespace MpLab
{
    public static class LabArbiterRecorder
    {
        internal static void StartAllRecorders()
        {
            try
            {
                LabHarness.CreateRunFolderAndEventLog();
                LabHarness.LogEvent($"START role={LabHarness.ArbiterRole} (passive) mods={LoadedModManager.RunningModsListForReading.Count}");
                var harmony = new Harmony(LabHarness.HarmonyIdPrefix + ".arbiter");
                LabHarness.ApplyEveryPeerPatches(harmony, LabArgs.GetNameList("labscenario"));
                harmony.Patch(AccessTools.Method(typeof(Root), nameof(Root.Update)), postfix: new HarmonyMethod(typeof(LabArbiterRecorder), nameof(UpdatePost)));
            }
            catch (Exception e) { Log.Warning("[MpLab] arbiter recorder failed: " + e); }
        }

        static void UpdatePost()
        {
            float now = Time.realtimeSinceStartup;
            LabRunLoop.RunEveryPeerFrameWork(now);
            if (Current.Game == null || !LabRunLoop.IsStatusDue(now)) return;
            try { LabRunLoop.LogStatus(now, Find.TickManager.TicksGame, $"timer={TickPatch.Timer}", ""); }
            catch (Exception e) { LabHarness.LogEvent("STATUS failed " + e.Message); }
        }
    }
}
