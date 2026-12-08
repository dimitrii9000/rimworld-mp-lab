// Optional hooks into the sync-fix mod of your pack: your own mod that holds the Multiplayer sync fixes.
// Some scenarios test fixes that live in that mod, not in this harness. The harness finds them by name through
// reflection, so it needs no compile-time reference to your mod. -labsyncfixns gives the root namespace and
// -labsyncfixharmonyid the Harmony id. Without them every hook stays off.
//
// Hooks the harness looks up under the namespace (all optional):
//   VF.VfCaravanSync:UiAutoAssignAndConfirm   caravan scenario, Vehicle Framework seat dialog (-labvehmode=ui)
//   RoadsOfTheRimFixes                        roads scenario (SetRoadDefFromMenu, SyncedSetRoadDef)
//   LifeLessons.SyncedHelpers                 Life Lessons scenario (LabHarnessLL)
// A missing hook turns off only the feature that needs it. The event log names that feature.
// Code that serves the mods of one pack only belongs in that sync-fix mod or in a scenario assembly of your own
// (like lab/harness/LabHarnessLL), not in the harness.
using System;
using System.Reflection;
using HarmonyLib;

namespace MpLab
{
    public static class SyncFixModHooks
    {
        /// <summary>Returns the Harmony id of the sync-fix mod, or null when -labsyncfixharmonyid is not given.</summary>
        public static string HarmonyId => LabArgs.Get("labsyncfixharmonyid");

        static string Namespace => LabArgs.Get("labsyncfixns");

        /// <summary>Returns the type "&lt;namespace&gt;.&lt;relative&gt;", or null when the namespace is not given or the type is missing.</summary>
        public static Type FindType(string relative)
        {
            string rootNamespace = Namespace;
            return rootNamespace == null ? null : AccessTools.TypeByName(rootNamespace + "." + relative);
        }

        /// <summary>Returns the method "&lt;namespace&gt;.&lt;Type:Method&gt;", or null when the namespace is not given or the method is missing.</summary>
        public static MethodInfo FindMethod(string relativeTypeColonMethod)
        {
            string rootNamespace = Namespace;
            return rootNamespace == null ? null : AccessTools.Method(rootNamespace + "." + relativeTypeColonMethod);
        }

        /// <summary>Returns the log text for a relative name that FindType or FindMethod did not find.</summary>
        public static string DescribeMissing(string relative)
        {
            string rootNamespace = Namespace;
            return rootNamespace == null ? $"sync-fix {relative} not found (-labsyncfixns not given)"
                : $"sync-fix {rootNamespace}.{relative} not found (-labsyncfixns={rootNamespace})";
        }
    }
}
