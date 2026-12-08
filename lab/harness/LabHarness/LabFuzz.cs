// -labfuzz: the fuzz bot clicks gizmos like a player. A mod gizmo that changes the game without a synced command then shows
// up as a desync or as a FUZZ-NOCMD line.
using System;
using System.Collections.Generic;
using System.Linq;
using Multiplayer.Client;
using Multiplayer.Client.Persistent;
using RimWorld;
using UnityEngine;
using Verse;

namespace MpLab
{
    public static class LabFuzz
    {
        const int AttemptsPerStep = 6;
        const int MaxStackChars = 1500;
        const float StaleSessionSeconds = 6f, SessionRetrySeconds = 30f;
        // Labels of gizmos and menu options that open a web page or a folder.
        static readonly string[] ExternalLinkWords = { "wiki", "website", "discord", "patreon", "folder" };
        // Labels of gizmos that end the test early.
        static readonly string[] RunEndingWords = { "launch", "self-destruct", "detonate", "banish", "release" };
        static readonly string[] CloseMethods = { "Cancel", "CancelSplittingSession", "Remove" };

        static System.Random random;
        static readonly Dictionary<string, int> timesPressed = new Dictionary<string, int>();
        static readonly HashSet<string> gizmoStackLogged = new HashSet<string>();
        static readonly Dictionary<int, float> sessionSeen = new Dictionary<int, float>();

        public static void Init(int seed) { random = new System.Random(seed); }

        // Returns the delegate that a click on the gizmo calls, or null for a gizmo without such a delegate.
        static Delegate GetGizmoDelegate(Gizmo gizmo) =>
            gizmo is Command_Action action ? (Delegate)action.action : gizmo is Command_Toggle toggle ? toggle.toggleAction : null;

        // Returns "Type.Method" of the delegate that the gizmo calls, or null for a gizmo without such a delegate.
        static string DescribeGizmoDelegate(Command gizmo)
        {
            var handler = GetGizmoDelegate(gizmo);
            return handler == null ? null : handler.Method.DeclaringType.FullName + "." + handler.Method.Name;
        }

        static string DescribeGizmoOrigin(Command gizmo) => DescribeGizmoDelegate(gizmo) ?? gizmo.GetType().FullName;

        // The key of the "pressed least often" count separates gizmos without a delegate by their label.
        static string MakeUsageKey(Command gizmo) => DescribeGizmoDelegate(gizmo) ?? gizmo.GetType().FullName + ":" + gizmo.defaultLabel;

        static bool IsModAssembly(System.Reflection.Assembly assembly) =>
            assembly != typeof(Thing).Assembly && assembly != typeof(LabFuzz).Assembly && !assembly.GetName().Name.StartsWith("Multiplayer") && !assembly.GetName().Name.StartsWith("Unity");

        static bool IsModGizmo(Gizmo gizmo)
        {
            var handler = GetGizmoDelegate(gizmo);
            return IsModAssembly(gizmo.GetType().Assembly) || handler != null && IsModAssembly(handler.Method.DeclaringType.Assembly);
        }

        static bool IsFuzzTarget(Thing thing) =>
            thing.Spawned && (thing.Faction == Faction.OfPlayer || thing is Pawn pawn && pawn.IsColonist) && !(thing is Blueprint) && !(thing is Frame);

        static bool IsDevLabel(string label) => (label ?? "").ToLowerInvariant().StartsWith("dev:");

        // Multiplayer sessions (load cargo, transporter loading, trade, rituals) pause their map until the player closes the dialog.
        // A player always closes it. The bot does not, so the host cancels a session that stays open, through its synced cancel method.
        public static void CloseStaleSessions(bool keepCaravanSessions)
        {
            float now = Time.realtimeSinceStartup;
            foreach (var map in Find.Maps)
            {
                var manager = Multiplayer.API.MP.GetLocalSessionManager(map);
                if (manager == null) continue;
                foreach (var session in manager.AllSessions.ToList())
                {
                    if (keepCaravanSessions && (session is CaravanFormingSession || session is MpTradeSession)) continue;
                    int key = session.SessionId;
                    if (!sessionSeen.TryGetValue(key, out float first)) { sessionSeen[key] = now; continue; }
                    if (now - first < StaleSessionSeconds) continue;
                    sessionSeen[key] = now + SessionRetrySeconds;
                    CloseSession(session, key);
                }
            }
        }

