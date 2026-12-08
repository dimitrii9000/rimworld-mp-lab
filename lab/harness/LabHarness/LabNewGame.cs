// The new colony of a lab host: like Root_Play.SetupForQuickTestPlay, with a fixed seed.
// An active scenario can change the world options (LabScenarios.RunNewGameSetup).
using System;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace MpLab
{
    public static class LabNewGame
    {
        const int MapSize = 250;

        public sealed class WorldOptions
        {
            public float PlanetCoverage = 0.3f;
            public OverallPopulation Population = OverallPopulation.Normal;
            /// <summary>Runs after the game chooses a random start tile, with the random state of the world seed. Null keeps that tile.</summary>
            public Action ChooseStartTile;
        }

        /// <summary>Queues the generation of the world and the map, then the start of the game.</summary>
        internal static void Queue(string worldSeed)
        {
            LabHarness.LogEvent("NEWGAME queue seed=" + worldSeed);
            var world = new WorldOptions();
            LabScenarios.RunNewGameSetup(world);
            LongEventHandler.QueueLongEvent(() =>
            {
                Setup(worldSeed, world);
                PageUtility.InitGameStart();
            }, "GeneratingMap", doAsynchronously: false, exceptionHandler: null);
        }

        static void Setup(string worldSeed, WorldOptions world)
        {
            Current.ProgramState = ProgramState.Entry;
            Game.ClearCaches();
            Current.Game = new Game();
            Current.Game.InitData = new GameInitData();
            Current.Game.Scenario = ScenarioDefOf.Crashlanded.scenario;
            Find.Scenario.PreConfigure();
            Current.Game.storyteller = new Storyteller(StorytellerDefOf.Cassandra, DifficultyDefOf.Rough);
            Current.Game.World = WorldGenerator.GenerateWorld(world.PlanetCoverage, worldSeed, OverallRainfall.Normal, OverallTemperature.Normal,
                world.Population, LandmarkDensity.Normal);
            Rand.PushState(GenText.StableStringHash(worldSeed));
            try
            {
                Find.GameInitData.ChooseRandomStartingTile();
                world.ChooseStartTile?.Invoke();
            }
            finally { Rand.PopState(); }
            Find.GameInitData.mapSize = MapSize;
            Find.Scenario.PostIdeoChosen();
        }
    }
}
