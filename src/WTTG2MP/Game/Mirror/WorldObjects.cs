using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Mirror
{
    /// <summary>
    /// The shared objects of the live world and how to read and drive them. Same code on both sides: the host reads
    /// its world to send it, the guest reads its world to compare it with the host's and performs the mirror actions.
    /// Ids: doors by their <c>LookUp.Doors</c> field name (plan M2), any other DoorTrigger by its rounded position;
    /// light switches by the id the game itself saves them under (LightTrigger.myID = position hash). Both worlds load
    /// the same scenes, so the ids match.
    /// </summary>
    internal sealed class WorldObjects
    {
        static readonly AccessTools.FieldRef<DoorTrigger, bool> DoorOpen = AccessTools.FieldRefAccess<DoorTrigger, bool>("amOpend");
        static readonly AccessTools.FieldRef<DoorTrigger, bool> DoorBusy = AccessTools.FieldRefAccess<DoorTrigger, bool>("amBusy");
        static readonly MethodInfo DoorLockToggle = AccessTools.Method(typeof(DoorTrigger), "rightClickAction");
        static readonly AccessTools.FieldRef<LightTrigger, bool> LightBusy = AccessTools.FieldRefAccess<LightTrigger, bool>("amBusy");
        static readonly AccessTools.FieldRef<LightTrigger, int> LightId = AccessTools.FieldRefAccess<LightTrigger, int>("myID");
        static readonly MethodInfo LightToggle = AccessTools.Method(typeof(LightTrigger), "triggerLights");
        static readonly MethodInfo PowerOffMethod = AccessTools.Method(typeof(PowerBehaviour), "powerOff");
        static readonly AccessTools.FieldRef<TimeKeeper, int> ClockHour = AccessTools.FieldRefAccess<TimeKeeper, int>("gameHour");
        static readonly AccessTools.FieldRef<TimeKeeper, int> ClockMin = AccessTools.FieldRefAccess<TimeKeeper, int>("gameMin");
        static readonly AccessTools.FieldRef<TimeKeeper, float> ClockStamp = AccessTools.FieldRefAccess<TimeKeeper, float>("curTimeStamp");
        static readonly AccessTools.FieldRef<StageManager, bool> StageThreats = AccessTools.FieldRefAccess<StageManager, bool>("threatsActivated");

        readonly Dictionary<string, DoorTrigger> doors = new Dictionary<string, DoorTrigger>(StringComparer.Ordinal);
        readonly Dictionary<int, LightTrigger> lights = new Dictionary<int, LightTrigger>();

        public int DuplicateLightIds { get; private set; }
        public int DuplicateDoorIds { get; private set; }
        public float ScannedAt { get; private set; }
        public IDictionary<string, DoorTrigger> Doors { get { return doors; } }
        public IDictionary<int, LightTrigger> Lights { get { return lights; } }

        public bool Empty { get { return doors.Count == 0 && lights.Count == 0; } }

        public void Clear()
        {
            doors.Clear();
            lights.Clear();
            ScannedAt = 0f;
        }

        /// <summary>Finds every door and light switch of the loaded world.</summary>
        public void Scan()
        {
            doors.Clear();
            lights.Clear();
            DuplicateDoorIds = 0;
            DuplicateLightIds = 0;
            ScannedAt = Time.realtimeSinceStartup;

            var named = new HashSet<DoorTrigger>();
            Doors table = LookUp.Doors;
            if (table != null)
            {
                foreach (FieldInfo f in typeof(Doors).GetFields(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (f.FieldType != typeof(DoorTrigger)) continue;
                    var d = f.GetValue(table) as DoorTrigger;
                    if (d == null) continue;
                    doors[f.Name] = d;
                    named.Add(d);
                }
            }
            foreach (DoorTrigger d in UnityEngine.Object.FindObjectsOfType<DoorTrigger>())
            {
                if (named.Contains(d)) continue;
                string id = PositionId(d.transform.position);
                if (doors.ContainsKey(id))
                {
                    DuplicateDoorIds++;
                    continue;
                }
                doors[id] = d;
            }
            foreach (LightTrigger l in UnityEngine.Object.FindObjectsOfType<LightTrigger>())
            {
                int id = LightId(l);
                if (lights.ContainsKey(id))
                {
                    DuplicateLightIds++;
                    MpLog.Warn("two light switches share the id " + id + "; only the first is mirrored");
                    continue;
                }
                lights[id] = l;
            }
        }

        public static string PositionId(Vector3 p)
        {
            return "door@" + p.x.ToString("0.00", CultureInfo.InvariantCulture) + "," + p.y.ToString("0.00", CultureInfo.InvariantCulture)
                + "," + p.z.ToString("0.00", CultureInfo.InvariantCulture);
        }

        /// <summary>Reads the shared state of the local world. The threat flag is the host's view (see HostWorldSync).</summary>
        public void Read(MirrorObservation obs)
        {
            obs.Clear();
            WorldState s = obs.Actual;
            TimeKeeper tk = GameManager.TimeKeeper;
            if (tk != null)
            {
                s.HasClock = true;
                s.Hour = (byte)Mathf.Clamp(tk.GetCurrentGameHour(), 0, 255);
                s.Minute = (byte)Mathf.Clamp(tk.GetCurrentGameMin(), 0, 255);
            }
            s.PowerOn = EnvironmentManager.PowerState == POWER_STATE.ON;
            PowerBehaviour pb = EnvironmentManager.PowerBehaviour;
            s.PowerLockedOut = pb != null && pb.LockedOut;
            s.EnemyState = (byte)EnemyManager.State;
            StageManager sm = GameManager.StageManager;
            s.ThreatsActivated = sm != null && StageThreats(sm);

            foreach (KeyValuePair<string, DoorTrigger> kv in doors)
            {
                DoorTrigger d = kv.Value;
                if (d == null) continue; // destroyed
                bool open = DoorOpen(d);
                s.Doors[kv.Key] = new DoorState(open, d.Locked);
                if (DoorBusy(d) && !open) obs.BusyDoors.Add(kv.Key);
                if (d.DoorLockable) obs.LockableDoors.Add(kv.Key);
            }
            foreach (KeyValuePair<int, LightTrigger> kv in lights)
            {
                LightTrigger l = kv.Value;
                if (l == null) continue;
                s.Lights[kv.Key] = l.LightsAreOn;
                if (LightBusy(l)) obs.BusyLights.Add(kv.Key);
            }
        }

        /// <summary>Performs one mirror action on the local (guest) world through the game's own methods.</summary>
        public void Perform(MirrorAction a, WorldState target)
        {
            PowerBehaviour pb = EnvironmentManager.PowerBehaviour;
            switch (a.Kind)
            {
                case MirrorActionKind.PowerOn:
                    if (pb == null) throw new InvalidOperationException("no PowerBehaviour");
                    if (a.Breaker) pb.SwitchPowerOn();
                    else pb.ForcePowerOn();
                    break;
                case MirrorActionKind.PowerOff:
                    if (pb == null) throw new InvalidOperationException("no PowerBehaviour");
                    if (a.Quiet) PowerOffMethod.Invoke(pb, new object[] { false });
                    else pb.ForcePowerOff();
                    break;
                case MirrorActionKind.ToggleLight:
                    LightToggle.Invoke(lights[a.LightId], null);
                    break;
                case MirrorActionKind.OpenDoor:
                    DoorTrigger o = doors[a.DoorId];
                    o.LockOutAutoClose = true; // auto-close measures the guest's own camera; the host closes it
                    o.ForceOpenDoor();
                    break;
                case MirrorActionKind.CloseDoor:
                    doors[a.DoorId].ForceDoorClose();
                    break;
                case MirrorActionKind.ToggleLock:
                    DoorLockToggle.Invoke(doors[a.DoorId], null);
                    break;
                case MirrorActionKind.SetClock:
                    SetClock(target.Hour, target.Minute);
                    break;
                case MirrorActionKind.SetLockedOut:
                    if (pb != null) pb.LockedOut = target.PowerLockedOut;
                    break;
                case MirrorActionKind.SetEnemyState:
                    EnemyManager.State = (ENEMY_STATE)target.EnemyState;
                    break;
            }
        }

        /// <summary>What a click on the switch does (LightTrigger.triggerLights).</summary>
        public static void ToggleLight(LightTrigger l) { LightToggle.Invoke(l, null); }

        /// <summary>What a right click on the door does (lock/unlock; needs a closed, idle, lockable door).</summary>
        public static void ToggleLock(DoorTrigger d) { DoorLockToggle.Invoke(d, null); }

        public static bool IsBusy(DoorTrigger d) { return DoorBusy(d); }

        public static bool IsOpen(DoorTrigger d) { return DoorOpen(d); }

        /// <summary>Sets the clock and updates every wall clock, as TimeKeeper does on a minute tick.</summary>
        public static void SetClock(int hour, int minute)
        {
            TimeKeeper tk = GameManager.TimeKeeper;
            if (tk == null) return;
            ClockHour(tk) = hour;
            ClockMin(tk) = minute;
            ClockStamp(tk) = Time.time;
            tk.UpdateClockEvents.Execute(tk.GetCurrentTimeString());
        }
    }
}
