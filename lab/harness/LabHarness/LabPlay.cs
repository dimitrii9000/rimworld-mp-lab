// Run-Play.ps1 starts every instance with -labplay. The harness then sends no votes, no fuzz clicks and no rejoins, and it never quits the game.
// It records the interface actions of the player and the errors with stacks. After a desync, the host saves a replay.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Multiplayer.Client;
using Multiplayer.Client.Desyncs;
using RimWorld;
using UnityEngine;
using Verse;
using MP = Multiplayer.Client.Multiplayer;

namespace MpLab
{
    public static class LabPlay
    {
        const int MaxIdReads = 3000, MaxLoggedIdStacks = 150, StackFramesShown = 9;
        static readonly HashSet<string> idSeen = new HashSet<string>();
        static int idCount;

        public static void Apply(Harmony harmony, bool ui)
        {
            LabLogRecorder.OpenErrorFile(Path.Combine(LabHarness.RunDir, LabHarness.Role + "_errors.txt"));
            // GetNextID runs in the tick, but it calls no synced random number, so it is never in the stack of a desync trace.
            PatchPostfix(harmony, AccessTools.Method(typeof(UniqueIDsManager), "GetNextID"), nameof(IdPost));
            var doRejoinMethod = AccessTools.Method(typeof(Rejoiner), nameof(Rejoiner.DoRejoin));
            if (doRejoinMethod != null) harmony.Patch(doRejoinMethod, prefix: new HarmonyMethod(typeof(LabPlay), nameof(RejoinPre)));
            if (!ui) return;
            PatchPostfix(harmony, AccessTools.Method(typeof(WindowStack), nameof(WindowStack.Add)), nameof(WindowPost));
            PatchPostfix(harmony, AccessTools.Method(typeof(Command_Action), nameof(Command_Action.ProcessInput)), nameof(CommandPost));
            PatchPostfix(harmony, AccessTools.Method(typeof(Command_Toggle), nameof(Command_Toggle.ProcessInput)), nameof(CommandPost));
            PatchPostfix(harmony, AccessTools.Method(typeof(DesignatorManager), nameof(DesignatorManager.Select)), nameof(DesignatorPost));
            PatchPostfix(harmony, AccessTools.Method(typeof(FloatMenuOption), nameof(FloatMenuOption.Chosen)), nameof(FloatPost));
            PatchPostfix(harmony, AccessTools.Method(typeof(MainTabsRoot), nameof(MainTabsRoot.SetCurrentTab)), nameof(TabPost));
            PatchPostfix(harmony, AccessTools.Method(typeof(Selector), nameof(Selector.Select)), nameof(SelectPost));
            PatchPostfix(harmony, AccessTools.Method(typeof(Widgets), "ButtonTextWorker"), nameof(ButtonPost));
            PatchPostfix(harmony, AccessTools.PropertySetter(typeof(Game), nameof(Game.CurrentMap)), nameof(MapPost));
            var gui = AccessTools.Method(typeof(UIRoot), nameof(UIRoot.UIRootOnGUI));
            harmony.Patch(gui, prefix: new HarmonyMethod(typeof(LabPlay), nameof(GuiPre)) { priority = Priority.First });
        }

        static void PatchPostfix(Harmony harmony, System.Reflection.MethodBase method, string postfix)
        {
            if (method == null) { LabHarness.LogEvent("PLAY patch target missing for " + postfix); return; }
            try { harmony.Patch(method, postfix: new HarmonyMethod(typeof(LabPlay), postfix)); } catch (Exception e) { LabHarness.LogEvent("PLAY patch failed " + postfix + " " + e.Message); }
        }

        static string FormatTick => "t=" + LabHarness.GameTickForLog;
        static void LogUiAction(string action) => LabHarness.LogEvent("UI " + FormatTick + " " + action);

