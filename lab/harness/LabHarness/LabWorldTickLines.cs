// Every peer writes each state line at the same game tick, so peers with equal state write equal lines.
// The lines of the arbiter go to arbiter_events.log and change no game state.
using System;
using System.Collections.Generic;
using HarmonyLib;
using Multiplayer.Client;
using RimWorld.Planet;
using Verse;

namespace MpLab
{
    public static class LabWorldTickLines
    {
        sealed class TickLine
        {
            public string Prefix;
            public int IntervalTicks;
            public Func<string> BuildText;
            public int BuilderExceptions;
        }

        static readonly List<TickLine> lines = new List<TickLine>();

        /// <summary>Writes "&lt;prefix&gt; tick=&lt;game tick&gt; &lt;text&gt;" with the text of the builder at each game tick that is a
        /// multiple of the interval. Writes no line when the builder returns null. The text holds only state that every peer has.</summary>
        public static void Add(Harmony harmony, string prefix, int intervalTicks, Func<string> buildText)
        {
            if (lines.Count == 0)
                harmony.Patch(AccessTools.Method(typeof(World), nameof(World.WorldTick)), postfix: new HarmonyMethod(typeof(LabWorldTickLines), nameof(WorldTickPost)));
            lines.Add(new TickLine { Prefix = prefix, IntervalTicks = intervalTicks, BuildText = buildText });
        }

        static void WorldTickPost()
        {
            int tick = Find.TickManager.TicksGame;
            foreach (var line in lines)
            {
                if (tick % line.IntervalTicks != 0) continue;
                // Building a line must not change the random numbers of the simulation. An exception of a line builder would stop the world tick.
                Rand.PushState();
                // With multifaction, Multiplayer makes the spectator faction the player faction for the whole world tick
                // (AsyncWorldTimeComp.PreContext). The builders run as the faction of the home map, so every peer describes the same colony.
                FactionContext.Push(LabHarness.HomeMap?.ParentFaction);
                try
                {
                    string text = line.BuildText();
                    if (text != null) LabHarness.LogEvent($"{line.Prefix} tick={tick} {text}");
                }
                catch (Exception e) { if (line.BuilderExceptions++ == 0) LabHarness.LogEvent($"{line.Prefix} line failed {e.Message}"); }
                finally
                {
                    FactionContext.Pop();
                    Rand.PopState();
                }
            }
        }
    }
}
