using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.ExceptionServices;
using HarmonyLib;
using Verse;

namespace MpLab
{
    public static class LabReflection
    {
        /// <summary>Returns the types of an assembly that load. An assembly with a missing dependency still gives its other types.</summary>
        public static Type[] ListLoadableTypes(Assembly assembly)
        {
            try { return assembly.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types; }
            catch (Exception e)
            {
                LabHarness.LogEvent("REFLECTION types of " + assembly.GetName().Name + " not readable: " + e.Message);
                return Type.EmptyTypes;
            }
        }

        /// <summary>Calls a static method and returns its result. An exception of the method reaches the caller unwrapped, with its own stack.</summary>
        public static object InvokeStatic(MethodInfo method, params object[] arguments)
        {
            try { return method.Invoke(null, arguments); }
            catch (TargetInvocationException e) when (e.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(e.InnerException).Throw();
                throw;
            }
        }

        /// <summary>Returns the options of a float menu. The game keeps them in a private field.</summary>
        public static List<FloatMenuOption> ReadFloatMenuOptions(FloatMenu menu) =>
            Traverse.Create(menu).Field("options").GetValue<List<FloatMenuOption>>();
    }
}
