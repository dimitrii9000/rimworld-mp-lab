// -labload=<Multiplayer save .zip>: the host hosts a copy of a real Multiplayer save instead of a generated colony.
using System;
using System.IO;
using System.Runtime.CompilerServices;
using Multiplayer.Client;
using Multiplayer.Common;
using Verse;

namespace MpLab
{
    public static class LabLoad
    {
        /// <summary>Returns the server settings of the lab host. -labautosavemin=x sets an autosave every x Multiplayer minutes.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static ServerSettings BuildServerSettings()
        {
            var settings = new ServerSettings
            {
                gameName = "mplab",
                direct = true,
                directAddress = LabArgs.Get("labbind", "127.0.0.1") + ":" + LabRunOptions.Port,
                lan = false,
                steam = false,
                arbiter = LabRunOptions.HasArbiter,
                asyncTime = false,
                multifaction = false,
                desyncTraces = true,
                syncConfigs = true,
                timeControl = TimeControl.EveryoneControls,
            };
            // A human player keeps the default pauses of Multiplayer. Bots must never wait for a pause.
            if (!LabRunOptions.IsPlayMode)
            {
                settings.asyncTime = LabRunOptions.IsAsyncTime;
                settings.multifaction = LabRunOptions.IsMultifaction;
                settings.pauseOnLetter = PauseOnLetter.Never;
                settings.pauseOnJoin = false;
                settings.pauseOnDesync = false;
            }
            float autosaveMinutes = LabArgs.GetFloat("labautosavemin", 0f, 0f, 1e6f);
            if (autosaveMinutes > 0f)
            {
                settings.autosaveUnit = AutosaveUnit.Minutes;
                settings.autosaveInterval = autosaveMinutes;
                LabHarness.LogEvent($"PERF autosave every {autosaveMinutes} MP minutes");
            }
            return settings;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void Load(string path)
        {
            Replay.LoadReplay(new FileInfo(path), true, OnLoaded, null, "MpSimulatingServer", true);
        }

        static void OnLoaded()
        {
            try
            {
                var settings = BuildServerSettings();
                bool ok = HostWindow.TryStartLocalServer(settings);
                if (ok) HostUtil.HostServer(settings, true);
                LabRunLoop.IsHostStarted = true;
                LabHarness.LogHostStarted(ok, " tick=" + Find.TickManager.TicksGame);
            }
            catch (Exception e) { LabHarness.LogEvent("LOAD failed " + e); }
        }
    }
}
