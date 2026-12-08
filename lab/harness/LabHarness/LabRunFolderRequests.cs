// A peer asks the lab peers on this PC for work through a file <prefix>_<name>.txt in the run folder that they share.
// Each peer polls the folder and takes each request file once.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace MpLab
{
    public sealed class LabRunFolderRequests
    {
        const float PollSeconds = 2f;

        readonly string prefix;
        readonly HashSet<string> taken = new HashSet<string>();
        // The real time of the last poll. Null before the first poll.
        float? lastPoll;

        /// <summary>Handles one kind of request. The prefix starts the file name of each request of this kind.</summary>
        public LabRunFolderRequests(string prefix)
        {
            this.prefix = prefix;
        }

        /// <summary>Writes an empty request file. A failed write gives an event log line.</summary>
        public void Post(string name)
        {
            string file = $"{prefix}_{name}.txt";
            try { File.WriteAllText(Path.Combine(LabHarness.RunDir, file), ""); }
            catch (Exception e) { LabHarness.LogEvent($"REQUEST {file} write failed " + e.Message); }
        }

        /// <summary>Returns the names of the request files that this peer has not taken yet. It reads the folder at most
        /// once per PollSeconds and gives an empty list between two reads.</summary>
        public List<string> TakeNewRequests()
        {
            var names = new List<string>();
            float now = Time.realtimeSinceStartup;
            if (lastPoll.HasValue && now - lastPoll.Value < PollSeconds) return names;
            lastPoll = now;
            foreach (string file in Directory.GetFiles(LabHarness.RunDir, prefix + "_*.txt"))
            {
                string name = Path.GetFileNameWithoutExtension(file).Substring(prefix.Length + 1);
                if (taken.Add(name)) names.Add(name);
            }
            return names;
        }
    }
}
