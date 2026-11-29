namespace WTTG2MP.Core.Anomaly
{
    /// <summary>
    /// The anomaly run's own clock (review anomalies M-1): real seconds that pass only while the run may tick (the host's
    /// game is live and not paused, the operator can see). Ages, acknowledgement timeouts, the report lock, the quiet after a
    /// threat and the planner's timers all read it, so a pause or a lost guest stands everything still.
    /// </summary>
    public sealed class RunClock
    {
        double now;
        double lastReal = double.NaN;

        public RunClock(double start)
        {
            now = start;
        }

        public double Now { get { return now; } }

        /// <summary>One frame at real time <paramref name="real"/>: the clock moves by the time since the last running frame.</summary>
        public double Advance(double real, bool running)
        {
            if (running && !double.IsNaN(lastReal) && real > lastReal) now += real - lastReal;
            lastReal = running ? real : double.NaN;
            return now;
        }
    }
}
