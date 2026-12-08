// The reason= values of <role>_summary.txt. docs/lab-reference.md describes each value.
namespace MpLab
{
    static class FinishReason
    {
        public const string TicksDone = "ticks-done", ScenarioDone = "scenario-done", ScenarioFailed = "scenario-failed",
            Timeout = "timeout", Disconnected = "disconnected";
    }
}