        static void CloseSession(object session, int key)
        {
            string typeName = session.GetType().Name;
            bool closed = false;
            foreach (var name in CloseMethods)
            {
                var method = HarmonyLib.AccessTools.Method(session.GetType(), name, Type.EmptyTypes);
                if (method == null || method.IsStatic) continue;
                try { method.Invoke(session, null); closed = true; LabHarness.LogEvent($"FUZZ closed stale session {typeName}#{key} via {name}()"); }
                catch (Exception e) { LabHarness.LogEvent($"FUZZ close session {typeName} failed: {e.InnerException?.Message ?? e.Message}"); }
                break;
            }
            if (!closed && session is MpTradeSession trade)
            {
                TradingWindow.CancelTradeSession(trade);
                closed = true;
                LabHarness.LogEvent($"FUZZ closed stale trade session #{key}");
            }
            if (!closed) LabHarness.LogEvent($"FUZZ cannot close session {typeName}#{key} (no synced cancel found)");
        }

        static bool IsLeftoverWindow(Window window) =>
            window is FloatMenu || window.GetType().Namespace?.StartsWith("Multiplayer") != true && window.layer == WindowLayer.Dialog;

        public static void Step(bool modOnly)
        {
            var map = Find.CurrentMap;
            if (map == null) return;
            // Close the dialogs and float menus of earlier actions. Multiplayer windows stay open.
            foreach (var window in Find.WindowStack.Windows.ToList())
                if (IsLeftoverWindow(window)) window.Close(false);

            var candidates = map.listerThings.AllThings.Where(IsFuzzTarget).ToList();
            if (candidates.Count == 0) return;
            for (int attempt = 0; attempt < AttemptsPerStep; attempt++)
            {
                var thing = candidates[random.Next(candidates.Count)];
                var gizmos = TryReadGizmos(thing);
                if (gizmos == null) continue;
                var pool = gizmos.Where(g => !(g is Designator) && !(g is Command_Target) && !IsSkippedGizmo(g)).ToList();
                if (modOnly)
                {
                    var modPool = pool.Where(IsModGizmo).ToList();
                    if (modPool.Count > 0) pool = modPool;
                    else if (random.NextDouble() < 0.7) continue;
                }
                if (pool.Count == 0) continue;
                // Prefer the gizmos that the bot pressed least often: coverage before repetition.
                int minUse = pool.Min(g => timesPressed.TryGetValue(MakeUsageKey((Command)g), out var used) ? used : 0);
                var least = pool.Where(g => (timesPressed.TryGetValue(MakeUsageKey((Command)g), out var used) ? used : 0) == minUse).ToList();
                // First look for another thing with gizmos that the bot never pressed.
                if (minUse > 0 && attempt < AttemptsPerStep - 1 && random.NextDouble() < 0.8) continue;
                var gizmo = (Command)least[random.Next(least.Count)];
                timesPressed[MakeUsageKey(gizmo)] = minUse + 1;
                Press(thing, gizmo);
                return;
            }
        }

        // Returns the visible, enabled commands of a thing, or null when its gizmo code throws.
        static List<Gizmo> TryReadGizmos(Thing thing)
        {
            try
            {
                Find.Selector.ClearSelection();
                Find.Selector.Select(thing, playSound: false, forceDesignatorDeselect: false);
                return ((ISelectable)thing).GetGizmos().Where(g => g != null && !g.Disabled && g.Visible && g is Command).ToList();
            }
            catch (Exception e)
            {
                LabHarness.LogEvent($"FUZZ getgizmos {thing} {e.GetType().Name}");
                if (thing.def != null && gizmoStackLogged.Add(thing.def.defName))
                {
                    string stack = (e.ToString() ?? "").Replace("\r", "").Replace("\n", " | ");
                    LabHarness.LogEvent($"FUZZ getgizmos-stack {thing.def.defName} {(stack.Length > MaxStackChars ? stack.Substring(0, MaxStackChars) : stack)}");
                }
                return null;
            }
        }

