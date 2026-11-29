using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Avatar;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>Mode A (plan M5): the guard's requests as the host validates them.</summary>
    public class GuardRequestTests
    {
        const int Light = 1234;
        const string Bath = "BathroomDoor";
        readonly RequestValidator v = new RequestValidator();
        readonly MirrorObservation world = new MirrorObservation();
        readonly GuardWorldState guard = new GuardWorldState();
        RequestContext ctx = new RequestContext { Live = true, GuardMode = true, HasGuardHead = true, GuardHead = new Vec3(0f, 41.6f, 0f), LocationCount = 16 };

        public GuardRequestTests()
        {
            world.Actual.Lights[Light] = true;
            world.Actual.PowerOn = true;
            world.Actual.Doors[RequestValidator.MainDoor] = new DoorState(false, false);
            world.Actual.Doors[Bath] = new DoorState(false, false);
            world.LockableDoors.Add(RequestValidator.MainDoor);
            guard.Packages.Add(new PackageInfo { Id = 7, Product = 2, Landed = true, Pos = new Vec3(1f, 40f, 1f) });
            guard.Packages.Add(new PackageInfo { Id = 8, Product = 4, Landed = false });
            guard.Sensors.Add(new GuardSensor { Slot = 0, Where = SensorWhere.Home });
            guard.Sensors.Add(new GuardSensor { Slot = 1, Where = SensorWhere.Placed });
            guard.Sensors.Add(new GuardSensor { Slot = 2, Where = SensorWhere.Hacker });
            guard.OpenUnits.Add(101);
            guard.OpenUnits.Add(305);
        }

        RequestVerdict Ask(RemoteAction a, int arg = 0, string door = null, Vec3 pos = new Vec3())
        {
            return v.Validate(new RequestMsg { Action = a, Light = arg, Target = door ?? "", Pos = pos }, world, ctx, 100, guard);
        }

        [Fact]
        public void A_closed_door_opens_a_locked_one_answers_locked()
        {
            Assert.True(Ask(RemoteAction.DoorUse, 0, Bath).Accepted);
            world.Actual.Doors[RequestValidator.MainDoor] = new DoorState(false, true);
            Assert.Equal(RequestReason.Locked, Ask(RemoteAction.DoorUse, 0, RequestValidator.MainDoor).Reason);
        }

        [Fact]
        public void Door_use_refuses_open_busy_and_unknown_doors()
        {
            world.Actual.Doors[Bath] = new DoorState(true, false);
            Assert.Equal(RequestReason.AlreadyDone, Ask(RemoteAction.DoorUse, 0, Bath).Reason);
            world.BusyDoors.Add(RequestValidator.MainDoor);
            Assert.Equal(RequestReason.Busy, Ask(RemoteAction.DoorUse, 0, RequestValidator.MainDoor).Reason);
            Assert.Equal(RequestReason.UnknownTarget, Ask(RemoteAction.DoorUse, 0, "door@1.00,2.00,3.00").Reason);
            Assert.Equal(RequestReason.UnknownTarget, Ask(RemoteAction.DoorUse, 0, "").Reason);
        }

        [Fact]
        public void Locking_needs_a_lockable_closed_idle_door()
        {
            Assert.True(Ask(RemoteAction.DoorLock, 0, RequestValidator.MainDoor).Accepted);
            Assert.Equal(RequestReason.NoLock, Ask(RemoteAction.DoorLock, 0, Bath).Reason);
            world.Actual.Doors[RequestValidator.MainDoor] = new DoorState(true, false);
            Assert.Equal(RequestReason.DoorOpen, Ask(RemoteAction.DoorLock, 0, RequestValidator.MainDoor).Reason);
            world.Actual.Doors[RequestValidator.MainDoor] = new DoorState(false, true);
            Assert.True(Ask(RemoteAction.DoorLock, 0, RequestValidator.MainDoor).Accepted); // unlocking too
            world.BusyDoors.Add(RequestValidator.MainDoor);
            Assert.Equal(RequestReason.Busy, Ask(RemoteAction.DoorLock, 0, RequestValidator.MainDoor).Reason);
        }

        [Fact]
        public void The_breaker_only_when_the_power_is_off()
        {
            Assert.Equal(RequestReason.AlreadyDone, Ask(RemoteAction.BreakerOn).Reason);
            world.Actual.PowerOn = false;
            Assert.True(Ask(RemoteAction.BreakerOn).Accepted);
            Assert.True(Ask(RemoteAction.BreakerOn).Accepted); // no cooldown for the guard: the game's state decides
        }

        [Fact]
        public void Lights_have_no_cooldown_for_the_guard_but_keep_the_game_rules()
        {
            Assert.True(Ask(RemoteAction.ToggleLight, Light).Accepted);
            v.Commit(RemoteAction.ToggleLight, 100);
            Assert.True(Ask(RemoteAction.ToggleLight, Light).Accepted);
            world.BusyLights.Add(Light);
            Assert.Equal(RequestReason.Busy, Ask(RemoteAction.ToggleLight, Light).Reason);
            world.BusyLights.Clear();
            world.Actual.PowerOn = false;
            Assert.Equal(RequestReason.NoPower, Ask(RemoteAction.ToggleLight, Light).Reason);
            Assert.Equal(RequestReason.UnknownTarget, Ask(RemoteAction.ToggleLight, 5).Reason);
        }

        [Fact]
        public void A_box_is_picked_up_once_and_only_after_the_drone_let_go()
        {
            Assert.True(Ask(RemoteAction.PickUpPackage, 7).Accepted);
            Assert.Equal(RequestReason.Busy, Ask(RemoteAction.PickUpPackage, 8).Reason);
            guard.Packages.RemoveAt(0); // the host's pick-up took it out of the list
            Assert.Equal(RequestReason.UnknownTarget, Ask(RemoteAction.PickUpPackage, 7).Reason);
        }

        [Fact]
        public void Sensors_are_taken_from_the_shelf_or_the_wall_one_at_a_time()
        {
            Assert.True(Ask(RemoteAction.SensorTake, 0).Accepted);
            Assert.True(Ask(RemoteAction.SensorTake, 1).Accepted);
            Assert.Equal(RequestReason.Taken, Ask(RemoteAction.SensorTake, 2).Reason);
            Assert.Equal(RequestReason.UnknownTarget, Ask(RemoteAction.SensorTake, 9).Reason);
            guard.Sensors[0] = new GuardSensor { Slot = 0, Where = SensorWhere.Guard };
            Assert.Equal(RequestReason.Busy, Ask(RemoteAction.SensorTake, 1).Reason);
            Assert.Equal(RequestReason.Taken, Ask(RemoteAction.SensorTake, 0).Reason);
        }

        [Fact]
        public void Only_the_carried_sensor_is_placed_and_within_reach()
        {
            Assert.Equal(RequestReason.Taken, Ask(RemoteAction.SensorPlace, 0, null, new Vec3(0f, 41f, 1f)).Reason);
            guard.Sensors[0] = new GuardSensor { Slot = 0, Where = SensorWhere.Guard };
            Assert.True(Ask(RemoteAction.SensorPlace, 0, null, new Vec3(0f, 41f, 1f)).Accepted);
            RequestVerdict far = Ask(RemoteAction.SensorPlace, 0, null, new Vec3(0f, 41f, 6f));
            Assert.Equal(RequestReason.TooFar, far.Reason);
            Assert.Contains("m", far.Detail);
            Assert.True(Ask(RemoteAction.SensorReturn, 0).Accepted);
            Assert.Equal(RequestReason.Taken, Ask(RemoteAction.SensorReturn, 1).Reason);
            ctx.HasGuardHead = false; // no avatar sample yet (or a stale one): the reach cannot be judged, the guard tries again
            Assert.Equal(RequestReason.Busy, Ask(RemoteAction.SensorPlace, 0, null, new Vec3(0f, 41f, 1f)).Reason);
            Assert.True(Ask(RemoteAction.SensorReturn, 0).Accepted); // putting it back needs no spot
        }

        RequestVerdict Place(Vec3 pos, Vec3 rot, byte location)
        {
            return v.Validate(new RequestMsg { Action = RemoteAction.SensorPlace, Pos = pos, Rot = rot, Location = location }, world, ctx, 100, guard);
        }

        [Fact]
        public void A_placed_sensor_needs_a_finite_spot_and_a_known_location()
        {
            guard.Sensors[0] = new GuardSensor { Slot = 0, Where = SensorWhere.Guard };
            Vec3 near = new Vec3(0f, 41f, 1f), rot = new Vec3(0f, 90f, 0f);
            Assert.True(Place(near, rot, 1).Accepted);
            Assert.True(Place(near, rot, 15).Accepted);
            Assert.Equal(RequestReason.Failed, Place(new Vec3(float.NaN, 41f, 1f), rot, 1).Reason);
            Assert.Equal(RequestReason.Failed, Place(new Vec3(0f, float.PositiveInfinity, 1f), rot, 1).Reason);
            Assert.Equal(RequestReason.Failed, Place(near, new Vec3(0f, float.NaN, 0f), 1).Reason);
            Assert.Equal(RequestReason.Failed, Place(near, new Vec3(0f, 0f, float.NegativeInfinity), 1).Reason);
            Assert.Equal(RequestReason.Failed, Place(near, new Vec3(0f, 1e6f, 0f), 1).Reason);
            Assert.Equal(RequestReason.UnknownTarget, Place(near, rot, 16).Reason);
            Assert.Equal(RequestReason.UnknownTarget, Place(near, rot, 255).Reason);
            ctx.LocationCount = 0; // a host that does not know the game's locations places nothing
            Assert.Equal(RequestReason.UnknownTarget, Place(near, rot, 0).Reason);
        }

        [Fact]
        public void A_nan_spot_survives_the_wire_and_is_refused_by_the_host()
        {
            guard.Sensors[0] = new GuardSensor { Slot = 0, Where = SensorWhere.Guard };
            var m = new RequestMsg { Id = 4, Action = RemoteAction.SensorPlace, Pos = new Vec3(float.NaN, float.NaN, float.NaN), Location = 1 };
            MsgType type;
            var back = (RequestMsg)Codec.Decode(Codec.Encode(m), out type);
            Assert.Equal(RequestReason.Failed, v.Validate(back, world, ctx, 100, guard).Reason); // answered, not dropped
        }

        [Fact]
        public void The_marker_is_taken_where_it_lies_and_placed_at_an_open_unit()
        {
            Assert.Equal(RequestReason.UnknownTarget, Ask(RemoteAction.MarkerTake).Reason);
            guard.Marker = MarkerWhere.Hacker;
            Assert.Equal(RequestReason.Taken, Ask(RemoteAction.MarkerTake).Reason);
            guard.Marker = MarkerWhere.Placed;
            Assert.True(Ask(RemoteAction.MarkerTake).Accepted);
            Assert.Equal(RequestReason.Taken, Ask(RemoteAction.MarkerPlace, 101).Reason);
            guard.Marker = MarkerWhere.Guard;
            Assert.True(Ask(RemoteAction.MarkerPlace, 305).Accepted);
            Assert.Equal(RequestReason.UnknownTarget, Ask(RemoteAction.MarkerPlace, 999).Reason);
        }

        [Fact]
        public void The_night_is_over_and_not_live_refuse_everything()
        {
            world.Actual.EnemyState = ThreatBoard.EnemyLocked;
            Assert.Equal(RequestReason.GameLocked, Ask(RemoteAction.DoorUse, 0, Bath).Reason);
            world.Actual.EnemyState = ThreatBoard.EnemyIdle;
            ctx.Live = false;
            Assert.Equal(RequestReason.NotLive, Ask(RemoteAction.DoorUse, 0, Bath).Reason);
            ctx.Live = true;
            Assert.Equal(RequestReason.NotLive, v.Validate(new RequestMsg { Action = RemoteAction.DoorUse, Target = Bath }, world, ctx, 100, null).Reason);
        }

        [Fact]
        public void Each_mode_keeps_its_own_actions()
        {
            Assert.Equal(RequestReason.UnknownAction, Ask(RemoteAction.BreakerOff).Reason);
            Assert.Equal(RequestReason.UnknownAction, Ask(RemoteAction.PingHacker).Reason);
            Assert.Equal(RequestReason.UnknownAction, Ask(RemoteAction.LockMainDoor).Reason);
            var op = new RequestContext { Live = true, OperatorMode = true, RemoteActionsEnabled = true };
            Assert.Equal(RequestReason.NotGuard, v.Validate(new RequestMsg { Action = RemoteAction.DoorUse, Target = Bath }, world, op, 100, guard).Reason);
            Assert.True(RequestValidator.GuardMay(RemoteAction.ToggleLight));
            Assert.True(RequestValidator.GuardMay(RemoteAction.BreakerOn));
            Assert.False(RequestValidator.GuardMay(RemoteAction.FakeKnock));
            Assert.Equal(RequestReason.UnknownAction, v.Validate(new RequestMsg { Action = (RemoteAction)17 }, world, ctx, 100, guard).Reason);
        }

        [Fact]
        public void Every_guard_action_and_reason_has_a_text()
        {
            for (RemoteAction a = RemoteAction.DoorUse; a <= RemoteAction.MarkerPlace; a++)
                Assert.NotEqual("unknown action", RequestValidator.ActionText(a));
            for (RequestReason r = RequestReason.Locked; r <= RequestReason.NotGuard; r++)
                Assert.NotEqual("refused", RequestValidator.Describe(r));
        }
    }

    public class GuardMessageTests
    {
        static T RoundTrip<T>(T msg) where T : class, IMessage
        {
            MsgType type;
            IMessage back = Codec.Decode(Codec.Encode(msg), out type);
            Assert.Equal(msg.Type, type);
            return Assert.IsType<T>(back);
        }

        [Fact]
        public void A_guard_request_carries_its_appended_fields()
        {
            var m = new RequestMsg { Id = 9, Action = RemoteAction.SensorPlace, Light = 3, Target = "MainDoor", Pos = new Vec3(1.5f, 40.25f, -2f), Rot = new Vec3(0f, 90f, 0f), Location = 1 };
            RequestMsg b = RoundTrip(m);
            Assert.Equal(RemoteAction.SensorPlace, b.Action);
            Assert.Equal(3, b.Light);
            Assert.Equal("MainDoor", b.Target);
            Assert.Equal(40.25f, b.Pos.Y);
            Assert.Equal(90f, b.Rot.Y);
            Assert.Equal(1, b.Location);
        }

        [Fact]
        public void An_operator_request_is_written_as_in_protocol_1_6()
        {
            var op = new RequestMsg { Id = 2, Action = RemoteAction.PingHacker, Text = "hey", Target = "ignored" };
            byte[] bytes = Codec.Encode(op);
            Assert.Equal(1 + 2 + 1 + 4 + 4, bytes.Length); // type, id, action, light, "hey" with its length byte
            RequestMsg b = RoundTrip(op);
            Assert.Equal("", b.Target);
        }

        [Fact]
        public void An_overlong_door_id_is_cut()
        {
            var m = new RequestMsg { Action = RemoteAction.DoorUse, Target = new string('d', 200) };
            Assert.Equal(RequestMsg.MaxTarget, RoundTrip(m).Target.Length);
        }

        static GuardWorldState Sample()
        {
            var s = new GuardWorldState { Marker = MarkerWhere.Placed, MarkerPos = new Vec3(-2.5f, 40.6f, -5f), MarkerRot = new Vec3(0f, 180f, 0f), MarkerUnit = 101 };
            s.Packages.Add(new PackageInfo { Id = 1, Product = 2, Landed = true, Pos = new Vec3(3f, 39.9f, 4f) });
            s.Packages.Add(new PackageInfo { Id = 2, Product = 6, Landed = false });
            s.Sensors.Add(new GuardSensor { Slot = 0, Where = SensorWhere.Placed, Location = 1, Pos = new Vec3(1f, 41f, 2f), Rot = new Vec3(0f, 45f, 0f) });
            s.Sensors.Add(new GuardSensor { Slot = 1, Where = SensorWhere.Guard });
            s.OpenUnits.Add(101);
            s.OpenUnits.Add(305);
            return s;
        }

        [Fact]
        public void The_guard_world_round_trips()
        {
            GuardWorldMsg b = RoundTrip(new GuardWorldMsg { State = Sample(), Full = true });
            Assert.True(b.Full);
            Assert.True(b.State.SameAs(Sample()));
            Assert.Equal(2u, b.State.Packages[1].Id);
            Assert.False(b.State.Packages[1].Landed);
            Assert.Equal(SensorWhere.Guard, b.State.Sensors[1].Where);
            Assert.Equal(1, b.State.GuardSensorSlot());
            Assert.Equal(305, b.State.OpenUnits[1]);
            Assert.Contains("2 boxes (1 landed)", b.State.Summary());
        }

        [Fact]
        public void Small_moves_are_not_news_but_real_changes_are()
        {
            GuardWorldState a = Sample(), b = Sample();
            b.Packages[0] = new PackageInfo { Id = 1, Product = 2, Landed = true, Pos = new Vec3(3.02f, 39.9f, 4f) };
            b.Packages[1] = new PackageInfo { Id = 2, Product = 6, Landed = false, Pos = new Vec3(9f, 9f, 9f) }; // in flight: no position
            Assert.True(a.SameAs(b));
            b.Packages[0] = new PackageInfo { Id = 1, Product = 2, Landed = true, Pos = new Vec3(3.5f, 39.9f, 4f) };
            Assert.False(a.SameAs(b));
            b = Sample();
            b.Sensors[1] = new GuardSensor { Slot = 1, Where = SensorWhere.Home };
            Assert.False(a.SameAs(b));
            b = Sample();
            b.OpenUnits.RemoveAt(0);
            Assert.False(a.SameAs(b));
            Assert.False(a.SameAs(null));
        }

        [Fact]
        public void Bad_guard_worlds_are_refused()
        {
            GuardWorldState s = Sample();
            for (int i = 0; i < GuardWorldState.MaxSensors; i++) s.Sensors.Add(new GuardSensor());
            Assert.Throws<System.InvalidOperationException>(() => Codec.Encode(new GuardWorldMsg { State = s }));
            byte[] bytes = Codec.Encode(new GuardWorldMsg { State = Sample() });
            // the second sensor's state byte: type, full, version, box count, 2 boxes of 18 bytes, sensor count, sensor 0 (27), slot
            int at = 1 + 1 + 1 + 1 + 2 * 18 + 1 + 27 + 1;
            Assert.Equal((byte)SensorWhere.Guard, bytes[at]);
            bytes[at] = 9;
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(bytes, out t));
        }

        [Fact]
        public void The_sender_sends_full_first_then_only_changes()
        {
            var sender = new GuardWorldSender();
            var sent = new List<GuardWorldMsg>();
            System.Func<IMessage, bool> send = m => { sent.Add((GuardWorldMsg)m); return true; };
            GuardWorldState s = Sample();
            Assert.True(sender.Update(s, send));
            Assert.False(sender.Update(s, send));
            s.Marker = MarkerWhere.Guard;
            Assert.True(sender.Update(s, send));
            sender.RequestFull();
            Assert.True(sender.Update(s, send));
            Assert.Equal(3, sent.Count);
            Assert.True(sent[0].Full);
            Assert.False(sent[1].Full);
            Assert.True(sent[2].Full);
            Assert.False(sender.Update(s, m => false)); // nothing changed
            s.Marker = MarkerWhere.None;
            Assert.False(sender.Update(s, m => false)); // a failed send is tried again
            Assert.True(sender.Update(s, send));
        }

        [Fact]
        public void Mode_A_needs_a_guest_with_protocol_1_7_and_since_M6_1_8()
        {
            var host = new HostHandshakeContext { GameBuildId = "b", PasswordHash = "", Mode = ModeId.Guard };
            HandshakeDecision d = Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Guard, ProtoMinor = 6 }, host);
            Assert.Equal(RejectReason.ProtocolMismatch, d.Reject);
            Assert.Contains("1.8", d.Detail);
            Assert.True(Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Guard, ProtoMinor = 8 }, host).Accepted);
            Assert.Equal(RejectReason.ModeMismatch, Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Operator, ProtoMinor = 8 }, host).Reject);
            Assert.Equal("Hacker + Guard", ProtocolInfo.ModeName(ModeId.Guard));
            Assert.Equal(8, ProtocolInfo.RequiredGuestMinor(ModeId.Guard, true));
            Assert.Equal(4, ProtocolInfo.RequiredGuestMinor(ModeId.Operator, false)); // mode E is unchanged
        }

        [Fact]
        public void A_steam_lobby_announces_mode_A()
        {
            var data = new Dictionary<string, string>();
            foreach (KeyValuePair<string, string> kv in LobbyMetadata.Make("0.11.0", "b", ModeId.Guard, "Host", null, false)) data[kv.Key] = kv.Value;
            System.Func<string, string> get = k => { string x; return data.TryGetValue(k, out x) ? x : ""; };
            ModeId m;
            Assert.True(LobbyMetadata.TryReadMode(get, out m));
            Assert.Equal(ModeId.Guard, m);
            Assert.True(LobbyMetadata.Check(get, "0.11.0", "b", ModeId.Guard).Ok);
            LobbyCheck old = LobbyMetadata.Check(get, "0.11.0", "b", ModeId.Guard, 7);
            Assert.False(old.Ok);
            Assert.Contains("1.8", old.Error);
        }
    }

    public class GuardPlannerTests
    {
        readonly GuardWorldState target = new GuardWorldState();
        readonly GuardWorldView view = new GuardWorldView();
        readonly List<GuardAction> plan = new List<GuardAction>();

        List<GuardAction> Plan(bool full = false)
        {
            GuardWorldPlanner.Plan(target, view, full, plan);
            return plan;
        }

        static GuardAction Only(List<GuardAction> p)
        {
            Assert.Single(p);
            return p[0];
        }

        void GuestSensors(params SensorWhere[] where)
        {
            view.Sensors.Clear();
            view.SensorPos.Clear();
            foreach (SensorWhere w in where)
            {
                view.Sensors.Add(w);
                view.SensorPos.Add(new Vec3());
            }
        }

        [Fact]
        public void A_new_delivery_flies_in_one_seen_late_is_put_down()
        {
            target.Packages.Add(new PackageInfo { Id = 4, Product = 2, Landed = false });
            GuardAction a = Only(Plan());
            Assert.Equal(GuardActionKind.ShipPackage, a.Kind);
            Assert.Equal(4u, a.Package);
            Assert.Equal(2, a.Product);
            a = Only(Plan(true)); // the first state of a world: no drone for a box already on its way
            Assert.Equal(GuardActionKind.PlacePackage, a.Kind);
            Assert.False(a.HasPos);
            target.Packages[0] = new PackageInfo { Id = 4, Product = 2, Landed = true, Pos = new Vec3(1f, 2f, 3f) };
            a = Only(Plan());
            Assert.Equal(GuardActionKind.PlacePackage, a.Kind);
            Assert.True(a.HasPos);
            Assert.Equal(3f, a.Pos.Z);
            view.Packages.Add(4);
            Assert.Empty(Plan());
        }

        [Fact]
        public void A_box_gone_on_the_host_goes_here_with_the_guards_sound_if_it_was_the_guard()
        {
            view.Packages.Add(4);
            view.Packages.Add(5);
            view.PickedByGuard.Add(5);
            List<GuardAction> p = Plan();
            Assert.Equal(2, p.Count);
            Assert.Equal(GuardActionKind.RemovePackage, p[0].Kind);
            Assert.Equal(4u, p[0].Package);
            Assert.False(p[0].ByGuest);
            Assert.True(p[1].ByGuest);
        }

        [Fact]
        public void Bought_sensors_are_spawned_and_follow_the_host()
        {
            target.Sensors.Add(new GuardSensor { Slot = 0, Where = SensorWhere.Home });
            target.Sensors.Add(new GuardSensor { Slot = 1, Where = SensorWhere.Placed, Pos = new Vec3(1f, 41f, 1f), Location = 1 });
            List<GuardAction> p = Plan();
            Assert.Equal(GuardActionKind.SpawnSensor, p[0].Kind);
            Assert.Equal(GuardActionKind.SpawnSensor, p[1].Kind);
            Assert.Equal(1, p[1].Slot);
            Assert.Equal(GuardActionKind.SensorPlace, p[2].Kind);
            Assert.Equal(3, p.Count);
            GuestSensors(SensorWhere.Home, SensorWhere.Placed);
            view.SensorPos[1] = new Vec3(1f, 41f, 1f);
            Assert.Empty(Plan());
            target.Sensors[0] = new GuardSensor { Slot = 0, Where = SensorWhere.Hacker };
            Assert.Equal(GuardActionKind.SensorHide, Only(Plan()).Kind);
            GuestSensors(SensorWhere.Hacker, SensorWhere.Placed);
            view.SensorPos[1] = new Vec3(1f, 41f, 1f);
            target.Sensors[0] = new GuardSensor { Slot = 0, Where = SensorWhere.Home };
            Assert.Equal(GuardActionKind.SensorHome, Only(Plan()).Kind);
        }

        [Fact]
        public void The_guards_take_ends_locally_only_when_a_host_state_shows_it()
        {
            target.Sensors.Add(new GuardSensor { Slot = 0, Where = SensorWhere.Home });
            GuestSensors(SensorWhere.Home);
            view.PendingTake = 0; // the host accepted, but this state was sent before
            Assert.Empty(Plan());
            target.Sensors[0] = new GuardSensor { Slot = 0, Where = SensorWhere.Guard };
            Assert.Equal(GuardActionKind.SensorTakeLocal, Only(Plan()).Kind);
            view.PendingTake = -1; // no take of the guard's own: the host says the guard has it, so it is hidden here
            Assert.Equal(GuardActionKind.SensorHide, Only(Plan()).Kind);
            GuestSensors(SensorWhere.Guard);
            view.GuestCarries = 0;
            Assert.Empty(Plan());
        }

        [Fact]
        public void A_sensor_carried_into_a_death_is_back_after_the_respawn_once_the_host_sent_it_home()
        {
            // the respawned world: the sensor spawned on its shelf spot, nothing in hand, no take pending (review m6 M1)
            GuestSensors(SensorWhere.Home);
            target.Sensors.Add(new GuardSensor { Slot = 0, Where = SensorWhere.Guard }); // still "in the guard's hand" on the host
            Assert.Equal(GuardActionKind.SensorHide, Only(Plan()).Kind); // lost for the guard and the hacker
            target.Sensors[0] = new GuardSensor { Slot = 0, Where = SensorWhere.Home }; // the host put it back when the guard went down
            Assert.Empty(Plan());
            // still on the console: the dead world's carried sensor goes home the guard's way
            GuestSensors(SensorWhere.Guard);
            view.GuestCarries = 0;
            GuardAction a = Only(Plan());
            Assert.Equal(GuardActionKind.SensorHome, a.Kind);
            Assert.True(a.ByGuest);
        }

        [Fact]
        public void A_carried_sensor_is_placed_or_returned_the_guards_way()
        {
            GuestSensors(SensorWhere.Guard);
            view.GuestCarries = 0;
            target.Sensors.Add(new GuardSensor { Slot = 0, Where = SensorWhere.Placed, Pos = new Vec3(2f, 41f, 0f), Rot = new Vec3(0f, 90f, 0f), Location = 2 });
            GuardAction a = Only(Plan());
            Assert.Equal(GuardActionKind.SensorPlace, a.Kind);
            Assert.True(a.ByGuest);
            Assert.Equal(90f, a.Rot.Y);
            target.Sensors[0] = new GuardSensor { Slot = 0, Where = SensorWhere.Home };
            a = Only(Plan());
            Assert.Equal(GuardActionKind.SensorHome, a.Kind);
            Assert.True(a.ByGuest);
            target.Sensors[0] = new GuardSensor { Slot = 0, Where = SensorWhere.Hacker };
            a = Only(Plan());
            Assert.Equal(GuardActionKind.SensorHide, a.Kind);
            Assert.True(a.Drop);
        }

        [Fact]
        public void The_marker_follows_the_host_and_the_guards_own_steps()
        {
            target.Marker = MarkerWhere.Placed;
            target.MarkerPos = new Vec3(-2.5f, 40.6f, -5f);
            Assert.Equal(GuardActionKind.MarkerShow, Only(Plan()).Kind);
            view.MarkerShown = true;
            view.MarkerPos = target.MarkerPos;
            Assert.Empty(Plan());
            target.Marker = MarkerWhere.Guard;
            Assert.Equal(GuardActionKind.MarkerHide, Only(Plan()).Kind); // not the guard's own take
            view.PendingMarkerTake = true;
            Assert.Equal(GuardActionKind.MarkerTakeLocal, Only(Plan()).Kind);
            view.PendingMarkerTake = false;
            view.MarkerShown = false;
            view.GuestHasMarker = true;
            Assert.Empty(Plan());
            target.Marker = MarkerWhere.Placed;
            target.MarkerUnit = 305;
            target.MarkerPos = new Vec3(10f, 50f, 3f);
            view.PendingMarkerUnit = 305;
            GuardAction a = Only(Plan());
            Assert.Equal(GuardActionKind.MarkerPlaceLocal, a.Kind);
            Assert.Equal(305, a.Unit);
            view.PendingMarkerUnit = 0; // the hacker placed it while the guard carried it
            a = Only(Plan());
            Assert.Equal(GuardActionKind.MarkerShow, a.Kind);
            Assert.True(a.Drop);
            target.Marker = MarkerWhere.None;
            Assert.True(Only(Plan()).Drop);
        }

        [Fact]
        public void No_state_no_steps()
        {
            GuardWorldPlanner.Plan(null, view, true, plan);
            Assert.Empty(plan);
        }
    }

    public class HackerFeedTests
    {
        static PcState Pc(float coins = 100f)
        {
            var p = new PcState { PcOn = true, Coins = coins, Hour = 1, Minute = 5, Online = true, Network = "Neighbour" };
            return p;
        }

        [Fact]
        public void The_first_states_set_the_baseline()
        {
            var f = new HackerFeed();
            f.OnPc(Pc());
            f.OnOperator(new OperatorState());
            f.OnWorld(new GuardWorldState());
            Assert.Empty(f.Lines);
            Assert.NotNull(f.Pc);
        }

        [Fact]
        public void Visits_coins_keys_and_wifi_become_lines_with_the_game_clock()
        {
            var f = new HackerFeed();
            f.OnPc(Pc());
            PcState n = Pc(125f);
            n.Minute = 6;
            n.AddVisit(new SiteVisit { Seq = 1, Url = "wiki.ann", Title = "The Wiki", Found = true });
            n.AddVisit(new SiteVisit { Seq = 2, Url = "nowhere.ann", Found = false });
            n.KeysFound = 1;
            f.OnPc(n);
            var texts = new List<string>();
            foreach (FeedLine l in f.Lines) texts.Add(l.Text);
            Assert.Contains("Visited The Wiki (wiki.ann)", texts);
            Assert.Contains("Tried nowhere.ann (not found)", texts);
            Assert.Contains("+25 DOS coins (now 125)", texts);
            Assert.Contains("Found a key (1 of 8)", texts);
            Assert.Equal("01:06", f.Lines[0].Clock);
            PcState m = n.Clone();
            m.Coins = 75f;
            m.Online = false;
            f.OnPc(m);
            Assert.Equal("Went offline", f.Lines[f.Lines.Count - 1].Text);
            Assert.Equal("Spent 50 DOS coins (now 75)", f.Lines[f.Lines.Count - 2].Text);
            f.OnPc(m); // the same state again: nothing new
            Assert.Equal(6, f.Lines.Count);
        }

        [Fact]
        public void A_hack_and_the_scanners_warning_are_alerts()
        {
            var f = new HackerFeed();
            f.OnOperator(new OperatorState());
            f.OnOperator(new OperatorState { BeingHacked = true, PoliceWarning = true }); // no scanner: the warning stays unknown
            Assert.Single(f.Lines);
            Assert.True(f.Lines[0].Alert);
            f.OnOperator(new OperatorState { OwnsPoliceScanner = true });
            f.OnOperator(new OperatorState { OwnsPoliceScanner = true, PoliceWarning = true });
            Assert.Equal("Police scanner: a trace is closing in", f.Lines[f.Lines.Count - 1].Text);
            Assert.True(f.Lines[f.Lines.Count - 1].Alert);
        }

        [Fact]
        public void Deliveries_are_followed_from_the_drone_to_the_pick_up()
        {
            var f = new HackerFeed();
            var w = new GuardWorldState();
            f.OnWorld(w);
            w.Packages.Add(new PackageInfo { Id = 1, Product = 2 });
            f.OnWorld(w);
            w.Packages[0] = new PackageInfo { Id = 1, Product = 2, Landed = true };
            f.OnWorld(w);
            w.Packages.Clear();
            f.OnWorld(w);
            Assert.Equal("A drone is bringing motion sensor", f.Lines[0].Text);
            Assert.Equal("The drone dropped the box (motion sensor)", f.Lines[1].Text);
            Assert.Equal("The box was picked up (motion sensor)", f.Lines[2].Text);
            Assert.Equal("product 77", HackerFeed.Product(77));
        }

        [Fact]
        public void The_feed_keeps_the_newest_lines()
        {
            var f = new HackerFeed();
            for (int i = 0; i < HackerFeed.MaxLines + 5; i++) f.Add("line " + i, false);
            Assert.Equal(HackerFeed.MaxLines, f.Lines.Count);
            Assert.Equal("line 5", f.Lines[0].Text);
            f.Reset();
            Assert.Empty(f.Lines);
        }
    }

    /// <summary>The CCTV blur rect of a player avatar on the move (mode A and E use the same projection).</summary>
    public class FaceBlurMotionTests
    {
        static Pinhole Cam()
        {
            return new Pinhole { Position = new Vec3(0f, 2.4f, 0f), Rotation = Quat.FromYaw(0f), FovY = 60f, Aspect = 16f / 9f };
        }

        static PixelRect Rect(Pinhole cam, Vec3 head, float yaw = 0f)
        {
            var corners = new Vec3[8];
            FaceBlur.BoxCorners(head, Quat.FromYaw(yaw), new Vec3(0.11f, 0.14f, 0.125f), corners);
            var vp = new List<Vec3>();
            foreach (Vec3 c in corners) vp.Add(cam.ToViewport(c));
            PixelRect r;
            Assert.True(FaceBlur.RectFromViewport(vp, 256, 144, out r));
            return r;
        }

        [Fact]
        public void The_rect_follows_a_head_walking_across_the_picture()
        {
            Pinhole c = Cam();
            int lastCentre = -1;
            for (float x = -1.5f; x <= 1.5f; x += 0.5f)
            {
                PixelRect r = Rect(c, new Vec3(x, 1.7f, 4f));
                int centre = r.X + r.W / 2;
                Assert.True(centre > lastCentre, "x " + x + ": " + r);
                lastCentre = centre;
            }
        }

        [Fact]
        public void Ducking_moves_the_rect_down_in_the_picture()
        {
            Pinhole c = Cam();
            PixelRect stand = Rect(c, new Vec3(0f, 1.7f, 3f));
            PixelRect duck = Rect(c, new Vec3(0f, 1.1f, 3f));
            Assert.True(duck.Y < stand.Y - 5, stand + " / " + duck); // pixel rows count from the bottom (render texture)
        }

        [Fact]
        public void A_head_turned_away_or_sideways_keeps_a_rect()
        {
            Pinhole c = Cam();
            foreach (float yaw in new[] { 0f, 90f, 180f, 270f })
            {
                PixelRect r = Rect(c, new Vec3(0.3f, 1.7f, 2.5f), yaw);
                Assert.True(r.W >= FaceBlur.MinPixels && r.H >= FaceBlur.MinPixels, yaw + ": " + r);
            }
        }
    }
}
