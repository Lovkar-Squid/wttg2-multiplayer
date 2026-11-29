using System;
using System.IO;

namespace WTTG2MP.Core.Anomaly
{
    /// <summary>
    /// The nine anomaly types of "Operator + anomalies" (plan "Anomaly catalogue"). Values are on the wire; 0 is never a
    /// type. The names and the texts are our own (decisions R49).
    /// </summary>
    public enum AnomalyType : byte
    {
        None = 0,
        Missing = 1,
        Moved = 2,
        Extra = 3,
        Changed = 4,
        Door = 5,
        Light = 6,
        CameraFault = 7,
        Figure = 8,
        Strange = 9,
    }

    /// <summary>Variant numbers per type (one byte on the wire; the guest renders them).</summary>
    public static class AnomalyVariant
    {
        public const byte MovedShift = 0, MovedTurn = 1;
        public const byte DoorAjar = 0, DoorWide = 1;
        public const byte LightDead = 0, LightRed = 1, LightBlue = 2, LightFlicker = 3;
        public const byte FaultStatic = 0, FaultFrozen = 1, FaultWrongRoom = 2;
        public const byte StrangeUpsideDown = 0, StrangeFloating = 1, StrangeOnItsSide = 2, StrangeBig = 3;

        /// <summary>How many variants a type has.</summary>
        public static int Count(AnomalyType t)
        {
            switch (t)
            {
                case AnomalyType.Moved: return 2;
                case AnomalyType.Door: return 2;
                case AnomalyType.Light: return 4;
                case AnomalyType.CameraFault: return 3;
                case AnomalyType.Strange: return 4;
                default: return 1;
            }
        }

        /// <summary>A variant that needs normal light to be seen (a colour): never spawned in a dark area (R55).</summary>
        public static bool NeedsLight(AnomalyType t, byte variant)
        {
            if (t == AnomalyType.Changed) return true;
            return t == AnomalyType.Light && variant != LightDead;
        }

        public static string Name(AnomalyType t, byte v)
        {
            switch (t)
            {
                case AnomalyType.Moved: return v == MovedTurn ? "turned" : "moved";
                case AnomalyType.Door: return v == DoorWide ? "wide open" : "ajar";
                case AnomalyType.Light: return v == LightRed ? "red" : v == LightBlue ? "blue" : v == LightFlicker ? "flicker" : "dead";
                case AnomalyType.CameraFault: return v == FaultFrozen ? "frozen" : v == FaultWrongRoom ? "wrong room" : "static";
                case AnomalyType.Strange: return v == StrangeFloating ? "floating" : v == StrangeOnItsSide ? "on its side" : v == StrangeBig ? "big" : "upside down";
                default: return "";
            }
        }
    }

    /// <summary>Why an anomaly left the board (AnomalyClear).</summary>
    public enum ClearCause : byte
    {
        /// <summary>A correct report removed it (switch 1 on).</summary>
        Cleared = 0,
        /// <summary>Reported with switch 1 off: it stayed on the feed and faded out 3 minutes later.</summary>
        Faded = 1,
        /// <summary>Still active at the end of the run.</summary>
        Missed = 2,
        /// <summary>Not counted: the guest could not render it, its door opened for real, a figure met a real threat.</summary>
        Void = 3,
        /// <summary>Cleared as missed by an escalation (the interference drew a threat; "CAMERAS RESET").</summary>
        Reset = 4,
    }

    /// <summary>What the host answered to a report.</summary>
    public enum ReportOutcome : byte
    {
        /// <summary>An active anomaly of that type is there; it is removed (switch 1 on).</summary>
        Correct = 0,
        /// <summary>An active anomaly of that type is there; it is marked reported and stays on the feed (switch 1 off).</summary>
        Confirmed = 1,
        /// <summary>Nothing of that type there: a lock (switch 1 on) or a false alarm (switch 1 off).</summary>
        Wrong = 2,
        /// <summary>Refused: reporting is locked after a wrong report; the remaining time comes with it.</summary>
        Locked = 3,
        /// <summary>Refused: a report came right after another one.</summary>
        Busy = 4,
        /// <summary>Refused: the variant is off.</summary>
        Disabled = 5,
        /// <summary>That anomaly was already reported (switch 1 off): nothing changes.</summary>
        Already = 6,
        /// <summary>Refused: the host's game is not live or the night is over.</summary>
        NotLive = 7,
        /// <summary>Refused: an unknown type or area.</summary>
        Invalid = 8,
    }