        static void Press(Thing thing, Command gizmo)
        {
            string origin = DescribeGizmoOrigin(gizmo);
            LabHarness.LogEvent($"FUZZ tick={Find.TickManager.TicksGame} thing={thing.def.defName}#{thing.thingIDNumber} gizmo={gizmo.GetType().Name} label=\"{gizmo.LabelCap}\" origin={origin}");
            int sentBefore = LabHarness.SentCommands;
            int windowsBefore = Find.WindowStack.Windows.Count(w => !(w is FloatMenu));
            bool toggleBefore = gizmo is Command_Toggle toggle0 && toggle0.isActive != null && IsToggleActive(toggle0);
            try { gizmo.ProcessInput(new Event { type = EventType.MouseDown, button = 0 }); }
            catch (Exception e) { LabHarness.LogEvent($"FUZZ invoke exception {e.GetType().Name}: {e.Message}"); }
            var floatMenu = Find.WindowStack.Windows.OfType<FloatMenu>().FirstOrDefault();
            if (floatMenu != null) ChooseRandomOption(floatMenu);
            bool targeting = Find.Targeter.IsTargeting;
            if (targeting) { LabHarness.LogEvent("FUZZ   stop targeting"); Find.Targeter.StopTargeting(); }
            // No command went to the server, and no window or targeter opened: the click did nothing or changed state on
            // this PC only. A toggle whose isActive flipped without a command is strong evidence of an unsynced action.
            if (LabHarness.SentCommands == sentBefore && !targeting && floatMenu == null
                && Find.WindowStack.Windows.Count(w => !(w is FloatMenu)) <= windowsBefore)
            {
                bool flipped = gizmo is Command_Toggle toggle1 && toggle1.isActive != null && IsToggleActive(toggle1) != toggleBefore;
                LabHarness.LogEvent($"FUZZ-NOCMD{(flipped ? " TOGGLE-FLIPPED" : "")} thing={thing.def.defName} label=\"{gizmo.LabelCap}\" origin={origin}");
            }
            Find.Selector.ClearSelection();
        }

        // Vanilla float menus are synced by Multiplayer, so the bot picks a random enabled option.
        static void ChooseRandomOption(FloatMenu floatMenu)
        {
            var options = LabReflection.ReadFloatMenuOptions(floatMenu)
                ?.Where(o => !o.Disabled && o.action != null && !IsExternalLinkLabel(o.Label) && !IsDevLabel(o.Label)).ToList();
            if (options != null && options.Count > 0)
            {
                var option = options[random.Next(options.Count)];
                LabHarness.LogEvent($"FUZZ   floatmenu choose \"{option.Label}\" origin={option.action.Method.DeclaringType.FullName}.{option.action.Method.Name}");
                try { option.Chosen(false, floatMenu); }
                catch (Exception e) { LabHarness.LogEvent($"FUZZ   floatmenu exception {e.GetType().Name}: {e.Message}"); }
            }
            floatMenu.Close(false);
        }

        // A toggle whose state getter throws counts as off. The FUZZ-NOCMD line then shows no flip.
        static bool IsToggleActive(Command_Toggle toggle)
        {
            try { return toggle.isActive(); }
            catch (Exception) { return false; }
        }

        static bool IsExternalLinkLabel(string label)
        {
            label = (label ?? "").ToLowerInvariant();
            return ExternalLinkWords.Any(label.Contains);
        }

        static bool IsSkippedGizmo(Gizmo gizmo)
        {
            var label = (gizmo as Command)?.defaultLabel?.ToLowerInvariant() ?? "";
            if (IsDevLabel(label) || label.StartsWith("debug") || IsExternalLinkLabel(label) || RunEndingWords.Any(label.Contains)) return true;
            // "Make matching grow zone" (for example of the sun lamp) throws a NullReferenceException only on the arbiter,
            // and the arbiter then leaves the game. Skip it, so that a run with -Arbiter keeps its arbiter.
            if (gizmo is Command_Action growZone && growZone.action != null && growZone.action.Method.Name == "MakeMatchingGrowZone") return true;
            // "Cancel forming caravan" ends the caravan scenario. The English words above do not match other languages,
            // so this check compares the translated key.
            string cancelForming = "CommandCancelFormingCaravan".Translate().ToString().ToLowerInvariant();
            return label.Length > 0 && label == cancelForming;
        }
    }
}
