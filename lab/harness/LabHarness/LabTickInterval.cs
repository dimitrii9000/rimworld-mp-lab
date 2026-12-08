namespace MpLab
{
    public sealed class LabTickInterval
    {
        readonly int ticks;
        // The interval of the last call that returned true. Null before that call.
        int? lastInterval;

        public LabTickInterval(int ticks) => this.ticks = ticks;

        /// <summary>Returns true for the first call in a new interval.</summary>
        public bool TryStartNext(int playedTicks)
        {
            int interval = playedTicks / ticks;
            if (interval == lastInterval) return false;
            lastInterval = interval;
            return true;
        }
    }
}
