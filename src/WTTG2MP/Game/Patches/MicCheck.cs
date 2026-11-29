using System;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;

namespace WTTG2MP.Game.Patches
{
    /// <summary>
    /// The game's microphone check in a session (Core <see cref="GameMic"/>, owner answer 23 Oct 2026): off in every multiplayer
    /// mode unless the host's lobby switch is on. The options object the game reads (<c>OptionDataHook.Ins.Options</c>) is the
    /// one in the lookup it writes to disk, so the override is in memory only and every <c>DataManager.WriteOptionData</c> writes
    /// the player's own value. Applied every frame in a game world and right before the game decides to open the microphone
    /// (<c>MicManager.gameLive</c>); given back when the world ends or the session stops.
    /// </summary>
    internal static class MicCheck
    {
        /// <summary>The check must be off now (a session that is not a host with the switch on).</summary>
        public static Func<bool> ForcedOff = () => false;

        static readonly MicOverride Override = new MicOverride();
        static Options held;

        /// <summary>The game's check listens right now (smoke).</summary>
        public static bool Listening
        {
            get
            {
                Options o = Current;
                return o != null && o.Mic;
            }
        }

        public static bool Overridden { get { return Override.Active; } }

        /// <summary>The player's own option while <see cref="Overridden"/>.</summary>
        public static bool PlayerValue { get { return Override.PlayerValue; } }

        static Options Current { get { return OptionDataHook.Ins != null ? OptionDataHook.Ins.Options : null; } }

        /// <summary>Per frame from the plugin.</summary>
        public static void Update()
        {
            bool world = GameBridge.Phase == GamePhase.Loading || GameBridge.Phase == GamePhase.Live;
            Apply(world && ForcedOff());
        }

        static void Apply(bool forceOff)
        {
            Options o = Current;
            if (held != null && held != o && Override.Active)
            {
                held.Mic = Override.Step(false, held.Mic); // a different options object: give the old one its value back
                MpLog.Info("game microphone check: the player's option is back (" + (held.Mic ? "on" : "off") + ")");
            }
            if (o == null)
            {
                if (held != null && Override.Active) held.Mic = Override.Step(false, held.Mic);
                if (!Override.Active) held = null;
                return;
            }
            bool was = Override.Active;
            o.Mic = Override.Step(forceOff, o.Mic);
            held = o;
            if (was != Override.Active)
                MpLog.Info(Override.Active
                    ? "game microphone check off for this session (the player's option " + (Override.PlayerValue ? "on" : "off") + " is kept; host switch: Game microphone)"
                    : "game microphone check: the player's option is back (" + (o.Mic ? "on" : "off") + ")");
        }

        /// <summary>Prefix on MicManager.gameLive: the game opens the microphone only if the option is on.</summary>
        public static void GameLivePrefix()
        {
            Apply(ForcedOff());
        }

        /// <summary>Prefix on DataManager.WriteOptionData: the file gets the player's own value.</summary>
        public static void WriteOptionDataPrefix()
        {
            if (held != null) held.Mic = Override.BeforeWrite(held.Mic);
        }

        /// <summary>Postfix on DataManager.WriteOptionData: the override again.</summary>
        public static void WriteOptionDataPostfix()
        {
            if (held != null) held.Mic = Override.AfterWrite(held.Mic);
        }
    }
}
