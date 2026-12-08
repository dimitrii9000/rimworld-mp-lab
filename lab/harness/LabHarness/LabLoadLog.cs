// -labloadlog: writes every warning and error of the game (type, text, short stack) to loadlog_<role>.txt in the run folder.
// A Mod constructor starts it, so it also sees def and XML loading. LabLogRecorder writes the file.
using System;
using System.IO;
using Verse;

namespace MpLab
{
    public class LabLoadLogMod : Mod
    {
        public LabLoadLogMod(ModContentPack content) : base(content)
        {
            try
            {
                bool isLabPeer = LabArgs.IsLabInstance || LabArgs.IsLabArbiter;
                if (!isLabPeer || !LabArgs.Has("labloadlog")) return;
                string dir = LabArgs.RunDir;
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "loadlog_" + LabArgs.Role + ".txt");
                LabLogRecorder.OpenLoadLog(path);
                Log.Message("[MpLab] loadlog on: " + path);
            }
            catch (Exception e) { Log.Message("[MpLab] loadlog failed " + e); }
        }
    }
}
