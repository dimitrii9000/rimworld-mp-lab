// The run options of a lab instance. LabHarness reads them once at startup from the -lab* arguments (LabArgs).
// The arguments are in docs/lab-reference.md.
using System.Collections.Generic;

namespace MpLab
{
    public static class LabRunOptions
    {
        // Defaults of a missing argument, for an instance that a person starts by hand. They equal the parameter defaults
        // of lab/tools/Run-LabTest.ps1.
        const int DefaultRunTicks = 60000, DefaultPort = 30577, DefaultSpeed = 3, DefaultKitColonists = 6;
        const float DefaultTimeoutMinutes = 45f;
        const string DefaultSeed = "mplab";

        public static int RunTicks { get; private set; } = DefaultRunTicks;
        public static float TimeoutMinutes { get; private set; } = DefaultTimeoutMinutes;
        public static int Port { get; private set; } = DefaultPort;
        /// <summary>Returns the game speed that this instance votes for.</summary>
        public static int Speed { get; private set; } = DefaultSpeed;
        public static string Seed { get; private set; } = DefaultSeed;
        /// <summary>Returns the number of peers, the host included, that must play before the run starts.</summary>
        public static int ExpectedPlayers { get; private set; } = 1;
        public static int KitColonists { get; private set; } = DefaultKitColonists;
        /// <summary>Returns the real seconds between two fuzz clicks. Zero or a negative value turns the fuzz bot off.</summary>
        public static float FuzzEverySeconds { get; private set; }
        /// <summary>Returns the Multiplayer save that the host hosts, or null for a new colony.</summary>
        public static string LoadFile { get; private set; }
        /// <summary>Returns the played ticks at which a client rejoins on purpose.</summary>
        public static IReadOnlyList<int> ForcedRejoinMarks { get; private set; } = new List<int>();
        /// <summary>Returns how the caravan scenario puts pawns into the seats of a vehicle (-labvehmode).</summary>
        public static LabScenarioCaravan.SeatMode VehicleSeatMode { get; private set; }

        /// <summary>Returns true in the record-only mode for a human player (-labplay).</summary>
        public static bool IsPlayMode { get; private set; }
        public static bool HasArbiter { get; private set; }
        public static bool IsAsyncTime { get; private set; }
        public static bool IsMultifaction { get; private set; }
        public static bool IsRejoinAfterDesync { get; private set; }
        /// <summary>Returns true when the host and the clients run the map update and the camera like the PC of a player (-labmapupdate).</summary>
        public static bool IsMapUpdateOn { get; private set; }
        public static bool HasKit { get; private set; }
        public static bool IsFuzzModOnly { get; private set; }
        /// <summary>Returns true when the instance exports the texts of the active language and quits (-labexporttexts).</summary>
        public static bool IsTextExport { get; private set; }

        internal static void Read()
        {
            RunTicks = LabArgs.GetInt("labticks", DefaultRunTicks, 1, int.MaxValue);
            TimeoutMinutes = LabArgs.GetFloat("labtimeout", DefaultTimeoutMinutes, 0.1f, 1e6f);
            Port = LabArgs.GetInt("labport", DefaultPort, 1, 65535);
            Speed = LabArgs.GetInt("labspeed", DefaultSpeed, 0, 4);
            Seed = LabArgs.Get("labseed", DefaultSeed);
            ExpectedPlayers = LabArgs.GetInt("labplayers", 1, 1, 64);
            KitColonists = LabArgs.GetInt("labkitcolonists", DefaultKitColonists, 0, 100);
            FuzzEverySeconds = LabArgs.GetFloat("labfuzz", 0f, -1f, 3600f);
            LoadFile = LabArgs.Get("labload");
            ForcedRejoinMarks = LabArgs.GetIntList("labforcerejoin");
            VehicleSeatMode = LabArgs.GetEnum("labvehmode", LabScenarioCaravan.SeatMode.Ui);
            IsPlayMode = LabArgs.Has("labplay");
            HasArbiter = LabArgs.Has("labarbiter");
            IsAsyncTime = LabArgs.Has("labasync");
            IsMultifaction = LabArgs.Has("labmf");
            IsRejoinAfterDesync = LabArgs.Has("labrejoin");
            IsMapUpdateOn = LabArgs.Has("labmapupdate");
            HasKit = LabArgs.Has("labkit");
            IsFuzzModOnly = LabArgs.Has("labfuzzmod");
            IsTextExport = LabArgs.Has("labexporttexts");
        }
    }
}
