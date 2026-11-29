using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using WTTG2MP.Core.Interp;

namespace WTTG2MP.Core.State
{
    /// <summary>A delivered box in the host's world (id = the host's number for one delivery).</summary>
    public struct PackageInfo
    {
        public uint Id;
        /// <summary>HARDWARE_PRODUCTS value of what is inside.</summary>
        public byte Product;
        /// <summary>
        /// The drone dropped it (<see cref="BoxPhase.Landed"/>); before that it waits for the busy drone or hangs under it, and
        /// <see cref="Pos"/> means nothing (decisions R104).
        /// </summary>
        public bool Landed;
        public Vec3 Pos;
    }

    /// <summary>Where a motion sensor is in the host's world.</summary>
    public enum SensorWhere : byte
    {
        /// <summary>On its shelf spot (the spawn point), waiting to be picked up.</summary>
        Home = 0,
        Placed = 1,
        /// <summary>The hacker carries it (placement mode on the host).</summary>
        Hacker = 2,
        /// <summary>The guard carries it.</summary>
        Guard = 3,
    }

    /// <summary>A motion sensor the hacker owns (slot = its index among the owned sensors, the same in both worlds).</summary>
    public struct GuardSensor
    {
        public byte Slot;
        public SensorWhere Where;
        /// <summary>PLAYER_LOCATION value where it was placed.</summary>
        public byte Location;
        public Vec3 Pos;
        /// <summary>Euler angles in degrees.</summary>
        public Vec3 Rot;
    }

    /// <summary>Where the doll maker's marker is in the host's world.</summary>
    public enum MarkerWhere : byte
    {
        /// <summary>Not in the world (before the doll maker's visit, or used up).</summary>
        None = 0,
        /// <summary>Lying somewhere (at the main door after the visit, or at a tenant's door).</summary>
        Placed = 1,
        Hacker = 2,
        Guard = 3,
    }

    /// <summary>
    /// Mode A (M5): what the guard's world must show of the host's things that are not doors, lights or power (those are the
    /// M2 mirror): the delivered boxes, the motion sensors and the doll maker's marker, plus the tenant doors the marker can
    /// still be placed at. The host reads it from its world every frame and sends all of it when it changes (it is small);
    /// the guest brings its world to it (<see cref="GuardWorldPlanner"/>).
    /// </summary>
    public sealed class GuardWorldState
    {
        public const byte FormatVersion = 1;
        public const int MaxPackages = 16;
        public const int MaxSensors = 16;
        public const int MaxUnits = 32;
        /// <summary>Positions closer than this count as the same (a box settling on the floor is not news).</summary>
        public const float SamePlace = 0.05f;

        public readonly List<PackageInfo> Packages = new List<PackageInfo>();
        public readonly List<GuardSensor> Sensors = new List<GuardSensor>();
        public MarkerWhere Marker;
        public Vec3 MarkerPos;
        public Vec3 MarkerRot;
        /// <summary>The tenant unit the marker lies at (0 = none, e.g. at the main door).</summary>
        public int MarkerUnit;
        /// <summary>Tenant units whose door still takes the marker (the game locks a unit out once used).</summary>
        public readonly List<int> OpenUnits = new List<int>();

        public void CopyFrom(GuardWorldState o)
        {
            Packages.Clear();
            Packages.AddRange(o.Packages);
            Sensors.Clear();
            Sensors.AddRange(o.Sensors);
            Marker = o.Marker;
            MarkerPos = o.MarkerPos;
            MarkerRot = o.MarkerRot;
            MarkerUnit = o.MarkerUnit;
            OpenUnits.Clear();
            OpenUnits.AddRange(o.OpenUnits);
        }

        public GuardWorldState Clone()
        {
            var c = new GuardWorldState();
            c.CopyFrom(this);
            return c;
        }

        public bool TryPackage(uint id, out PackageInfo p)
        {
            foreach (PackageInfo x in Packages)
                if (x.Id == id)
                {
                    p = x;
                    return true;
                }
            p = default(PackageInfo);
            return false;
        }

        public bool TrySensor(int slot, out GuardSensor s)
        {
            foreach (GuardSensor x in Sensors)
                if (x.Slot == slot)
                {
                    s = x;
                    return true;
                }
            s = default(GuardSensor);
            return false;
        }

