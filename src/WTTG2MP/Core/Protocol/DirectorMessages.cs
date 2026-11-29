using System;
using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Director;

namespace WTTG2MP.Core.Protocol
{
    /// <summary>One armed trap on the director's console.</summary>
    public struct TrapInfo
    {
        public byte Id;
        public DirectorCard Card;
        public DirectorTrigger Trigger;
        /// <summary>Seconds until it expires (-1: the breather's, until his next roll).</summary>
        public float Left;
        /// <summary>Its cue runs: it fires in a moment.</summary>
        public bool Firing;
    }

    /// <summary>
    /// Host -> director (protocol 1.9): the settings, the budget, the respites, every card's status and the armed traps. On change
    /// (at most 4 per second) and after every Ready (a resume restores budget, cooldowns and traps).
    /// </summary>
    public sealed class DirectorStateMsg : IMessage
    {
        public const byte FormatVersion = 1;
        public const int MaxCards = 32, MaxTraps = 8;
        const int MaxDetail = 80;

        public DirectorSettings Settings = new DirectorSettings();
        public float Points;
        public bool RegenHeld;
        public float RunTime;
        public float GraceLeft;
        public float LethalRespiteLeft;
        public float AnyRespiteLeft;
        /// <summary>The game's own threats are held (director only, the director here).</summary>
        public bool Holding;
        public bool Ended;
        /// <summary>Auto mode: the robot director plays the deck (protocol 1.10, appended).</summary>
        public bool AutoOn;
        public int Spent, Refunded;
        public readonly List<CardStatus> Cards = new List<CardStatus>();
        public readonly List<TrapInfo> Traps = new List<TrapInfo>();

        public MsgType Type { get { return MsgType.DirectorState; } }

        public void Write(BinaryWriter w)
        {
            w.Write(FormatVersion);
            (Settings ?? new DirectorSettings()).Write(w);
            w.Write(Points);
            w.Write(RegenHeld);
            w.Write(RunTime);
            w.Write(GraceLeft);
            w.Write(LethalRespiteLeft);
            w.Write(AnyRespiteLeft);
            w.Write(Holding);
            w.Write(Ended);
            w.Write(Spent);
            w.Write(Refunded);
            int n = Math.Min(Cards.Count, MaxCards);
            w.Write((byte)n);
            for (int i = 0; i < n; i++)
            {
                CardStatus c = Cards[i];
                w.Write((byte)c.Card);
                w.Write((byte)c.Reason);
                w.Write(Cap(c.Detail));
                w.Write(c.CooldownLeft);
                w.Write(c.UsesLeft);
                w.Write(c.CanArm);
            }
            n = Math.Min(Traps.Count, MaxTraps);
            w.Write((byte)n);
            for (int i = 0; i < n; i++)
            {
                TrapInfo t = Traps[i];
                w.Write(t.Id);
                w.Write((byte)t.Card);
                w.Write((byte)t.Trigger);
                w.Write(t.Left);
                w.Write(t.Firing);
            }
            w.Write(AutoOn);
        }

