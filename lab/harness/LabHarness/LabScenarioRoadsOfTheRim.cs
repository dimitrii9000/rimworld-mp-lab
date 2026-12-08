// The members of Roads of the Rim (Mlie.RoadsOfTheRim) and of its sync fix that the roads scenario (LabScenarioRoads)
// reads through reflection, and the reads of the mod state that use them. The harness has no compile-time reference to either mod.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MpLab
{
    static class RoadsOfTheRimMembers
    {
        const string RoadsNamespace = "RoadsOfTheRim.";
        // The type of the sync fix, under the namespace of the sync-fix mod (SyncFixModHooks).
        const string FixTypeName = "RoadsOfTheRimFixes";
        static bool resolved;
        static string unavailableReason;
        static Type constructionSiteType, constructionLegType, roadsModType, buildingStateType;
        internal static Type constructionMenuType, caravanCompType, siteCompType;
        internal static FieldInfo roadDefField, lastLegField, workingOnSiteField;
        internal static MethodInfo actionOnTileMethod, getLeftMethod, getCostMethod, setRoadDefFromMenuMethod, syncedSetRoadDefMethod;
        internal static PropertyInfo buildingStateProperty, currentlyTargetingProperty, stateCaravanProperty;
        internal static WorldObjectDef siteDef, legDef;
        internal static RoadDef roadDef;
        // The roads that the mod builds (DefModExtension_RotR_RoadDef.built), for the builtLinks counter.
        internal static HashSet<RoadDef> builtRoads = new HashSet<RoadDef>();

        /// <summary>Finds the members once. Returns null when the scenario can run, else the reason why it cannot.</summary>
        internal static string Resolve()
        {
            if (resolved) return unavailableReason;
            resolved = true;
            unavailableReason = FindMembers();
            if (unavailableReason == null)
                LabHarness.LogEvent($"ROADS ready. Roads of the Rim and the sync fix are present. Built roads: {string.Join(",", builtRoads.Select(road => road.defName))}");
            return unavailableReason;
        }

        static string FindMembers()
        {
            constructionSiteType = AccessTools.TypeByName(RoadsNamespace + "RoadConstructionSite");
            constructionLegType = AccessTools.TypeByName(RoadsNamespace + "RoadConstructionLeg");
            constructionMenuType = AccessTools.TypeByName(RoadsNamespace + "ConstructionMenu");
            roadsModType = AccessTools.TypeByName(RoadsNamespace + "RoadsOfTheRim");
            caravanCompType = AccessTools.TypeByName(RoadsNamespace + "WorldObjectComp_Caravan");
            siteCompType = AccessTools.TypeByName(RoadsNamespace + "WorldObjectComp_ConstructionSite");
            buildingStateType = AccessTools.TypeByName(RoadsNamespace + "WorldComponent_RoadBuildingState");
            if (constructionSiteType == null || constructionLegType == null || constructionMenuType == null || roadsModType == null
                || caravanCompType == null || siteCompType == null || buildingStateType == null)
                return "Roads of the Rim is not active";
            Type fixType = SyncFixModHooks.FindType(FixTypeName);
            if (fixType == null) return SyncFixModHooks.DescribeMissing(FixTypeName) + ". Without it the scenario desyncs";
            ResolveMembers(fixType);
            var missing = ListMissingMembers();
            if (missing.Count > 0) return "missing members: " + string.Join(", ", missing);
            builtRoads = ListBuiltRoads();
            return null;
        }

        static void ResolveMembers(Type fixType)
        {
            roadDefField = AccessTools.Field(constructionSiteType, "roadDef");
            lastLegField = AccessTools.Field(constructionSiteType, "LastLeg");
            workingOnSiteField = AccessTools.Field(caravanCompType, "currentlyWorkingOnSite");
            actionOnTileMethod = AccessTools.Method(constructionLegType, "ActionOnTile");
            getLeftMethod = AccessTools.Method(siteCompType, "GetLeft", new[] { typeof(string) });
            getCostMethod = AccessTools.Method(siteCompType, "GetCost", new[] { typeof(string) });
            setRoadDefFromMenuMethod = AccessTools.Method(fixType, "SetRoadDefFromMenu");
            syncedSetRoadDefMethod = AccessTools.Method(fixType, "SyncedSetRoadDef");
            buildingStateProperty = AccessTools.Property(roadsModType, "RoadBuildingState");
            currentlyTargetingProperty = AccessTools.Property(buildingStateType, "CurrentlyTargeting");
            stateCaravanProperty = AccessTools.Property(buildingStateType, "Caravan");
            siteDef = DefDatabase<WorldObjectDef>.GetNamedSilentFail("RoadConstructionSite");
            legDef = DefDatabase<WorldObjectDef>.GetNamedSilentFail("RoadConstructionLeg");
            roadDef = DefDatabase<RoadDef>.GetNamedSilentFail("DirtRoadBuilt");
        }

        // ---------------------------------------------------------------- reads of the Roads of the Rim state (every peer)

        internal static WorldObject TheSite => Find.WorldObjects.AllWorldObjects.Where(o => o.def == siteDef).OrderBy(o => o.ID).FirstOrDefault();

        internal static int CountLegs() => Find.WorldObjects.AllWorldObjects.Count(o => o.def == legDef);

        internal static bool IsCaravanWorking(Caravan caravan)
        {
            var comp = caravan?.GetComponent(caravanCompType);
            return comp != null && (bool)workingOnSiteField.GetValue(comp);
        }

        internal static int CountBuiltRoadLinks()
        {
            var grid = Find.WorldGrid;
            int count = 0;
            for (int tile = 0; tile < grid.TilesCount; tile++)
            {
                var roads = (grid[tile] as SurfaceTile)?.potentialRoads;
                if (roads == null) continue;
                for (int link = 0; link < roads.Count; link++)
                    if (roads[link].road != null && builtRoads.Contains(roads[link].road)) count++;
            }
            return count;
        }

        // Returns the site part of a ROADSSTATE line.
        internal static string BuildSiteDigest()
        {
            var site = TheSite;
            if (site == null) return "site=none";
            var road = roadDefField.GetValue(site) as RoadDef;
            var comp = site.GetComponent(siteCompType);
            string work = comp == null ? "?" : $"{(float)getLeftMethod.Invoke(comp, new object[] { "Work" }):F2}/{(int)getCostMethod.Invoke(comp, new object[] { "Work" })}";
            string wood = comp == null ? "?" : $"{(float)getLeftMethod.Invoke(comp, new object[] { "WoodLog" }):F0}/{(int)getCostMethod.Invoke(comp, new object[] { "WoodLog" })}";
            var last = lastLegField.GetValue(site) as WorldObject;
            return $"site#{site.ID} tile={site.Tile.tileId} road={road?.defName ?? "null"} lastLeg={(last == null ? "null" : last == site ? "site" : last.Tile.tileId.ToString())} work={work} wood={wood}";
        }

        // ---------------------------------------------------------------- member lookup

        static List<string> ListMissingMembers()
        {
            var missing = new List<string>();
            if (roadDefField == null) missing.Add("roadDef");
            if (lastLegField == null) missing.Add("LastLeg");
            if (workingOnSiteField == null) missing.Add("currentlyWorkingOnSite");
            if (actionOnTileMethod == null) missing.Add("ActionOnTile");
            if (getLeftMethod == null || getCostMethod == null) missing.Add("GetLeft/GetCost");
            if (setRoadDefFromMenuMethod == null || syncedSetRoadDefMethod == null) missing.Add("sync-fix SetRoadDefFromMenu/SyncedSetRoadDef");
            if (buildingStateProperty == null || currentlyTargetingProperty == null || stateCaravanProperty == null) missing.Add("RoadBuildingState");
            if (siteDef == null || legDef == null) missing.Add("world object defs");
            if (roadDef == null) missing.Add("DirtRoadBuilt");
            return missing;
        }

        // Returns the roads that the mod builds. Without the mod extension type or its field, the set is empty.
        static HashSet<RoadDef> ListBuiltRoads()
        {
            var roads = new HashSet<RoadDef>();
            Type extensionType = AccessTools.TypeByName(RoadsNamespace + "DefModExtension_RotR_RoadDef");
            FieldInfo builtField = extensionType != null ? AccessTools.Field(extensionType, "built") : null;
            if (builtField == null) return roads;
            foreach (RoadDef road in DefDatabase<RoadDef>.AllDefsListForReading)
                if (road.modExtensions != null && road.modExtensions.Any(extension => extensionType.IsInstanceOfType(extension) && (bool)builtField.GetValue(extension)))
                    roads.Add(road);
            return roads;
        }
    }
}