        /// <summary>The slot of the sensor the guard carries, or -1.</summary>
        public int GuardSensorSlot()
        {
            foreach (GuardSensor x in Sensors) if (x.Where == SensorWhere.Guard) return x.Slot;
            return -1;
        }

        static bool Near(Vec3 a, Vec3 b) { return Vec3.Distance(a, b) < SamePlace; }

        /// <summary>Same content; positions within <see cref="SamePlace"/> are the same, a box in flight has no position.</summary>
        public bool SameAs(GuardWorldState o)
        {
            if (o == null || Packages.Count != o.Packages.Count || Sensors.Count != o.Sensors.Count || Marker != o.Marker
                || MarkerUnit != o.MarkerUnit || OpenUnits.Count != o.OpenUnits.Count) return false;
            for (int i = 0; i < Packages.Count; i++)
            {
                PackageInfo a = Packages[i], b = o.Packages[i];
                if (a.Id != b.Id || a.Product != b.Product || a.Landed != b.Landed || (a.Landed && !Near(a.Pos, b.Pos))) return false;
            }
            for (int i = 0; i < Sensors.Count; i++)
            {
                GuardSensor a = Sensors[i], b = o.Sensors[i];
                if (a.Slot != b.Slot || a.Where != b.Where || a.Location != b.Location) return false;
                if (a.Where == SensorWhere.Placed && (!Near(a.Pos, b.Pos) || !Near(a.Rot * 0.01f, b.Rot * 0.01f))) return false;
            }
            if (Marker == MarkerWhere.Placed && (!Near(MarkerPos, o.MarkerPos) || !Near(MarkerRot * 0.01f, o.MarkerRot * 0.01f))) return false;
            for (int i = 0; i < OpenUnits.Count; i++) if (OpenUnits[i] != o.OpenUnits[i]) return false;
            return true;
        }

        public void Write(BinaryWriter w)
        {
            if (Packages.Count > MaxPackages || Sensors.Count > MaxSensors || OpenUnits.Count > MaxUnits) throw new InvalidOperationException("guard world too large");
            w.Write(FormatVersion);
            w.Write((byte)Packages.Count);
            foreach (PackageInfo p in Packages)
            {
                w.Write(p.Id);
                w.Write(p.Product);
                w.Write(p.Landed);
                Protocol.Codec.WriteVec3(w, p.Pos);
            }
            w.Write((byte)Sensors.Count);
            foreach (GuardSensor s in Sensors)
            {
                w.Write(s.Slot);
                w.Write((byte)s.Where);
                w.Write(s.Location);
                Protocol.Codec.WriteVec3(w, s.Pos);
                Protocol.Codec.WriteVec3(w, s.Rot);
            }
            w.Write((byte)Marker);
            Protocol.Codec.WriteVec3(w, MarkerPos);
            Protocol.Codec.WriteVec3(w, MarkerRot);
            w.Write(MarkerUnit);
            w.Write((byte)OpenUnits.Count);
            foreach (int u in OpenUnits) w.Write(u);
        }

        public void Read(BinaryReader r)
        {
            byte v = r.ReadByte();
            if (v < 1) throw new IOException("bad guard world format " + v);
            int n = r.ReadByte();
            if (n > MaxPackages) throw new IOException("too many packages: " + n);
            Packages.Clear();
            for (int i = 0; i < n; i++)
            {
                var p = new PackageInfo { Id = r.ReadUInt32(), Product = r.ReadByte(), Landed = r.ReadBoolean() };
                p.Pos = Protocol.Codec.ReadVec3(r);
                Packages.Add(p);
            }
            n = r.ReadByte();
            if (n > MaxSensors) throw new IOException("too many sensors: " + n);
            Sensors.Clear();
            for (int i = 0; i < n; i++)
            {
                var s = new GuardSensor { Slot = r.ReadByte(), Where = (SensorWhere)r.ReadByte(), Location = r.ReadByte() };
                if (s.Where > SensorWhere.Guard) throw new IOException("bad sensor state " + (byte)s.Where);
                s.Pos = Protocol.Codec.ReadVec3(r);
                s.Rot = Protocol.Codec.ReadVec3(r);
                Sensors.Add(s);
            }
            Marker = (MarkerWhere)r.ReadByte();
            if (Marker > MarkerWhere.Guard) throw new IOException("bad marker state " + (byte)Marker);
            MarkerPos = Protocol.Codec.ReadVec3(r);
            MarkerRot = Protocol.Codec.ReadVec3(r);
            MarkerUnit = r.ReadInt32();
            n = r.ReadByte();
            if (n > MaxUnits) throw new IOException("too many units: " + n);
            OpenUnits.Clear();
            for (int i = 0; i < n; i++) OpenUnits.Add(r.ReadInt32());
        }