    /// <summary>The danger meter's stage (R55): Calm &lt; 50 %, Warning &gt;= 50 %, High &gt;= 75 %, Limit &gt;= 100 %.</summary>
    public enum DangerStage : byte
    {
        Calm = 0,
        Warning = 1,
        High = 2,
        Limit = 3,
    }

    /// <summary>The guest's acknowledgement of a spawn, or that its console came on.</summary>
    public enum AckKind : byte
    {
        Rendered = 0,
        Failed = 1,
        /// <summary>Id 0: the operator console is on; the grace period starts (plan "Pacing").</summary>
        ConsoleOn = 2,
    }

    /// <summary>The variant switch of mode E.</summary>
    public enum OperatorVariant : byte
    {
        Classic = 0,
        Anomalies = 1,
    }

    public enum AnomalyDifficulty : byte
    {
        Calm = 0,
        Normal = 1,
        Hard = 2,
    }

    /// <summary>The threats the escalation may send at the limit (R56); never police, doll maker, breather.</summary>
    public enum EscalationThreat : byte
    {
        None = 0,
        Blackout = 1,
        Hack = 2,
        Cult = 3,
        Hitman = 4,
    }

    /// <summary>The numbers of one difficulty preset (plan "Pacing").</summary>
    public sealed class PresetRules
    {
        public AnomalyDifficulty Difficulty;
        public double GraceSeconds;
        public double IntervalStart, IntervalEnd;
        public double MinSpacing;
        public float DangerLimit;
        /// <summary>Smallest prop a Missing anomaly uses, in metres.</summary>
        public float MinMissingSize;
        /// <summary>Smallest prop a Changed anomaly uses.</summary>
        public float MinChangedSize;
        /// <summary>Smallest move of a Moved anomaly.</summary>
        public float MinMoveDistance;
        /// <summary>The 1.6x "big" Strange variant is allowed.</summary>
        public bool StrangeBig;
        public bool ReferenceView;
        public EscalationThreat[] Ladder;

        public static PresetRules For(AnomalyDifficulty d)
        {
            switch (d)
            {
                case AnomalyDifficulty.Calm:
                    return new PresetRules
                    {
                        Difficulty = d, GraceSeconds = 240, IntervalStart = 150, IntervalEnd = 90, MinSpacing = 45, DangerLimit = 7,
                        MinMissingSize = 0.5f, MinChangedSize = 0.5f, MinMoveDistance = 1.0f, StrangeBig = false, ReferenceView = true,
                        Ladder = new[] { EscalationThreat.Blackout, EscalationThreat.Hack, EscalationThreat.Cult },
                    };
                case AnomalyDifficulty.Hard:
                    return new PresetRules
                    {
                        Difficulty = d, GraceSeconds = 180, IntervalStart = 80, IntervalEnd = 35, MinSpacing = 20, DangerLimit = 5,
                        MinMissingSize = 0.25f, MinChangedSize = 0.3f, MinMoveDistance = 0.4f, StrangeBig = true, ReferenceView = false,
                        Ladder = new[] { EscalationThreat.Hitman, EscalationThreat.Cult, EscalationThreat.Blackout },
                    };
                default:
                    return new PresetRules
                    {
                        Difficulty = AnomalyDifficulty.Normal, GraceSeconds = 240, IntervalStart = 110, IntervalEnd = 55, MinSpacing = 30, DangerLimit = 6,
                        MinMissingSize = 0.25f, MinChangedSize = 0.3f, MinMoveDistance = 0.6f, StrangeBig = true, ReferenceView = true,
                        Ladder = new[] { EscalationThreat.Cult, EscalationThreat.Blackout, EscalationThreat.Hitman },
                    };
            }
        }

        /// <summary>The spawn interval at <paramref name="nightFraction"/> (0 = 10 PM, 1 = 4 AM), before jitter.</summary>
        public double Interval(double nightFraction)
        {
            double f = Math.Max(0, Math.Min(1, nightFraction));
            return IntervalStart + (IntervalEnd - IntervalStart) * f;
        }
    }

