namespace WTTG2MP.Core.Protocol
{
    /// <summary>
    /// Every message type on the wire. Ranges per subsystem (plan section 1.3); only the session and presence
    /// messages exist in M1, later chunks add theirs inside their range.
    /// </summary>
    public enum MsgType : byte
    {
        // 0x00-0x0F session
        Hello = 0x01,
        Welcome = 0x02,
        Reject = 0x03,
        Ping = 0x04,
        Pong = 0x05,
        Bye = 0x06,
        Resume = 0x07, // reserved: resume is a Hello with a resume token, answered by Welcome(resumed = true)
        PhaseChanged = 0x08,
        Ready = 0x09,

        // 0x10-0x1F presence
        AvatarState = 0x10,
        Chat = 0x11,

        // 0x20-0x3F world state (M2)
        FullSnapshot = 0x20,
        DoorChanged = 0x21,
        LightChanged = 0x22,
        PowerChanged = 0x23,
        Clock = 0x24,
        EnemyMutex = 0x25,
        ThreatsActivated = 0x26,
        /// <summary>M3: the operator console's view of the host (placed motion sensors, scanner, hack, warnings).</summary>
        OperatorState = 0x27,
        MotionSensorTripped = 0x28,
        /// <summary>M4: enemy actors as the host shows them (pose, visible parts, animator).</summary>
        Actors = 0x29,
        /// <summary>Operator intel: the hacker's PC (browser, timed sites, wifi and the police trace, keys, coins).</summary>
        PcState = 0x2A,
        /// <summary>Mode A: the delivered boxes, the motion sensors and the doll maker's marker as the guard's world must show them.</summary>
        GuardWorld = 0x2B,

        // 0x40-0x5F threats (M3: events for the operator's log; the banner itself follows the enemy mutex)
        ThreatEvent = 0x40,
        /// <summary>M4: every running threat and its step (after Ready, so a resume mid-threat is in the right phase).</summary>
        ThreatSnapshot = 0x41,
        /// <summary>M6 (mode A, protocol 1.8): a threat targets the guard; its sequence runs on the guard's machine.</summary>
        VictimStart = 0x42,
        /// <summary>M6: guest -> host, how the guard's victim sequence ended.</summary>
        VictimOutcome = 0x43,
        /// <summary>M6: guest -> host, the guard's life (guard down, respawning) and a look out of a hiding spot.</summary>
        GuardStatus = 0x44,
        /// <summary>M6: guest -> host, the guard arrived at or left the dead drop.</summary>
        GuardEvent = 0x45,
        /// <summary>M6: host -> guest, the co-op settings, the hitman's search, the guard as the host sees it.</summary>
        CoopState = 0x46,

        // 0x60-0x6F requests (M3: the operator's remote actions)
        Request = 0x60,
        RequestResult = 0x61,

        // 0x80-0x8F director (mode B, protocol 1.9): host -> guest 0x80-0x87, guest -> host 0x88-0x8F. In mode D (protocol 1.12)
        // they flow both ways: State/Result/Event/Summary from the owner of a world to its attacker, Play/Cancel back (the codecs do
        // not depend on the direction); DirectorAuto is refused in mode D (no robot).
        DirectorState = 0x80,
        DirectorResult = 0x81,
        DirectorEvent = 0x82,
        DirectorSummary = 0x83,
        DirectorPlay = 0x88,
        DirectorCancel = 0x89,
        /// <summary>Director -> host (protocol 1.10): auto mode on/off, the robot director plays the deck.</summary>
        DirectorAuto = 0x8A,

        // 0x90-0x9F versus (mode D "Hacker vs Hacker", protocol 1.12): both ways unless noted
        VersusState = 0x90,
        /// <summary>Host -> guest: the host's web save objects (the same web, owner answer Q1 a).</summary>
        VersusSeed = 0x91,
        /// <summary>Host -> guest: both worlds are live, the countdown and the race seed.</summary>
        VersusStart = 0x92,
        VersusPause = 0x93,
        VersusEnd = 0x94,
        /// <summary>Host -> guest: the referee's result and the end card.</summary>
        VersusResult = 0x95,

        // 0xA0-0xAF anomalies ("Operator + anomalies", protocol 1.5): host -> guest 0xA0-0xA7, guest -> host 0xA8-0xAF
        AnomalySpawn = 0xA0,
        AnomalyClear = 0xA1,
        AnomalySnapshot = 0xA2,
        AnomalyReportResult = 0xA3,
        DangerState = 0xA4,
        AnomalyScore = 0xA5,
        AnomalyReport = 0xA8,
        AnomalyAck = 0xA9,

        // 0xB0-0xBF cheats (protocol 1.6): host -> guest 0xB0-0xB7, guest -> host 0xB8-0xBF
        CheatState = 0xB0,
        CheatResult = 0xB1,
        CheatEvent = 0xB2,
        CheatRequest = 0xB8,
    }

    /// <summary>Where a game instance is in its title -> loading -> live cycle.</summary>
    public enum GamePhase : byte
    {
        Unknown = 0,
        Title = 1,
        Loading = 2,
        Live = 3,
        Ended = 4,
    }

