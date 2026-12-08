// Selects the methods that -labprof and -labslow time.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace MpLab
{
    public static class LabProfiledMethods
    {
        const BindingFlags Declared = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        // The tick and frame overrides of -labprof, by base type.
        static readonly (Type, string[])[] Overrides =
        {
            (typeof(Thing), new[] { "Tick", "TickRare", "TickLong", "TickInterval", "DrawGUIOverlay", "GetGizmos", "DynamicDrawPhaseAt", "DrawAt", "Print", "GetInspectString" }),
            (typeof(ThingComp), new[] { "CompTick", "CompTickRare", "CompTickLong", "CompTickInterval", "PostDraw", "DrawGUIOverlay", "CompGetGizmosExtra", "PostDrawExtraSelectionOverlays", "CompInspectStringExtra", "PostPrintOnto" }),
            (typeof(HediffComp), new[] { "CompPostTick", "CompPostTickInterval" }),
            (typeof(Hediff), new[] { "Tick", "TickInterval", "PostTick", "PostTickInterval" }),
            (typeof(Need), new[] { "NeedInterval" }),
            (typeof(MapComponent), new[] { "MapComponentTick", "MapComponentUpdate", "MapComponentOnGUI" }),
            (typeof(GameComponent), new[] { "GameComponentTick", "GameComponentUpdate", "GameComponentOnGUI" }),
            (typeof(WorldComponent), new[] { "WorldComponentTick", "WorldComponentUpdate", "WorldComponentOnGUI" }),
            (typeof(WorldObject), new[] { "Tick", "TickInterval", "Draw" }),
            (typeof(ThinkNode), new[] { "TryIssueJobPackage" }),
            (typeof(WorkGiver_Scanner), new[] { "PotentialWorkThingsGlobal", "PotentialWorkCellsGlobal", "HasJobOnThing", "JobOnThing", "HasJobOnCell", "JobOnCell", "ShouldSkip" }),
            (typeof(WorkGiver), new[] { "NonScanJob", "ShouldSkip" }),
            (typeof(StatWorker), new[] { "GetValueUnfinalized", "FinalizeValue" }),
            (typeof(StatPart), new[] { "TransformValue" }),
            (typeof(Window), new[] { "DoWindowContents", "WindowUpdate", "WindowOnGUI", "ExtraOnGUI" }),
            (typeof(Gizmo), new[] { "GizmoOnGUI" }),
            (typeof(SectionLayer), new[] { "Regenerate", "DrawLayer" }),
            (typeof(IncidentWorker), new[] { "TryExecuteWorker", "CanFireNowSub" }),
            (typeof(Alert), new[] { "GetReport", "AlertActiveUpdate" }),
            (typeof(JobDriver), new[] { "DriverTickInterval", "TryMakePreToilReservations" }),
            (typeof(Designator), new[] { "SelectedUpdate", "DesignateMultiCell" }),
            (typeof(MainButtonWorker), new[] { "DoButton" }),
            (typeof(Verb), new[] { "VerbTick", "VerbTickInterval" }),
            (typeof(Lord), new[] { "LordTick" }),
            (typeof(LordToil), new[] { "LordToilTick", "UpdateAllDuties" }),
        };

        // The component ticks of -labslow, in every subclass of the game and the mods.
        static readonly (Type, string)[] ComponentTicks =
        {
            (typeof(MapComponent), nameof(MapComponent.MapComponentTick)),
            (typeof(GameComponent), nameof(GameComponent.GameComponentTick)),
            (typeof(WorldComponent), nameof(WorldComponent.WorldComponentTick)),
        };

        // The tick entry points of the game and of Multiplayer, as "Type:Method" (every overload).
        static readonly string[] TickEntryPoints =
        {
            "Verse.TickManager:DoSingleTick", "Verse.Map:MapPreTick", "Verse.Map:MapPostTick", "Verse.TickList:Tick",
            "RimWorld.Planet.World:WorldTick", "RimWorld.Planet.World:WorldPostTick", "RimWorld.Planet.WorldPawns:WorldPawnsTick",
            "RimWorld.FactionManager:FactionManagerTick", "RimWorld.QuestManager:QuestManagerTick", "RimWorld.Storyteller:StorytellerTick",
            "RimWorld.StoryWatcher:StoryWatcherTick", "RimWorld.TaleManager:TaleManagerTick", "RimWorld.History:HistoryTick",
            "RimWorld.Planet.WorldObjectsHolder:WorldObjectsHolderTick", "RimWorld.Planet.WorldPawnGC:WorldPawnGCTick", "RimWorld.Planet.WorldPawnGC:RunGC",
            "RimWorld.LetterStack:LetterStackTick", "Verse.GameComponentUtility:GameComponentTick", "RimWorld.Planet.WorldComponentUtility:WorldComponentTick",
            "Verse.MapComponentUtility:MapComponentTick", "Verse.AI.ReservationManager:ReservationManagerTick",
            "RimWorld.Storyteller:TryFire", "RimWorld.IncidentWorker:TryExecute", "RimWorld.IncidentWorker:CanFireNow",
            "RimWorld.QuestUtility:GenerateQuestAndMakeAvailable", "RimWorld.QuestGen.QuestGen:Generate",
            "Verse.AI.Pawn_JobTracker:DetermineNextJob", "Verse.AI.Pawn_JobTracker:TryFindAndStartJob", "Verse.AI.JobDriver:DriverTick",
            "Verse.RegionAndRoomUpdater:TryRebuildDirtyRegionsAndRooms", "Verse.MapTemperature:MapTemperatureTick",
            "Verse.GenClosest:ClosestThingReachable", "Verse.GenClosest:ClosestThing_Global_Reachable", "Verse.GenClosest:RegionwiseBFSWorker",
            "Verse.Reachability:CanReach", "Verse.Reachability:CanReachColony", "Verse.AI.PathFinder:FindPath", "Verse.AI.PathFinder:FindPathNow",
            "Verse.AI.Group.LordManager:LordManagerTick", "RimWorld.ListerHaulables:ListerHaulablesTick", "RimWorld.ResourceCounter:ResourceCounterTick",
            "RimWorld.WealthWatcher:ForceRecount", "Verse.ListerBuildingsRepairable:ListerBuildingsRepairableTick",
            "Multiplayer.Client.AsyncTimeComp:Tick", "Multiplayer.Client.AsyncWorldTimeComp:Tick", "Multiplayer.Client.TickPatch:RunCmds",
        };

        // The frame entry points of -labprof: drawing and interface.
        static readonly string[] FrameEntryPoints =
        {
            "Verse.Map:MapUpdate", "Verse.DynamicDrawManager:DrawDynamicThings", "Verse.MapDrawer:DrawMapMesh", "Verse.MapDrawer:MapMeshDrawerUpdate_First",
            "RimWorld.MapInterface:MapInterfaceOnGUI_BeforeMainTabs", "RimWorld.MapInterface:MapInterfaceOnGUI_AfterMainTabs", "RimWorld.MapInterface:MapInterfaceUpdate",
            "RimWorld.UIRoot_Play:UIRootOnGUI", "Verse.UIRoot:UIRootOnGUI", "RimWorld.UIRoot_Play:UIRootUpdate", "Verse.UIRoot_Play:UIRootOnGUI", "Verse.WindowStack:WindowStackOnGUI",
            "RimWorld.AlertsReadout:AlertsReadoutUpdate", "RimWorld.AlertsReadout:AlertsReadoutOnGUI", "RimWorld.InspectGizmoGrid:DrawInspectGizmoGridFor",
            "Verse.PawnRenderer:RenderPawnAt", "Verse.PawnRenderer:ParallelGetPreRenderResults", "Verse.ThingOverlays:ThingOverlaysOnGUI",
            "RimWorld.ColonistBar:ColonistBarOnGUI", "RimWorld.ResourceReadout:ResourceReadoutOnGUI", "Verse.Game:UpdatePlay", "Verse.Root_Play:Update",
            "RimWorld.Planet.WorldRenderer:DrawWorldLayers", "RimWorld.Planet.WorldInterface:WorldInterfaceUpdate", "RimWorld.Planet.WorldInterface:WorldInterfaceOnGUI",
            "Verse.WeatherManager:WeatherManagerUpdate", "Verse.GlowGrid:GlowGridUpdate_First", "Verse.SelectionDrawer:DrawSelectionOverlays",
            "Verse.Selector:SelectorOnGUI", "RimWorld.MainButtonsRoot:MainButtonsOnGUI", "RimWorld.PlaySettings:DoPlaySettingsGlobalControls",
        };

        static readonly Regex TrackerTick = new Regex("(Tick|TickInterval|TickRare|TickLong)$");

        /// <summary>Returns every overload of each "Type:Method" name. A missing type gives no method.</summary>
        static List<MethodBase> ListProfiledRootMethods(IEnumerable<string> names)
        {
            const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var methods = new List<MethodBase>();
            foreach (string name in names)
            {
                int colon = name.IndexOf(':');
                var type = AccessTools.TypeByName(name.Substring(0, colon));
                if (type == null) continue;
                string methodName = name.Substring(colon + 1);
                foreach (var method in type.GetMethods(all)) if (method.Name == methodName) methods.Add(method);
            }
            return methods;
        }

        /// <summary>Returns the methods of -labprof: the tick and frame overrides of the game and the mods, the entry points
        /// and the Harmony patch methods of the mods.</summary>
        internal static HashSet<MethodBase> ListMethodsForLabProf()
        {
            var set = new HashSet<MethodBase>();
            Assembly own = typeof(LabProfiledMethods).Assembly;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly == own || assembly.IsDynamic || IsEngineAssembly(assembly)) continue;
                bool core = assembly == typeof(Thing).Assembly;
                foreach (var type in LabReflection.ListLoadableTypes(assembly))
                    if (type != null && !type.IsInterface && !type.ContainsGenericParameters) AddOverrides(set, type, core);
            }
            set.UnionWith(ListProfiledRootMethods(TickEntryPoints.Concat(FrameEntryPoints)));
            int patchMethods = 0;
            foreach (var patchedMethod in Harmony.GetAllPatchedMethods().ToList())
            {
                var info = Harmony.GetPatchInfo(patchedMethod);
                if (info == null) continue;
                foreach (var patch in info.Prefixes.Concat(info.Postfixes).Concat(info.Finalizers))
                {
                    if (patch.owner != null && patch.owner.StartsWith(LabHarness.HarmonyIdPrefix)) continue;
                    if (patch.PatchMethod.DeclaringType?.Assembly == own) continue;
                    if (set.Add(patch.PatchMethod)) patchMethods++;
                }
            }
            LabHarness.LogEvent($"PROF {patchMethods} Harmony patch methods of mods");
            return set;
        }

        /// <summary>Returns the methods of -labslow: the component ticks, the interval incidents of every storyteller comp
        /// and the tick entry points.</summary>
        internal static List<MethodBase> ListMethodsForLabSlow()
        {
            var methods = new List<MethodBase>();
            var types = AppDomain.CurrentDomain.GetAssemblies().SelectMany(assembly => LabReflection.ListLoadableTypes(assembly));
            foreach (var type in types)
            {
                if (type == null || type.IsAbstract) continue;
                foreach (var (baseType, name) in ComponentTicks)
                    if (baseType.IsAssignableFrom(type)) methods.Add(type.GetMethod(name, Declared, null, Type.EmptyTypes, null));
                // The interval enumeration of every storyteller comp runs inside StorytellerTick, so time the MoveNext of each.
                if (typeof(StorytellerComp).IsAssignableFrom(type)) methods.Add(FindIntervalIncidentsMoveNext(type));
            }
            methods.AddRange(ListProfiledRootMethods(TickEntryPoints));
            return methods;
        }

        /// <summary>Returns true when Harmony can patch the method.</summary>
        internal static bool IsPatchable(MethodBase method)
        {
            if (method == null || method.IsAbstract || method.ContainsGenericParameters || !method.HasMethodBody()) return false;
            return !(method is MethodInfo methodInfo && (methodInfo.ReturnType.IsByRef || methodInfo.ReturnType.IsPointer));
        }

        static bool IsEngineAssembly(Assembly assembly)
        {
            string name = assembly.GetName().Name;
            return name.StartsWith("System") || name.StartsWith("Unity") || name.StartsWith("mscorlib") || name.StartsWith("0Harmony") || name.StartsWith("Mono.");
        }

        // Adds the tick and frame methods that a type declares, and the tick methods of the pawn trackers of Core.
        static void AddOverrides(HashSet<MethodBase> set, Type type, bool core)
        {
            foreach (var (baseType, names) in Overrides)
                if (baseType.IsAssignableFrom(type))
                    set.UnionWith(type.GetMethods(Declared).Where(m => Array.IndexOf(names, m.Name) >= 0));
            if (core && type.Name.StartsWith("Pawn_"))
                set.UnionWith(type.GetMethods(Declared).Where(m => TrackerTick.IsMatch(m.Name)));
        }

        static MethodBase FindIntervalIncidentsMoveNext(Type storytellerComp)
        {
            try
            {
                var method = storytellerComp.GetMethod("MakeIntervalIncidents", Declared);
                var stateMachine = method?.GetCustomAttribute<StateMachineAttribute>();
                return stateMachine != null ? AccessTools.Method(stateMachine.StateMachineType, "MoveNext") : null;
            }
            catch (Exception e)
            {
                LabHarness.LogEvent("SLOW storyteller patch failed " + storytellerComp.FullName + " " + e.Message);
                return null;
            }
        }
    }
}
