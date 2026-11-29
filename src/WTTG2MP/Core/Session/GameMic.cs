namespace WTTG2MP.Core.Session
{
    /// <summary>
    /// The game's own microphone check (its option "Mic", on by default): while Lucas searches the room the game counts loud
    /// microphone levels and stages the caught doom. In a session the players talk on voice chat, so the check is off in every
    /// multiplayer mode unless the host turns on the lobby switch "Game microphone (Lucas hears you)" (owner answer 23 Oct
    /// 2026). Single player keeps the player's own option. The option is only overridden in memory (<see cref="MicOverride"/>);
    /// the player's options file never gets the override.
    /// </summary>
    public static class GameMic
    {
        /// <summary>
        /// The game's microphone check must be off in this process: a session is active and this is not a host with the switch on.
        /// The guest's world never runs Lucas' search for its own player (mirror world, mode A's guard is judged by the host), so a
        /// guest never listens.
        /// </summary>
        public static bool ForcedOff(bool sessionActive, bool isHost, bool hostSwitch)
        {
            return sessionActive && !(isHost && hostSwitch);
        }

        /// <summary>Whether the game listens to the microphone: the player's own option, unless forced off.</summary>
        public static bool Listens(bool sessionActive, bool isHost, bool hostSwitch, bool playerOption)
        {
            return playerOption && !ForcedOff(sessionActive, isHost, hostSwitch);
        }
    }

    /// <summary>
    /// Holds the player's own "Mic" value while the in-memory option reads off. The game keeps one options object, also in the
    /// lookup it writes to disk, so every write is wrapped: <see cref="BeforeWrite"/> puts the player's value back for the write and
    /// <see cref="AfterWrite"/> takes the override again.
    /// </summary>
    public sealed class MicOverride
    {
        /// <summary>The option reads off because of us.</summary>
        public bool Active { get; private set; }

        /// <summary>The player's own value while <see cref="Active"/>.</summary>
        public bool PlayerValue { get; private set; }

        /// <summary>
        /// One step: <paramref name="forceOff"/> = the option must read off now (a session, in a game world). Returns the value the
        /// option must have; <paramref name="current"/> is its value now.
        /// </summary>
        public bool Step(bool forceOff, bool current)
        {
            if (forceOff)
            {
                if (!Active)
                {
                    PlayerValue = current;
                    Active = true;
                }
                return false;
            }
            if (!Active) return current;
            Active = false;
            return PlayerValue;
        }

        /// <summary>The option's value for a write to disk (the player's own while the override is on).</summary>
        public bool BeforeWrite(bool current)
        {
            return Active ? PlayerValue : current;
        }

        /// <summary>The option's value after a write to disk.</summary>
        public bool AfterWrite(bool current)
        {
            return Active ? false : current;
        }
    }
}
