using System;
using System.Globalization;
using System.IO;

namespace WTTG2MP.Core.Director
{
    /// <summary>The director's cards (wire values; plan M7 "The threat deck").</summary>
    public enum DirectorCard : byte
    {
        None = 0,
        Knock = 1,
        Message = 2,
        FalseAlert = 3,
        Virus = 4,
        Blackout = 5,
        Hack = 6,
        Trace = 7,
        Breather = 8,
        Cult = 9,
        Lucas = 10,
        DollMaker = 11,
        Wake = 12,
    }

    /// <summary>What a card is: scares are always allowed, nuisances and lethal threats wait for grace and respites.</summary>
    public enum CardKind : byte
    {
        Scare = 0,
        Nuisance = 1,
        Lethal = 2,
        /// <summary>"Wake the building": not a threat, but not in the opening grace either.</summary>
        Wake = 3,
    }

    /// <summary>When a card fires: now, or as a trap when the hacker does something.</summary>
    public enum DirectorTrigger : byte
    {
        Now = 0,
        AtPc = 1,
        AwayFromPc = 2,
        Outside = 3,
        Bathroom = 4,
        MainRoom = 5,
        Online = 6,
        /// <summary>The breather's: his next dead drop roll (by nature).</summary>
        DeadDrop = 7,
    }

    /// <summary>Why a card cannot be played or fire now (the deck's status line); Ok = ready.</summary>
    public enum DirectorReason : byte
    {
        Ok = 0,
        NotLive = 1,
        Paused = 2,
        NightOver = 3,
        UnknownCard = 4,
        BadTrigger = 5,
        BadText = 6,
        NoBudget = 7,
        Cooldown = 8,
        UsedUp = 9,
        AlreadyArmed = 10,
        TrapsFull = 11,
        LethalTrapArmed = 12,
        OpeningGrace = 13,
        Respite = 14,
        ThreatsNotBegun = 15,
        LucasNotArmed = 16,
        ThreatRunning = 17,
        BeingHacked = 18,
        Offline = 19,
        NotAtPc = 20,
        NoScanner = 21,
        NoTrace = 22,
        TraceShort = 23,
        NoFirstDelivery = 24,
        NoCultSpawn = 25,
        PowerOff = 26,
        LockedOut = 27,
        DollMakerDone = 28,
        AlreadyAwake = 29,
        HacksNotBegun = 30,
        Failed = 31,
        NoAnswer = 32,
        Busy = 33,
        NoTrap = 34,
        /// <summary>Auto mode is on: the robot plays the deck, the director's own plays wait.</summary>
        AutoMode = 35,
        /// <summary>The hacker has not opened the Doll Maker's site yet (0.13.3, protocol 1.11).</summary>
        DollMakerNotReleased = 36,
        /// <summary>Mode D "Knocked out": the player is out of play for a while (protocol 1.12; mode B never sends it).</summary>
        KnockedOut = 37,
    }

    /// <summary>Budget presets (owner question 1).</summary>
    public enum DirectorBudget : byte
    {
        Slow = 0,
        Normal = 1,
        Fast = 2,
    }

    /// <summary>Who sends the night's threats (owner question 2).</summary>
    public enum DirectorSource : byte
    {
        /// <summary>The game's own threats are held while a director is there (back while none is, and when he is gone for good).</summary>
        DirectorOnly = 0,
        GameAndDirector = 1,
    }

    /// <summary>When Lucas may be sent (owner question 3).</summary>
    public enum LucasFrom : byte
    {
        ThreatsBegun = 0,
        /// <summary>Only once the game itself has armed Lucas (its key count; owner answer 3b).</summary>
        GameArmed = 1,
        Anytime = 2,
    }

    /// <summary>The hacker's warning before a lethal card (owner question 4).</summary>
    public enum HackerCue : byte
    {
        /// <summary>"You feel watched..." 3 s before (owner answer 4a).</summary>
        Vague = 0,
        None = 1,
        /// <summary>"The director sent Lucas" when it fires.</summary>
        Named = 2,
    }

    /// <summary>The run's result (owner question 6).</summary>
    public enum DirectorResult : byte
    {
        None = 0,
        HackerWon = 1,
        DirectorWon = 2,
        /// <summary>The run ended otherwise (the host left, no winner shown).</summary>
        NoWinner = 3,
    }

    /// <summary>
    /// The host's director settings (<c>[Director]</c> in wttg2mp.cfg, owner answers 23 Oct 2026). Sent at the end of Welcome after
    /// the cheat switch, in the Steam lobby data (key <c>director</c>) and in every DirectorState. Q5 was answered "no": there is no
    /// direct kill and no setting for it (fairness rule 1 holds always).
    /// </summary>
    public sealed class DirectorSettings
    {
        public const byte FormatVersion = 1;

        public DirectorBudget Budget = DirectorBudget.Normal;
        public DirectorSource Source = DirectorSource.DirectorOnly;
        public LucasFrom Lucas = LucasFrom.GameArmed;
        public HackerCue Cue = HackerCue.Vague;
        /// <summary>A winner on the summary card (owner answer 6a); off = the summary only.</summary>
        public bool Winner = true;
        public int StartPoints = 3;
        /// <summary>Seconds of run time per point (the preset's; 0 = the preset decides).</summary>
        public float RegenSeconds;
        /// <summary>The most points the director can save (0 = the preset decides).</summary>
        public int Cap;
        public float RespiteLethal = 90f;
        public float RespiteAny = 20f;
        public float OpeningGrace = 120f;
        public float TrapExpiry = 240f;

