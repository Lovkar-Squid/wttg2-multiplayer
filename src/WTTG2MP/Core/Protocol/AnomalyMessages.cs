using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Anomaly;

namespace WTTG2MP.Core.Protocol
{
    /// <summary>
    /// One anomaly as the host tells the guest: what to render where (plan "Messages"). The target is a key of the curated
    /// table (a prop, door, lamp or spot) or "cam:&lt;camera name&gt;"; Extra holds the spot of an Extra anomaly or the source
    /// camera of a "wrong room" camera fault.
    /// </summary>
    public sealed class AnomalyInfo
    {
        public uint Id;
        public AnomalyType Type;
        public byte Variant;
        public string Area = "";
        public string Target = "";
        public string Extra = "";
        public int Seed;
        /// <summary>Host clock (seconds into the run) at the spawn; for the log only.</summary>
        public float SpawnedAt;
        /// <summary>Reported with switch 1 off: weight 0, stays on the feed until it fades.</summary>
        public bool Reported;

        public AnomalyInfo Clone()
        {
            return (AnomalyInfo)MemberwiseClone();
        }

        public void Write(BinaryWriter w)
        {
            w.Write(Id);
            w.Write((byte)Type);
            w.Write(Variant);
            w.Write(Area ?? "");
            w.Write(Target ?? "");
            w.Write(Extra ?? "");
            w.Write(Seed);
            w.Write(SpawnedAt);
            w.Write(Reported);
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadUInt32();
            byte t = r.ReadByte();
            if (t < 1 || t > (byte)AnomalyType.Strange) throw new IOException("bad anomaly type " + t);
            Type = (AnomalyType)t;
            Variant = r.ReadByte();
            if (Variant >= AnomalyVariant.Count(Type)) throw new IOException("bad anomaly variant " + Variant + " for " + Type);
            Area = AnomalyCodec.ReadCapped(r, AnomalyCodec.MaxArea);
            Target = AnomalyCodec.ReadCapped(r, AnomalyCodec.MaxKey);
            Extra = AnomalyCodec.ReadCapped(r, AnomalyCodec.MaxKey);
            Seed = r.ReadInt32();
            SpawnedAt = AnomalyCodec.ReadFinite(r, -1f, 1e7f);
            Reported = r.ReadBoolean();
        }
    }

    /// <summary>The score of a run (plan "Rewards", R58).</summary>
    public sealed class ScoreCard
    {
        public int Spawned, Found, Missed, FalseReports, Escalations;
        public float AverageSeconds, SlowestSeconds;
        public int Points, Best;
        public string Grade = "-";
        /// <summary>How the run ended ("THE HACKER IS DEAD", "the end of the night", ...), empty mid-run.</summary>
        public string Reason = "";

        public ScoreCard Clone() { return (ScoreCard)MemberwiseClone(); }

        public void Write(BinaryWriter w)
        {
            w.Write(Spawned);
            w.Write(Found);
            w.Write(Missed);
            w.Write(FalseReports);
            w.Write(Escalations);
            w.Write(AverageSeconds);
            w.Write(SlowestSeconds);
            w.Write(Points);
            w.Write(Best);
            w.Write(Grade ?? "-");
            w.Write(Reason ?? "");
        }

        public void Read(BinaryReader r)
        {
            Spawned = Count(r);
            Found = Count(r);
            Missed = Count(r);
            FalseReports = Count(r);
            Escalations = Count(r);
            AverageSeconds = AnomalyCodec.ReadFinite(r, 0f, 1e6f);
            SlowestSeconds = AnomalyCodec.ReadFinite(r, 0f, 1e6f);
            Points = Count(r);
            Best = Count(r);
            Grade = AnomalyCodec.ReadCapped(r, 2);
            Reason = AnomalyCodec.ReadCapped(r, 120);
        }

