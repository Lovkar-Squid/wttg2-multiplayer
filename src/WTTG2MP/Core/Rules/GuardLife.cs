using System;

namespace WTTG2MP.Core.Rules
{
    /// <summary>The guard's life in mode A (plan M6 "guard down"), as the guest reports it to the host.</summary>
    public enum GuardStatus : byte
    {
        /// <summary>In the world.</summary>
        Alive = 0,
        /// <summary>A threat's sequence runs on the guard's machine (victim-local): it ends in a death or the guard survives.</summary>
        Dying = 1,
        /// <summary>Dead: the guard watches the operator console until the respawn.</summary>
        Down = 2,
        /// <summary>The guard's game reloads the world (the normal join and snapshot path) and puts the guard in the lobby.</summary>
        Respawning = 3,
    }

    /// <summary>What the game side has to do now for <see cref="GuardLife"/>.</summary>
    public enum GuardLifeAction : byte
    {
        None = 0,
        /// <summary>Dead: switch to the operator console (the guard's world stays loaded behind it).</summary>
        EnterConsole = 1,
        /// <summary>The time is up: leave the world; the session's normal join path loads it again.</summary>
        Reload = 2,
        /// <summary>The new world is live and the intro is over: stand the guard up and put the guard in the lobby.</summary>
        PlaceInLobby = 3,
        /// <summary>A victim sequence ended without a death (survived, or it never finished): the guard plays on.</summary>
        Survived = 4,
    }

    /// <summary>
    /// The guest's guard-down state machine (plan M6): Alive -> Dying (a victim sequence runs here) -> Down (60 s on the operator
    /// console) -> Respawning (the world reloads, the guard is put in the lobby) -> Alive. A sequence that ends without a death
    /// goes back to Alive; one that neither kills nor ends within <see cref="DyingTimeout"/> is given up (Alive, reported as
    /// failed). Time is the caller's clock in seconds (real time, so a paused host does not hold the respawn: the guard's own
    /// game runs on). Unit-tested; the game side only performs the actions it returns.
    /// </summary>
    public sealed class GuardLife
    {
        /// <summary>The longest victim sequence (the cult's figure despawns by itself after 60 s; the breather can take longer).</summary>
        public const double DyingTimeout = 240;
        /// <summary>The longest reload before the machine gives up waiting and lets the guard play where it stands.</summary>
        public const double RespawnTimeout = 180;

        double since;
        double downUntil;
        bool reloaded;
        bool worldLive;

        public GuardStatus Status { get; private set; }
        /// <summary>The victim sequence being run (0 = none): the host's sequence number, echoed in the outcome.</summary>
        public ushort Victim { get; private set; }
        public string KilledBy { get; private set; }
        public int Deaths { get; private set; }
        public int Respawns { get; private set; }

        /// <summary>Seconds left on the console (0 unless Down).</summary>
        public double SecondsLeft(double now)
        {
            return Status == GuardStatus.Down ? Math.Max(0, downUntil - now) : 0;
        }

        public bool InWorld { get { return Status == GuardStatus.Alive || Status == GuardStatus.Dying; } }

        /// <summary>A countdown as m:ss, rounded up (0:42; 1:00 for the full minute).</summary>
        public static string Countdown(double seconds)
        {
            int s = seconds <= 0 || double.IsNaN(seconds) ? 0 : (int)Math.Ceiling(seconds - 1e-9);
            return (s / 60) + ":" + (s % 60).ToString("00");
        }

        /// <summary>A victim sequence starts on this machine. False (ignored) unless the guard is alive and free.</summary>
        public bool StartVictim(ushort seq, double now)
        {
            if (Status != GuardStatus.Alive || seq == 0) return false;
            Status = GuardStatus.Dying;
            Victim = seq;
            since = now;
            return true;
        }

        /// <summary>
        /// The game's game over reached the guard (the jump's end): Down for <paramref name="downSeconds"/>. Also from Alive (a
        /// death without a sequence of ours, e.g. a mirror timing); ignored once down.
        /// </summary>
        public GuardLifeAction Died(string reason, double now, double downSeconds)
        {
            if (Status == GuardStatus.Down || Status == GuardStatus.Respawning) return GuardLifeAction.None;
            Status = GuardStatus.Down;
            KilledBy = reason ?? "";
            Deaths++;
            since = now;
            downUntil = now + Math.Max(0, downSeconds);
            reloaded = false;
            worldLive = false;
            return GuardLifeAction.EnterConsole;
        }

        /// <summary>The victim sequence ended without a death.</summary>
        public GuardLifeAction Survived()
        {
            if (Status != GuardStatus.Dying) return GuardLifeAction.None;
            Status = GuardStatus.Alive;
            return GuardLifeAction.Survived;
        }

        /// <summary>The guard's world went away (the title loaded or a reload started): what was pending is over.</summary>
        public void WorldEnded()
        {
            worldLive = false;
            if (Status == GuardStatus.Dying)
            {
                Status = GuardStatus.Alive; // the sequence died with its world
                Victim = 0;
            }
        }

        /// <summary>The new world is live and the guard can be moved (the intro handed over).</summary>
        public void WorldReady()
        {
            worldLive = true;
        }

        /// <summary>The guard stands in the lobby: alive again.</summary>
        public void Placed()
        {
            if (Status != GuardStatus.Respawning) return;
            Status = GuardStatus.Alive;
            Victim = 0;
            Respawns++;
        }

        /// <summary>The host ended the run (or the session): no respawn, everything back to the start.</summary>
        public void Reset()
        {
            Status = GuardStatus.Alive;
            Victim = 0;
            KilledBy = null;
            reloaded = false;
            worldLive = false;
        }

        /// <summary>Called every frame: the timers. Returns what the game side must do now (once per transition).</summary>
        public GuardLifeAction Tick(double now)
        {
            switch (Status)
            {
                case GuardStatus.Dying:
                    if (now - since >= DyingTimeout)
                    {
                        Status = GuardStatus.Alive;
                        return GuardLifeAction.Survived;
                    }
                    return GuardLifeAction.None;
                case GuardStatus.Down:
                    if (now >= downUntil)
                    {
                        Status = GuardStatus.Respawning;
                        since = now;
                        reloaded = true;
                        worldLive = false;
                        return GuardLifeAction.Reload;
                    }
                    return GuardLifeAction.None;
                case GuardStatus.Respawning:
                    if (reloaded && worldLive)
                    {
                        reloaded = false;
                        return GuardLifeAction.PlaceInLobby;
                    }
                    if (now - since >= RespawnTimeout)
                    {
                        Status = GuardStatus.Alive;
                        Victim = 0;
                        return GuardLifeAction.None;
                    }
                    return GuardLifeAction.None;
                default:
                    return GuardLifeAction.None;
            }
        }
    }
}
