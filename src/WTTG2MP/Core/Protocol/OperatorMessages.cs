using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.State;

namespace WTTG2MP.Core.Protocol
{
    /// <summary>Host -> guest (M3): the whole operator state, sent after every Ready and whenever it changes.</summary>
    public sealed class OperatorStateMsg : IMessage
    {
        public OperatorState State = new OperatorState();

        public MsgType Type { get { return MsgType.OperatorState; } }

        public void Write(BinaryWriter w) { State.Write(w); }

        public void Read(BinaryReader r)
        {
            State = new OperatorState();
            State.Read(r);
        }
    }

    /// <summary>Host -> guest (operator intel): the hacker's PC, sent on change and once a second while a countdown runs.</summary>
    public sealed class PcStateMsg : IMessage
    {
        public PcState State = new PcState();

        public MsgType Type { get { return MsgType.PcState; } }

        public void Write(BinaryWriter w) { State.Write(w); }

        public void Read(BinaryReader r)
        {
            State = new PcState();
            State.Read(r);
        }
    }

    /// <summary>Host -> guest: a placed motion sensor saw something (debounced per sensor on the host).</summary>
    public sealed class MotionSensorTrippedMsg : IMessage
    {
        public byte Slot;
        public byte Location;

        public MsgType Type { get { return MsgType.MotionSensorTripped; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Slot);
            w.Write(Location);
        }

        public void Read(BinaryReader r)
        {
            Slot = r.ReadByte();
            Location = r.ReadByte();
        }
    }

    /// <summary>
    /// Host -> guest: a threat started, warned, made a visible step or ended in the host's world, or the hacker died
    /// (one message type with a phase instead of the plan's separate ThreatStart/ThreatEnd/ThreatWarning). Step and
    /// Detail were appended in protocol 1.3; an older peer ignores them.
    /// </summary>
    public sealed class ThreatEventMsg : IMessage
    {
        public ThreatKind Kind;
        public ThreatPhase Phase;
        public ThreatStep Step;
        /// <summary>The game-over text for a kill, the unit number of a placed marker, else empty.</summary>
        public string Detail = "";

        public MsgType Type { get { return MsgType.ThreatEvent; } }

        public void Write(BinaryWriter w)
        {
            w.Write((byte)Kind);
            w.Write((byte)Phase);
            w.Write((byte)Step);
            w.Write(Detail ?? "");
        }

        public void Read(BinaryReader r)
        {
            Kind = (ThreatKind)r.ReadByte();
            Phase = (ThreatPhase)r.ReadByte();
            Step = ThreatStep.None;
            Detail = "";
            if (r.BaseStream.Position >= r.BaseStream.Length) return; // a protocol 1.2 host
            Step = (ThreatStep)r.ReadByte();
            Detail = r.ReadString();
            if (Detail.Length > 120) Detail = Detail.Substring(0, 120);
        }
    }

    /// <summary>Host -> guest (M4): every running threat with its step, and whether the hacker died; sent after Ready.</summary>
    public sealed class ThreatSnapshotMsg : IMessage
    {
        public readonly List<ThreatStatus> Running = new List<ThreatStatus>();
        public bool HostDied;
        public ThreatKind Killer;
        public string Reason = "";

        public MsgType Type { get { return MsgType.ThreatSnapshot; } }

        public void Write(BinaryWriter w) { ThreatSnapshotCodec.Write(w, Running, HostDied, Killer, Reason); }

        public void Read(BinaryReader r) { ThreatSnapshotCodec.Read(r, Running, out HostDied, out Killer, out Reason); }
    }

    /// <summary>
    /// Host -> guest (M4): enemy actors as the host shows them. <see cref="Full"/> = every actor the host knows (sent
    /// after Ready); otherwise only the actors that changed.
    /// </summary>
    public sealed class ActorsMsg : IMessage
    {
        public const int MaxActors = 64;

        public bool Full;
        public readonly List<ActorState> Actors = new List<ActorState>();

        public MsgType Type { get { return MsgType.Actors; } }

        public void Write(BinaryWriter w)
        {
            if (Actors.Count > MaxActors) throw new System.InvalidOperationException("too many actors");
            w.Write(Full);
            w.Write((byte)Actors.Count);
            foreach (ActorState a in Actors) a.Write(w);
        }

        public void Read(BinaryReader r)
        {
            Full = r.ReadBoolean();
            int n = r.ReadByte();
            if (n > MaxActors) throw new IOException("too many actors: " + n);
            Actors.Clear();
            for (int i = 0; i < n; i++)
            {
                var a = new ActorState();
                a.Read(r);
                Actors.Add(a);
            }
        }
    }

    /// <summary>Guest -> host: please do a remote action. The host answers every request with a RequestResult.</summary>
    public sealed class RequestMsg : IMessage
    {
        public const int MaxTarget = 64;

        public ushort Id;
        public RemoteAction Action;
        /// <summary>
        /// Light switch id for ToggleLight (the game's LightTrigger id); the guard's actions: the box's delivery id, the sensor's
        /// slot or the tenant unit of the marker; else 0.
        /// </summary>
        public int Light;
        /// <summary>Free text (the ping's message), may be empty.</summary>
        public string Text = "";

        // Protocol 1.7 (mode A), appended after the 1.6 body only for the guard's actions (an older peer ignores trailing bytes).
        /// <summary>The door id (the M2 mirror's: a LookUp.Doors field name or door@x,y,z).</summary>
        public string Target = "";
        /// <summary>Where the guard puts a motion sensor (world position, Euler degrees) and the guard's PLAYER_LOCATION there.</summary>
        public Interp.Vec3 Pos;
        public Interp.Vec3 Rot;
        public byte Location;

        public MsgType Type { get { return MsgType.Request; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Id);
            w.Write((byte)Action);
            w.Write(Light);
            w.Write(Text ?? "");
            if (!RequestValidator.IsGuardAction(Action)) return;
            w.Write(Target ?? "");
            Codec.WriteVec3(w, Pos);
            Codec.WriteVec3(w, Rot);
            w.Write(Location);
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadUInt16();
            Action = (RemoteAction)r.ReadByte();
            Light = r.ReadInt32();
            Text = r.ReadString();
            if (Text.Length > 120) Text = Text.Substring(0, 120);
            if (r.BaseStream.Position >= r.BaseStream.Length) return;
            Target = r.ReadString();
            if (Target.Length > MaxTarget) Target = Target.Substring(0, MaxTarget);
            Pos = Codec.ReadVec3(r);
            Rot = Codec.ReadVec3(r);
            Location = r.ReadByte();
        }
    }

    /// <summary>Host -> guest: what became of a request (Reason Ok = applied).</summary>
    public sealed class RequestResultMsg : IMessage
    {
        public ushort Id;
        public RemoteAction Action;
        public RequestReason Reason;
        public string Detail = "";

        public bool Accepted { get { return Reason == RequestReason.Ok; } }

        public MsgType Type { get { return MsgType.RequestResult; } }

        public void Write(BinaryWriter w)
        {
            w.Write(Id);
            w.Write((byte)Action);
            w.Write((byte)Reason);
            w.Write(Detail ?? "");
        }

        public void Read(BinaryReader r)
        {
            Id = r.ReadUInt16();
            Action = (RemoteAction)r.ReadByte();
            Reason = (RequestReason)r.ReadByte();
            Detail = r.ReadString();
        }
    }
}