        public void Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v < 1) throw new IOException("bad director state version " + v);
            Settings = DirectorSettings.Read(r);
            Points = Finite(r.ReadSingle());
            RegenHeld = r.ReadBoolean();
            RunTime = Finite(r.ReadSingle());
            GraceLeft = Finite(r.ReadSingle());
            LethalRespiteLeft = Finite(r.ReadSingle());
            AnyRespiteLeft = Finite(r.ReadSingle());
            Holding = r.ReadBoolean();
            Ended = r.ReadBoolean();
            Spent = r.ReadInt32();
            Refunded = r.ReadInt32();
            int n = r.ReadByte();
            if (n > MaxCards) throw new IOException("too many director cards " + n);
            Cards.Clear();
            for (int i = 0; i < n; i++)
            {
                var c = new CardStatus();
                c.Card = ReadCard(r);
                c.Reason = ReadReason(r);
                c.Detail = Cap(r.ReadString());
                c.CooldownLeft = Finite(r.ReadSingle());
                c.UsesLeft = r.ReadByte();
                c.CanArm = r.ReadBoolean();
                Cards.Add(c);
            }
            n = r.ReadByte();
            if (n > MaxTraps) throw new IOException("too many director traps " + n);
            Traps.Clear();
            for (int i = 0; i < n; i++)
            {
                var t = new TrapInfo();
                t.Id = r.ReadByte();
                t.Card = ReadCard(r);
                t.Trigger = ReadTrigger(r);
                t.Left = Finite(r.ReadSingle());
                t.Firing = r.ReadBoolean();
                Traps.Add(t);
            }
            AutoOn = r.BaseStream.Position < r.BaseStream.Length && r.ReadBoolean(); // a protocol 1.9 host has no auto mode
        }

        public bool TryGetCard(DirectorCard c, out CardStatus st)
        {
            foreach (CardStatus s in Cards)
                if (s.Card == c)
                {
                    st = s;
                    return true;
                }
            st = default(CardStatus);
            return false;
        }

        internal static string Cap(string s)
        {
            if (s == null) return "";
            return s.Length > MaxDetail ? s.Substring(0, MaxDetail) : s;
        }

        internal static float Finite(float f) { return float.IsNaN(f) || float.IsInfinity(f) ? 0f : f; }

        internal static DirectorCard ReadCard(BinaryReader r)
        {
            var c = (DirectorCard)r.ReadByte();
            if (c != DirectorCard.None && !DirectorDeck.Known(c)) throw new IOException("bad director card " + (byte)c);
            return c;
        }

        internal static DirectorTrigger ReadTrigger(BinaryReader r)
        {
            var t = (DirectorTrigger)r.ReadByte();
            if (!Enum.IsDefined(typeof(DirectorTrigger), t)) throw new IOException("bad director trigger " + (byte)t);
            return t;
        }

        internal static DirectorReason ReadReason(BinaryReader r)
        {
            var x = (DirectorReason)r.ReadByte();
            if (!Enum.IsDefined(typeof(DirectorReason), x)) throw new IOException("bad director reason " + (byte)x);
            return x;
        }
    }

    public enum PlayOutcome : byte
    {
        Sent = 1,
        Armed = 2,
        Refused = 3,
        Cancelled = 4,
    }

    /// <summary>Host -> director: the answer to a play or a cancel.</summary>
    public sealed class DirectorResultMsg : IMessage
    {
        public ushort Id;
        public DirectorCard Card;
        public PlayOutcome Outcome;
        public DirectorReason Reason;
        public string Detail = "";
        public int Paid;
        public int Refunded;

        public MsgType Type { get { return MsgType.DirectorResult; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Id);
            w.Write((byte)Card);
            w.Write((byte)Outcome);
            w.Write((byte)Reason);
            w.Write(DirectorStateMsg.Cap(Detail));
            w.Write(Paid);
            w.Write(Refunded);
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadUInt16();
            Card = DirectorStateMsg.ReadCard(r);
            Outcome = (PlayOutcome)r.ReadByte();
            if (!Enum.IsDefined(typeof(PlayOutcome), Outcome)) throw new IOException("bad play outcome " + (byte)Outcome);
            Reason = DirectorStateMsg.ReadReason(r);
            Detail = DirectorStateMsg.Cap(r.ReadString());
            Paid = r.ReadInt32();
            Refunded = r.ReadInt32();
        }
    }

    /// <summary>Host -> director: a card was sent, armed, fired, refused, expired, cancelled, survived ... (the log line).</summary>
    public sealed class DirectorEventMsg : IMessage
    {
        public DirectorEvent Event;

        public MsgType Type { get { return MsgType.DirectorEvent; } }

        public void Write(BinaryWriter w)
        {
            w.Write((byte)Event.Card);
            w.Write((byte)Event.Phase);
            w.Write((byte)Event.Trigger);
            w.Write(Event.Points);
            w.Write(DirectorStateMsg.Cap(Event.Detail));
            w.Write((float)Event.RunTime);
            w.Write(DirectorStateMsg.Cap(Event.Clock));
            w.Write(Event.Robot);
        }

        public void Read(BinaryReader r)
        {
            var e = new DirectorEvent();
            e.Card = DirectorStateMsg.ReadCard(r);
            e.Phase = (DirectorPhase)r.ReadByte();
            if (!Enum.IsDefined(typeof(DirectorPhase), e.Phase)) throw new IOException("bad director phase " + (byte)e.Phase);
            e.Trigger = DirectorStateMsg.ReadTrigger(r);
            e.Points = r.ReadInt32();
            e.Detail = DirectorStateMsg.Cap(r.ReadString());
            e.RunTime = DirectorStateMsg.Finite(r.ReadSingle());
            e.Clock = DirectorStateMsg.Cap(r.ReadString());
            e.Robot = r.BaseStream.Position < r.BaseStream.Length && r.ReadBoolean();
            Event = e;
        }
    }

    /// <summary>Host -> director (and the host's own card): the run's summary at its end.</summary>
    public sealed class DirectorSummaryMsg : IMessage
    {
        public DirectorSummary Summary = new DirectorSummary();

        public MsgType Type { get { return MsgType.DirectorSummary; } }

        public void Write(BinaryWriter w) { (Summary ?? new DirectorSummary()).Write(w); }

        public void Read(BinaryReader r) { Summary = DirectorSummary.Read(r); }
    }

    /// <summary>Director -> host: play a card now or arm it as a trap.</summary>
    public sealed class DirectorPlayMsg : IMessage
    {
        public ushort Id;
        public DirectorCard Card;
        public DirectorTrigger Trigger;
        /// <summary>The Message card's text (capped at 80 characters), empty otherwise.</summary>
        public string Text = "";

        public MsgType Type { get { return MsgType.DirectorPlay; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Id);
            w.Write((byte)Card);
            w.Write((byte)Trigger);
            w.Write(Text ?? "");
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadUInt16();
            Card = DirectorStateMsg.ReadCard(r);
            Trigger = DirectorStateMsg.ReadTrigger(r);
            Text = r.ReadString();
            // too long is refused by the rules (BadText); keep a little more so the refusal is honest, never unbounded
            if (Text.Length > DirectorDeck.MaxMessage + 1) Text = Text.Substring(0, DirectorDeck.MaxMessage + 1);
        }
    }

    /// <summary>Director -> host: cancel an armed trap (full refund).</summary>
    public sealed class DirectorCancelMsg : IMessage
    {
        public ushort Id;
        public byte TrapId;

        public MsgType Type { get { return MsgType.DirectorCancel; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Id);
            w.Write(TrapId);
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadUInt16();
            TrapId = r.ReadByte();
        }
    }

    /// <summary>Director -> host (protocol 1.10): switch auto mode (the robot director plays the deck) on or off. The state answers.</summary>
    public sealed class DirectorAutoMsg : IMessage
    {
        public bool On;

        public MsgType Type { get { return MsgType.DirectorAuto; } }

        public void Write(BinaryWriter w) { w.Write(On); }

        public void Read(BinaryReader r) { On = r.ReadBoolean(); }
    }
}
