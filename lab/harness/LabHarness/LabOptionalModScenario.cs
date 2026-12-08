// The scenario type has public static HostStep(Map, int) and ApplyTickPatches(Harmony) methods. docs/lab-reference.md
// says why the harness finds a scenario in a separate assembly by name.
using System;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace MpLab
{
    sealed class LabOptionalModScenario
    {
        readonly string scenarioName, typeName, modName;
        readonly Type scenarioType;
        readonly MethodInfo hostStep, applyTickPatches;

        public LabOptionalModScenario(string scenarioName, string typeName, string modName)
        {
            this.scenarioName = scenarioName;
            this.typeName = typeName;
            this.modName = modName;
            scenarioType = AccessTools.TypeByName(typeName);
            hostStep = FindMethod(nameof(HostStep));
            applyTickPatches = FindMethod(nameof(ApplyTickPatches));
        }

        MethodInfo FindMethod(string name) => scenarioType == null ? null : AccessTools.Method(scenarioType, name);

        public void Start()
        {
            string missingMethod = hostStep == null ? nameof(HostStep) : applyTickPatches == null ? nameof(ApplyTickPatches) : null;
            if (scenarioType == null) LabScenarios.Skip(scenarioName, modName + " is not active");
            else if (missingMethod != null) LabScenarios.Skip(scenarioName, typeName + "." + missingMethod + " not found");
        }

        public void HostStep(Map map, int played) => LabReflection.InvokeStatic(hostStep, map, played);

        public void ApplyTickPatches(Harmony harmony)
        {
            // Without the type or the method, the start action logs the skip.
            if (applyTickPatches == null) return;
            LabReflection.InvokeStatic(applyTickPatches, harmony);
        }
    }
}
