// The ids of the things that a synced scenario setup makes. The game saves this component, so every join point
// carries the ids. docs/lab-reference.md (Rules for scenario code) says why a static field cannot keep them.
// The game adds this component to a new game and to a loaded save without it. A game without the harness loads a save with
// this component, but logs two errors.
using Verse;

namespace MpLab
{
    public class LabScenarioIds : GameComponent
    {
        // The caravan of the roads scenario. LabScenarioRoads.SyncedMakeCaravan sets it.
        public int? RoadsCaravanId;
        // The shuttle and the animal of the shuttle scenario. LabScenarioShuttle.SyncedSpawn sets them.
        public int? ShuttleId, ShuttleAnimalId;

        // Game.FillComponents calls this constructor through reflection.
        public LabScenarioIds(Game game) { }

        /// <summary>Returns the component of the game that runs now.</summary>
        public static LabScenarioIds OfCurrentGame => Current.Game.GetComponent<LabScenarioIds>();

        public override void ExposeData()
        {
            Scribe_Values.Look(ref RoadsCaravanId, "roadsCaravanId");
            Scribe_Values.Look(ref ShuttleId, "shuttleId");
            Scribe_Values.Look(ref ShuttleAnimalId, "shuttleAnimalId");
        }
    }
}
