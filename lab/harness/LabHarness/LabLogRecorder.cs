// Counts the errors and warnings of the game and logs an ERROR or WARN line for each new first line of a message.
// It also writes loadlog_<role>.txt with -labloadlog and <role>_errors.txt in play mode, with the stacks.
// Postfixes on Log.Error and Log.Warning see every call, also after the game stops logging at its message limit.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace MpLab
{
    public static class LabLogRecorder
    {
        const int EventKeyMaxChars = 300, EventWarningKeysMax = 400;
        const int LoadLogStackLines = 8, ErrorFileStackLines = int.MaxValue;
        const int ErrorFileKeyMaxChars = 400, ErrorFileEntriesMax = 400;

        static readonly object recordLock = new object();
        static readonly HashSet<string> errorKeys = new HashSet<string>(), warningKeys = new HashSet<string>(), errorFileKeys = new HashSet<string>();
        static bool isPatched, isEventLogOn;
        static string loadLogPath, errorFilePath;

        /// <summary>Returns the number of Log.Error calls since the event log opened.</summary>
        public static int Errors { get; private set; }
        /// <summary>Returns the number of Log.Warning calls since the event log opened.</summary>
        public static int Warnings { get; private set; }
        /// <summary>Returns the number of different first lines of those errors.</summary>
        public static int UniqueErrors { get { lock (recordLock) return errorKeys.Count; } }

        /// <summary>Starts the counts and the ERROR and WARN lines. Call it after the event log of LabHarness opens.</summary>
        internal static void StartWritingToEventLog()
        {
            EnsureLogErrorAndWarningPatched();
            isEventLogOn = true;
        }

        /// <summary>Writes every warning and error to the file: the earlier ones of the log queue first, then every later one.</summary>
        internal static void OpenLoadLog(string path)
        {
            EnsureLogErrorAndWarningPatched();
            File.WriteAllText(path, "");
            lock (recordLock)
            {
                loadLogPath = path;
                foreach (var message in Log.Messages.ToList())
                    if (message.type != LogMessageType.Message) AppendToFile(path, BuildEntry(message.type.ToString(), "early", message.text, message.StackTrace, LoadLogStackLines));
            }
        }

        /// <summary>Writes each different error and each exception that no code catches, with its stack, to the file.</summary>
        internal static void OpenErrorFile(string path)
        {
            EnsureLogErrorAndWarningPatched();
            errorFilePath = path;
            // Unity reports an exception that no code catches only to its log callback.
            Application.logMessageReceivedThreaded += OnUnityLog;
        }

        static void EnsureLogErrorAndWarningPatched()
        {
            if (isPatched) return;
            isPatched = true;
            var harmony = new Harmony(LabHarness.HarmonyIdPrefix + ".log");
            harmony.Patch(AccessTools.Method(typeof(Log), nameof(Log.Error), new[] { typeof(string) }), postfix: new HarmonyMethod(typeof(LabLogRecorder), nameof(ErrorPost)));
            harmony.Patch(AccessTools.Method(typeof(Log), nameof(Log.Warning), new[] { typeof(string) }), postfix: new HarmonyMethod(typeof(LabLogRecorder), nameof(WarningPost)));
        }

        // __runOriginal is false when the prefix of another mod suppressed the message, for example to log it as a plain message.
        static void ErrorPost(string text, bool __runOriginal) => Record(LogType.Error, text, __runOriginal);

        static void WarningPost(string text, bool __runOriginal) => Record(LogType.Warning, text, __runOriginal);

        // The counts take a suppressed message too. The files do not.
        static void Record(LogType type, string text, bool isShownByGame)
        {
            lock (recordLock)
            {
                if (isEventLogOn) Count(type, text);
                if (!isShownByGame || (loadLogPath == null && errorFilePath == null)) return;
                string stack = new StackTrace(1).ToString();
                if (loadLogPath != null) AppendToFile(loadLogPath, BuildEntry(type.ToString(), DescribeGameState(), text, stack, LoadLogStackLines));
                if (type == LogType.Error) WriteErrorFileEntry(type, text, stack);
            }
        }

        static void Count(LogType type, string text)
        {
            string key = (text ?? "").Split('\n')[0];
            if (key.Length > EventKeyMaxChars) key = key.Substring(0, EventKeyMaxChars);
            if (type == LogType.Error)
            {
                Errors++;
                if (errorKeys.Add(key)) LabHarness.LogEvent("ERROR " + key);
                return;
            }
            Warnings++;
            if (warningKeys.Count < EventWarningKeysMax && warningKeys.Add(key)) LabHarness.LogEvent("WARN " + key);
        }

        static void OnUnityLog(string message, string stack, LogType type)
        {
            if (type != LogType.Exception && type != LogType.Assert) return;
            // This handler runs on any thread for every log message, so it must never throw.
            try { lock (recordLock) WriteErrorFileEntry(type, message, stack); }
            catch (Exception) { }
        }

        // Call it under the lock.
        static void WriteErrorFileEntry(LogType type, string text, string stack)
        {
            if (errorFilePath == null || errorFileKeys.Count >= ErrorFileEntriesMax) return;
            string key = (text ?? "") + "\n" + stack;
            if (key.Length > ErrorFileKeyMaxChars) key = key.Substring(0, ErrorFileKeyMaxChars);
            if (!errorFileKeys.Add(key)) return;
            AppendToFile(errorFilePath, BuildEntry(type.ToString(), DateTime.Now.ToString("HH:mm:ss") + " " + DescribeGameState(), text, stack, ErrorFileStackLines));
        }

        // Returns "### <type> [<when>] <text>" and the stack lines without the frames of Unity, of the game log and of this recorder.
        static string BuildEntry(string type, string when, string text, string stack, int maxStackLines)
        {
            var entry = new StringBuilder();
            entry.Append("### ").Append(type).Append(" [").Append(when).Append("] ").AppendLine((text ?? "").Replace("\r", ""));
            var lines = (stack ?? "").Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0
                && !line.StartsWith("UnityEngine.") && !line.StartsWith("Verse.Log:") && !line.Contains("Verse.Log.") && !line.Contains("(wrapper dynamic-method)")
                && !line.Contains("LogMessageQueue") && !line.Contains(nameof(LabLogRecorder))).Take(maxStackLines);
            foreach (var line in lines) entry.Append("    ").AppendLine(line);
            return entry.ToString();
        }

        static string DescribeGameState()
        {
            // The game state can be half built during loading. The entry then says "?".
            try { return Current.ProgramState + (Current.Game != null && Find.TickManager != null ? " t=" + Find.TickManager.TicksGame : ""); }
            catch (Exception) { return "?"; }
        }

        /// <summary>Appends the text to the file. It never throws.</summary>
        internal static void AppendToFile(string path, string text)
        {
            // A failed write has no other place to go. It must not break the caller of Log.Error.
            try { File.AppendAllText(path, text); }
            catch (Exception) { }
        }
    }
}
