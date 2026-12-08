// Reads every -lab* argument of the harness. Every class of the harness reads its arguments here.
// Multiplayer starts the arbiter without -lab arguments. The arbiter reads the shared -lab* arguments of the runner from
// the environment variable MPLAB_ARGS instead, which it inherits from the host process (Set-LabArbiterEnvironment in
// lab/tools/LabCommon.ps1 sets it). The arbiter needs -labstatedump, -labscenario, -labsyncfixns, -labslow and -labprof,
// because they choose the patches of every peer (LabHarness.ApplyEveryPeerPatches).
// Has and Get apply the rules of Verse.GenCommandLine to one list of arguments, so every peer reads an argument the same way.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Verse;

namespace MpLab
{
    public static class LabArgs
    {
        const string ArbiterArgumentsVariable = "MPLAB_ARGS";

        static readonly List<string> problems = new List<string>();
        // Null until the first read.
        static string[] arguments;

        /// <summary>Returns true when the game runs with -lab.</summary>
        public static bool IsLabInstance => IsFlagIn(Environment.GetCommandLineArgs(), "lab");

        /// <summary>Returns true for an arbiter that a lab host started: no -lab, and MPLAB_ARGS holds -labout.</summary>
        public static bool IsLabArbiter => IsArbiterOfLabHost && Get("labout") != null;

        /// <summary>Returns the arguments that had a bad value. The harness logs them after the event log opens.</summary>
        public static IReadOnlyList<string> Problems => problems;

        /// <summary>Returns the role: "arbiter" on the arbiter, else -labrole, else "host" with -labhost and "client" without it.</summary>
        public static string Role => IsLabArbiter ? LabHarness.ArbiterRole : Get("labrole", Has("labhost") ? LabHarness.HostRole : LabHarness.ClientRolePrefix);

        /// <summary>Returns the run folder of a lab instance: -labout, else LabOut in the save data folder.</summary>
        public static string RunDir => Get("labout", Path.Combine(GenFilePaths.SaveDataFolderPath, "LabOut"));

        static bool IsArbiterOfLabHost => !IsLabInstance && IsFlagIn(Environment.GetCommandLineArgs(), "arbiter");

        static string[] Arguments
        {
            get
            {
                if (arguments != null) return arguments;
                string[] commandLine = Environment.GetCommandLineArgs();
                if (!IsArbiterOfLabHost) return arguments = commandLine;
                string text = Environment.GetEnvironmentVariable(ArbiterArgumentsVariable) ?? "";
                return arguments = commandLine.Concat(text.Split('\n').Where(line => line.Length > 0)).ToArray();
            }
        }

        /// <summary>Returns true when the flag "-name" is given.</summary>
        public static bool Has(string name) => IsFlagIn(Arguments, name);

        /// <summary>Returns the value of "-name=value". A missing or empty value gives the default, null without one.</summary>
        public static string Get(string name, string defaultValue = null) =>
            TryGetValueIn(Arguments, name, out string value) && value.Length > 0 ? value : defaultValue;

        // The rule of GenCommandLine.CommandLineArgPassed: an argument equals "name" or "-name", in any letter case.
        static bool IsFlagIn(string[] list, string name)
        {
            foreach (string argument in list)
                if (IsArgumentName(argument, name)) return true;
            return false;
        }

        // The rule of GenCommandLine.TryGetCommandLineArg: the first argument "name=value" or "-name=value" with exactly one "=".
        static bool TryGetValueIn(string[] list, string name, out string value)
        {
            foreach (string argument in list)
            {
                string[] parts = argument.Split('=');
                if (parts.Length == 2 && IsArgumentName(parts[0], name)) { value = parts[1]; return true; }
            }
            value = null;
            return false;
        }

        static bool IsArgumentName(string text, string name) =>
            string.Compare(text, name, ignoreCase: true) == 0 || string.Compare(text, "-" + name, ignoreCase: true) == 0;

        /// <summary>Returns the integer value of "-name=value" in [min, max]. A bad value gives the default and a problem line.</summary>
        public static int GetInt(string name, int defaultValue, int min, int max)
        {
            string text = Get(name);
            if (text == null) return defaultValue;
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= min && value <= max) return value;
            problems.Add($"-{name}={text} is not an integer in {min}..{max}, using {defaultValue}");
            return defaultValue;
        }

        /// <summary>Returns the number value of "-name=value" in [min, max]. NaN, infinity and a bad value give the default and a problem line.</summary>
        public static float GetFloat(string name, float defaultValue, float min, float max)
        {
            string text = Get(name);
            if (text == null) return defaultValue;
            if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
                && !float.IsNaN(value) && !float.IsInfinity(value) && value >= min && value <= max) return value;
            problems.Add($"-{name}={text} is not a number in {min}..{max}, using {defaultValue}");
            return defaultValue;
        }

        /// <summary>Returns the enum member of "-name=value", in any letter case. A bad value gives the default and a problem line.</summary>
        public static T GetEnum<T>(string name, T defaultValue) where T : struct
        {
            string text = Get(name);
            if (text == null) return defaultValue;
            foreach (string memberName in Enum.GetNames(typeof(T)))
                if (string.Equals(memberName, text.Trim(), StringComparison.OrdinalIgnoreCase)) return (T)Enum.Parse(typeof(T), memberName);
            problems.Add($"-{name}={text} is not one of {string.Join(", ", Enum.GetNames(typeof(T))).ToLowerInvariant()}, using {defaultValue.ToString().ToLowerInvariant()}");
            return defaultValue;
        }

        /// <summary>Returns the comma-separated integers of "-name=a,b,c". A bad item gives a problem line and is skipped.</summary>
        public static List<int> GetIntList(string name)
        {
            var result = new List<int>();
            foreach (string item in SplitList(name))
            {
                if (int.TryParse(item, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value >= 0) result.Add(value);
                else problems.Add($"-{name}: item '{item}' is not a non-negative integer, skipped");
            }
            return result;
        }

        /// <summary>Returns the comma-separated names of "-name=a,b,c", lower case, without empty items.</summary>
        public static List<string> GetNameList(string name)
        {
            var result = new List<string>();
            foreach (string item in SplitList(name)) result.Add(item.ToLowerInvariant());
            return result;
        }

        // Returns the trimmed, non-empty items of "-name=a,b,c". A missing argument gives no items.
        static List<string> SplitList(string name)
        {
            var items = new List<string>();
            string text = Get(name);
            if (text == null) return items;
            foreach (string item in text.Split(','))
                if (item.Trim().Length > 0) items.Add(item.Trim());
            return items;
        }
    }
}