        static int Count(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > 10000000) throw new IOException("count out of range: " + n);
            return n;
        }
    }

    /// <summary>Host -> guest: a new anomaly to render on the operator's cameras (only there).</summary>
    public sealed class AnomalySpawnMsg : IMessage
    {
        public AnomalyInfo Info = new AnomalyInfo();

        public MsgType Type { get { return MsgType.AnomalySpawn; } }

        public void Write(BinaryWriter w) { Info.Write(w); }

        public void Read(BinaryReader r)
        {
            Info = new AnomalyInfo();
            Info.Read(r);
        }
    }

    /// <summary>Host -> guest: an anomaly is gone (or, with Reported, an anomaly was confirmed and stays).</summary>
    public sealed class AnomalyClearMsg : IMessage
    {
        public uint Id;
        public ClearCause Cause;

        public MsgType Type { get { return MsgType.AnomalyClear; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Id);
            w.Write((byte)Cause);
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadUInt32();
            Cause = AnomalyCodec.ReadEnum<ClearCause>(r, (int)ClearCause.Reset);
        }
    }

    /// <summary>
    /// Host -> guest after every Ready (and when the settings change between runs): the settings, every active anomaly, the
    /// report lock, the danger meter and the score so far, so a resume or a late join restores everything (plan "Report").
    /// </summary>
    public sealed class AnomalySnapshotMsg : IMessage
    {
        public const int MaxActive = 64;

        public AnomalySettings Settings = new AnomalySettings();
        public readonly List<AnomalyInfo> Active = new List<AnomalyInfo>();
        public float LockSeconds;
        public float Meter;
        public DangerStage Stage;
        public bool Holding;
        public ScoreCard Score = new ScoreCard();

        public MsgType Type { get { return MsgType.AnomalySnapshot; } }

        public void Write(BinaryWriter w)
        {
            if (Active.Count > MaxActive) throw new System.InvalidOperationException("too many anomalies");
            Settings.Write(w);
            w.Write((byte)Active.Count);
            foreach (AnomalyInfo a in Active) a.Write(w);
            w.Write(LockSeconds);
            w.Write(Meter);
            w.Write((byte)Stage);
            w.Write(Holding);
            Score.Write(w);
        }

        public void Read(BinaryReader r)
        {
            Settings = new AnomalySettings();
            Settings.Read(r);
            int n = r.ReadByte();
            if (n > MaxActive) throw new IOException("too many anomalies: " + n);
            Active.Clear();
            for (int i = 0; i < n; i++)
            {
                var a = new AnomalyInfo();
                a.Read(r);
                Active.Add(a);
            }
            LockSeconds = AnomalyCodec.ReadFinite(r, 0f, 600f);
            Meter = AnomalyCodec.ReadFinite(r, 0f, 100f);
            Stage = AnomalyCodec.ReadEnum<DangerStage>(r, (int)DangerStage.Limit);
            Holding = r.ReadBoolean();
            Score = new ScoreCard();
            Score.Read(r);
        }
    }

    /// <summary>Host -> guest: the answer to a report.</summary>
    public sealed class AnomalyReportResultMsg : IMessage
    {
        public ushort ReportId;
        public ReportOutcome Outcome;
        /// <summary>The anomaly the report found (0 = none).</summary>
        public uint AnomalyId;
        /// <summary>The report lock's remaining time (a new lock after Wrong, the rest of it after Locked).</summary>
        public float LockSeconds;
        /// <summary>DOS coins the host paid the hacker for this report (switch 2).</summary>
        public int CoinsPaid;

        public MsgType Type { get { return MsgType.AnomalyReportResult; } }

        public void Write(BinaryWriter w)
        {
            w.Write(ReportId);
            w.Write((byte)Outcome);
            w.Write(AnomalyId);
            w.Write(LockSeconds);
            w.Write(CoinsPaid);
        }

        public void Read(BinaryReader r)
        {
            ReportId = r.ReadUInt16();
            Outcome = AnomalyCodec.ReadEnum<ReportOutcome>(r, (int)ReportOutcome.Invalid);
            AnomalyId = r.ReadUInt32();
            LockSeconds = AnomalyCodec.ReadFinite(r, 0f, 600f);
            CoinsPaid = r.ReadInt32();
            if (CoinsPaid < 0 || CoinsPaid > AnomalySettings.MaxCoins) throw new IOException("coins out of range: " + CoinsPaid);
        }
    }

    /// <summary>Host -> guest: the danger meter (on change, at most 4 times a second).</summary>
    public sealed class DangerStateMsg : IMessage
    {
        /// <summary>Danger as a fraction of the preset's limit (1 = the limit).</summary>
        public float Meter;
        public DangerStage Stage;
        /// <summary>At the limit, but no threat can be sent yet (gates or the cooldown).</summary>
        public bool Holding;

        public MsgType Type { get { return MsgType.DangerState; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Meter);
            w.Write((byte)Stage);
            w.Write(Holding);
        }

        public void Read(BinaryReader r)
        {
            Meter = AnomalyCodec.ReadFinite(r, 0f, 100f);
            Stage = AnomalyCodec.ReadEnum<DangerStage>(r, (int)DangerStage.Limit);
            Holding = r.ReadBoolean();
        }
    }

    /// <summary>Host -> guest: the score card at the end of the run (switch 3).</summary>
    public sealed class AnomalyScoreMsg : IMessage
    {
        public ScoreCard Card = new ScoreCard();

        public MsgType Type { get { return MsgType.AnomalyScore; } }

        public void Write(BinaryWriter w) { Card.Write(w); }

        public void Read(BinaryReader r)
        {
            Card = new ScoreCard();
            Card.Read(r);
        }
    }

    /// <summary>Guest -> host: "there is a &lt;type&gt; on &lt;camera&gt; / in &lt;area&gt;". Carries no world state.</summary>
    public sealed class AnomalyReportMsg : IMessage
    {
        public ushort ReportId;
        /// <summary>The camera's name (empty when a room was picked on the map).</summary>
        public string Camera = "";
        /// <summary>The area id (BuildingModel) of the camera or the picked room.</summary>
        public string Area = "";
        public AnomalyType Kind;

        public MsgType Type { get { return MsgType.AnomalyReport; } }

        public void Write(BinaryWriter w)
        {
            w.Write(ReportId);
            w.Write(Camera ?? "");
            w.Write(Area ?? "");
            w.Write((byte)Kind);
        }

        public void Read(BinaryReader r)
        {
            ReportId = r.ReadUInt16();
            Camera = AnomalyCodec.ReadCapped(r, AnomalyCodec.MaxKey);
            Area = AnomalyCodec.ReadCapped(r, AnomalyCodec.MaxArea);
            Kind = (AnomalyType)r.ReadByte(); // checked by the host's validator (an unknown type is refused, not a protocol error)
        }
    }

    /// <summary>Guest -> host: an anomaly was rendered or could not be (voids it), or (id 0) the console came on.</summary>
    public sealed class AnomalyAckMsg : IMessage
    {
        public uint Id;
        public AckKind Kind;
        public string Reason = "";

        public MsgType Type { get { return MsgType.AnomalyAck; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Id);
            w.Write((byte)Kind);
            w.Write(Reason ?? "");
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadUInt32();
            Kind = AnomalyCodec.ReadEnum<AckKind>(r, (int)AckKind.ConsoleOn);
            Reason = AnomalyCodec.ReadCapped(r, 160);
        }
    }
}