        public string Summary()
        {
            var sb = new StringBuilder();
            sb.Append(Packages.Count).Append(" boxes");
            int landed = 0;
            foreach (PackageInfo p in Packages) if (p.Landed) landed++;
            if (Packages.Count > 0) sb.Append(" (").Append(landed).Append(" landed)");
            sb.Append(", ").Append(Sensors.Count).Append(" sensors");
            foreach (GuardSensor s in Sensors) sb.Append(' ').Append(s.Slot).Append(':').Append(s.Where);
            sb.Append(", marker ").Append(Marker);
            if (MarkerUnit > 0) sb.Append(" at unit ").Append(MarkerUnit);
            return sb.ToString();
        }
    }

    /// <summary>
    /// Host side: sends the guard world the first time, after <see cref="RequestFull"/> (guest Ready) and whenever it differs
    /// from what was sent; a failed send is retried next time. Each message carries <see cref="GuardWorldMsg.Full"/> when it
    /// is the first one after a Ready (the guest then places boxes directly instead of flying them in).
    /// </summary>
    public sealed class GuardWorldSender
    {
        GuardWorldState lastSent;
        bool needFull = true;

        public int Sent { get; private set; }

        public void RequestFull() { needFull = true; }

        public void Reset()
        {
            lastSent = null;
            needFull = true;
        }

        public bool Update(GuardWorldState current, Func<Protocol.IMessage, bool> send)
        {
            if (!needFull && lastSent != null && lastSent.SameAs(current)) return false;
            if (!send(new Protocol.GuardWorldMsg { State = current.Clone(), Full = needFull })) return false;
            if (lastSent == null) lastSent = current.Clone();
            else lastSent.CopyFrom(current);
            needFull = false;
            Sent++;
            return true;
        }
    }

    /// <summary>What the guest's world shows now of the guard world (read by the game layer each frame).</summary>
    public sealed class GuardWorldView
    {
        /// <summary>Delivery ids the guest's world shows a box for.</summary>
        public readonly HashSet<uint> Packages = new HashSet<uint>();
        /// <summary>The boxes of <see cref="Packages"/> that lie on the ground in the guest's world (not with its drone): where, and for how long.</summary>
        public readonly Dictionary<uint, GuestBox> Landed = new Dictionary<uint, GuestBox>();
        /// <summary>Boxes the guard asked to pick up and the host accepted (they vanish with the guard's own pick-up sound).</summary>
        public readonly HashSet<uint> PickedByGuard = new HashSet<uint>();
        /// <summary>Per slot (index): where the guest's sensor is; Hacker/Guard both mean "hidden".</summary>
        public readonly List<SensorWhere> Sensors = new List<SensorWhere>();
        public readonly List<Vec3> SensorPos = new List<Vec3>();
        /// <summary>The slot the guest itself carries (placement mode in the guest's world), or -1.</summary>
        public int GuestCarries = -1;
        /// <summary>The slot the host accepted a take for and the guest has not picked up locally yet, or -1.</summary>
        public int PendingTake = -1;
        public bool MarkerShown;
        public Vec3 MarkerPos;
        /// <summary>The guest carries the marker (its inventory icon is shown).</summary>
        public bool GuestHasMarker;
        /// <summary>The host accepted the guard's marker take and it was not picked up locally yet.</summary>
        public bool PendingMarkerTake;
        /// <summary>The unit the host accepted the guard's placement at (0 = none).</summary>
        public int PendingMarkerUnit;
    }

    /// <summary>A box lying on the ground in the guest's world.</summary>
    public struct GuestBox
    {
        public Vec3 Pos;
        /// <summary>Seconds since it landed (or was last put at the host's spot).</summary>
        public double For;
    }

