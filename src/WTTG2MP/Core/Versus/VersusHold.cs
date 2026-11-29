using System;

namespace WTTG2MP.Core.Versus
{
    /// <summary>
    /// One side's start hold, countdown and remote pause (plan M8 + M9 "A fair start" and "Pause"; decisions R120, R121). A world
    /// that goes live is held until both are live; the host then sends VersusStart and both count down and release together. Either
    /// player's pause holds both worlds; only the one who paused resumes; a lost link ends the hold the rival put on this side.
    /// The race clock runs only while <see cref="RaceRunning"/> (feed it to a <see cref="Anomaly.RunClock"/>). No Unity.
    /// </summary>
    public sealed class VersusHold
    {
        readonly VersusSide self;
        double countdownEnd = double.NaN;
        bool startSent;
        bool paused;
        VersusSide pauser;

        public VersusHold(VersusSide self) { this.self = self; }

        public VersusSide Self { get { return self; } }
        public bool OwnLive { get; private set; }
        public bool RivalLive { get; private set; }
        /// <summary>The race is over (or the rival is gone for good): nothing holds this world any more.</summary>
        public bool Over { get; private set; }
        /// <summary>The rival left before GO: this world plays alone (no race).</summary>
        public bool Solo { get; private set; }
        public bool CountdownBegun { get { return !double.IsNaN(countdownEnd); } }
        public bool Paused { get { return paused; } }
        public VersusSide PausedBy { get { return pauser; } }
        /// <summary>The rival paused: this side shows the opaque card and blocks its own Esc.</summary>
        public bool PausedByRival { get { return paused && pauser != self; } }

        public void OwnWentLive() { OwnLive = true; }

        /// <summary>The rival's world is live (the host: the guest's Ready; the guest: the host's state). Twice is harmless.</summary>
        public void RivalWentLive() { RivalLive = true; }

        /// <summary>The host only: both worlds are live and no start was sent yet; true once (then send VersusStart).</summary>
        public bool TakeStart()
        {
            if (self != VersusSide.Host || startSent || Over || !OwnLive || !RivalLive) return false;
            startSent = true;
            return true;
        }

        /// <summary>The countdown begins (the host when it sends VersusStart, the guest when it arrives). A second call is ignored.</summary>
        public void BeginCountdown(double real, double seconds)
        {
            if (CountdownBegun || Over) return;
            startSent = true;
            countdownEnd = real + Math.Max(0, seconds);
        }

        /// <summary>GO has passed (or the hold was lifted for good).</summary>
        public bool Released(double real) { return Over || Solo || (CountdownBegun && real >= countdownEnd); }

        /// <summary>The number on the card: 3, 2, 1 during the countdown; 0 at GO and before the countdown.</summary>
        public int CountdownShown(double real)
        {
            if (!CountdownBegun || Released(real)) return 0;
            return (int)Math.Ceiling(countdownEnd - real);
        }

        /// <summary>This world stands (time scale 0): before GO, or paused by either player.</summary>
        public bool Held(double real) { return !Over && !Solo && (!Released(real) || paused); }

        /// <summary>The race clock runs: after GO, not paused, not over.</summary>
        public bool RaceRunning(double real) { return !Over && !Solo && Released(real) && !paused; }

        /// <summary>A pause by <paramref name="by"/> (own Esc or the rival's VersusPause). Refused before GO, after the race, or when paused.</summary>
        public bool Pause(VersusSide by, double real)
        {
            if (paused || Over || Solo || !Released(real)) return false;
            paused = true;
            pauser = by;
            return true;
        }

        /// <summary>Only the one who paused resumes.</summary>
        public bool Resume(VersusSide by)
        {
            if (!paused || by != pauser) return false;
            paused = false;
            return true;
        }

        /// <summary>The link was lost (after the 5 s detection): a pause the rival put on this world ends; this side's own stays.</summary>
        public bool LinkLost()
        {
            if (!PausedByRival) return false;
            paused = false;
            return true;
        }

        /// <summary>The rival is gone for good: every hold ends; before GO this world plays on alone.</summary>
        public void RivalGone(double real)
        {
            if (PausedByRival) paused = false;
            if (!Released(real)) Solo = true;
            Over = true;
        }

        /// <summary>The race was decided: the hold is lifted (a pause the rival put on this world too).</summary>
        public void End()
        {
            if (PausedByRival) paused = false;
            Over = true;
        }
    }
}
