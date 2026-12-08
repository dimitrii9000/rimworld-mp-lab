// Multiplayer disposes the traces of a sync opinion with ClientSyncOpinion.Clear.
// LabTraceArchive.ClearPrefix stops that call while the opinion has a hold here. The last release then makes the stopped call.
using System.Collections.Generic;
using Multiplayer.Client;

namespace MpLab
{
    public static class LabKeptOpinions
    {
        /// <summary>The lock of the kept opinions, of the trace archive and of the session comparison.</summary>
        internal static readonly object Lock = new object();

        sealed class KeptOpinion
        {
            public int Holds;
            // Multiplayer still lists a held opinion whose Clear was not stopped, and clears it itself.
            public bool IsClearStopped;
        }

        // Prepatcher scans this type before Multiplayer.dll loads, so the keys are object (docs/lab-reference.md).
        static readonly Dictionary<object, KeptOpinion> keptOpinions = new Dictionary<object, KeptOpinion>();

        /// <summary>Adds one hold on the opinion. Call it under Lock.</summary>
        internal static void Hold(object opinion)
        {
            if (!keptOpinions.TryGetValue(opinion, out var kept)) keptOpinions[opinion] = kept = new KeptOpinion();
            kept.Holds++;
        }

        /// <summary>Removes one hold. Call it under Lock.</summary>
        internal static void Release(object opinion)
        {
            if (!keptOpinions.TryGetValue(opinion, out var kept)) return;
            if (--kept.Holds > 0) return;
            keptOpinions.Remove(opinion);
            if (kept.IsClearStopped) ((ClientSyncOpinion)opinion).Clear(); // ClearPrefix lets this call through, because no one holds the opinion now
        }

        /// <summary>Returns true while someone holds the opinion. Call it under Lock.</summary>
        internal static bool TryStopClear(object opinion)
        {
            if (!keptOpinions.TryGetValue(opinion, out var kept)) return false;
            kept.IsClearStopped = true;
            return true;
        }
    }
}
