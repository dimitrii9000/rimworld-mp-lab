// Synced helpers for any scenario, also for scenario assemblies that cannot register sync methods of their own.
using System;
using RimWorld;
using Verse;

namespace MpLab
{
    public static class LabSyncHelpers
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void RegisterSync()
        {
            Multiplayer.API.MP.RegisterSyncMethod(typeof(LabSyncHelpers), nameof(SyncedSpawnBuilding));
            Multiplayer.API.MP.RegisterSyncMethod(typeof(LabSyncHelpers), nameof(SyncedInvoke));
        }

        /// <summary>Calls the static method "Type:Method(Map)" of another lab assembly on every peer.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void SyncedInvoke(Map map, string typeColonMethod)
        {
            try
            {
                var method = HarmonyLib.AccessTools.Method(typeColonMethod);
                if (method == null) { LabHarness.LogEvent("INVOKE missing " + typeColonMethod); return; }
                LabReflection.InvokeStatic(method, map);
            }
            catch (Exception e) { LabHarness.LogEvent("INVOKE failed " + typeColonMethod + ": " + e.Message); }
        }

        /// <summary>Spawns a player building on every peer. An empty stuff name takes the default stuff.</summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public static void SyncedSpawnBuilding(Map map, string defName, string stuffName, int x, int z, int rotation)
        {
            try
            {
                var def = DefDatabase<ThingDef>.GetNamed(defName, false);
                var stuff = stuffName.NullOrEmpty() ? null : DefDatabase<ThingDef>.GetNamed(stuffName, false);
                var cell = new IntVec3(x, 0, z);
                if (def == null || map == null || !cell.InBounds(map)) { LabHarness.LogEvent($"SPAWN skip {defName} at {cell}"); return; }
                var thing = LabSpawn.SpawnPlayerBuilding(def, stuff, cell, new Rot4(rotation), map);
                LabHarness.LogEvent($"SPAWN {defName}#{thing.thingIDNumber} at {cell} rot={rotation}");
            }
            catch (Exception e) { LabHarness.LogEvent("SPAWN failed " + e.Message); }
        }
    }
}