    public enum GuardActionKind : byte
    {
        /// <summary>A new delivery: the guest's drone flies it in.</summary>
        ShipPackage,
        /// <summary>A box the guest never saw arrive: put it straight on the ground (at Pos when HasPos).</summary>
        PlacePackage,
        RemovePackage,
        /// <summary>The hacker owns one more sensor: spawn it on its shelf spot in the guest's world.</summary>
        SpawnSensor,
        SensorHome,
        SensorPlace,
        SensorHide,
        /// <summary>The host gave the guard the sensor: pick it up in the guest's world (placement mode).</summary>
        SensorTakeLocal,
        MarkerShow,
        MarkerHide,
        /// <summary>The host gave the guard the marker: pick it up in the guest's world.</summary>
        MarkerTakeLocal,
        /// <summary>The host placed the guard's marker at Unit: place it in the guest's world through the same door.</summary>
        MarkerPlaceLocal,
        /// <summary>The guest's landed box lies far from the host's landed box: put it at the host's spot (Pos).</summary>
        SettlePackage,
    }

    public struct GuardAction
    {
        public GuardActionKind Kind;
        public uint Package;
        public byte Product;
        public bool HasPos;
        public Vec3 Pos;
        public Vec3 Rot;
        public int Slot;
        public byte Location;
        public int Unit;
        /// <summary>The guest's own action is finished by this one (its sound, its placement mode ends).</summary>
        public bool ByGuest;
        /// <summary>The guest carried it and loses it (the host decided otherwise): leave the guest's placement mode.</summary>
        public bool Drop;

        public override string ToString()
        {
            switch (Kind)
            {
                case GuardActionKind.ShipPackage:
                case GuardActionKind.PlacePackage:
                case GuardActionKind.RemovePackage:
                case GuardActionKind.SettlePackage:
                    return Kind + " #" + Package + (ByGuest ? " (guard)" : "");
                case GuardActionKind.MarkerPlaceLocal: return Kind + " unit " + Unit;
                case GuardActionKind.MarkerShow:
                case GuardActionKind.MarkerHide:
                case GuardActionKind.MarkerTakeLocal:
                    return Kind + (Drop ? " (drop)" : "");
                default: return Kind + " " + Slot + (ByGuest ? " (guard)" : "") + (Drop ? " (drop)" : "");
            }
        }
    }

    /// <summary>
    /// Guest side, mode A: the steps that bring the guest's world to the host's guard world. State driven: the guard's own
    /// pick-ups and placements are finished in the guest's world only when a host state shows them (a request result alone
    /// changes nothing, so a state sent before the result can never undo the guard's action). Unit-tested.
    /// </summary>
    public static class GuardWorldPlanner
    {
        /// <param name="full">The first state after a Ready: boxes already on their way are put on the ground, not flown in.</param>
        public static void Plan(GuardWorldState target, GuardWorldView actual, bool full, List<GuardAction> output)
        {
            output.Clear();
            if (target == null) return;
            PlanPackages(target, actual, full, output);
            PlanSensors(target, actual, output);
            PlanMarker(target, actual, output);
        }

        static void PlanPackages(GuardWorldState target, GuardWorldView actual, bool full, List<GuardAction> output)
        {
            var wanted = new HashSet<uint>();
            foreach (PackageInfo p in target.Packages)
            {
                wanted.Add(p.Id);
                if (actual.Packages.Contains(p.Id))
                {
                    // both boxes are down but apart: the guard must find it where the hacker would (decisions R104)
                    GuestBox g;
                    if (p.Landed && actual.Landed.TryGetValue(p.Id, out g) && Deliveries.NeedsSettle(p.Pos, g.Pos, g.For))
                        output.Add(new GuardAction { Kind = GuardActionKind.SettlePackage, Package = p.Id, Product = p.Product, HasPos = true, Pos = p.Pos });
                    continue;
                }
                // a box the host's drone has not taken yet is on its way (not landed), so the guest's drone queues it too
                if (!full && !p.Landed) output.Add(new GuardAction { Kind = GuardActionKind.ShipPackage, Package = p.Id, Product = p.Product });
                else output.Add(new GuardAction { Kind = GuardActionKind.PlacePackage, Package = p.Id, Product = p.Product, HasPos = p.Landed, Pos = p.Pos });
            }
            var gone = new List<uint>();
            foreach (uint id in actual.Packages) if (!wanted.Contains(id)) gone.Add(id);
            gone.Sort();
            foreach (uint id in gone)
                output.Add(new GuardAction { Kind = GuardActionKind.RemovePackage, Package = id, ByGuest = actual.PickedByGuard.Contains(id) });
        }

