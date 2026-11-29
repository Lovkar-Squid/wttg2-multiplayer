using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Transport;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class OperatorMessageTests
    {
        static T RoundTrip<T>(T msg) where T : class, IMessage
        {
            MsgType type;
            IMessage back = Codec.Decode(Codec.Encode(msg), out type);
            Assert.Equal(msg.Type, type);
            return Assert.IsType<T>(back);
        }

        static OperatorState SampleState()
        {
            var s = new OperatorState { RemoteActionsEnabled = false, OwnsPoliceScanner = true, BeingHacked = true, PoliceWarning = true };
            s.Sensors.Add(new SensorInfo { Slot = 0, Location = 1, X = 1.5f, Y = 40.2f, Z = -3f });
            s.Sensors.Add(new SensorInfo { Slot = 3, Location = 4, X = -7f, Y = 50.9f, Z = 2.25f });
            return s;
        }

        [Fact]
        public void Operator_state_round_trips()
        {
            OperatorStateMsg back = RoundTrip(new OperatorStateMsg { State = SampleState() });
            Assert.True(back.State.SameAs(SampleState()));
            Assert.Equal(2, back.State.Sensors.Count);
            Assert.Equal(50.9f, back.State.Sensors[1].Y);
        }

        [Fact]
        public void Empty_operator_state_round_trips()
        {
            OperatorStateMsg back = RoundTrip(new OperatorStateMsg());
            Assert.True(back.State.RemoteActionsEnabled);
            Assert.Empty(back.State.Sensors);
        }

        [Fact]
        public void Operator_state_with_too_many_sensors_is_a_protocol_error()
        {
            byte[] payload = Codec.Encode(new OperatorStateMsg { State = SampleState() });
            payload[6] = 200; // type, format, 4 flags, then the sensor count
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(payload, out t));
        }

        [Fact]
        public void Truncated_operator_state_is_a_protocol_error()
        {
            byte[] payload = Codec.Encode(new OperatorStateMsg { State = SampleState() });
            var cut = new byte[payload.Length - 3];
            System.Array.Copy(payload, cut, cut.Length);
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(cut, out t));
        }

        [Fact]
        public void Sending_too_many_sensors_throws()
        {
            var s = new OperatorState();
            for (int i = 0; i <= OperatorState.MaxSensors; i++) s.Sensors.Add(new SensorInfo { Slot = (byte)i });
            Assert.Throws<System.InvalidOperationException>(() => Codec.Encode(new OperatorStateMsg { State = s }));
        }

        [Fact]
        public void Event_and_request_messages_round_trip()
        {
            MotionSensorTrippedMsg t = RoundTrip(new MotionSensorTrippedMsg { Slot = 2, Location = 9 });
            Assert.Equal(2, t.Slot);
            Assert.Equal(9, t.Location);

            ThreatEventMsg e = RoundTrip(new ThreatEventMsg { Kind = ThreatKind.Breather, Phase = ThreatPhase.End });
            Assert.Equal(ThreatKind.Breather, e.Kind);
            Assert.Equal(ThreatPhase.End, e.Phase);

            RequestMsg r = RoundTrip(new RequestMsg { Id = 65535, Action = RemoteAction.ToggleLight, Light = -669986969, Text = "look up" });
            Assert.Equal(65535, r.Id);
            Assert.Equal(RemoteAction.ToggleLight, r.Action);
            Assert.Equal(-669986969, r.Light);
            Assert.Equal("look up", r.Text);

            RequestResultMsg res = RoundTrip(new RequestResultMsg { Id = 7, Action = RemoteAction.LockMainDoor, Reason = RequestReason.Cooldown, Detail = "2 s" });
            Assert.Equal(7, res.Id);
            Assert.False(res.Accepted);
            Assert.Equal(RequestReason.Cooldown, res.Reason);
            Assert.Equal("2 s", res.Detail);
        }

        [Fact]
        public void A_long_ping_text_is_cut()
        {
            RequestMsg r = RoundTrip(new RequestMsg { Action = RemoteAction.PingHacker, Text = new string('x', 500) });
            Assert.Equal(120, r.Text.Length);
        }

        [Fact]
        public void Operator_state_sender_sends_first_on_change_and_on_request()
        {
            var sender = new OperatorStateSender();
            var sent = new List<IMessage>();
            var s = new OperatorState();
            Assert.True(sender.Update(s, m => { sent.Add(m); return true; }));
            Assert.False(sender.Update(s, m => { sent.Add(m); return true; }));
            s.BeingHacked = true;
            Assert.True(sender.Update(s, m => { sent.Add(m); return true; }));
            Assert.False(sender.Update(s, m => { sent.Add(m); return true; }));
            sender.RequestFull();
            Assert.True(sender.Update(s, m => { sent.Add(m); return true; }));
            Assert.Equal(3, sent.Count);
            Assert.True(((OperatorStateMsg)sent[1]).State.BeingHacked);

            // a failed send is retried; the message carries a copy, not the live object
            s.Sensors.Add(new SensorInfo { Slot = 1 });
            Assert.False(sender.Update(s, m => false));
            Assert.True(sender.Update(s, m => { sent.Add(m); return true; }));
            s.Sensors.Clear();
            Assert.Single(((OperatorStateMsg)sent[3]).State.Sensors);
        }
    }

    public class ThreatBoardTests
    {
        [Fact]
        public void Banner_follows_the_enemy_mutex()
        {
            var op = new OperatorState();
            Assert.Null(ThreatBoard.Banner(ThreatBoard.EnemyIdle, op));
            Assert.Equal("Something is in the hallway", ThreatBoard.Banner(ThreatBoard.EnemyHitman, op));
            Assert.Equal("Someone is in the apartment", ThreatBoard.Banner(ThreatBoard.EnemyCult, op));
            Assert.Equal("Someone is at the door", ThreatBoard.Banner(ThreatBoard.EnemyDollMaker, op));
            Assert.NotNull(ThreatBoard.Banner(ThreatBoard.EnemyBreather, op));
            Assert.Null(ThreatBoard.Banner(ThreatBoard.EnemyLocked, op));
        }

        [Fact]
        public void Police_only_with_the_scanner()
        {
            var op = new OperatorState { PoliceWarning = true };
            Assert.Null(ThreatBoard.Banner(ThreatBoard.EnemyPolice, op));
            Assert.Null(ThreatBoard.Banner(ThreatBoard.EnemyIdle, op));
            Assert.Null(ThreatBoard.Describe(ThreatKind.Police, ThreatPhase.Warning, false));
            op.OwnsPoliceScanner = true;
            Assert.Equal("Police are coming", ThreatBoard.Banner(ThreatBoard.EnemyPolice, op));
            Assert.NotNull(ThreatBoard.Banner(ThreatBoard.EnemyIdle, op));
            Assert.NotNull(ThreatBoard.Describe(ThreatKind.Police, ThreatPhase.Warning, true));
            // an active enemy wins over the scanner warning
            Assert.Equal("Something is in the hallway", ThreatBoard.Banner(ThreatBoard.EnemyHitman, op));
        }

        [Fact]
        public void Every_threat_has_log_lines_and_an_enemy_state()
        {
            foreach (ThreatKind k in new[] { ThreatKind.Hitman, ThreatKind.Cult, ThreatKind.DollMaker, ThreatKind.Breather, ThreatKind.Police })
            {
                Assert.NotNull(ThreatBoard.Describe(k, ThreatPhase.Start, true));
                Assert.NotNull(ThreatBoard.Describe(k, ThreatPhase.End, true));
                Assert.NotEqual(ThreatBoard.EnemyIdle, ThreatBoard.EnemyStateOf(k));
            }
            Assert.Null(ThreatBoard.Describe(ThreatKind.None, ThreatPhase.Start, true));
        }

        [Fact]
        public void Trips_are_debounced_per_sensor()
        {
            var d = new TripDebouncer { Window = 5 };
            Assert.True(d.ShouldReport(1, 10));
            Assert.False(d.ShouldReport(1, 10.02));
            Assert.True(d.ShouldReport(2, 10.02));
            Assert.False(d.ShouldReport(1, 14.9));
            Assert.True(d.ShouldReport(1, 15.1));
        }
    }

    public class RequestValidatorTests
    {
        const int Light = 1234;
        readonly RequestValidator v = new RequestValidator();
        readonly MirrorObservation world = new MirrorObservation();
        RequestContext ctx = new RequestContext { Live = true, OperatorMode = true, RemoteActionsEnabled = true };

        public RequestValidatorTests()
        {
            world.Actual.Lights[Light] = true;
            world.Actual.Lights[99] = false;
            world.Actual.Doors[RequestValidator.MainDoor] = new DoorState(false, false);
            world.Actual.Doors["BathroomDoor"] = new DoorState(false, false);
            world.LockableDoors.Add(RequestValidator.MainDoor);
        }

        RequestVerdict Ask(RemoteAction a, double now = 100, int light = Light)
        {
            return v.Validate(new RequestMsg { Action = a, Light = light }, world, ctx, now);
        }

        [Fact]
        public void Every_action_is_accepted_in_a_quiet_world()
        {
            Assert.True(Ask(RemoteAction.ToggleLight).Accepted);
            Assert.True(Ask(RemoteAction.LockMainDoor).Accepted);
            Assert.True(Ask(RemoteAction.PingHacker).Accepted);
            Assert.True(Ask(RemoteAction.BreakerOff).Accepted);
            Assert.True(Ask(RemoteAction.FakeKnock).Accepted);
            world.Actual.Doors[RequestValidator.MainDoor] = new DoorState(false, true);
            Assert.True(Ask(RemoteAction.UnlockMainDoor).Accepted);
            world.Actual.Doors[RequestValidator.MainDoor] = new DoorState(true, false);
            Assert.True(Ask(RemoteAction.CloseMainDoor).Accepted);
            world.Actual.PowerOn = false;
            Assert.True(Ask(RemoteAction.BreakerOn).Accepted);
        }

        [Fact]
        public void Cooldown_per_action()
        {
            Assert.True(Ask(RemoteAction.ToggleLight, 100).Accepted);
            v.Commit(RemoteAction.ToggleLight, 100);
            RequestVerdict again = Ask(RemoteAction.ToggleLight, 100.5);
            Assert.Equal(RequestReason.Cooldown, again.Reason);
            Assert.Equal("1 s", again.Detail);
            // another light switch shares the action's cooldown; another action does not
            Assert.Equal(RequestReason.Cooldown, Ask(RemoteAction.ToggleLight, 100.5, 99).Reason);
            Assert.True(Ask(RemoteAction.LockMainDoor, 100.5).Accepted);
            Assert.True(Ask(RemoteAction.ToggleLight, 101.6).Accepted);
            Assert.Equal(0, v.CooldownLeft(RemoteAction.ToggleLight, 101.6));

            v.Commit(RemoteAction.BreakerOff, 200);
            Assert.Equal(RequestReason.Cooldown, Ask(RemoteAction.BreakerOff, 230).Reason);
            Assert.True(Ask(RemoteAction.BreakerOff, 260.5).Accepted);
            v.Reset();
            Assert.True(Ask(RemoteAction.BreakerOff, 201).Accepted);
        }

        [Fact]
        public void Rejected_while_the_enemy_mutex_is_locked()
        {
            world.Actual.EnemyState = ThreatBoard.EnemyLocked;
            foreach (RemoteAction a in new[] { RemoteAction.ToggleLight, RemoteAction.LockMainDoor, RemoteAction.PingHacker, RemoteAction.FakeKnock, RemoteAction.BreakerOff })
                Assert.Equal(RequestReason.GameLocked, Ask(a).Reason);
        }

        [Fact]
        public void Rejected_while_the_target_door_is_busy()
        {
            world.BusyDoors.Add(RequestValidator.MainDoor);
            Assert.Equal(RequestReason.Busy, Ask(RemoteAction.LockMainDoor).Reason);
            world.Actual.Doors[RequestValidator.MainDoor] = new DoorState(true, false);
            Assert.Equal(RequestReason.Busy, Ask(RemoteAction.CloseMainDoor).Reason);
        }

        [Fact]
        public void A_busy_light_switch_waits()
        {
            world.BusyLights.Add(Light);
            Assert.Equal(RequestReason.Busy, Ask(RemoteAction.ToggleLight).Reason);
            Assert.True(Ask(RemoteAction.ToggleLight, 100, 99).Accepted);
        }

        [Fact]
        public void Unknown_light_id()
        {
            RequestVerdict r = Ask(RemoteAction.ToggleLight, 100, 4242);
            Assert.Equal(RequestReason.UnknownTarget, r.Reason);
            Assert.Contains("4242", r.Detail);
        }

        [Fact]
        public void No_light_switching_in_a_blackout()
        {
            world.Actual.PowerOn = false;
            Assert.Equal(RequestReason.NoPower, Ask(RemoteAction.ToggleLight).Reason);
        }

        [Fact]
        public void Door_rules()
        {
            Assert.Equal(RequestReason.AlreadyDone, Ask(RemoteAction.UnlockMainDoor).Reason);
            Assert.Equal(RequestReason.AlreadyDone, Ask(RemoteAction.CloseMainDoor).Reason);
            world.Actual.Doors[RequestValidator.MainDoor] = new DoorState(true, false);
            Assert.Equal(RequestReason.DoorOpen, Ask(RemoteAction.LockMainDoor).Reason);
            world.LockableDoors.Clear();
            Assert.Equal(RequestReason.NoLock, Ask(RemoteAction.LockMainDoor).Reason);
            world.Actual.Doors.Remove(RequestValidator.MainDoor);
            Assert.Equal(RequestReason.UnknownTarget, Ask(RemoteAction.LockMainDoor).Reason);
            Assert.Equal(RequestReason.UnknownTarget, Ask(RemoteAction.CloseMainDoor).Reason);
        }

        [Fact]
        public void Breaker_rules()
        {
            Assert.Equal(RequestReason.AlreadyDone, Ask(RemoteAction.BreakerOn).Reason);
            world.Actual.PowerLockedOut = true;
            Assert.Equal(RequestReason.EnemyActive, Ask(RemoteAction.BreakerOff).Reason);
            world.Actual.PowerLockedOut = false;
            world.Actual.EnemyState = ThreatBoard.EnemyCult;
            Assert.Equal(RequestReason.EnemyActive, Ask(RemoteAction.BreakerOff).Reason);
            world.Actual.EnemyState = ThreatBoard.EnemyIdle;
            ctx.BeingHacked = true;
            Assert.Equal(RequestReason.BeingHacked, Ask(RemoteAction.BreakerOff).Reason);
            world.Actual.PowerOn = false;
            Assert.Equal(RequestReason.AlreadyDone, Ask(RemoteAction.BreakerOff).Reason);
            Assert.True(Ask(RemoteAction.BreakerOn).Accepted);
        }

        [Fact]
        public void Session_gates_come_first()
        {
            Assert.Equal(RequestReason.UnknownAction, Ask(RemoteAction.None).Reason);
            Assert.Equal(RequestReason.UnknownAction, Ask((RemoteAction)77).Reason);
            Assert.Equal(RequestReason.UnknownAction, v.Validate(null, world, ctx, 1).Reason);
            ctx.Live = false;
            Assert.Equal(RequestReason.NotLive, Ask(RemoteAction.PingHacker).Reason);
            ctx.RemoteActionsEnabled = false;
            Assert.Equal(RequestReason.Disabled, Ask(RemoteAction.PingHacker).Reason);
            ctx.OperatorMode = false;
            Assert.Equal(RequestReason.NotOperator, Ask(RemoteAction.PingHacker).Reason);
        }

        [Fact]
        public void Every_reason_and_action_has_a_text()
        {
            for (int i = 0; i <= (int)RequestReason.NoAnswer; i++) Assert.NotEqual("refused", RequestValidator.Describe((RequestReason)i));
            for (int i = 1; i <= (int)RemoteAction.FakeKnock; i++) Assert.NotEqual("unknown action", RequestValidator.ActionText((RemoteAction)i));
        }
    }

    public class RequestTrackerTests
    {
        [Fact]
        public void Matches_results_and_expires_lost_requests()
        {
            var t = new RequestTracker { Timeout = 10 };
            RequestMsg a = t.Create(RemoteAction.ToggleLight, 5, null, 1);
            RequestMsg b = t.Create(RemoteAction.PingHacker, 0, "hey", 2);
            Assert.NotEqual(a.Id, b.Id);
            Assert.True(t.IsOpen(RemoteAction.PingHacker));
            Assert.False(t.IsOpen(RemoteAction.BreakerOn));
            double rtt;
            Assert.Same(a, t.Match(new RequestResultMsg { Id = a.Id }, 1.25, out rtt));
            Assert.Equal(0.25, rtt, 3);
            Assert.Null(t.Match(new RequestResultMsg { Id = a.Id }, 1.3, out rtt)); // a duplicate or late answer
            Assert.Empty(t.Expire(11));
            List<RequestMsg> gone = t.Expire(12.5);
            Assert.Same(b, Assert.Single(gone));
            Assert.Equal(0, t.OpenCount);
        }

        [Fact]
        public void Ids_wrap_without_zero()
        {
            var t = new RequestTracker();
            var seen = new HashSet<ushort>();
            for (int i = 0; i < 70000; i++)
            {
                RequestMsg r = t.Create(RemoteAction.PingHacker, 0, null, 0);
                Assert.NotEqual(0, r.Id);
                if (i < 65535) Assert.True(seen.Add(r.Id));
                double s;
                t.Match(new RequestResultMsg { Id = r.Id }, 0, out s);
            }
        }
    }

    public class OperatorHandshakeTests
    {
        static HostHandshakeContext Host(ModeId mode)
        {
            return new HostHandshakeContext { GameBuildId = "b", PasswordHash = "", Mode = mode };
        }

        static HelloMsg Hello(ModeId mode, ushort minor)
        {
            return new HelloMsg { GameBuildId = "b", Mode = mode, ProtoMinor = minor };
        }

        [Fact]
        public void Operator_mode_needs_a_guest_with_the_operator_messages()
        {
            Assert.True(Handshake.Evaluate(Hello(ModeId.Operator, 4), Host(ModeId.Operator)).Accepted);
            HandshakeDecision d = Handshake.Evaluate(Hello(ModeId.Operator, 1), Host(ModeId.Operator));
            Assert.Equal(RejectReason.ProtocolMismatch, d.Reject);
            Assert.Contains("1.4", d.Detail);
            // M4: a 0.4.0 operator (protocol 1.2) has no enemy actors and is refused too
            Assert.Equal(RejectReason.ProtocolMismatch, Handshake.Evaluate(Hello(ModeId.Operator, 2), Host(ModeId.Operator)).Reject);
        }

        [Fact]
        public void A_guest_without_the_mirror_is_refused_review_M2_7()
        {
            Assert.Equal(RejectReason.ProtocolMismatch, Handshake.Evaluate(Hello(ModeId.GhostTest, 0), Host(ModeId.GhostTest)).Reject);
            Assert.True(Handshake.Evaluate(Hello(ModeId.GhostTest, 1), Host(ModeId.GhostTest)).Accepted);
        }

        [Fact]
        public void Mode_mismatch_names_both_modes()
        {
            HandshakeDecision d = Handshake.Evaluate(Hello(ModeId.GhostTest, 2), Host(ModeId.Operator));
            Assert.Equal(RejectReason.ModeMismatch, d.Reject);
            Assert.Contains("Operator", d.Detail);
            Assert.Contains("Ghost test", d.Detail);
        }
    }

    /// <summary>The operator messages travel over both transports' session stacks (review M2 I-5).</summary>
    public class OperatorSessionTests
    {
        const ulong HostId = 76561198000000001;
        const ulong GuestId = 76561198000000002;

        static void Exchange(HostSession host, GuestSession guest, ManualClock clock)
        {
            var hostGot = new List<IMessage>();
            var guestGot = new List<IMessage>();
            host.MessageReceived += hostGot.Add;
            guest.MessageReceived += guestGot.Add;
            for (int i = 0; i < 8 && guest.State != GuestState.Connected; i++)
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            Assert.Equal(GuestState.Connected, guest.State);
            Assert.Equal(ModeId.Operator, guest.Welcome.Mode);

            var tracker = new RequestTracker();
            Assert.True(guest.Send(tracker.Create(RemoteAction.ToggleLight, 42, null, clock.Now)));
            var big = new OperatorState();
            for (int i = 0; i < OperatorState.MaxSensors; i++) big.Sensors.Add(new SensorInfo { Slot = (byte)i, X = i });
            for (int i = 0; i < 3; i++)
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            RequestMsg req = Assert.IsType<RequestMsg>(Assert.Single(hostGot));
            Assert.Equal(42, req.Light);
            Assert.True(host.Send(new RequestResultMsg { Id = req.Id, Action = req.Action }));
            Assert.True(host.Send(new OperatorStateMsg { State = big }));
            Assert.True(host.Send(new ThreatEventMsg { Kind = ThreatKind.Cult }));
            Assert.True(host.Send(new MotionSensorTrippedMsg { Slot = 3 }));
            for (int i = 0; i < 3; i++)
            {
                clock.Now += 0.05;
                host.Tick();
                guest.Tick();
            }
            Assert.Equal(4, guestGot.Count);
            double rtt;
            Assert.NotNull(tracker.Match((RequestResultMsg)guestGot[0], clock.Now, out rtt));
            Assert.True(((OperatorStateMsg)guestGot[1]).State.SameAs(big));
            Assert.Equal(ThreatKind.Cult, ((ThreatEventMsg)guestGot[2]).Kind);
            Assert.Equal(3, ((MotionSensorTrippedMsg)guestGot[3]).Slot);
        }

        static SessionConfig Cfg(string name)
        {
            return new SessionConfig { PlayerName = name, GameBuildId = "b1", Mode = ModeId.Operator };
        }

        [Fact]
        public void Over_the_tcp_session_stack()
        {
            var net = new MemoryNetwork();
            var clock = new ManualClock { Now = 10 };
            var host = new HostSession(new MemoryTransport(net), Cfg("Host"), clock.Get);
            var guest = new GuestSession(new MemoryTransport(net), Cfg("Guest"), clock.Get);
            host.Start(26950);
            guest.Connect("127.0.0.1", 26950);
            Exchange(host, guest, clock);
        }

        [Fact]
        public void Over_steam_p2p()
        {
            var hub = new FakeP2PHub();
            var clock = new ManualClock { Now = 10 };
            var hostT = new P2PTransport(hub.Node(HostId), clock.Get);
            hostT.Allowlist.Allow(GuestId);
            var host = new HostSession(hostT, Cfg("Host"), clock.Get);
            var guest = new GuestSession(new P2PTransport(hub.Node(GuestId), clock.Get), Cfg("Guest"), clock.Get);
            host.Start(0);
            guest.Connect(HostId.ToString(), 0);
            Exchange(host, guest, clock);
        }
    }
}
