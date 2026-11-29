using System.Collections.Generic;
using UnityEngine;

namespace WTTG2MP.Game.Modes.Operator
{
    /// <summary>
    /// Which room a point is in, by the game's own LocationVolumes (the bounds the game uses for PLAYER_LOCATION:
    /// collider centre in world space, unscaled collider size), and readable room names.
    /// </summary>
    internal static class Rooms
    {
        public struct Volume
        {
            public PLAYER_LOCATION Location;
            public Bounds Bounds;
        }

        public static List<Volume> ReadVolumes()
        {
            var list = new List<Volume>();
            foreach (LocationVolume v in Object.FindObjectsOfType<LocationVolume>())
            {
                var box = v.GetComponent<BoxCollider>();
                if (box == null) continue;
                list.Add(new Volume { Location = v.Location, Bounds = new Bounds(v.transform.TransformPoint(box.center), box.size) });
            }
            return list;
        }

        /// <summary>The location whose volume contains <paramref name="p"/> (the smallest one if several do), else UNKNOWN.</summary>
        public static PLAYER_LOCATION LocationOf(Vector3 p, List<Volume> volumes)
        {
            PLAYER_LOCATION best = PLAYER_LOCATION.UNKNOWN;
            float bestSize = float.MaxValue;
            foreach (Volume v in volumes)
            {
                if (!v.Bounds.Contains(p)) continue;
                float size = v.Bounds.size.x * v.Bounds.size.y * v.Bounds.size.z;
                if (size < bestSize)
                {
                    bestSize = size;
                    best = v.Location;
                }
            }
            return best;
        }

        public static string Name(PLAYER_LOCATION l)
        {
            switch (l)
            {
                case PLAYER_LOCATION.MAIN_ROON: return "Main room";
                case PLAYER_LOCATION.BATH_ROOM: return "Bathroom";
                case PLAYER_LOCATION.HALL_WAY10: return "Hallway 10";
                case PLAYER_LOCATION.HALL_WAY8: return "Hallway 8";
                case PLAYER_LOCATION.HALL_WAY6: return "Hallway 6";
                case PLAYER_LOCATION.HALL_WAY5: return "Hallway 5";
                case PLAYER_LOCATION.HALL_WAY3: return "Hallway 3";
                case PLAYER_LOCATION.HALL_WAY1: return "Hallway 1";
                case PLAYER_LOCATION.STAIR_WAY: return "Stairwell";
                case PLAYER_LOCATION.MAINTENANCE_ROOM: return "Maintenance room";
                case PLAYER_LOCATION.LOBBY: return "Lobby";
                case PLAYER_LOCATION.OUTSIDE: return "Balcony";
                case PLAYER_LOCATION.DEAD_DROP: return "Dead drop alley";
                case PLAYER_LOCATION.LOBBY_COMPUTER: return "Lobby computer";
                case PLAYER_LOCATION.DEAD_DROP_ROOM: return "Dead drop room";
                default: return "Unknown";
            }
        }

        /// <summary>
        /// A readable label per light switch, the same in both worlds: its room, and when a room has several switches,
        /// the nearest named door ("Main room, by the main door"), numbered if that still repeats.
        /// </summary>
        public static Dictionary<int, string> LightLabels(IDictionary<int, LightTrigger> switches)
        {
            List<Volume> vols = ReadVolumes();
            var doors = new List<KeyValuePair<string, Vector3>>();
            Doors table = LookUp.Doors;
            if (table != null)
            {
                if (table.MainDoor != null) doors.Add(new KeyValuePair<string, Vector3>("main door", table.MainDoor.transform.position));
                if (table.BathroomDoor != null) doors.Add(new KeyValuePair<string, Vector3>("bathroom door", table.BathroomDoor.transform.position));
                if (table.BalconyDoor != null) doors.Add(new KeyValuePair<string, Vector3>("balcony door", table.BalconyDoor.transform.position));
            }
            var room = new Dictionary<int, PLAYER_LOCATION>();
            var perRoom = new Dictionary<PLAYER_LOCATION, int>();
            foreach (KeyValuePair<int, LightTrigger> kv in switches)
            {
                if (kv.Value == null) continue;
                PLAYER_LOCATION l = LocationOf(kv.Value.transform.position, vols);
                room[kv.Key] = l;
                int n;
                perRoom.TryGetValue(l, out n);
                perRoom[l] = n + 1;
            }
            var labels = new Dictionary<int, string>();
            var used = new Dictionary<string, int>();
            var ids = new List<int>(room.Keys);
            ids.Sort();
            foreach (int id in ids)
            {
                string label = Name(room[id]);
                if (perRoom[room[id]] > 1 && doors.Count > 0)
                {
                    Vector3 p = switches[id].transform.position;
                    KeyValuePair<string, Vector3> best = doors[0];
                    foreach (KeyValuePair<string, Vector3> d in doors)
                        if ((d.Value - p).sqrMagnitude < (best.Value - p).sqrMagnitude) best = d;
                    label += ", by the " + best.Key;
                }
                int k;
                used.TryGetValue(label, out k);
                used[label] = k + 1;
                labels[id] = k == 0 ? label : label + " (" + (k + 1) + ")";
            }
            return labels;
        }

        public static string Name(byte location)
        {
            return location <= (byte)PLAYER_LOCATION.DEAD_DROP_ROOM ? Name((PLAYER_LOCATION)location) : "Unknown";
        }

        public static string StateName(byte playerState)
        {
            switch ((PLAYER_STATE)playerState)
            {
                case PLAYER_STATE.ROAMING: return "walking";
                case PLAYER_STATE.DESK: return "at the desk";
                case PLAYER_STATE.COMPUTER: return "at the computer";
                case PLAYER_STATE.WIFI_DONGLE_PLACEMENT: return "placing a wifi dongle";
                case PLAYER_STATE.MOTION_SENSOR_PLACEMENT: return "placing a motion sensor";
                case PLAYER_STATE.REMOTE_VPN_PLACEMENT: return "placing a remote VPN";
                case PLAYER_STATE.PEEPING: return "at the peephole";
                case PLAYER_STATE.HIDING: return "hiding";
                case PLAYER_STATE.LOBBY_COMPUTER: return "at the lobby computer";
                case PLAYER_STATE.STAGING: return "waking up";
                case PLAYER_STATE.BRACE: return "bracing the door";
                default: return "busy";
            }
        }
    }
}
