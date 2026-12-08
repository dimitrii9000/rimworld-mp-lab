// Lists, once on the host, every Harmony patch of another mod on a synced method (SYNCPATCH lines).
// Multiplayer replaces the body of a synced method with "send a command and return".
// Prefixes and postfixes of other mods on that method still run only on the PC of the player who clicks.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using HarmonyLib;

namespace MpLab
{
    public static class LabSyncPatchAudit
    {
        public static void Run()
        {
            try
            {
                int patches = 0, methods = 0;
                foreach (MethodBase method in Multiplayer.Client.Sync.methodBaseToInternalId.Keys)
                {
                    methods++;
                    var info = Harmony.GetPatchInfo(method);
                    if (info == null) continue;
                    patches += LogPatches(method, "prefix", info.Prefixes);
                    patches += LogPatches(method, "postfix", info.Postfixes);
                    patches += LogPatches(method, "finalizer", info.Finalizers);
                }
                LabHarness.LogEvent($"SYNCPATCH audit: {methods} synced methods, {patches} prefix/postfix/finalizer patches");
            }
            catch (Exception e) { LabHarness.LogEvent("SYNCPATCH audit failed " + e.Message); }
        }

        static int LogPatches(MethodBase method, string kind, IEnumerable<Patch> patches)
        {
            int count = 0;
            var sb = new StringBuilder();
            foreach (var patch in patches)
            {
                sb.Length = 0;
                sb.Append("SYNCPATCH ").Append(method.DeclaringType?.FullName).Append("::").Append(method.Name)
                  .Append(' ').Append(kind).Append(" owner=").Append(patch.owner)
                  .Append(" patch=").Append(patch.PatchMethod?.DeclaringType?.FullName).Append('.').Append(patch.PatchMethod?.Name);
                LabHarness.LogEvent(sb.ToString());
                count++;
            }
            return count;
        }
    }
}