    /// <summary>Texts the console and the host show (our own wording, R49).</summary>
    public static class AnomalyText
    {
        public static string TypeName(AnomalyType t)
        {
            switch (t)
            {
                case AnomalyType.Missing: return "Missing";
                case AnomalyType.Moved: return "Moved";
                case AnomalyType.Extra: return "Extra";
                case AnomalyType.Changed: return "Changed";
                case AnomalyType.Door: return "Door";
                case AnomalyType.Light: return "Light";
                case AnomalyType.CameraFault: return "Camera fault";
                case AnomalyType.Figure: return "Figure";
                case AnomalyType.Strange: return "Strange";
                default: return "?";
            }
        }

        /// <summary>The card's tooltip: what counts as this type.</summary>
        public static string TypeHelp(AnomalyType t)
        {
            switch (t)
            {
                case AnomalyType.Missing: return "Something that should be there is gone.";
                case AnomalyType.Moved: return "Something is in another place or turned around.";
                case AnomalyType.Extra: return "There is one more of something than before.";
                case AnomalyType.Changed: return "Something has another colour (needs light; not visible in infrared).";
                case AnomalyType.Door: return "A door that should be shut stands open or ajar.";
                case AnomalyType.Light: return "A lamp is dead, has a strange colour or flickers.";
                case AnomalyType.CameraFault: return "The camera shows static, a frozen picture or another room. Report the camera.";
                case AnomalyType.Figure: return "A dark person stands where nobody should be.";
                case AnomalyType.Strange: return "Something in an impossible pose: upside down, floating, on its side, too big.";
                default: return "";
            }
        }

        public static string Outcome(ReportOutcome o, bool reportsClear)
        {
            switch (o)
            {
                case ReportOutcome.Correct: return "ANOMALY CLEARED";
                case ReportOutcome.Confirmed: return "CONFIRMED - logged";
                case ReportOutcome.Wrong: return "NOTHING UNUSUAL THERE";
                case ReportOutcome.Locked: return "REPORTING LOCKED";
                case ReportOutcome.Busy: return "ONE REPORT AT A TIME";
                case ReportOutcome.Disabled: return "ANOMALY REPORTS ARE OFF";
                case ReportOutcome.Already: return "ALREADY REPORTED";
                case ReportOutcome.NotLive: return "NOT NOW: THE GAME IS PAUSED OR OVER";
                case ReportOutcome.Invalid: return "INVALID REPORT";
                default: return "";
            }
        }

        public static string Stage(DangerStage s)
        {
            switch (s)
            {
                case DangerStage.Warning: return "INTERFERENCE";
                case DangerStage.High: return "HEAVY INTERFERENCE";
                case DangerStage.Limit: return "SIGNAL LOST";
                default: return "STABLE";
            }
        }

        public static string Threat(EscalationThreat t)
        {
            switch (t)
            {
                case EscalationThreat.Blackout: return "a blackout";
                case EscalationThreat.Hack: return "a hacker attack";
                case EscalationThreat.Cult: return "a figure in the dark";
                case EscalationThreat.Hitman: return "a visitor at the door";
                default: return "nothing";
            }
        }

        public static string Difficulty(AnomalyDifficulty d)
        {
            return d == AnomalyDifficulty.Calm ? "Calm" : d == AnomalyDifficulty.Hard ? "Hard" : "Normal";
        }
    }

    /// <summary>String limits for the anomaly messages.</summary>
    internal static class AnomalyCodec
    {
        public const int MaxKey = 120;
        public const int MaxArea = 32;

        public static string ReadCapped(BinaryReader r, int max)
        {
            string s = r.ReadString();
            if (s.Length > max) throw new IOException("string too long: " + s.Length + " > " + max);
            return s;
        }

        public static T ReadEnum<T>(BinaryReader r, int max)
        {
            byte b = r.ReadByte();
            if (b > max) throw new IOException(typeof(T).Name + " out of range: " + b);
            return (T)Enum.ToObject(typeof(T), b);
        }

        public static float ReadFinite(BinaryReader r, float min, float max)
        {
            float f = r.ReadSingle();
            if (float.IsNaN(f) || float.IsInfinity(f) || f < min || f > max) throw new IOException("number out of range: " + f);
            return f;
        }
    }
}
