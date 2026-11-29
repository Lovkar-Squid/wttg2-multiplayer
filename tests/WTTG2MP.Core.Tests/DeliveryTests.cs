using System;
using System.Collections.Generic;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.State;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>
    /// Mode A's mirrored deliveries (decisions R104): the box phases, the pool hold-back, the guest's settle step, and the night of
    /// 23 Oct 2026 replayed on a model of the game's shipping (ProductsManager's pool of five, the drone's one-at-a-time queue,
    /// the pick-up's one-second timer) read the way <c>GuardHost</c> reads it and planned the way the guard's world plans it.
    /// </summary>
    public class DeliveryTests
    {
        [Fact]
        public void A_box_waiting_for_the_drone_is_never_landed()
        {
            Assert.Equal(BoxPhase.Queued, Deliveries.PhaseOf(true, true)); // the pool's boxes sit under the products' parent
            Assert.Equal(BoxPhase.Queued, Deliveries.PhaseOf(false, true));
            Assert.Equal(BoxPhase.Flying, Deliveries.PhaseOf(false, false));
            Assert.Equal(BoxPhase.Landed, Deliveries.PhaseOf(true, false));
        }

        [Fact]
        public void A_box_is_settled_only_when_far_and_lying_still_long_enough()
        {
            var host = new Vec3(10f, 0f, 20f);
            Assert.False(Deliveries.NeedsSettle(host, new Vec3(10.5f, 0.3f, 20.4f), 60)); // a pile differs a little
            Assert.False(Deliveries.NeedsSettle(host, new Vec3(0f, -30f, 0f), Deliveries.SettleAfter - 0.1)); // may still be falling
            Assert.True(Deliveries.NeedsSettle(host, new Vec3(0f, -30f, 0f), Deliveries.SettleAfter));
            Assert.True(Deliveries.NeedsSettle(host, new Vec3(10f, 0f, 21.6f), 5));
            Assert.True(Deliveries.NeedsSettle(host, new Vec3(float.NaN, 0f, 0f), 5));
        }

        // ------------------------------------------------------------------ the pool hold-back

        sealed class Item
        {
            public bool Done, Gone;
        }

        [Fact]
        public void A_held_item_comes_back_once_its_timer_ran_and_not_before_the_minimum()
        {
            var h = new PoolHold<Item>();
            var a = new Item();
            var b = new Item();
            var into = new List<Item>();
            h.Hold(a, 10);
            h.Hold(a, 10.5); // once
            h.Hold(b, 10.2);
            Assert.Equal(2, h.Count);
            a.Done = b.Done = true;
            h.Release(10.9, i => i.Done, i => i.Gone, into);
            Assert.Empty(into); // the game's timer is one second: not before
            h.Release(11.1, i => i.Done, i => i.Gone, into);
            Assert.Equal(new[] { a }, into.ToArray());
            b.Done = false;
            h.Release(50, i => i.Done, i => i.Gone, into);
            Assert.Empty(into); // b's timer has not run
            h.Release(10.3 + h.MaxSeconds, i => i.Done, i => i.Gone, into);
            Assert.Equal(new[] { b }, into.ToArray()); // never held for ever
            Assert.Equal(0, h.Count);
            Assert.Equal(2, h.Held);
            Assert.Equal(2, h.Released);
        }

        [Fact]
        public void A_destroyed_item_is_dropped_not_released()
        {
            var h = new PoolHold<Item>();
            var a = new Item { Gone = true };
            var into = new List<Item>();
            h.Hold(a, 0);
            h.Release(0.1, i => i.Done, i => i.Gone, into);
            Assert.Empty(into);
            Assert.Equal(0, h.Count);
            Assert.Equal(0, h.Released);
        }

        // ------------------------------------------------------------------ the guest's settle step

        [Fact]
        public void The_guests_box_is_put_where_the_hosts_lies()
        {
            var target = new GuardWorldState();
            var view = new GuardWorldView();
            var plan = new List<GuardAction>();
            var hostPos = new Vec3(10f, 0f, 20f);
            target.Packages.Add(new PackageInfo { Id = 7, Product = 4, Landed = true, Pos = hostPos });
            view.Packages.Add(7);
            GuardWorldPlanner.Plan(target, view, false, plan);
            Assert.Empty(plan); // still on the guest's drone
            view.Landed[7] = new GuestBox { Pos = new Vec3(0f, 0.02f, 0f), For = 1 };
            GuardWorldPlanner.Plan(target, view, false, plan);
            Assert.Empty(plan); // just down
            view.Landed[7] = new GuestBox { Pos = new Vec3(0f, 0.02f, 0f), For = 4 };
            GuardWorldPlanner.Plan(target, view, false, plan);
            GuardAction a = Assert.Single(plan);
            Assert.Equal(GuardActionKind.SettlePackage, a.Kind);
            Assert.Equal(7u, a.Package);
            Assert.Equal(20f, a.Pos.Z);
            view.Landed[7] = new GuestBox { Pos = new Vec3(10.3f, 0.1f, 20.2f), For = 30 };
            GuardWorldPlanner.Plan(target, view, false, plan);
            Assert.Empty(plan); // near enough
            target.Packages[0] = new PackageInfo { Id = 7, Product = 4, Landed = false, Pos = new Vec3() };
            view.Landed[7] = new GuestBox { Pos = new Vec3(0f, 0f, 0f), For = 30 };
            GuardWorldPlanner.Plan(target, view, false, plan);
            Assert.Empty(plan); // the host's is not down: nothing to settle against
        }

        // ------------------------------------------------------------------ the game's shipping, modelled

        sealed class Box
        {
            public int Product;
            /// <summary>Under the products' parent (made by the pool, or dropped by the drone).</summary>
            public bool UnderDrop = true;
            public Vec3 Pos;
            /// <summary>When the pick-up's one-second timer moves it to the origin (-1 = no timer).</summary>
            public double ZeroAt = -1;
            /// <summary>The timer moved it while the drone had it: it lands somewhere else than the drop.</summary>
            public bool Lost;
        }

        /// <summary>ProductsManager + DroneBehaviour + ShippedProductObject as the decompile shows them, timed like the game (about 18 s to the drop).</summary>
        sealed class Shipping
        {
            public const double ToDrop = 18, Hang = 3, Back = 15;
            public static readonly Vec3 Drop = new Vec3(10f, 0f, 20f);
            public readonly Stack<Box> Pool = new Stack<Box>();
            public readonly List<Box> Shipped = new List<Box>();
            public readonly List<Box> Pending = new List<Box>();
            public PoolHold<Box> Hold;
            Box carried;
            bool busy, dropped;
            double dropAt, freeAt;
            readonly List<Box> back = new List<Box>();
            /// <summary>Every box the pool ever made (the timers run on them wherever they are).</summary>
            readonly List<Box> every = new List<Box>();

            public Shipping()
            {
                for (int i = 0; i < 5; i++) Pool.Push(Make());
            }

            Box Make()
            {
                var b = new Box();
                every.Add(b);
                return b;
            }

            public Box Ship(int product, double now)
            {
                Box b = Pool.Count > 0 ? Pool.Pop() : Make();
                b.Product = product;
                b.Lost = false;
                Shipped.Add(b);
                Deliver(b, now);
                return b;
            }

            void Deliver(Box b, double now)
            {
                if (busy)
                {
                    Pending.Add(b); // DeliverPackage while busy: the box stays where it is, under the products' parent
                    return;
                }
                busy = true;
                dropped = false;
                carried = b;
                b.UnderDrop = false;
                dropAt = now + ToDrop;
                freeAt = dropAt + Hang + Back;
            }

            public void PickUp(Box b, double now)
            {
                b.ZeroAt = now + 1;
                Shipped.Remove(b);
                Pool.Push(b);
                if (Hold != null && Pool.Peek() == b)
                {
                    Pool.Pop();
                    Hold.Hold(b, now);
                }
            }

            public void Tick(double now)
            {
                foreach (Box b in every)
                    if (b.ZeroAt >= 0 && now >= b.ZeroAt)
                    {
                        b.ZeroAt = -1;
                        b.Pos = new Vec3();
                        if (Shipped.Contains(b) && !Pending.Contains(b)) b.Lost = true; // a new delivery had it already
                    }
                if (busy && !dropped && now >= dropAt)
                {
                    dropped = true;
                    carried.UnderDrop = true;
                    carried.Pos = carried.Lost ? new Vec3(-40f, -5f, 3f) : Drop;
                }
                if (busy && now >= freeAt)
                {
                    busy = false;
                    carried = null;
                    if (Pending.Count > 0)
                    {
                        Box n = Pending[0];
                        Pending.RemoveAt(0);
                        Deliver(n, now);
                    }
                }
                if (Hold != null)
                {
                    Hold.Release(now, b => b.ZeroAt < 0 && b.Pos.X == 0f && b.Pos.Y == 0f && b.Pos.Z == 0f, null, back);
                    foreach (Box b in back) Pool.Push(b);
                }
            }
        }

        /// <summary>GuardHost.ReadWorld: an id per box object while it is in the shipped list; old = the 0.12.0 rule (the parent only).</summary>
        sealed class HostReader
        {
            readonly Dictionary<Box, uint> ids = new Dictionary<Box, uint>();
            uint next = 1;
            public readonly GuardWorldState State = new GuardWorldState();

            public uint IdOf(Box b) { return ids[b]; }

            public void Read(Shipping s, bool old)
            {
                State.Packages.Clear();
                foreach (Box b in s.Shipped)
                {
                    uint id;
                    if (!ids.TryGetValue(b, out id)) ids[b] = id = next++;
                    bool landed = old ? b.UnderDrop : Deliveries.PhaseOf(b.UnderDrop, s.Pending.Contains(b)) == BoxPhase.Landed;
                    State.Packages.Add(new PackageInfo { Id = id, Product = (byte)b.Product, Landed = landed, Pos = b.Pos });
                }
                var gone = new List<Box>();
                foreach (Box b in ids.Keys) if (!s.Shipped.Contains(b)) gone.Add(b);
                foreach (Box b in gone) ids.Remove(b);
            }
        }

        /// <summary>The guard's world: what the planner had it do with each delivery.</summary>
        sealed class Guest
        {
            public readonly GuardWorldView View = new GuardWorldView();
            public readonly Dictionary<uint, GuardAction> Made = new Dictionary<uint, GuardAction>();
            readonly List<GuardAction> plan = new List<GuardAction>();

            public void Follow(GuardWorldState target)
            {
                GuardWorldPlanner.Plan(target, View, false, plan);
                foreach (GuardAction a in plan)
                {
                    if (a.Kind == GuardActionKind.ShipPackage || a.Kind == GuardActionKind.PlacePackage)
                    {
                        Made[a.Package] = a;
                        View.Packages.Add(a.Package);
                    }
                    else if (a.Kind == GuardActionKind.RemovePackage) View.Packages.Remove(a.Package);
                }
            }
        }

        static double Dist(Vec3 a, Vec3 b)
        {
            double dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>The host log of 23 Oct 2026: nine deliveries, the guard picking up #1-#3, then #8, #5, #4, then #9.</summary>
        static Dictionary<uint, GuardAction> Night(bool old, out Shipping s)
        {
            s = new Shipping { Hold = old ? null : new PoolHold<Box>() };
            var host = new HostReader();
            var guest = new Guest();
            var boxes = new Dictionary<int, Box>();
            // (time, delivery number to ship, or -n to pick up delivery n)
            var script = new List<KeyValuePair<double, int>>
            {
                P(0, 1), P(40, 2), P(80, 3), P(130, -3), P(130.5, -2), P(131, -1), P(140, 4),
                P(200, 5), P(201, 6), P(203, 7), P(400, 8), P(430, -8), P(430.5, -5), P(431, -4), P(445, 9), P(480, -9),
            };
            int k = 0;
            for (double t = 0; t < 600; t += 0.1)
            {
                while (k < script.Count && script[k].Key <= t + 1e-9)
                {
                    int n = script[k].Value;
                    if (n > 0) boxes[n] = s.Ship(n, t);
                    else s.PickUp(boxes[-n], t);
                    k++;
                    host.Read(s, old); // the host reads after a request is applied, and every frame
                    guest.Follow(host.State);
                }
                s.Tick(t);
                host.Read(s, old);
                guest.Follow(host.State);
            }
            return guest.Made;
        }

        static KeyValuePair<double, int> P(double t, int n) { return new KeyValuePair<double, int>(t, n); }

        [Fact]
        public void The_night_of_23_Oct_2026_lost_the_two_deliveries_that_waited_for_the_drone()
        {
            Shipping s;
            Dictionary<uint, GuardAction> made = Night(true, out s);
            Assert.Equal(9, made.Count);
            // the old rule: #6 and #7 waited behind #5 under the products' parent, read as landed at the pool's spot, and the
            // guard's world put them down there instead of flying them in
            foreach (uint id in new uint[] { 6, 7 })
            {
                Assert.Equal(GuardActionKind.PlacePackage, made[id].Kind);
                Assert.True(made[id].HasPos);
                Assert.True(Dist(made[id].Pos, Shipping.Drop) > 5, "#" + id + " was put at the drop");
            }
            foreach (uint id in new uint[] { 1, 2, 3, 4, 5, 8, 9 }) Assert.Equal(GuardActionKind.ShipPackage, made[id].Kind);
        }

        [Fact]
        public void Every_delivery_of_that_night_flies_in_for_the_guard_now()
        {
            Shipping s;
            Dictionary<uint, GuardAction> made = Night(false, out s);
            Assert.Equal(9, made.Count);
            for (uint id = 1; id <= 9; id++) Assert.True(made[id].Kind == GuardActionKind.ShipPackage, "#" + id + ": " + made[id].Kind);
            // the host's #6 and #7 lie at the drop, still waiting for someone to pick them up
            Assert.Equal(2, s.Shipped.Count);
            foreach (Box b in s.Shipped)
            {
                Assert.True(b.UnderDrop && !b.Lost);
                Assert.True(Dist(b.Pos, Shipping.Drop) < 0.01);
            }
        }

        [Fact]
        public void A_delivery_shipped_within_a_second_of_a_pick_up_reaches_the_drop_only_with_the_hold()
        {
            foreach (bool hold in new[] { false, true })
            {
                var s = new Shipping { Hold = hold ? new PoolHold<Box>() : null };
                Box a = s.Ship(1, 0);
                double t = 0;
                for (; t < 40; t += 0.1) s.Tick(t); // a is down, the drone is home
                s.PickUp(a, t);
                Box b = s.Ship(2, t + 0.5); // the shop's ship timer ends half a second later
                Assert.Equal(!hold, ReferenceEquals(a, b)); // the game's pool gives the just-picked box back
                for (double u = t; u < t + 40; u += 0.1) s.Tick(u);
                Assert.True(b.UnderDrop);
                if (hold)
                {
                    Assert.False(b.Lost);
                    Assert.True(Dist(b.Pos, Shipping.Drop) < 0.01);
                    Assert.Equal(0, s.Hold.Count); // a went back once its timer ran
                    Assert.Contains(a, s.Pool);
                }
                else Assert.True(b.Lost); // moved off the drone by the old box's timer: it never reaches the drop
            }
        }
    }
}
