using System;
using System.Collections.Generic;
using WTTG2MP.Core.Interp;

namespace WTTG2MP.Core.State
{
    /// <summary>Where a box of the game's shipping is (decisions R104).</summary>
    public enum BoxPhase : byte
    {
        /// <summary>
        /// Waiting for the drone, which is busy with an earlier box (<c>DroneBehaviour.pendingProducts</c>). The box still sits
        /// where the pool left it, under the products' parent: shown and clickable, but at the pool's spot, not at the drop.
        /// </summary>
        Queued = 0,
        /// <summary>Hanging under the drone.</summary>
        Flying = 1,
        /// <summary>The drone let go of it (<c>ShippedProductObject.DroneDrop</c>): at the dead drop, it can be picked up.</summary>
        Landed = 2,
    }

    /// <summary>The rules of mode A's mirrored deliveries that need no game (decisions R104, unit-tested).</summary>
    public static class Deliveries
    {
        /// <summary>
        /// The phase of a shipped box. <paramref name="underDropParent"/>: its parent is the products' parent (where
        /// <c>DroneDrop</c> puts it, but also where the pool makes and keeps its boxes); <paramref name="waitingForDrone"/>: the
        /// drone's pending list holds it. A box waiting for the drone is never landed, whatever its parent.
        /// </summary>
        public static BoxPhase PhaseOf(bool underDropParent, bool waitingForDrone)
        {
            if (waitingForDrone) return BoxPhase.Queued;
            return underDropParent ? BoxPhase.Landed : BoxPhase.Flying;
        }

        /// <summary>A guest box lying this far (m) from the host's landed box is put at the host's spot.</summary>
        public const float SettleDistance = 1.5f;
        /// <summary>... once it has lain for this long (s): before that, either box may still be falling or tumbling.</summary>
        public const double SettleAfter = 3.0;

        /// <summary>
        /// The guest's landed box is somewhere else than the host's landed box (a tumble off the pile, a box that fell where the
        /// host's did not, a box made at the wrong spot by an older version), so the guard would not find it where the hacker would.
        /// </summary>
        public static bool NeedsSettle(Vec3 host, Vec3 guest, double guestLandedFor)
        {
            if (guestLandedFor < SettleAfter) return false;
            float dx = host.X - guest.X, dy = host.Y - guest.Y, dz = host.Z - guest.Z;
            float d2 = dx * dx + dy * dy + dz * dz;
            return float.IsNaN(d2) || d2 > SettleDistance * SettleDistance;
        }
    }

    /// <summary>
    /// Objects held back from a pool until a delayed action of the game on them has run (decisions R104): the game's pick-up
    /// (<c>ShippedProductObject.pickUpPackage</c>) moves the box to the origin one second later through a timer, also when the
    /// pool has given that box to a new delivery meanwhile, which then flies and lands at the wrong place. A held object comes
    /// back once the delayed action is seen done and at least <see cref="MinSeconds"/> passed, or after <see cref="MaxSeconds"/>
    /// in any case (the pool makes a new object when it is empty, so holding costs nothing but an object).
    /// </summary>
    public sealed class PoolHold<T> where T : class
    {
        public double MinSeconds = 1.0;
        public double MaxSeconds = 120.0;

        readonly List<T> items = new List<T>();
        readonly List<double> since = new List<double>();

        public int Count { get { return items.Count; } }
        public int Held { get; private set; }
        public int Released { get; private set; }

        public bool Contains(T item) { return items.Contains(item); }

        public void Hold(T item, double now)
        {
            if (item == null || items.Contains(item)) return;
            items.Add(item);
            since.Add(now);
            Held++;
        }

        /// <summary>
        /// Moves the objects that may go back into <paramref name="into"/>, in the order they were held. <paramref name="done"/>:
        /// the game's delayed action on it has run; <paramref name="gone"/>: the object no longer exists (dropped, not released).
        /// </summary>
        public void Release(double now, Func<T, bool> done, Func<T, bool> gone, List<T> into)
        {
            into.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                T it = items[i];
                double held = now - since[i];
                bool drop = gone != null && gone(it);
                if (!drop && !(held >= MaxSeconds || (held >= MinSeconds && done != null && done(it)))) continue;
                if (!drop)
                {
                    into.Add(it);
                    Released++;
                }
                items.RemoveAt(i);
                since.RemoveAt(i);
                i--;
            }
        }

        public void Clear()
        {
            items.Clear();
            since.Clear();
        }
    }
}
