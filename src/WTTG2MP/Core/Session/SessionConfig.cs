using System;
using System.Collections.Generic;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Transport;

namespace WTTG2MP.Core.Session
{
    public sealed class SessionConfig
    {
        public string PlayerName = "Player";
        public string ModVersion = "0.0.0";
        /// <summary>MVID of the game's Assembly-CSharp; both sides must match.</summary>
        public string GameBuildId = "";
        public string Password = "";
        public ModeId Mode = ModeId.GhostTest;
        /// <summary>Host: the "Operator + anomalies" settings sent in Welcome (null = Classic).</summary>
        public AnomalySettings Anomalies;
        /// <summary>Host: cheats are allowed in this session (sent in Welcome and the CheatState messages).</summary>
        public bool Cheats;
        /// <summary>Host: the director settings sent in Welcome (mode B; null = the defaults).</summary>
        public Director.DirectorSettings Director;
        /// <summary>Host: the mode D settings sent in Welcome (protocol 1.12; null = the defaults).</summary>
        public Versus.VersusSettings Versus;
    }

    /// <summary>Shared plumbing of host and guest sessions: encode/send, decode, logging, unknown types.</summary>
    public abstract class SessionBase
    {
        protected readonly ITransport Transport;
        protected readonly SessionConfig Config;
        protected readonly Func<double> Clock;
        readonly HashSet<byte> unknownLogged = new HashSet<byte>();

        /// <summary>Diagnostics for the log file / UI.</summary>
        public event Action<string> Log;

        /// <summary>Messages that the session layer does not handle itself (presence, world, ...).</summary>
        public event Action<IMessage> MessageReceived;

        public string LastError { get; protected set; }

        public long MessagesSent { get; private set; }
        public long MessagesReceived { get; private set; }

        protected SessionBase(ITransport transport, SessionConfig config, Func<double> clock)
        {
            Transport = transport;
            Config = config;
            Clock = clock;
        }

        protected void SendTo(int conn, IMessage msg)
        {
            if (conn <= 0) return;
            Transport.Send(conn, Codec.Encode(msg));
            MessagesSent++;
        }

        /// <summary>Decodes a payload; returns null for unknown types (logged once) and for malformed payloads (the
        /// connection is then closed).</summary>
        protected IMessage DecodeFrom(int conn, byte[] payload)
        {
            try
            {
                MsgType type;
                IMessage msg = Codec.Decode(payload, out type);
                if (msg == null)
                {
                    if (unknownLogged.Add((byte)type)) Info("ignoring unknown message type 0x" + ((byte)type).ToString("x2"));
                    return null;
                }
                MessagesReceived++;
                return msg;
            }
            catch (ProtocolException e)
            {
                Info("protocol error from connection " + conn + ": " + e.Message);
                Transport.Disconnect(conn, "protocol error");
                return null;
            }
        }

        protected void Deliver(IMessage msg)
        {
            if (MessageReceived != null) MessageReceived(msg);
        }

        protected void Info(string text)
        {
            if (Log != null) Log(text);
        }
    }
}
