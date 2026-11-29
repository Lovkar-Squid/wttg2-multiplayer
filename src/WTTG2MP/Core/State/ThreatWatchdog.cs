namespace WTTG2MP.Core.State
{
    /// <summary>
    /// The host's safety net for the game state that drives the operator's banner and refusals (the enemy mutex and the
    /// breaker lock-out). A threat may hold them as long as something of it is in the world or the game waits for the hacker
    /// (power off after a trip, the doll maker's trigger in the apartment); a hold with neither for <see cref="Limit"/> seconds,
    /// and no threat event in that time, is stale: a path the game never finishes (the doll maker's visit that started while
    /// the hacker was away from the PC, 11 Oct 2026). The caller then releases the game's state.
    /// </summary>
    public sealed class ThreatWatchdog
    {
        /// <summary>Seconds of real time a hold may last with nothing behind it.</summary>
        public double Limit = 300.0;

        byte heldState;
        bool heldLock;
        double since = -1;

        public bool Holding { get { return since >= 0; } }

        /// <summary>Seconds the current hold has had nothing behind it (0 when none).</summary>
        public double StaleFor(double now) { return since >= 0 ? now - since : 0; }

        /// <summary>
        /// One look at the game: true when the hold (<paramref name="enemyState"/> not idle or the night's end, or the
        /// lock-out) has had nothing behind it for <see cref="Limit"/> seconds. The timer restarts when the hold changes.
        /// </summary>
        public bool Stale(byte enemyState, bool lockedOut, bool somethingInWorld, bool waitingOnHacker, double now)
        {
            bool held = (enemyState != ThreatBoard.EnemyIdle && enemyState != ThreatBoard.EnemyLocked) || (lockedOut && enemyState != ThreatBoard.EnemyLocked);
            if (!held || somethingInWorld || waitingOnHacker)
            {
                since = -1;
                return false;
            }
            if (since < 0 || enemyState != heldState || lockedOut != heldLock)
            {
                heldState = enemyState;
                heldLock = lockedOut;
                since = now;
                return false;
            }
            return now - since >= Limit;
        }

        /// <summary>A threat event (a start, a step): the threat is moving, the timer restarts.</summary>
        public void Progress(double now)
        {
            if (since >= 0) since = now;
        }

        public void Reset() { since = -1; }
    }
}
