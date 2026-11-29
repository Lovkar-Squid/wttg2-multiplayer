using System;

namespace WTTG2MP.Core.Anomaly
{
    /// <summary>The game's gates for the threats the limit may send, read on the host each frame (plan "At the limit").</summary>
    public struct ThreatGates
    {
        public bool Live;
        public bool MutexIdle;
        public bool Locked;
        public bool BeingHacked;
        /// <summary>The game's own threat activation happened (StageManager.threatsActivated): lethal threats allowed.</summary>
        public bool ThreatsActivated;
        public bool PowerOn;
        public bool LockedOut;
        public bool OpenForHacks;
        /// <summary>The hacker sits at the PC (PLAYER_STATE.COMPUTER).</summary>
        public bool AtComputer;
        public bool Online;
        /// <summary>The cult has a normal spawn for the hacker's location.</summary>
        public bool CultSpawnHere;

        /// <summary>Whether <paramref name="t"/> may be sent now.</summary>
        public bool Pass(EscalationThreat t)
        {
            if (!Live || !MutexIdle || Locked || BeingHacked) return false;
            switch (t)
            {
                case EscalationThreat.Blackout: return PowerOn && !LockedOut;
                case EscalationThreat.Hack: return OpenForHacks && AtComputer && Online;
                case EscalationThreat.Cult: return ThreatsActivated && PowerOn && CultSpawnHere;
                case EscalationThreat.Hitman: return ThreatsActivated && PowerOn;
                default: return false;
            }
        }
    }

    /// <summary>
    /// What happens at the limit (plan "At the limit", decisions R56): the preset's ladder, first entry whose gates pass; if
    /// none passes it retries every 5 s, after 60 s it "holds" (the meter says so) and fires as soon as one passes; a second
    /// escalation waits 8 minutes after the last one (danger may reach the limit again, then it holds).
    /// </summary>
    public sealed class EscalationPlanner
    {
        public const double RetrySeconds = 5, HoldAfter = 60, Cooldown = 480;

        readonly EscalationThreat[] ladder;
        double limitSince = -1;
        double nextTry = double.MinValue;
        double lastFired = double.MinValue;

        public EscalationPlanner(EscalationThreat[] ladder)
        {
            this.ladder = ladder ?? new EscalationThreat[0];
        }

        public EscalationThreat[] Ladder { get { return ladder; } }
        /// <summary>At the limit, but nothing can be sent (gates for 60 s, or the cooldown).</summary>
        public bool Holding { get; private set; }
        public int Fired { get; private set; }
        public double LastFiredAt { get { return lastFired; } }

        public bool CoolingDown(double now) { return now - lastFired < Cooldown; }

        /// <summary>The threat to send now, or None. The caller fires it and calls <see cref="Done"/> on success.</summary>
        public EscalationThreat Tick(double now, bool atLimit, ThreatGates gates)
        {
            if (!atLimit)
            {
                limitSince = -1;
                Holding = false;
                nextTry = double.MinValue;
                return EscalationThreat.None;
            }
            if (limitSince < 0) limitSince = now;
            if (CoolingDown(now))
            {
                Holding = true;
                return EscalationThreat.None;
            }
            if (now < nextTry) return EscalationThreat.None;
            foreach (EscalationThreat t in ladder)
                if (gates.Pass(t)) return t;
            Holding = now - limitSince >= HoldAfter;
            nextTry = now + (Holding ? 0.5 : RetrySeconds);
            return EscalationThreat.None;
        }

        /// <summary>The threat went out: the cooldown starts.</summary>
        public void Done(double now)
        {
            lastFired = now;
            Fired++;
            limitSince = -1;
            Holding = false;
            nextTry = double.MinValue;
        }

        /// <summary>The entry point failed (an exception): try again in 5 s.</summary>
        public void Failed(double now)
        {
            nextTry = now + RetrySeconds;
        }

        /// <summary>Smoke only: forget the cooldown.</summary>
        public void ClearCooldown()
        {
            lastFired = double.MinValue;
            Holding = false;
            nextTry = double.MinValue;
        }
    }
}
