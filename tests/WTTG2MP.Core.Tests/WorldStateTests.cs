using System;
using System.Collections.Generic;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.State;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class WorldStateTests
    {
        static T RoundTrip<T>(T msg) where T : class, IMessage
        {
            MsgType type;
            IMessage back = Codec.Decode(Codec.Encode(msg), out type);
            Assert.Equal(msg.Type, type);
            return Assert.IsType<T>(back);
        }

        internal static WorldState Sample()
        {
            var s = new WorldState
            {
                HasClock = true, Hour = 11, Minute = 42, PowerOn = false, PowerLockedOut = true, EnemyState = 5, ThreatsActivated = true,
            };
            s.Doors["MainDoor"] = new DoorState(false, true);
            s.Doors["BathroomDoor"] = new DoorState(true, false);
            s.Doors["door@24.17,0.00,-6.32"] = new DoorState(false, false);
            s.Lights[-1234567] = true;
            s.Lights[42] = false;
            s.Lights[int.MaxValue] = true;
            return s;
        }

        [Fact]
        public void Snapshot_encodes_and_decodes_the_whole_world_and_the_avatar()
        {
            WorldState w = Sample();
            var m = RoundTrip(new FullSnapshotMsg
            {
                World = w,
                HasAvatar = true,
                Avatar = new AvatarStateMsg { Seq = 9, Time = 12.5, Body = new Vec3(1, 2, 3), Head = new Vec3(1, 3.7f, 3), Yaw = 90, Pitch = -10, PlayerState = 2, Location = 1, FlashlightOn = true },
            });
            Assert.True(w.SameAs(m.World));
            Assert.Equal(w.Fingerprint(true), m.World.Fingerprint(true));
            Assert.Equal(3, m.World.Doors.Count);
            Assert.Equal(new DoorState(false, true), m.World.Doors["MainDoor"]);
            Assert.True(m.World.Lights[int.MaxValue]);
            Assert.True(m.HasAvatar);
            Assert.Equal(9u, m.Avatar.Seq);
            Assert.Equal(3.7f, m.Avatar.Head.Y);
            Assert.True(m.Avatar.FlashlightOn);
        }

        [Fact]
        public void Snapshot_without_avatar_and_empty_world_round_trips()
        {
            var m = RoundTrip(new FullSnapshotMsg());
            Assert.False(m.HasAvatar);
            Assert.Null(m.Avatar);
            Assert.True(new WorldState().SameAs(m.World));
            Assert.True(m.World.PowerOn); // default of a world: power on
        }

        [Fact]
        public void Truncated_snapshot_is_a_protocol_error()
        {
            byte[] full = Codec.Encode(new FullSnapshotMsg { World = Sample() });
            var cut = new byte[full.Length - 4];
            Array.Copy(full, cut, cut.Length);
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(cut, out t));
        }

        [Fact]
        public void Snapshot_with_a_bad_format_byte_is_a_protocol_error()
        {
            byte[] full = Codec.Encode(new FullSnapshotMsg { World = Sample() });
            full[1] = 0; // the format byte right after the type
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(full, out t));
        }

        [Theory]
        [InlineData(24, 0, 0)]
        [InlineData(255, 0, 0)]
        [InlineData(10, 60, 0)]
        [InlineData(10, 0, 7)]
        [InlineData(10, 0, 255)]
        public void Snapshot_with_an_out_of_range_clock_or_enemy_state_is_a_protocol_error(byte hour, byte minute, byte enemy)
        {
            WorldState w = Sample();
            w.Hour = hour;
            w.Minute = minute;
            w.EnemyState = enemy;
            byte[] bytes = Codec.Encode(new FullSnapshotMsg { World = w });
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(bytes, out t));
        }

        [Fact]
        public void Clock_and_enemy_messages_out_of_range_are_protocol_errors()
        {
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(Codec.Encode(new ClockMsg { Hour = 24, Minute = 0 }), out t));
            Assert.Throws<ProtocolException>(() => Codec.Decode(Codec.Encode(new ClockMsg { Hour = 10, Minute = 60 }), out t));
            Assert.Throws<ProtocolException>(() => Codec.Decode(Codec.Encode(new EnemyMutexMsg { State = 7 }), out t));
            Assert.Equal(23, RoundTrip(new ClockMsg { Hour = 23, Minute = 59 }).Hour);
            Assert.Equal(WorldState.MaxEnemyState, RoundTrip(new EnemyMutexMsg { State = WorldState.MaxEnemyState }).State);
        }

        [Fact]
        public void World_delta_messages_round_trip()
        {
            var d = RoundTrip(new DoorChangedMsg { Id = "Door8", Open = true, Locked = false });
            Assert.Equal("Door8", d.Id);
            Assert.True(d.Open);
            Assert.False(d.Locked);
            var l = RoundTrip(new LightChangedMsg { Id = -99, On = true });
            Assert.Equal(-99, l.Id);
            Assert.True(l.On);
            var p = RoundTrip(new PowerChangedMsg { On = true, LockedOut = true, ByBreaker = true });
            Assert.True(p.On && p.LockedOut && p.ByBreaker);
            var c = RoundTrip(new ClockMsg { Hour = 15, Minute = 59 });
            Assert.Equal(15, c.Hour);
            Assert.Equal(59, c.Minute);
            Assert.Equal(6, RoundTrip(new EnemyMutexMsg { State = 6 }).State);
            Assert.False(RoundTrip(new ThreatsActivatedMsg { Activated = false }).Activated);
        }

        [Fact]
        public void Reset_gives_a_fresh_world()
        {
            WorldState w = Sample();
            w.Reset();
            Assert.Equal(new WorldState().Fingerprint(true), w.Fingerprint(true));
            Assert.True(w.PowerOn);
        }

        [Fact]
        public void Clock_text_matches_the_game_clock()
        {
            Assert.Equal("10:00 PM", WorldState.ClockText(10, 0));
            Assert.Equal("11:05 PM", WorldState.ClockText(11, 5));
            Assert.Equal("12:00 AM", WorldState.ClockText(12, 0));
            Assert.Equal("1:30 AM", WorldState.ClockText(13, 30));
            Assert.Equal("4:00 AM", WorldState.ClockText(16, 0));
        }

        [Fact]
        public void Diff_reports_only_changed_entries()
        {
            WorldState a = Sample();
            WorldState b = a.Clone();
            var msgs = new List<IMessage>();
            WorldDiff.Diff(a, b, false, msgs);
            Assert.Empty(msgs);

            b.Doors["BathroomDoor"] = new DoorState(false, false);
            b.Lights[42] = true;
            WorldDiff.Diff(a, b, false, msgs);
            Assert.Equal(2, msgs.Count);
            var light = Assert.IsType<LightChangedMsg>(msgs[0]);
            Assert.Equal(42, light.Id);
            Assert.True(light.On);
            var door = Assert.IsType<DoorChangedMsg>(msgs[1]);
            Assert.Equal("BathroomDoor", door.Id);
            Assert.False(door.Open);

            msgs.Clear();
            b = a.Clone();
            b.Minute = 43;
            b.EnemyState = 0;
            b.PowerLockedOut = false;
            b.ThreatsActivated = false;
            WorldDiff.Diff(a, b, false, msgs);
            Assert.Equal(4, msgs.Count);
            Assert.IsType<PowerChangedMsg>(msgs[0]);
            Assert.IsType<ClockMsg>(msgs[1]);
            Assert.IsType<EnemyMutexMsg>(msgs[2]);
            Assert.IsType<ThreatsActivatedMsg>(msgs[3]);
        }

        [Fact]
        public void Diff_marks_the_breaker_only_for_a_power_on()
        {
            var off = new WorldState { PowerOn = false };
            var on = new WorldState { PowerOn = true };
            var msgs = new List<IMessage>();
            WorldDiff.Diff(off, on, true, msgs);
            Assert.True(((PowerChangedMsg)msgs[0]).ByBreaker);
            msgs.Clear();
            WorldDiff.Diff(on, off, true, msgs);
            Assert.False(((PowerChangedMsg)msgs[0]).ByBreaker);
            msgs.Clear();
            WorldDiff.Diff(off, on, false, msgs);
            Assert.False(((PowerChangedMsg)msgs[0]).ByBreaker);
        }

        [Fact]
        public void New_objects_are_reported_and_vanished_ones_are_not()
        {
            var a = new WorldState();
            a.Doors["Gone"] = new DoorState(true, false);
            var b = new WorldState();
            b.Lights[7] = true;
            var msgs = new List<IMessage>();
            WorldDiff.Diff(a, b, false, msgs);
            Assert.Single(msgs);
            Assert.Equal(7, Assert.IsType<LightChangedMsg>(msgs[0]).Id);
        }

        [Fact]
        public void Applying_the_diff_reproduces_the_new_state()
        {
            var rnd = new Random(1234);
            WorldState prev = Sample();
            for (int round = 0; round < 200; round++)
            {
                WorldState cur = prev.Clone();
                Mutate(cur, rnd);
                var msgs = new List<IMessage>();
                WorldDiff.Diff(prev, cur, rnd.Next(2) == 0, msgs);
                WorldState target = prev.Clone();
                var pending = new HashSet<string>();
                foreach (IMessage m in msgs)
                {
                    MsgType t;
                    Assert.True(WorldDiff.Apply(target, Codec.Decode(Codec.Encode(m), out t), pending)); // over the wire
                }
                Assert.Equal(cur.Fingerprint(true), target.Fingerprint(true));
                prev = cur;
            }
        }

        internal static void Mutate(WorldState w, Random rnd)
        {
            switch (rnd.Next(7))
            {
                case 0: w.PowerOn = !w.PowerOn; break;
                case 1: w.PowerLockedOut = !w.PowerLockedOut; break;
                case 2: w.HasClock = true; w.Minute = (byte)((w.Minute + 1) % 60); break;
                case 3: w.EnemyState = (byte)rnd.Next(7); break;
                case 4: w.ThreatsActivated = !w.ThreatsActivated; break;
                case 5:
                    var ids = new List<string>(w.Doors.Keys);
                    string id = ids[rnd.Next(ids.Count)];
                    w.Doors[id] = new DoorState(rnd.Next(2) == 0, rnd.Next(2) == 0);
                    break;
                default:
                    var lids = new List<int>(w.Lights.Keys);
                    int lid = lids[rnd.Next(lids.Count)];
                    w.Lights[lid] = !w.Lights[lid];
                    break;
            }
        }

        [Fact]
        public void Non_world_messages_are_not_applied()
        {
            var t = new WorldState();
            var pending = new HashSet<string>();
            Assert.False(WorldDiff.Apply(t, new ChatMsg { Text = "x" }, pending));
            Assert.False(WorldDiff.Apply(t, new AvatarStateMsg(), pending));
            Assert.Empty(pending);
        }

        [Fact]
        public void Mirror_keys_parse()
        {
            string id;
            int lid;
            Assert.True(MirrorKeys.TryDoor(MirrorKeys.Door("door@1,2,3"), out id));
            Assert.Equal("door@1,2,3", id);
            Assert.True(MirrorKeys.TryLight(MirrorKeys.Light(-2147483648), out lid));
            Assert.Equal(int.MinValue, lid);
            Assert.False(MirrorKeys.TryLight(MirrorKeys.Power, out lid));
            Assert.False(MirrorKeys.TryDoor(MirrorKeys.Light(3), out id));
        }
    }

    public class WorldSyncTests
    {
        [Fact]
        public void First_update_is_a_snapshot_then_only_deltas()
        {
            var sender = new WorldSyncSender();
            var sent = new List<IMessage>();
            WorldState w = WorldStateTests.Sample();
            Assert.Equal(1, sender.Update(w, false, m => { sent.Add(m); return true; }, null));
            Assert.IsType<FullSnapshotMsg>(sent[0]);
            Assert.Equal(0, sender.Update(w, false, m => { sent.Add(m); return true; }, null));
            w.Lights[42] = true;
            Assert.Equal(1, sender.Update(w, false, m => { sent.Add(m); return true; }, null));
            Assert.IsType<LightChangedMsg>(sent[1]);
            Assert.Equal(1, sender.SnapshotsSent);
            Assert.Equal(1, sender.DeltasSent);
        }

        [Fact]
        public void Snapshot_is_a_copy_and_can_be_decorated()
        {
            var sender = new WorldSyncSender();
            FullSnapshotMsg snap = null;
            WorldState w = WorldStateTests.Sample();
            sender.Update(w, false, m => { snap = (FullSnapshotMsg)m; return true; }, s => { s.HasAvatar = true; s.Avatar = new AvatarStateMsg { Seq = 3 }; });
            w.Lights[42] = true; // later changes must not leak into the message already queued
            Assert.False(snap.World.Lights[42]);
            Assert.True(snap.HasAvatar);
            Assert.Equal(3u, snap.Avatar.Seq);
        }

        [Fact]
        public void A_failed_send_falls_back_to_a_snapshot()
        {
            var sender = new WorldSyncSender();
            var sent = new List<IMessage>();
            WorldState w = WorldStateTests.Sample();
            sender.Update(w, false, m => true, null);
            w.Doors["MainDoor"] = new DoorState(true, false);
            Assert.Equal(0, sender.Update(w, false, m => false, null)); // guest lost
            Assert.True(sender.NeedsSnapshot);
            sender.Update(w, false, m => { sent.Add(m); return true; }, null);
            var snap = Assert.IsType<FullSnapshotMsg>(Assert.Single(sent));
            Assert.True(snap.World.Doors["MainDoor"].Open);
        }

        [Fact]
        public void Ready_requests_a_new_snapshot()
        {
            var sender = new WorldSyncSender();
            var sent = new List<IMessage>();
            WorldState w = WorldStateTests.Sample();
            sender.Update(w, false, m => true, null);
            sender.RequestSnapshot();
            sender.Update(w, false, m => { sent.Add(m); return true; }, null);
            Assert.IsType<FullSnapshotMsg>(Assert.Single(sent));
            Assert.Equal(2, sender.SnapshotsSent);
        }

        [Fact]
        public void Mirror_makes_every_key_pending_on_a_snapshot()
        {
            var mirror = new WorldMirror();
            Assert.False(mirror.HasSnapshot);
            mirror.Handle(new FullSnapshotMsg { World = WorldStateTests.Sample() });
            Assert.True(mirror.HasSnapshot);
            Assert.Equal(4 + 3 + 3, mirror.Pending.Count);
            Assert.Contains(MirrorKeys.Door("MainDoor"), mirror.Pending);
            Assert.Contains(MirrorKeys.Light(42), mirror.Pending);

            mirror.Pending.Clear();
            Assert.True(mirror.Handle(new PowerChangedMsg { On = true, ByBreaker = true }));
            Assert.True(mirror.LastPowerOnByBreaker);
            Assert.True(mirror.Target.PowerOn);
            Assert.Contains(MirrorKeys.Power, mirror.Pending);
            Assert.True(mirror.Handle(new ThreatsActivatedMsg { Activated = true }));
            Assert.False(mirror.Handle(new ChatMsg()));
            Assert.Equal(1, mirror.SnapshotsReceived);
            Assert.Equal(2, mirror.DeltasReceived);

            mirror.Reset();
            Assert.False(mirror.HasSnapshot);
            Assert.Empty(mirror.Pending);
            Assert.Empty(mirror.Target.Doors);
        }
    }

    public class MirrorPlannerTests
    {
        static MirrorObservation Obs(WorldState actual)
        {
            var o = new MirrorObservation();
            o.Actual.CopyFrom(actual);
            foreach (string id in actual.Doors.Keys) o.LockableDoors.Add(id);
            return o;
        }

        static List<MirrorAction> Plan(WorldState target, MirrorObservation obs, HashSet<string> pending, bool breaker = false)
        {
            var actions = new List<MirrorAction>();
            MirrorPlanner.Plan(target, obs, pending, breaker, actions, new List<string>());
            return actions;
        }

        static string Kinds(List<MirrorAction> actions)
        {
            var parts = new List<string>();
            foreach (MirrorAction a in actions) parts.Add(a.ToString());
            return string.Join(" | ", parts.ToArray());
        }

        static WorldState Base()
        {
            var w = new WorldState { HasClock = true, Hour = 10, Minute = 0 };
            w.Doors["MainDoor"] = new DoorState(false, false);
            w.Lights[1] = true;
            w.Lights[2] = true;
            return w;
        }

        [Fact]
        public void Nothing_to_do_when_everything_matches()
        {
            WorldState w = Base();
            var pending = new HashSet<string>();
            MirrorKeys.AddAll(w, pending);
            Assert.Empty(Plan(w, Obs(w), pending));
            Assert.Empty(pending);
        }

        [Fact]
        public void Lights_are_switched_before_a_blackout()
        {
            WorldState actual = Base();
            WorldState target = Base();
            target.Lights[1] = false;
            target.PowerOn = false;
            var pending = new HashSet<string> { MirrorKeys.Light(1), MirrorKeys.Power };
            Assert.Equal("ToggleLight 1 | PowerOff", Kinds(Plan(target, Obs(actual), pending)));
        }

        [Fact]
        public void Power_comes_back_before_lights_are_switched()
        {
            WorldState actual = Base();
            actual.PowerOn = false;
            WorldState target = Base();
            target.Lights[2] = false;
            var pending = new HashSet<string> { MirrorKeys.Light(2), MirrorKeys.Power };
            Assert.Equal("PowerOn (breaker) | ToggleLight 2", Kinds(Plan(target, Obs(actual), pending, breaker: true)));
        }

        [Fact]
        public void A_light_change_during_a_blackout_uses_a_quiet_power_cycle()
        {
            WorldState actual = Base();
            actual.PowerOn = false;
            WorldState target = Base();
            target.PowerOn = false;
            target.Lights[1] = false;
            var pending = new HashSet<string> { MirrorKeys.Light(1) };
            Assert.Equal("PowerOn (quiet) | ToggleLight 1 | PowerOff (quiet)", Kinds(Plan(target, Obs(actual), pending)));
        }

        [Fact]
        public void A_busy_light_waits_and_stays_pending()
        {
            WorldState actual = Base();
            WorldState target = Base();
            target.Lights[1] = false;
            MirrorObservation obs = Obs(actual);
            obs.BusyLights.Add(1);
            var pending = new HashSet<string> { MirrorKeys.Light(1) };
            Assert.Empty(Plan(target, obs, pending));
            Assert.Contains(MirrorKeys.Light(1), pending);
        }

        [Fact]
        public void A_locked_door_the_host_opened_is_unlocked_first()
        {
            WorldState actual = Base();
            actual.Doors["MainDoor"] = new DoorState(false, true);
            WorldState target = Base();
            target.Doors["MainDoor"] = new DoorState(true, false);
            var pending = new HashSet<string> { MirrorKeys.Door("MainDoor") };
            MirrorObservation obs = Obs(actual);
            Assert.Equal("ToggleLock MainDoor", Kinds(Plan(target, obs, pending)));

            obs.Actual.Doors["MainDoor"] = new DoorState(false, true);
            obs.BusyDoors.Add("MainDoor"); // the unlock animation runs
            Assert.Empty(Plan(target, obs, pending));

            obs.BusyDoors.Clear();
            obs.Actual.Doors["MainDoor"] = new DoorState(false, false);
            Assert.Equal("OpenDoor MainDoor", Kinds(Plan(target, obs, pending)));
            obs.Actual.Doors["MainDoor"] = new DoorState(true, false);
            Assert.Empty(Plan(target, obs, pending));
            Assert.Empty(pending);
        }

        [Fact]
        public void An_open_door_is_closed_before_it_is_locked()
        {
            WorldState actual = Base();
            actual.Doors["MainDoor"] = new DoorState(true, false);
            WorldState target = Base();
            target.Doors["MainDoor"] = new DoorState(false, true);
            var pending = new HashSet<string> { MirrorKeys.Door("MainDoor") };
            MirrorObservation obs = Obs(actual);
            Assert.Equal("CloseDoor MainDoor", Kinds(Plan(target, obs, pending)));
            obs.Actual.Doors["MainDoor"] = new DoorState(false, false);
            obs.BusyDoors.Add("MainDoor"); // closing animation
            Assert.Empty(Plan(target, obs, pending));
            obs.BusyDoors.Clear();
            Assert.Equal("ToggleLock MainDoor", Kinds(Plan(target, obs, pending)));
        }

        [Fact]
        public void A_door_without_a_lock_ignores_the_lock_flag()
        {
            WorldState actual = Base();
            WorldState target = Base();
            target.Doors["MainDoor"] = new DoorState(false, true);
            MirrorObservation obs = Obs(actual);
            obs.LockableDoors.Clear();
            var pending = new HashSet<string> { MirrorKeys.Door("MainDoor") };
            Assert.Empty(Plan(target, obs, pending));
            Assert.Empty(pending);
        }

        [Fact]
        public void Unknown_objects_are_reported_missing_and_stay_pending()
        {
            WorldState actual = Base();
            WorldState target = Base();
            target.Lights[99] = true;
            target.Doors["Door1"] = new DoorState(true, false);
            var pending = new HashSet<string> { MirrorKeys.Light(99), MirrorKeys.Door("Door1") };
            var missing = new List<string>();
            var actions = new List<MirrorAction>();
            MirrorPlanner.Plan(target, Obs(actual), pending, false, actions, missing);
            Assert.Empty(actions);
            Assert.Equal(2, missing.Count);
            Assert.Equal(2, pending.Count);
        }

        [Fact]
        public void Clock_lockout_and_enemy_are_always_enforced()
        {
            WorldState actual = Base();
            WorldState target = Base();
            target.Minute = 7;
            target.PowerLockedOut = true;
            target.EnemyState = 2;
            Assert.Equal("SetClock | SetLockedOut | SetEnemyState", Kinds(Plan(target, Obs(actual), new HashSet<string>())));
        }

        [Fact]
        public void A_local_guest_change_without_a_host_change_is_left_alone()
        {
            WorldState actual = Base();
            actual.Lights[1] = false; // the guest flipped it itself
            actual.Doors["MainDoor"] = new DoorState(true, false);
            Assert.Empty(Plan(Base(), Obs(actual), new HashSet<string>()));
        }

        [Fact]
        public void Simulated_guest_world_converges_to_random_host_changes()
        {
            var rnd = new Random(77);
            for (int run = 0; run < 30; run++)
            {
                WorldState host = Base();
                host.Doors["BathroomDoor"] = new DoorState(false, false);
                host.Lights[3] = false;
                var guest = new FakeGuestWorld(host);
                var sender = new WorldSyncSender();
                var mirror = new WorldMirror();
                var wire = new Queue<byte[]>();
                for (int frame = 0; frame < 400; frame++)
                {
                    if (frame % 5 == 0 && frame < 300) HostChange(host, rnd);
                    sender.Update(host, rnd.Next(2) == 0, m => { wire.Enqueue(Codec.Encode(m)); return true; }, null);
                    while (wire.Count > 0)
                    {
                        MsgType t;
                        mirror.Handle(Codec.Decode(wire.Dequeue(), out t));
                    }
                    guest.Step(mirror);
                }
                Assert.Equal(host.Fingerprint(false), guest.Observe().Actual.Fingerprint(false));
                Assert.Equal(0, guest.LightsOnInBlackout);
            }
        }

        /// <summary>Host-side changes that respect the game's rules (a door is locked only while closed).</summary>
        static void HostChange(WorldState w, Random rnd)
        {
            switch (rnd.Next(5))
            {
                case 0: w.PowerOn = !w.PowerOn; break;
                case 1: w.Minute = (byte)((w.Minute + 1) % 60); break;
                case 2:
                    var ids = new List<int>(w.Lights.Keys);
                    int lid = ids[rnd.Next(ids.Count)];
                    w.Lights[lid] = !w.Lights[lid];
                    break;
                default:
                    var doors = new List<string>(w.Doors.Keys);
                    string id = doors[rnd.Next(doors.Count)];
                    DoorState d = w.Doors[id];
                    if (d.Open) d = new DoorState(false, d.Locked);
                    else if (rnd.Next(2) == 0) d = new DoorState(false, !d.Locked);
                    else if (!d.Locked) d = new DoorState(true, false);
                    w.Doors[id] = d;
                    break;
            }
        }

        /// <summary>
        /// A stand-in for the guest's game world with the behaviour the planner has to respect: light switches have a
        /// cooldown and switch the lamp even during a blackout (which the blackout then restores wrongly), doors take
        /// frames to animate, can only be (un)locked while closed and idle, and opening ignores the lock.
        /// </summary>
        sealed class FakeGuestWorld
        {
            sealed class Lamp
            {
                public bool SwitchOn;
                public bool LampOn;
                public bool SavedBeforeBlackout;
                public int Cooldown;
            }

            sealed class Door
            {
                public bool Open;
                public bool Locked;
                public int Busy;
            }

            readonly Dictionary<int, Lamp> lamps = new Dictionary<int, Lamp>();
            readonly Dictionary<string, Door> doors = new Dictionary<string, Door>();
            readonly List<MirrorAction> actions = new List<MirrorAction>();
            bool power = true;
            byte hour, minute;
            bool lockedOut;
            byte enemy;

            public int LightsOnInBlackout;

            public FakeGuestWorld(WorldState start)
            {
                foreach (KeyValuePair<int, bool> kv in start.Lights) lamps[kv.Key] = new Lamp { SwitchOn = kv.Value, LampOn = kv.Value };
                foreach (KeyValuePair<string, DoorState> kv in start.Doors) doors[kv.Key] = new Door { Open = kv.Value.Open, Locked = kv.Value.Locked };
                hour = start.Hour;
                minute = start.Minute;
            }

            public MirrorObservation Observe()
            {
                var o = new MirrorObservation();
                o.Actual.HasClock = true;
                o.Actual.Hour = hour;
                o.Actual.Minute = minute;
                o.Actual.PowerOn = power;
                o.Actual.PowerLockedOut = lockedOut;
                o.Actual.EnemyState = enemy;
                foreach (KeyValuePair<int, Lamp> kv in lamps)
                {
                    o.Actual.Lights[kv.Key] = kv.Value.SwitchOn;
                    if (kv.Value.Cooldown > 0) o.BusyLights.Add(kv.Key);
                }
                foreach (KeyValuePair<string, Door> kv in doors)
                {
                    o.Actual.Doors[kv.Key] = new DoorState(kv.Value.Open, kv.Value.Locked);
                    o.LockableDoors.Add(kv.Key);
                    if (kv.Value.Busy > 0 && !kv.Value.Open) o.BusyDoors.Add(kv.Key);
                }
                return o;
            }

            public void Step(WorldMirror mirror)
            {
                foreach (Lamp l in lamps.Values) if (l.Cooldown > 0) l.Cooldown--;
                foreach (Door d in doors.Values) if (d.Busy > 0) d.Busy--;
                if (!mirror.HasSnapshot) return;
                MirrorPlanner.Plan(mirror.Target, Observe(), mirror.Pending, mirror.LastPowerOnByBreaker, actions, null);
                foreach (MirrorAction a in actions) Do(a, mirror.Target);
                if (!power)
                    foreach (Lamp l in lamps.Values) if (l.LampOn) LightsOnInBlackout++;
            }

            void Do(MirrorAction a, WorldState target)
            {
                switch (a.Kind)
                {
                    case MirrorActionKind.PowerOff:
                        Assert.True(power, "power off while off");
                        power = false;
                        foreach (Lamp l in lamps.Values)
                        {
                            l.SavedBeforeBlackout = l.LampOn;
                            l.LampOn = false;
                        }
                        break;
                    case MirrorActionKind.PowerOn:
                        Assert.False(power, "power on while on");
                        power = true;
                        foreach (Lamp l in lamps.Values) l.LampOn = l.SavedBeforeBlackout;
                        break;
                    case MirrorActionKind.ToggleLight:
                        Lamp lamp = lamps[a.LightId];
                        Assert.Equal(0, lamp.Cooldown);
                        lamp.SwitchOn = !lamp.SwitchOn;
                        lamp.LampOn = !lamp.LampOn; // also during a blackout, like the game
                        lamp.Cooldown = 3;
                        break;
                    case MirrorActionKind.OpenDoor:
                        Door o = doors[a.DoorId];
                        o.Open = true;
                        o.Busy = 4;
                        break;
                    case MirrorActionKind.CloseDoor:
                        Door c = doors[a.DoorId];
                        c.Open = false;
                        c.Busy = 4;
                        break;
                    case MirrorActionKind.ToggleLock:
                        Door k = doors[a.DoorId];
                        Assert.False(k.Open, "locking an open door");
                        Assert.Equal(0, k.Busy);
                        k.Locked = !k.Locked;
                        k.Busy = 2;
                        break;
                    case MirrorActionKind.SetClock:
                        hour = target.Hour;
                        minute = target.Minute;
                        break;
                    case MirrorActionKind.SetLockedOut: lockedOut = target.PowerLockedOut; break;
                    case MirrorActionKind.SetEnemyState: enemy = target.EnemyState; break;
                }
            }
        }
    }
}