    /// <summary>Session modes (plan 1.1): GhostTest (M1), Operator (mode E, M3), Guard (mode A, M5) and Director (mode B, M7) are playable; Versus (mode D, M8 + M9) is being built.</summary>
    public enum ModeId : byte
    {
        GhostTest = 0,
        Operator = 1,
        Guard = 2,
        Director = 3,
        Versus = 4,
        Coop = 5,
    }

    public enum Role : byte
    {
        None = 0,
        Host = 1,
        Guest = 2,
    }

    public enum RejectReason : byte
    {
        None = 0,
        BadMagic = 1,
        ProtocolMismatch = 2,
        GameBuildMismatch = 3,
        WrongPassword = 4,
        SessionFull = 5,
        ModeMismatch = 6,
        HandshakeTimeout = 7,
        Kicked = 8,
    }

    public static class ProtocolInfo
    {
        /// <summary>"W2MP" as a little-endian u32.</summary>
        public const uint Magic = 0x504D3257;
        public const ushort ProtoMajor = 1;
        /// <summary>
        /// 1 = M2 world-state messages (an older peer skips them as unknown types); 2 = M3 operator messages; 3 = M4 enemy
        /// actors, threat steps, kills and the threat snapshot; 4 = the operator's view of the hacker's PC; 5 = "Operator +
        /// anomalies" (the anomaly messages and the settings block at the end of Welcome); 6 = cheats (the cheat messages and the
        /// cheat switch after the settings block in Welcome); 7 = mode A "Hacker + Guard" (the guard's requests, appended request
        /// fields, the guard world message); 8 = mode A co-op threat rules (victim sequences on the guard's machine, the guard's
        /// status and dead drop events, the co-op state); 9 = mode B "Director" (the director messages and the director settings
        /// after the cheat switch in Welcome); 10 = the director's auto mode (the robot director: the auto request, the robot flag on events
        /// and the auto flag in the state, the robot's share in the summary); 11 = the doll maker's "site not visited" reason;
        /// 12 = mode D "Hacker vs Hacker" (the versus messages, the versus settings after the director settings in Welcome, the
        /// "knocked out" director reason); 13 = mode D's coin guard (the coins taken back in VersusState and in the summary) and the
        /// police tip-off (its share at the end of the versus settings).
        /// </summary>
        public const ushort ProtoMinor = 13;
        public const int DefaultPort = 26950;
        /// <summary>Largest accepted frame payload; larger is a protocol error.</summary>
        public const int MaxFrameBytes = 1024 * 1024;

        /// <summary>
        /// The lowest protocol minor a guest needs for a mode (review M2-7): without the M2 mirror a guest runs its own
        /// threats, without the M3 messages it has no operator console, without the M4 messages (protocol 1.3) the
        /// operator sees no enemies and no threat steps, and without protocol 1.4 it has no view of the hacker's PC.
        /// </summary>
        public static ushort RequiredGuestMinor(ModeId mode)
        {
            return RequiredGuestMinor(mode, false);
        }

        /// <summary>
        /// The same, with the host's variant: "Operator + anomalies" needs protocol 1.5 on the guest (it renders the anomalies
        /// and sends the reports); Classic stays at 1.4, so an older friend can still play it (decisions R50).
        /// </summary>
        public static ushort RequiredGuestMinor(ModeId mode, bool anomalies)
        {
            // without the guard's requests and world state the guard could change nothing (1.7); without the co-op messages (1.8)
            // a threat sent at the guard would hold the host's enemy mutex until its timeout
            if (mode == ModeId.Guard) return 8;
            // the director's deck, budget and summary are the 1.9 messages (M7), his auto switch and the robot's marks are 1.10,
            // the doll maker's "site not visited" reason is 1.11 (an older director would drop the state as a protocol error)
            if (mode == ModeId.Director) return 11;
            // mode D: the versus messages and settings (1.12); an older guest would mirror the host's world instead of racing; 1.13:
            // both worlds must run the coin guard and the police tip-off (a 1.12 world would cut the trace and keep a trainer's coins)
            if (mode == ModeId.Versus) return 13;
            if (mode != ModeId.Operator) return 1;
            return anomalies ? (ushort)5 : (ushort)4;
        }

        public static string ModeName(ModeId mode, bool anomalies)
        {
            return mode == ModeId.Operator && anomalies ? "Operator + anomalies" : ModeName(mode);
        }

        public static string ModeName(ModeId mode)
        {
            switch (mode)
            {
                case ModeId.GhostTest: return "Ghost test";
                case ModeId.Operator: return "Operator";
                case ModeId.Guard: return "Hacker + Guard";
                case ModeId.Director: return "Director";
                case ModeId.Versus: return "Hacker vs Hacker";
                default: return mode.ToString();
            }
        }

        public static string Describe(RejectReason reason)
        {
            switch (reason)
            {
                case RejectReason.BadMagic: return "not a WTTG2MP peer";
                case RejectReason.ProtocolMismatch: return "mod protocol version differs (update the mod on both PCs)";
                case RejectReason.GameBuildMismatch: return "game builds differ (update the game through Steam on both PCs)";
                case RejectReason.WrongPassword: return "wrong password";
                case RejectReason.SessionFull: return "the host already has a guest";
                case RejectReason.ModeMismatch: return "the host runs a different mode";
                case RejectReason.HandshakeTimeout: return "handshake timed out";
                case RejectReason.Kicked: return "removed by the host";
                default: return "unknown reason";
            }
        }
    }
}
