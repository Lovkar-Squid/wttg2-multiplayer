using System;
using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Transport;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class QuatTests
    {
        [Fact]
        public void Nlerp_halfway_between_two_yaws()
        {
            Quat mid = Quat.Nlerp(Quat.FromYaw(0f), Quat.FromYaw(90f), 0.5f);
            Assert.InRange(Quat.Angle(mid, Quat.FromYaw(45f)), 0f, 0.5f);
        }

        [Fact]
        public void Nlerp_takes_the_short_way_and_angle_ignores_the_sign()
        {
            Quat a = Quat.FromYaw(170f);
            Quat b = Quat.FromYaw(-170f);
            Assert.InRange(Quat.Angle(a, b), 19.5f, 20.5f);
            Quat mid = Quat.Nlerp(a, b, 0.5f);
            Assert.InRange(Quat.Angle(mid, Quat.FromYaw(180f)), 0f, 0.5f);
            Quat neg = new Quat(-a.X, -a.Y, -a.Z, -a.W);
            Assert.InRange(Quat.Angle(a, neg), 0f, 0.01f);
        }
    }

    public class ActorStateTests
    {
        internal static ActorState Sample(string id = "HitmanBehaviour:Hitman")
        {
            var a = new ActorState
            {
                Id = id,
                Parts = 0x5,
                PartCount = 3,
                Flags = 1,
                Pos = new Vec3(-2.3f, 39.6f, -5.9f),
                Rot = Quat.FromYaw(90f),
                AnimSpeed = 1.5f,
            };
            a.Layers.Add(new AnimLayer { Hash = 123456, Time = 0.25f });
            a.Params.Add(0.8f);
            a.Params.Add(1f);
            a.Subs.Add(new SubPose { Pos = new Vec3(-0.002f, 0f, 0f), Rot = Quat.FromYaw(-90f) });
            return a;
        }

        static T RoundTrip<T>(T msg) where T : class, IMessage
        {
            MsgType type;
            IMessage back = Codec.Decode(Codec.Encode(msg), out type);
            Assert.Equal(msg.Type, type);
            return Assert.IsType<T>(back);
        }

        [Fact]
        public void Actors_message_round_trips_every_field()
        {
            var m = new ActorsMsg { Full = true };
            m.Actors.Add(Sample());
            ActorState door = Sample("door");
            door.Driven = false;
            door.Local = true;
            door.Layers.Clear();
            m.Actors.Add(door);
            ActorsMsg back = RoundTrip(m);
            Assert.True(back.Full);
            Assert.Equal(2, back.Actors.Count);
            ActorState a = back.Actors[0];
            Assert.Equal("HitmanBehaviour:Hitman", a.Id);
            Assert.True(a.Driven);
            Assert.False(a.Local);
            Assert.Equal(0x5UL, a.Parts);
            Assert.Equal(3, a.PartCount);
            Assert.Equal(1, a.Flags);
            Assert.Equal(39.6f, a.Pos.Y);
            Assert.InRange(Quat.Angle(a.Rot, Quat.FromYaw(90f)), 0f, 0.01f);
            Assert.Equal(1.5f, a.AnimSpeed);
            Assert.Equal(123456, a.Layers[0].Hash);
            Assert.Equal(0.25f, a.Layers[0].Time);
            Assert.Equal(new[] { 0.8f, 1f }, a.Params.ToArray());
            Assert.Equal(-0.002f, a.Subs[0].Pos.X);
            Assert.False(back.Actors[1].Driven);
            Assert.True(back.Actors[1].Local);
            Assert.Empty(back.Actors[1].Layers);
        }

        [Fact]
        public void Oversized_or_broken_actor_states_are_protocol_errors()
        {
            ActorState a = Sample();
            for (int i = 0; i < ActorState.MaxLayers + 1; i++) a.Layers.Add(new AnimLayer());
            var m = new ActorsMsg();
            m.Actors.Add(a);
            Assert.Throws<InvalidOperationException>(() => Codec.Encode(m));

            // a NaN pose from a bad peer
            ActorState n = Sample();
            n.Pos = new Vec3(float.NaN, 0f, 0f);
            var bad = new ActorsMsg();
            bad.Actors.Add(n);
            MsgType t;
            Assert.Throws<ProtocolException>(() => Codec.Decode(Codec.Encode(bad), out t));

            // every other number must be finite, and a rotation must be one
            var broken = new List<Action<ActorState>>
            {
                s => s.Rot = new Quat(float.PositiveInfinity, 0f, 0f, 1f),
                s => s.Rot = new Quat(0f, 0f, 0f, 0f),
                s => s.AnimSpeed = float.NaN,
                s => s.Params[0] = float.PositiveInfinity,
                s => s.Layers[0] = new AnimLayer { Hash = 1, Time = float.NaN },
                s => s.Subs[0] = new SubPose { Pos = new Vec3(0f, float.NegativeInfinity, 0f), Rot = Quat.Identity },
                s => s.Subs[0] = new SubPose { Pos = new Vec3(0f, 0f, 0f), Rot = new Quat(0f, float.NaN, 0f, 1f) },
            };
            foreach (Action<ActorState> breakIt in broken)
            {
                ActorState s = Sample();
                breakIt(s);
                var m2 = new ActorsMsg();
                m2.Actors.Add(s);
                Assert.Throws<ProtocolException>(() => Codec.Decode(Codec.Encode(m2), out t));
            }

            // an absurd animator speed is clamped, not refused
            ActorState fast = Sample();
            fast.AnimSpeed = 1000f;
            var fm = new ActorsMsg();
            fm.Actors.Add(fast);
            Assert.Equal(ActorState.MaxAnimSpeed, ((ActorsMsg)Codec.Decode(Codec.Encode(fm), out t)).Actors[0].AnimSpeed);

            // a truncated message
            var ok = new ActorsMsg();
            ok.Actors.Add(Sample());
            byte[] bytes = Codec.Encode(ok);
            Array.Resize(ref bytes, bytes.Length - 3);
            Assert.Throws<ProtocolException>(() => Codec.Decode(bytes, out t));
        }

        [Fact]
        public void Event_and_motion_changes()
        {
            ActorState a = Sample(), b = Sample();
            Assert.False(ActorState.EventChange(a, b));
            Assert.False(ActorState.MotionChange(a, b));
            b.Layers[0] = new AnimLayer { Hash = 123456, Time = 0.9f };
            Assert.False(ActorState.EventChange(a, b)); // time alone is not news
            Assert.False(ActorState.MotionChange(a, b));
            b.Pos = new Vec3(-2.3f, 39.6f, -5.8f);
            Assert.True(ActorState.MotionChange(a, b));
            Assert.False(ActorState.EventChange(a, b));
            b.Parts = 0;
            Assert.True(ActorState.EventChange(a, b));
            ActorState c = Sample();
            c.Layers[0] = new AnimLayer { Hash = 99, Time = 0f };
            Assert.True(ActorState.EventChange(a, c));
            ActorState d = Sample();
            d.Params[0] = 0.5f;
            Assert.True(ActorState.MotionChange(a, d));
        }
    }

    public class ActorSyncSenderTests
    {
        static List<ActorState> World(params ActorState[] a) { return new List<ActorState>(a); }

        [Fact]
        public void First_a_full_batch_then_only_changes()
        {
            var s = new ActorSyncSender();
            var sent = new List<ActorsMsg>();
            Func<IMessage, bool> send = m => { sent.Add((ActorsMsg)m); return true; };
            ActorState h = ActorStateTests.Sample("h"), c = ActorStateTests.Sample("c");
            Assert.Equal(2, s.Update(World(h, c), 0, send));
            Assert.True(sent[0].Full);
            Assert.Equal(0, s.Update(World(h, c), 0.5, send));
            Assert.Single(sent);

            ActorState h2 = h.Clone();
            h2.Parts = 0; // he vanished
            Assert.Equal(1, s.Update(World(h2, c), 0.51, send));
            Assert.False(sent[1].Full);
            Assert.Equal("h", sent[1].Actors[0].Id);
        }

        [Fact]
        public void Movement_is_sent_at_most_ten_times_a_second_and_the_resting_pose_arrives()
        {
            var s = new ActorSyncSender();
            int sends = 0;
            Func<IMessage, bool> send = m => { sends++; return true; };
            ActorState a = ActorStateTests.Sample("a");
            s.Update(World(a), 0, send);
            sends = 0;
            double t = 0;
            for (int i = 1; i <= 60; i++)
            {
                t = i / 60.0;
                ActorState m = a.Clone();
                m.Pos = new Vec3(a.Pos.X + i * 0.02f, a.Pos.Y, a.Pos.Z);
                s.Update(World(m), t, send);
            }
            Assert.InRange(sends, 9, 11);
            // it stops: the last pose still goes out once the interval passed, then nothing
            ActorState rest = a.Clone();
            rest.Pos = new Vec3(a.Pos.X + 1.3f, a.Pos.Y, a.Pos.Z);
            int before = sends;
            s.Update(World(rest), t + 0.2, send);
            s.Update(World(rest), t + 0.4, send);
            Assert.Equal(before + 1, sends);
        }

        [Fact]
        public void A_state_change_goes_out_in_the_same_frame()
        {
            var s = new ActorSyncSender();
            var sent = new List<ActorsMsg>();
            Func<IMessage, bool> send = m => { sent.Add((ActorsMsg)m); return true; };
            ActorState a = ActorStateTests.Sample("a");
            s.Update(World(a), 0, send);
            ActorState moved = a.Clone();
            moved.Pos = new Vec3(0f, 0f, 0f);
            s.Update(World(moved), 0.01, send); // motion within the interval: held back
            Assert.Single(sent);
            ActorState anim = moved.Clone();
            anim.Layers[0] = new AnimLayer { Hash = 777, Time = 0f };
            s.Update(World(anim), 0.02, send);
            Assert.Equal(2, sent.Count);
            Assert.Equal(777, sent[1].Actors[0].Layers[0].Hash);
        }

        [Fact]
        public void A_failed_send_or_a_ready_brings_a_full_batch()
        {
            var s = new ActorSyncSender();
            bool up = false;
            var sent = new List<ActorsMsg>();
            Func<IMessage, bool> send = m => { if (!up) return false; sent.Add((ActorsMsg)m); return true; };
            ActorState a = ActorStateTests.Sample("a");
            Assert.Equal(0, s.Update(World(a), 0, send));
            Assert.True(s.NeedsFull);
            up = true;
            s.Update(World(a), 1, send);
            Assert.True(sent[0].Full);
            s.RequestFull();
            s.Update(World(a), 2, send);
            Assert.True(sent[1].Full);
            Assert.Equal(2, s.FullSent);
        }
    }

    public class ActorTrackTests
    {
        [Fact]
        public void Interpolates_between_samples_in_the_past()
        {
            var t = new ActorTrack { Delay = 0.1 };
            t.Push(1.0, new Vec3(0, 0, 0), Quat.FromYaw(0), true);
            t.Push(1.1, new Vec3(1, 0, 0), Quat.FromYaw(90), false);
            Vec3 p;
            Quat r;
            Assert.True(t.Sample(1.15, out p, out r)); // render time 1.05 = halfway
            Assert.InRange(p.X, 0.49f, 0.51f);
            Assert.InRange(Quat.Angle(r, Quat.FromYaw(45)), 0f, 0.5f);
            Assert.True(t.Sample(5.0, out p, out r)); // past the newest: hold the newest
            Assert.Equal(1f, p.X);
        }

        [Fact]
        public void A_teleport_snaps()
        {
            var t = new ActorTrack();
            t.Push(1.0, new Vec3(0, 0, 0), Quat.Identity, true);
            t.Push(1.1, new Vec3(-2.3f, 39.6f, -5.9f), Quat.Identity, false); // spawned at the door
            Vec3 p;
            Quat r;
            t.Sample(1.12, out p, out r);
            Assert.Equal(39.6f, p.Y);
            Assert.Equal(1, t.Count);
        }

        [Fact]
        public void After_standing_still_the_motion_starts_from_the_last_pose()
        {
            var t = new ActorTrack { Delay = 0.1 };
            t.Push(1.0, new Vec3(0, 0, 0), Quat.Identity, true);
            t.Push(9.0, new Vec3(0.5f, 0, 0), Quat.Identity, false); // 8 s later he walks on
            Vec3 p;
            Quat r;
            t.Sample(9.0, out p, out r); // render time 8.9 = the inserted rest sample
            Assert.InRange(p.X, -0.01f, 0.01f);
            t.Sample(9.05, out p, out r);
            Assert.InRange(p.X, 0.24f, 0.26f);
        }

        [Fact]
        public void Nothing_before_the_first_sample()
        {
            var t = new ActorTrack();
            Vec3 p;
            Quat r;
            Assert.False(t.Sample(1, out p, out r));
        }
    }

    public class ActorMirrorTests
    {
        [Fact]
        public void A_full_batch_forgets_unknown_actors_and_snaps()
        {
            var m = new ActorMirror();
            var first = new ActorsMsg { Full = true };
            first.Actors.Add(ActorStateTests.Sample("a"));
            first.Actors.Add(ActorStateTests.Sample("b"));
            m.Handle(first, 1);
            ActorMirror.Entry a = m.Get("a");
            a.Snap = false;
            var second = new ActorsMsg { Full = true };
            second.Actors.Add(ActorStateTests.Sample("a"));
            m.Handle(second, 2);
            Assert.Null(m.Get("b"));
            Assert.True(m.Get("a").Snap);
            Assert.Equal(2, m.Get("a").Version);
            Assert.Equal(2, m.FullReceived);
        }

        [Fact]
        public void A_delta_updates_and_an_appearing_actor_snaps_its_pose()
        {
            var m = new ActorMirror();
            ActorState hidden = ActorStateTests.Sample("h");
            hidden.Parts = 0;
            hidden.Pos = new Vec3(0, 0, 0);
            var full = new ActorsMsg { Full = true };
            full.Actors.Add(hidden);
            m.Handle(full, 1);
            m.Get("h").Snap = false;
            ActorState shown = ActorStateTests.Sample("h");
            shown.Pos = new Vec3(1, 0, 0); // close, but he just appeared: no slide from the old spot
            var delta = new ActorsMsg();
            delta.Actors.Add(shown);
            m.Handle(delta, 1.05);
            Vec3 p;
            Quat r;
            Assert.True(m.Get("h").Track.Sample(1.06, out p, out r));
            Assert.Equal(1f, p.X);
            Assert.False(m.Get("h").Snap); // the animator follows normally, only the pose snapped
            Assert.True(m.Get("h").Latest.Visible);
        }

        [Fact]
        public void A_delta_for_a_new_actor_creates_it()
        {
            var m = new ActorMirror();
            var delta = new ActorsMsg();
            delta.Actors.Add(ActorStateTests.Sample("late"));
            m.Handle(delta, 3);
            Assert.NotNull(m.Get("late"));
            Assert.True(m.Get("late").Snap);
            Assert.False(m.HasFull);
        }
    }

    public class AnimSyncTests
    {
        [Fact]
        public void Only_new_host_states_move_the_guest()
        {
            // first sight or after a resume: exactly into the host's state
            Assert.Equal(AnimAction.Play, AnimSync.Decide(5, 0, 1, 0, true));
            // the host went to a new state
            Assert.Equal(AnimAction.CrossFade, AnimSync.Decide(5, 4, 4, 0, false));
            // already applied: the guest's own exit-time transition to another state is left alone
            Assert.Equal(AnimAction.Keep, AnimSync.Decide(5, 5, 6, 0, false));
            // the guest got there by itself, or is on its way
            Assert.Equal(AnimAction.Keep, AnimSync.Decide(5, 4, 5, 0, false));
            Assert.Equal(AnimAction.Keep, AnimSync.Decide(5, 4, 4, 5, false));
            // nothing known
            Assert.Equal(AnimAction.Keep, AnimSync.Decide(0, 0, 3, 0, true));
        }
    }

    public class ThreatTrackerTests
    {
        [Fact]
        public void Start_step_end()
        {
            var t = new ThreatTracker();
            Assert.True(t.Apply(ThreatKind.Hitman, ThreatPhase.Start, ThreatStep.None, null));
            Assert.True(t.IsActive(ThreatKind.Hitman));
            Assert.True(t.Apply(ThreatKind.Hitman, ThreatPhase.Step, ThreatStep.HitmanLockPick, null));
            Assert.Equal(ThreatStep.HitmanLockPick, t.StepOf(ThreatKind.Hitman));
            Assert.True(t.Apply(ThreatKind.Hitman, ThreatPhase.Step, ThreatStep.HitmanSearching, null));
            Assert.True(t.Apply(ThreatKind.Hitman, ThreatPhase.End, ThreatStep.None, null));
            Assert.False(t.IsActive(ThreatKind.Hitman));
            Assert.Equal(ThreatStep.None, t.StepOf(ThreatKind.Hitman));
        }

        [Fact]
        public void Replays_are_idempotent()
        {
            var t = new ThreatTracker();
            Assert.True(t.Apply(ThreatKind.Cult, ThreatPhase.Start, ThreatStep.None, null));
            Assert.False(t.Apply(ThreatKind.Cult, ThreatPhase.Start, ThreatStep.None, null));
            Assert.True(t.Apply(ThreatKind.Cult, ThreatPhase.Step, ThreatStep.CultAppeared, null));
            Assert.False(t.Apply(ThreatKind.Cult, ThreatPhase.Step, ThreatStep.CultAppeared, null));
            Assert.True(t.Apply(ThreatKind.Cult, ThreatPhase.End, ThreatStep.None, null));
            Assert.False(t.Apply(ThreatKind.Cult, ThreatPhase.End, ThreatStep.None, null));
            Assert.False(t.Apply(ThreatKind.Breather, ThreatPhase.End, ThreatStep.None, null)); // never started
            Assert.False(t.Apply(ThreatKind.None, ThreatPhase.Start, ThreatStep.None, null));
            // warnings are events: every one counts
            Assert.True(t.Apply(ThreatKind.Police, ThreatPhase.Warning, ThreatStep.None, null));
            Assert.True(t.Apply(ThreatKind.Police, ThreatPhase.Warning, ThreatStep.None, null));
            Assert.False(t.IsActive(ThreatKind.Police));
        }

        [Fact]
        public void A_step_implies_the_start()
        {
            var t = new ThreatTracker();
            Assert.True(t.Apply(ThreatKind.Breather, ThreatPhase.Step, ThreatStep.BreatherAtDoor, null));
            Assert.True(t.IsActive(ThreatKind.Breather));
            Assert.False(t.Apply(ThreatKind.Breather, ThreatPhase.Start, ThreatStep.None, null));
            Assert.Equal(ThreatStep.BreatherAtDoor, t.StepOf(ThreatKind.Breather)); // a late start does not erase the step
        }

        [Fact]
        public void The_hacker_dies_once()
        {
            var t = new ThreatTracker();
            Assert.True(t.Apply(ThreatKind.Police, ThreatPhase.Kill, ThreatStep.None, "ARRESTED"));
            Assert.False(t.Apply(ThreatKind.Hitman, ThreatPhase.Kill, ThreatStep.None, "ASSASSINATED"));
            Assert.True(t.HostDied);
            Assert.Equal(ThreatKind.Police, t.Killer);
            Assert.Equal("ARRESTED", t.KillReason);
            t.Reset();
            Assert.False(t.HostDied);
        }

        [Fact]
        public void Resync_from_a_snapshot_mid_phase()
        {
            var host = new ThreatTracker();
            host.Apply(ThreatKind.Hitman, ThreatPhase.Start, ThreatStep.None, null);
            host.Apply(ThreatKind.Hitman, ThreatPhase.Step, ThreatStep.HitmanSearching, null);
            var msg = new ThreatSnapshotMsg();
            msg.Running.AddRange(host.Snapshot());
            MsgType type;
            var back = (ThreatSnapshotMsg)Codec.Decode(Codec.Encode(msg), out type);

            var guest = new ThreatTracker();
            guest.Apply(ThreatKind.Cult, ThreatPhase.Start, ThreatStep.None, null); // stale: ended while disconnected
            Assert.True(guest.ApplySnapshot(back.Running, back.HostDied, back.Killer, back.Reason));
            Assert.True(guest.IsActive(ThreatKind.Hitman));
            Assert.Equal(ThreatStep.HitmanSearching, guest.StepOf(ThreatKind.Hitman));
            Assert.False(guest.IsActive(ThreatKind.Cult));
            Assert.False(guest.ApplySnapshot(back.Running, false, ThreatKind.None, ""));
            // the next step after the resume is new, the replayed one is not
            Assert.False(guest.Apply(ThreatKind.Hitman, ThreatPhase.Step, ThreatStep.HitmanSearching, null));
            Assert.True(guest.Apply(ThreatKind.Hitman, ThreatPhase.Step, ThreatStep.HitmanLeaving, null));
        }

        [Fact]
        public void Snapshot_carries_a_death()
        {
            var msg = new ThreatSnapshotMsg { HostDied = true, Killer = ThreatKind.Cult, Reason = "KILLED" };
            MsgType type;
            var back = (ThreatSnapshotMsg)Codec.Decode(Codec.Encode(msg), out type);
            var g = new ThreatTracker();
            Assert.True(g.ApplySnapshot(back.Running, back.HostDied, back.Killer, back.Reason));
            Assert.True(g.HostDied);
            Assert.Equal(ThreatKind.Cult, g.Killer);
            Assert.Equal("KILLED", g.KillReason);

            // a long reason is cut like an event's detail
            msg.Reason = new string('x', 500);
            back = (ThreatSnapshotMsg)Codec.Decode(Codec.Encode(msg), out type);
            Assert.Equal(120, back.Reason.Length);
        }

        [Fact]
        public void Reconcile_with_the_enemy_mutex()
        {
            var t = new ThreatTracker { ReconcileAfter = 2 };
            var ev = new List<ThreatEvent>();
            // the mutex says HITMAN but no start was seen (proxy spawn path): after 2 s it starts
            t.Reconcile(ThreatBoard.EnemyHitman, 10, ev);
            t.Reconcile(ThreatBoard.EnemyHitman, 11, ev);
            Assert.Empty(ev);
            t.Reconcile(ThreatBoard.EnemyHitman, 12.1, ev);
            Assert.Single(ev);
            Assert.Equal(ThreatPhase.Start, ev[0].Phase);
            Assert.True(t.IsActive(ThreatKind.Hitman));
            // the mutex went idle without an end hook: after 2 s it ends
            ev.Clear();
            t.Reconcile(ThreatBoard.EnemyIdle, 20, ev);
            t.Reconcile(ThreatBoard.EnemyIdle, 22.5, ev);
            Assert.Single(ev);
            Assert.Equal(ThreatPhase.End, ev[0].Phase);
            // a short flicker is ignored
            ev.Clear();
            t.Reconcile(ThreatBoard.EnemyCult, 30, ev);
            t.Reconcile(ThreatBoard.EnemyIdle, 31, ev);
            t.Reconcile(ThreatBoard.EnemyCult, 32.5, ev);
            Assert.Empty(ev);
        }

        [Fact]
        public void Reconcile_keeps_the_doll_maker_and_the_ending()
        {
            var t = new ThreatTracker { ReconcileAfter = 2 };
            var ev = new List<ThreatEvent>();
            t.Apply(ThreatKind.DollMaker, ThreatPhase.Start, ThreatStep.None, null);
            t.Reconcile(ThreatBoard.EnemyIdle, 1, ev);
            t.Reconcile(ThreatBoard.EnemyIdle, 10, ev); // the marker phase runs with an idle mutex
            Assert.Empty(ev);
            t.Apply(ThreatKind.Hitman, ThreatPhase.Start, ThreatStep.None, null);
            t.Reconcile(ThreatBoard.EnemyLocked, 20, ev);
            t.Reconcile(ThreatBoard.EnemyLocked, 30, ev);
            Assert.Empty(ev);
            Assert.True(t.IsActive(ThreatKind.Hitman));
        }
    }

    public class ThreatTextTests
    {
        [Fact]
        public void The_hitman_banner_follows_his_step()
        {
            var op = new OperatorState();
            Assert.Equal("Something is in the hallway", ThreatBoard.Banner(ThreatBoard.EnemyHitman, op, ThreatStep.HitmanApproach));
            Assert.Equal("Someone is picking the lock", ThreatBoard.Banner(ThreatBoard.EnemyHitman, op, ThreatStep.HitmanLockPick));
            Assert.Equal("Someone is in the apartment", ThreatBoard.Banner(ThreatBoard.EnemyHitman, op, ThreatStep.HitmanSearching));
            Assert.Equal("Someone is leaving the apartment", ThreatBoard.Banner(ThreatBoard.EnemyHitman, op, ThreatStep.HitmanLeaving));
            // the step of a finished visit does not colour another threat's banner
            Assert.Equal("Someone is at the door", ThreatBoard.Banner(ThreatBoard.EnemyDollMaker, op, ThreatStep.HitmanSearching));
            Assert.Null(ThreatBoard.Banner(ThreatBoard.EnemyIdle, op, ThreatStep.HitmanSearching));
        }

        [Fact]
        public void Killer_from_the_game_over_text()
        {
            Assert.Equal(ThreatKind.Hitman, ThreatText.KillerOf("ASSASSINATED"));
            Assert.Equal(ThreatKind.Cult, ThreatText.KillerOf("KILLED"));
            Assert.Equal(ThreatKind.DollMaker, ThreatText.KillerOf("YOU DISAPPOINTED THE DOLL MAKER"));
            Assert.Equal(ThreatKind.Police, ThreatText.KillerOf("ARRESTED"));
            Assert.Equal(ThreatKind.Breather, ThreatText.KillerOf("YOU WERE KILLED"));
            Assert.Equal(ThreatKind.None, ThreatText.KillerOf("TIMES UP!"));
            Assert.Equal(ThreatKind.None, ThreatText.KillerOf(null));
        }

        [Fact]
        public void Watchdog_releases_only_a_hold_with_nothing_behind_it()
        {
            var w = new ThreatWatchdog { Limit = 300 };
            byte doll = ThreatBoard.EnemyDollMaker;
            Assert.False(w.Stale(ThreatBoard.EnemyIdle, false, false, false, 0));
            Assert.False(w.Holding);
            Assert.False(w.Stale(doll, true, false, false, 10)); // the hold starts
            Assert.False(w.Stale(doll, true, false, false, 309));
            Assert.True(w.Stale(doll, true, false, false, 310));
            w.Reset();
            // Something in the world or the game waiting for the hacker keeps the hold alive.
            Assert.False(w.Stale(doll, true, true, false, 0));
            Assert.False(w.Stale(doll, true, true, false, 1000));
            Assert.False(w.Stale(doll, true, false, true, 2000));
            Assert.False(w.Stale(doll, true, false, false, 2001));
            Assert.False(w.Stale(doll, true, false, false, 2300));
            // A threat event restarts the timer; a changed hold too.
            w.Progress(2300);
            Assert.False(w.Stale(doll, true, false, false, 2500));
            Assert.True(w.Stale(doll, true, false, false, 2600));
            w.Reset();
            Assert.False(w.Stale(doll, true, false, false, 0));
            Assert.False(w.Stale(ThreatBoard.EnemyHitman, true, false, false, 299));
            Assert.False(w.Stale(ThreatBoard.EnemyHitman, true, false, false, 400));
            Assert.True(w.Stale(ThreatBoard.EnemyHitman, true, false, false, 599));
            // A lock-out without a threat is a hold; the night's end is not.
            w.Reset();
            Assert.False(w.Stale(ThreatBoard.EnemyIdle, true, false, false, 0));
            Assert.True(w.Stale(ThreatBoard.EnemyIdle, true, false, false, 300));
            w.Reset();
            Assert.False(w.Stale(ThreatBoard.EnemyLocked, true, false, false, 0));
            Assert.False(w.Stale(ThreatBoard.EnemyLocked, true, false, false, 1000));
        }

        [Fact]
        public void Doll_maker_banner_follows_his_step()
        {
            byte doll = ThreatBoard.EnemyDollMaker;
            Assert.Equal("Someone is at the door", ThreatBoard.Banner(doll, null, ThreatStep.None, ThreatStep.None));
            Assert.Equal("The visitor cut the power", ThreatBoard.Banner(doll, null, ThreatStep.None, ThreatStep.DollMakerPowerTrip));
            Assert.Equal("Someone is behind the hacker", ThreatBoard.Banner(doll, null, ThreatStep.None, ThreatStep.DollMakerTalk));
            Assert.Null(ThreatBoard.Banner(ThreatBoard.EnemyIdle, null, ThreatStep.None, ThreatStep.DollMakerPowerTrip));
            // the power back after his trip: the game waits until the hacker walks into him (review camfix L-4)
            Assert.Equal("The visitor is waiting for the hacker", ThreatBoard.Banner(doll, null, ThreatStep.None, ThreatStep.DollMakerPowerTrip, true));
            // his marker visit while the hacker is at the dead drop (review camfix L-3); a door visit keeps its text
            Assert.Equal("The doll maker is waiting for the hacker", ThreatBoard.Banner(doll, null, ThreatStep.None, ThreatStep.None, true, true));
            Assert.Equal("Someone is at the door", ThreatBoard.Banner(doll, null, ThreatStep.None, ThreatStep.None, true, false));
        }

        [Fact]
        public void Banner_and_log_lines()
        {
            Assert.Equal("THE HACKER IS DEAD (ASSASSINATED)", ThreatText.KillBanner("ASSASSINATED"));
            Assert.Equal("THE HACKER WAS ARRESTED", ThreatText.KillBanner("ARRESTED"));
            Assert.Equal("TIME IS UP", ThreatText.KillBanner("TIMES UP!"));
            Assert.Contains("END OF THE NIGHT", ThreatText.KillBanner(ThreatText.Ending));
            foreach (ThreatStep s in Enum.GetValues(typeof(ThreatStep)))
            {
                if (s == ThreatStep.None) Assert.Null(ThreatText.Step(s, null));
                else Assert.NotNull(ThreatText.Step(s, null));
            }
            Assert.Contains("unit 612", ThreatText.Step(ThreatStep.DollMakerMarkerPlaced, "612"));
            Assert.Equal(ThreatText.Step(ThreatStep.PoliceRoomRaid, null), ThreatBoard.Describe(ThreatKind.Police, ThreatPhase.Step, ThreatStep.PoliceRoomRaid, null, false));
            Assert.Equal("THE HACKER IS DEAD (KILLED)", ThreatBoard.Describe(ThreatKind.Cult, ThreatPhase.Kill, ThreatStep.None, "KILLED", false));
        }

        [Fact]
        public void Threat_event_round_trips_and_reads_the_old_format()
        {
            var m = new ThreatEventMsg { Kind = ThreatKind.DollMaker, Phase = ThreatPhase.Step, Step = ThreatStep.DollMakerMarkerPlaced, Detail = "612" };
            MsgType type;
            var back = (ThreatEventMsg)Codec.Decode(Codec.Encode(m), out type);
            Assert.Equal(ThreatStep.DollMakerMarkerPlaced, back.Step);
            Assert.Equal("612", back.Detail);
            // a protocol 1.2 host sends kind and phase only
            var old = (ThreatEventMsg)Codec.Decode(new byte[] { (byte)MsgType.ThreatEvent, (byte)ThreatKind.Cult, (byte)ThreatPhase.End }, out type);
            Assert.Equal(ThreatKind.Cult, old.Kind);
            Assert.Equal(ThreatPhase.End, old.Phase);
            Assert.Equal(ThreatStep.None, old.Step);
            Assert.Equal("", old.Detail);
        }
    }

    public class NearestCameraTests
    {
        [Fact]
        public void The_camera_closest_to_the_point_wins_and_floors_count_more()
        {
            var cams = new List<AnchorSpec>
            {
                new AnchorSpec("Main room", -8.6f, 41.8f, 3.0f, 0, 0, 80),
                new AnchorSpec("Desk", 4.0f, 41.9f, -4.8f, 0, 0, 80),
                new AnchorSpec("Lobby", 3.0f, 2.3f, -3.0f, 0, 0, 80),
            };
            Assert.Equal(1, AnchorFile.Nearest(cams, 3.2f, 40.5f, -2.7f)); // at the desk
            Assert.Equal(0, AnchorFile.Nearest(cams, -6f, 40f, 2f));
            // a camera 10 m below is closer in a straight line than one 13 m away on the same floor, but the floor wins
            var two = new List<AnchorSpec> { cams[0], new AnchorSpec("Below", 3.0f, 30f, -3.0f, 0, 0, 80) };
            Assert.Equal(0, AnchorFile.Nearest(two, 3.0f, 40f, -3.0f));
            Assert.Equal(-1, AnchorFile.Nearest(new List<AnchorSpec>(), 0, 0, 0));
        }
    }

    /// <summary>The M4 messages travel over both transports' session stacks.</summary>
    public class ThreatSessionTests
    {
        const ulong HostId = 76561198000000001;
        const ulong GuestId = 76561198000000002;

        static SessionConfig Cfg(string name)
        {
            return new SessionConfig { PlayerName = name, GameBuildId = "b1", Mode = ModeId.Operator };
        }

        static void Exchange(HostSession host, GuestSession guest, ManualClock clock)
        {
            var guestGot = new List<IMessage>();
            guest.MessageReceived += guestGot.Add;
            for (int i = 0; i < 8 && guest.State != GuestState.Connected; i++)
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            Assert.Equal(GuestState.Connected, guest.State);
            var full = new ActorsMsg { Full = true };
            for (int i = 0; i < 20; i++) full.Actors.Add(ActorStateTests.Sample("actor/" + i));
            var snap = new ThreatSnapshotMsg { HostDied = true, Killer = ThreatKind.Police, Reason = "ARRESTED" };
            snap.Running.Add(new ThreatStatus { Kind = ThreatKind.Police, Step = ThreatStep.PoliceBreach });
            Assert.True(host.Send(full));
            Assert.True(host.Send(snap));
            Assert.True(host.Send(new ThreatEventMsg { Kind = ThreatKind.Police, Phase = ThreatPhase.Kill, Detail = "ARRESTED" }));
            for (int i = 0; i < 3; i++)
            {
                clock.Now += 0.05;
                host.Tick();
                guest.Tick();
            }
            Assert.Equal(3, guestGot.Count);
            var a = (ActorsMsg)guestGot[0];
            Assert.Equal(20, a.Actors.Count);
            Assert.Equal("actor/19", a.Actors[19].Id);
            Assert.Equal(ThreatStep.PoliceBreach, ((ThreatSnapshotMsg)guestGot[1]).Running[0].Step);
            Assert.Equal("ARRESTED", ((ThreatEventMsg)guestGot[2]).Detail);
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
