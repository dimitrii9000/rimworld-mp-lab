// Scenarios "openmaintabs" and "browsewindowsgui". Client 1 alone opens windows like a player, so that interface code
// runs during the game.
//   openmaintabs      opens every main tab in turn. A headless client builds and opens the windows but draws nothing.
//   browsewindowsgui  a windowed client 1 shows main tabs, inspect tabs of random things, info cards and the world view.
using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MpLab
{
    public static class LabScenarioTabs
    {
        const int FirstTabTick = 1500, TabIntervalTicks = 400, GuiIntervalTicks = 45;
        const int GuiActionKinds = 6;
        static int nextTabTick = FirstTabTick, nextGuiTick = FirstTabTick, tabIndex, guiStep;
        static List<MainButtonDef> tabs;
        // The seed is fixed. The interface actions do not touch the synced random sequence.
        static readonly System.Random random = new System.Random(4242);

        public static void StepTabs(int played)
        {
            if (!LabHarness.IsFirstClient || played < nextTabTick) return;
            nextTabTick = played + TabIntervalTicks;
            EnsureTabs();
            if (tabIndex >= tabs.Count) return;
            var def = tabs[tabIndex++];
            try
            {
                LabHarness.LogEvent("TAB open " + def.defName + " " + def.tabWindowClass.Name + " tick=" + Find.TickManager.TicksGame);
                Find.MainTabsRoot.SetCurrentTab(def, false);
                Find.MainTabsRoot.EscapeCurrentTab(false);
            }
            catch (Exception e) { LabHarness.LogEvent("TAB exception " + def.defName + " " + e.Message); }
        }

        public static void StepGui(int played)
        {
            if (!LabHarness.IsFirstClient || played < nextGuiTick) return;
            nextGuiTick = played + GuiIntervalTicks;
            string what = "";
            try
            {
                EnsureTabs();
                foreach (var window in Find.WindowStack.Windows.ToList()) if (window is Dialog_InfoCard || window is FloatMenu) window.Close(false);
                int kind = guiStep++ % GuiActionKinds;
                if (kind == 0) what = ShowMainTab();
                else if (kind == 4) what = ShowWorldObject();
                else if (kind == 5) what = ShowInfoCardOfRandomThing();
                else what = ShowInspectTabOfRandomThing();
                if (what == null) return;
                LabHarness.LogEvent("GUI " + what + " tick=" + Find.TickManager.TicksGame);
            }
            catch (Exception e) { LabHarness.LogEvent("GUI exception " + what + " " + e.GetType().Name + " " + e.Message); }
        }

        static string ShowMainTab()
        {
            var def = tabs[(guiStep / GuiActionKinds) % tabs.Count];
            if (Find.MainTabsRoot.OpenTab != def) Find.MainTabsRoot.SetCurrentTab(def, false);
            return "tab " + def.defName;
        }

        static string ShowWorldObject()
        {
            Find.MainTabsRoot.EscapeCurrentTab(false);
            Find.World.renderer.wantedMode = WorldRenderMode.Planet;
            Find.WorldSelector.ClearSelection();
            var worldObject = PickRandom(Find.WorldObjects.AllWorldObjects);
            Find.WorldSelector.Select(worldObject, false);
            return "world " + worldObject.def.defName;
        }

        static void EnsureTabs()
        {
            if (tabs == null) tabs = DefDatabase<MainButtonDef>.AllDefsListForReading.Where(d => d.tabWindowClass != null).ToList();
        }

        static string ShowInfoCardOfRandomThing()
        {
            var thing = SelectRandomThing();
            if (thing == null) return null;
            Find.WindowStack.Add(new Dialog_InfoCard(thing));
            return "info " + thing;
        }

        static string ShowInspectTabOfRandomThing()
        {
            var thing = SelectRandomThing();
            if (thing == null) return null;
            var inspectTabs = (thing.GetInspectTabs() ?? Enumerable.Empty<InspectTabBase>()).Where(x => x.IsVisible).ToList();
            if (inspectTabs.Count == 0) return "inspect " + thing;
            var tab = PickRandom(inspectTabs);
            Find.MainTabsRoot.SetCurrentTab(MainButtonDefOf.Inspect, false);
            ((MainTabWindow_Inspect)MainButtonDefOf.Inspect.TabWindow).OpenTabType = tab.GetType();
            tab.OnOpen();
            return "inspect " + thing + " " + tab.GetType().Name;
        }

        // Selects a random pawn, building or item on a random map and moves the camera to it. Returns null when the map has none.
        static Thing SelectRandomThing()
        {
            Find.World.renderer.wantedMode = WorldRenderMode.None;
            var map = PickRandom(Find.Maps);
            if (Find.CurrentMap != map) Current.Game.CurrentMap = map;
            var things = random.Next(2) == 0
                ? map.mapPawns.AllPawnsSpawned.Cast<Thing>().ToList()
                : map.listerThings.AllThings.Where(x => x.def.selectable && (x.def.category == ThingCategory.Building || x.def.category == ThingCategory.Item)).ToList();
            if (things.Count == 0) return null;
            var thing = PickRandom(things);
            Find.MainTabsRoot.EscapeCurrentTab(false);
            Find.Selector.ClearSelection();
            Find.Selector.Select(thing, false, false);
            Find.CameraDriver.JumpToCurrentMapLoc(thing.Position);
            return thing;
        }

        static T PickRandom<T>(IList<T> items) => items[random.Next(items.Count)];
    }
}