        static void WindowPost(Window window) { if (window != null && !(window is ImmediateWindow)) LogUiAction("window " + window.GetType().FullName); }
        static void CommandPost(Command __instance) => LogUiAction("gizmo " + __instance.GetType().Name + " '" + __instance.defaultLabel + "'");
        static void DesignatorPost(Designator des) { if (des != null) LogUiAction("designator " + des.GetType().FullName + " '" + des.Label + "'"); }
        static void FloatPost(FloatMenuOption __instance) => LogUiAction("menu '" + __instance.Label + "'");
        static void TabPost(MainButtonDef tab) => LogUiAction("tab " + (tab?.defName ?? "none"));
        static void SelectPost(object obj) => LogUiAction("select " + obj);
        static void MapPost() => LogUiAction("map " + Find.CurrentMap?.uniqueID);
        static void ButtonPost(string label, object __result) { if (__result != null && Convert.ToInt32(__result) != 0 && Event.current != null && Event.current.type == EventType.MouseUp) LogUiAction("button '" + label + "'"); }

        static void GuiPre()
        {
            var currentEvent = Event.current;
            if (currentEvent == null) return;
            if (currentEvent.type == EventType.MouseDown)
            {
                string cell = "";
                // This prefix runs before the interface of the player. A failed cell read must not break the interface.
                try { if (Current.ProgramState == ProgramState.Playing && Find.CurrentMap != null && !RimWorld.Planet.WorldRendererUtility.WorldRendered) cell = " cell=" + UI.MouseCell(); }
                catch (Exception) { cell = " cell=?"; }
                LogUiAction("mouse" + currentEvent.button + " " + UI.MousePositionOnUIInverted + cell);
            }
            else if (currentEvent.type == EventType.KeyDown && currentEvent.keyCode != KeyCode.None) LogUiAction("key " + currentEvent.keyCode);
        }

        static void IdPost(int __result)
        {
            if (idCount > MaxIdReads || !IsRunningInInterfaceCode()) return;
            idCount++;
            string stackTrace = ShortenStackTrace(Environment.StackTrace);
            lock (idSeen) if (idSeen.Count < MaxLoggedIdStacks && idSeen.Add(stackTrace)) LabHarness.LogEvent("UIID " + FormatTick + " id=" + __result + " from " + stackTrace);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool IsRunningInInterfaceCode() => MP.Client != null && MP.InInterface;

        // Returns the frames of a stack trace as "Type.Method < Type.Method", without the frames of the recorder itself.
        static string ShortenStackTrace(string stackTrace)
        {
            var frames = stackTrace.Split('\n').Select(line => line.Trim()).Where(line => line.StartsWith("at ") && !line.Contains("LabPlay") && !line.Contains("Environment.") && !line.Contains("UniqueIDsManager"))
                .Select(ShortenStackFrame);
            return string.Join(" < ", frames.Take(StackFramesShown));
        }

        static string ShortenStackFrame(string line)
        {
            string frame = line.Substring("at ".Length);
            int argumentsStart = frame.IndexOf('(');
            return (argumentsStart > 0 ? frame.Substring(0, argumentsStart) : frame).Replace("(wrapper dynamic-method) MonoMod.Utils.DynamicMethodDefinition.", "");
        }

        // Multiplayer's desync window writes the report some seconds after the desync. A rejoin before that loses the report, so save it here.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void RejoinPre()
        {
            try
            {
                foreach (var window in Find.WindowStack.Windows.ToList())
                {
                    if (!(window is DesyncedWindow desynced) || desynced.infoWritten) continue;
                    desynced.desyncInfo.Save(desynced.hostInfo);
                    desynced.infoWritten = true;
                    LabHarness.LogEvent("PLAY desync report saved before rejoin");
                }
                LabHarness.LogEvent("PLAY rejoin requested by the player");
            }
            catch (Exception e) { LabHarness.LogEvent("PLAY report save failed " + e); }
        }

        // A peer asks the host for a replay of the whole session: the last join point and all commands (replayreq_<name>.txt).
        static readonly LabRunFolderRequests replayRequests = new LabRunFolderRequests("replayreq");

        public static void RequestReplay(string replayName) => replayRequests.Post(replayName);

        /// <summary>Saves the session replay of each new replay request. Only the host calls it.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void PollHost()
        {
            foreach (string requestName in replayRequests.TakeNewRequests())
            {
                string name = "session_" + requestName;
                Autosaving.SaveGameToFile_Overwrite(name, true);
                LabHarness.LogEvent("PLAY session replay saved " + name + " " + FormatTick);
            }
        }
    }
}
