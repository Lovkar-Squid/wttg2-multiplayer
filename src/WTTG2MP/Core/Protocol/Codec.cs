using System;
using System.IO;
using System.Text;
using WTTG2MP.Core.Interp;

namespace WTTG2MP.Core.Protocol
{
    public sealed class ProtocolException : Exception
    {
        public ProtocolException(string message) : base(message) { }

        public ProtocolException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>
    /// Payload = u8 type + body. Unknown types decode to null (the caller logs and skips them); trailing bytes after a
    /// known body are ignored so a minor protocol version can append fields.
    /// </summary>
    public static class Codec
    {
        static readonly Encoding Utf8 = new UTF8Encoding(false);

        public static byte[] Encode(IMessage msg)
        {
            if (msg == null) throw new ArgumentNullException("msg");
            using (var ms = new MemoryStream(64))
            using (var w = new BinaryWriter(ms, Utf8))
            {
                w.Write((byte)msg.Type);
                msg.Write(w);
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>Decodes a payload. Returns null when the type is unknown; throws ProtocolException when malformed.</summary>
        public static IMessage Decode(byte[] payload, out MsgType type)
        {
            if (payload == null || payload.Length == 0) throw new ProtocolException("empty payload");
            type = (MsgType)payload[0];
            IMessage msg = Create(type);
            if (msg == null) return null;
            try
            {
                using (var ms = new MemoryStream(payload, 1, payload.Length - 1, false))
                using (var r = new BinaryReader(ms, Utf8))
                {
                    msg.Read(r);
                }
            }
            catch (EndOfStreamException e)
            {
                throw new ProtocolException("truncated " + type + " message", e);
            }
            catch (IOException e)
            {
                throw new ProtocolException("bad " + type + " message", e);
            }
            catch (ArgumentException e)
            {
                throw new ProtocolException("bad " + type + " message", e);
            }
            return msg;
        }

        public static IMessage Create(MsgType type)
        {
            switch (type)
            {
                case MsgType.Hello: return new HelloMsg();
                case MsgType.Welcome: return new WelcomeMsg();
                case MsgType.Reject: return new RejectMsg();
                case MsgType.Ping: return new PingMsg();
                case MsgType.Pong: return new PongMsg();
                case MsgType.Bye: return new ByeMsg();
                case MsgType.PhaseChanged: return new PhaseChangedMsg();
                case MsgType.Ready: return new ReadyMsg();
                case MsgType.AvatarState: return new AvatarStateMsg();
                case MsgType.Chat: return new ChatMsg();
                case MsgType.FullSnapshot: return new FullSnapshotMsg();
                case MsgType.DoorChanged: return new DoorChangedMsg();
                case MsgType.LightChanged: return new LightChangedMsg();
                case MsgType.PowerChanged: return new PowerChangedMsg();
                case MsgType.Clock: return new ClockMsg();
                case MsgType.EnemyMutex: return new EnemyMutexMsg();
                case MsgType.ThreatsActivated: return new ThreatsActivatedMsg();
                case MsgType.OperatorState: return new OperatorStateMsg();
                case MsgType.MotionSensorTripped: return new MotionSensorTrippedMsg();
                case MsgType.ThreatEvent: return new ThreatEventMsg();
                case MsgType.ThreatSnapshot: return new ThreatSnapshotMsg();
                case MsgType.VictimStart: return new VictimStartMsg();
                case MsgType.VictimOutcome: return new VictimOutcomeMsg();
                case MsgType.GuardStatus: return new GuardStatusMsg();
                case MsgType.GuardEvent: return new GuardEventMsg();
                case MsgType.CoopState: return new CoopStateMsg();
                case MsgType.Actors: return new ActorsMsg();
                case MsgType.PcState: return new PcStateMsg();
                case MsgType.GuardWorld: return new GuardWorldMsg();
                case MsgType.Request: return new RequestMsg();
                case MsgType.RequestResult: return new RequestResultMsg();
                case MsgType.AnomalySpawn: return new AnomalySpawnMsg();
                case MsgType.AnomalyClear: return new AnomalyClearMsg();
                case MsgType.AnomalySnapshot: return new AnomalySnapshotMsg();
                case MsgType.AnomalyReportResult: return new AnomalyReportResultMsg();
                case MsgType.DangerState: return new DangerStateMsg();
                case MsgType.AnomalyScore: return new AnomalyScoreMsg();
                case MsgType.AnomalyReport: return new AnomalyReportMsg();
                case MsgType.AnomalyAck: return new AnomalyAckMsg();
                case MsgType.CheatState: return new CheatStateMsg();
                case MsgType.CheatResult: return new CheatResultMsg();
                case MsgType.CheatEvent: return new CheatEventMsg();
                case MsgType.CheatRequest: return new CheatRequestMsg();
                case MsgType.DirectorState: return new DirectorStateMsg();
                case MsgType.DirectorResult: return new DirectorResultMsg();
                case MsgType.DirectorEvent: return new DirectorEventMsg();
                case MsgType.DirectorSummary: return new DirectorSummaryMsg();
                case MsgType.DirectorPlay: return new DirectorPlayMsg();
                case MsgType.DirectorCancel: return new DirectorCancelMsg();
                case MsgType.DirectorAuto: return new DirectorAutoMsg();
                case MsgType.VersusState: return new VersusStateMsg();
                case MsgType.VersusSeed: return new VersusSeedMsg();
                case MsgType.VersusStart: return new VersusStartMsg();
                case MsgType.VersusPause: return new VersusPauseMsg();
                case MsgType.VersusEnd: return new VersusEndMsg();
                case MsgType.VersusResult: return new VersusResultMsg();
                default: return null;
            }
        }

        public static void WriteVec3(BinaryWriter w, Vec3 v)
        {
            w.Write(v.X);
            w.Write(v.Y);
            w.Write(v.Z);
        }

        public static Vec3 ReadVec3(BinaryReader r)
        {
            float x = r.ReadSingle();
            float y = r.ReadSingle();
            float z = r.ReadSingle();
            return new Vec3(x, y, z);
        }
    }
}