        public float Regen { get { return RegenSeconds > 0f ? RegenSeconds : PresetRegen(Budget); } }
        public int MaxPoints { get { return Cap > 0 ? Cap : PresetCap(Budget); } }

        public static float PresetRegen(DirectorBudget b) { return b == DirectorBudget.Slow ? 45f : b == DirectorBudget.Fast ? 20f : 30f; }
        public static int PresetCap(DirectorBudget b) { return b == DirectorBudget.Slow ? 8 : b == DirectorBudget.Fast ? 12 : 10; }

        public DirectorSettings Clone() { return (DirectorSettings)MemberwiseClone(); }

        /// <summary>Every number in its range (a bad config entry or wire value cannot break the rules).</summary>
        public DirectorSettings Clamped()
        {
            DirectorSettings c = Clone();
            if (!Enum.IsDefined(typeof(DirectorBudget), c.Budget)) c.Budget = DirectorBudget.Normal;
            if (!Enum.IsDefined(typeof(DirectorSource), c.Source)) c.Source = DirectorSource.DirectorOnly;
            if (!Enum.IsDefined(typeof(LucasFrom), c.Lucas)) c.Lucas = LucasFrom.GameArmed;
            if (!Enum.IsDefined(typeof(HackerCue), c.Cue)) c.Cue = HackerCue.Vague;
            c.StartPoints = Clamp(c.StartPoints, 0, 20);
            c.RegenSeconds = c.RegenSeconds <= 0f || float.IsNaN(c.RegenSeconds) ? 0f : Clamp(c.RegenSeconds, 5f, 600f);
            c.Cap = c.Cap <= 0 ? 0 : Clamp(c.Cap, 1, 20);
            c.RespiteLethal = Clamp(c.RespiteLethal, 0f, 600f);
            c.RespiteAny = Clamp(c.RespiteAny, 0f, 300f);
            c.OpeningGrace = Clamp(c.OpeningGrace, 0f, 900f);
            c.TrapExpiry = Clamp(c.TrapExpiry, 30f, 1800f);
            return c;
        }

        static int Clamp(int v, int lo, int hi) { return v < lo ? lo : v > hi ? hi : v; }
        static float Clamp(float v, float lo, float hi) { return float.IsNaN(v) ? lo : v < lo ? lo : v > hi ? hi : v; }

        public bool SameAs(DirectorSettings o)
        {
            return o != null && Budget == o.Budget && Source == o.Source && Lucas == o.Lucas && Cue == o.Cue && Winner == o.Winner
                && StartPoints == o.StartPoints && RegenSeconds == o.RegenSeconds && Cap == o.Cap && RespiteLethal == o.RespiteLethal
                && RespiteAny == o.RespiteAny && OpeningGrace == o.OpeningGrace && TrapExpiry == o.TrapExpiry;
        }

        public void Write(BinaryWriter w)
        {
            w.Write(FormatVersion);
            w.Write((byte)Budget);
            w.Write((byte)Source);
            w.Write((byte)Lucas);
            w.Write((byte)Cue);
            w.Write(Winner);
            w.Write((byte)StartPoints);
            w.Write(RegenSeconds);
            w.Write((byte)Cap);
            w.Write(RespiteLethal);
            w.Write(RespiteAny);
            w.Write(OpeningGrace);
            w.Write(TrapExpiry);
        }

        /// <summary>Reads (and clamps) the settings; new fields go at the end, read only when present.</summary>
        public static DirectorSettings Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v < 1) throw new IOException("bad director settings version " + v);
            var s = new DirectorSettings
            {
                Budget = (DirectorBudget)r.ReadByte(),
                Source = (DirectorSource)r.ReadByte(),
                Lucas = (LucasFrom)r.ReadByte(),
                Cue = (HackerCue)r.ReadByte(),
                Winner = r.ReadBoolean(),
                StartPoints = r.ReadByte(),
                RegenSeconds = r.ReadSingle(),
                Cap = r.ReadByte(),
                RespiteLethal = r.ReadSingle(),
                RespiteAny = r.ReadSingle(),
                OpeningGrace = r.ReadSingle(),
                TrapExpiry = r.ReadSingle(),
            };
            return s.Clamped();
        }

        /// <summary>The Steam lobby's value: the preset's name (an invite shows it).</summary>
        public string LobbyValue { get { return Budget.ToString().ToLowerInvariant(); } }

        public static bool TryParseBudget(string v, out DirectorBudget b)
        {
            b = DirectorBudget.Normal;
            if (string.IsNullOrEmpty(v)) return false;
            switch (v.Trim().ToLowerInvariant())
            {
                case "slow": b = DirectorBudget.Slow; return true;
                case "normal": b = DirectorBudget.Normal; return true;
                case "fast": b = DirectorBudget.Fast; return true;
                default: return false;
            }
        }

        /// <summary>One line for the lobby and F8 ("Normal budget: 3 to start, +1 per 30 s, at most 10; ...").</summary>
        public string Describe()
        {
            return Budget + " budget: " + StartPoints + " to start, +1 per " + Regen.ToString("0", CultureInfo.InvariantCulture) + " s, at most " + MaxPoints
                + "; " + (Source == DirectorSource.DirectorOnly ? "only the director sends threats" : "the game's threats too")
                + "; Lucas " + (Lucas == LucasFrom.GameArmed ? "once the game armed him" : Lucas == LucasFrom.ThreatsBegun ? "once the threats began" : "at any time")
                + "; cue " + (Cue == HackerCue.Vague ? "vague" : Cue == HackerCue.Named ? "named" : "none")
                + (Winner ? "; a winner" : "; no winner");
        }
    }
}