        static void PlanSensors(GuardWorldState target, GuardWorldView actual, List<GuardAction> output)
        {
            int have = actual.Sensors.Count;
            int need = 0;
            foreach (GuardSensor s in target.Sensors) need = Math.Max(need, s.Slot + 1);
            for (int i = have; i < need; i++) output.Add(new GuardAction { Kind = GuardActionKind.SpawnSensor, Slot = i });
            foreach (GuardSensor s in target.Sensors)
            {
                int i = s.Slot;
                bool known = i < have;
                SensorWhere now = known ? actual.Sensors[i] : SensorWhere.Home; // a fresh spawn stands on its shelf spot
                bool carried = actual.GuestCarries == i;
                switch (s.Where)
                {
                    case SensorWhere.Home:
                        if (carried) output.Add(new GuardAction { Kind = GuardActionKind.SensorHome, Slot = i, ByGuest = true });
                        else if (now != SensorWhere.Home) output.Add(new GuardAction { Kind = GuardActionKind.SensorHome, Slot = i });
                        break;
                    case SensorWhere.Placed:
                        if (carried)
                            output.Add(new GuardAction { Kind = GuardActionKind.SensorPlace, Slot = i, Pos = s.Pos, Rot = s.Rot, Location = s.Location, ByGuest = true });
                        else if (now != SensorWhere.Placed || !known || Vec3.Distance(actual.SensorPos[i], s.Pos) > GuardWorldState.SamePlace)
                            output.Add(new GuardAction { Kind = GuardActionKind.SensorPlace, Slot = i, Pos = s.Pos, Rot = s.Rot, Location = s.Location });
                        break;
                    case SensorWhere.Hacker:
                        if (carried) output.Add(new GuardAction { Kind = GuardActionKind.SensorHide, Slot = i, Drop = true });
                        else if (now == SensorWhere.Home || now == SensorWhere.Placed) output.Add(new GuardAction { Kind = GuardActionKind.SensorHide, Slot = i });
                        break;
                    case SensorWhere.Guard:
                        if (carried) break;
                        if (actual.PendingTake == i && actual.GuestCarries < 0)
                            output.Add(new GuardAction { Kind = GuardActionKind.SensorTakeLocal, Slot = i });
                        else if (now == SensorWhere.Home || now == SensorWhere.Placed)
                            output.Add(new GuardAction { Kind = GuardActionKind.SensorHide, Slot = i });
                        break;
                }
            }
        }

        static void PlanMarker(GuardWorldState target, GuardWorldView actual, List<GuardAction> output)
        {
            bool has = actual.GuestHasMarker;
            switch (target.Marker)
            {
                case MarkerWhere.Placed:
                    if (has && actual.PendingMarkerUnit > 0 && actual.PendingMarkerUnit == target.MarkerUnit)
                        output.Add(new GuardAction { Kind = GuardActionKind.MarkerPlaceLocal, Unit = target.MarkerUnit, Pos = target.MarkerPos, Rot = target.MarkerRot });
                    else if (has || !actual.MarkerShown || Vec3.Distance(actual.MarkerPos, target.MarkerPos) > GuardWorldState.SamePlace)
                        output.Add(new GuardAction { Kind = GuardActionKind.MarkerShow, Pos = target.MarkerPos, Rot = target.MarkerRot, Drop = has });
                    break;
                case MarkerWhere.Guard:
                    if (has) break;
                    if (actual.PendingMarkerTake) output.Add(new GuardAction { Kind = GuardActionKind.MarkerTakeLocal });
                    else if (actual.MarkerShown) output.Add(new GuardAction { Kind = GuardActionKind.MarkerHide });
                    break;
                default:
                    if (has || actual.MarkerShown) output.Add(new GuardAction { Kind = GuardActionKind.MarkerHide, Drop = has });
                    break;
            }
        }
    }
}
