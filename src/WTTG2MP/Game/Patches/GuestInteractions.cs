using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Rules;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Modes.Guard;

namespace WTTG2MP.Game.Patches
{
    /// <summary>
    /// Mode A (plan M5): the guard's clicks on shared things become requests to the host instead of changing the guard's own
    /// world (a door, a light switch, the breaker, a delivered box, a motion sensor, the doll maker's marker); the PC is the
    /// hacker's and stays shut. Each prefix runs the original only when the call is not the guard's (the mirror's own
    /// replays run under <see cref="Replay"/>, and single player, the host and the other modes are untouched). The host-side
    /// postfix keeps a door open while the guard stands in it (the game measures only the local camera).
    /// </summary>
    internal static class GuestInteractions
    {
        /// <summary>True while this process is the guard in a mode A mirror world (set by the plugin).</summary>
        public static Func<bool> Active = () => false;

        static readonly AccessTools.FieldRef<DoorTrigger, bool> DoorBusy = AccessTools.FieldRefAccess<DoorTrigger, bool>("amBusy");
        static readonly AccessTools.FieldRef<DoorTrigger, float> DoorDistance = AccessTools.FieldRefAccess<DoorTrigger, float>("playersCurrentDistance");
        static readonly AccessTools.FieldRef<LightTrigger, bool> LightBusy = AccessTools.FieldRefAccess<LightTrigger, bool>("amBusy");
        static readonly AccessTools.FieldRef<LightTrigger, int> LightId = AccessTools.FieldRefAccess<LightTrigger, int>("myID");

        static readonly Dictionary<string, int> intercepted = new Dictionary<string, int>();

        public static int Intercepted { get; private set; }

        public static int Count(string what)
        {
            int n;
            return intercepted.TryGetValue(what, out n) ? n : 0;
        }

        /// <summary>The guard's world must not do it itself; counts it.</summary>
        static bool Mine(string what)
        {
            if (Replay.Active || !Active()) return false;
            int n;
            intercepted.TryGetValue(what, out n);
            intercepted[what] = n + 1;
            Intercepted++;
            return true;
        }

        static GuardGuest Guard { get { return Plugin.Instance.GuardGuest; } }

        // ------------------------------------------------------------------ guest prefixes

        public static bool DoorLeftClickPrefix(DoorTrigger __instance)
        {
            if (!Mine("door")) return true;
            if (!DoorBusy(__instance)) Guard.RequestDoor(__instance, RemoteAction.DoorUse);
            return false;
        }

        public static bool DoorRightClickPrefix(DoorTrigger __instance)
        {
            if (!Mine("lock")) return true;
            if (!DoorBusy(__instance) && __instance.DoorLockable) Guard.RequestDoor(__instance, RemoteAction.DoorLock);
            return false;
        }

        public static bool LightPrefix(LightTrigger __instance)
        {
            if (!Mine("light")) return true;
            if (!LightBusy(__instance)) Guard.Request(RemoteAction.ToggleLight, LightId(__instance));
            return false;
        }

        public static bool BreakerPrefix()
        {
            if (!Mine("breaker")) return true;
            Guard.Request(RemoteAction.BreakerOn, 0);
            return false;
        }

        /// <summary>The PC (its power button and the switch into it) belongs to the hacker: the guard's world keeps it shut.</summary>
        public static bool PcPrefix()
        {
            if (!Mine("pc")) return true;
            Guard.Notice("The PC is the hacker's: you watch the feed instead (" + Plugin.Instance.Cfg.FeedKey.Value + ")");
            return false;
        }

        public static bool PackagePrefix(ShippedProductObject __instance)
        {
            if (!Mine("box")) return true;
            Guard.RequestBox(__instance);
            return false;
        }

        public static bool SensorTakePrefix(MotionSensorObject __instance)
        {
            if (!Mine("sensor")) return true;
            Guard.RequestSensor(__instance, RemoteAction.SensorTake, Vector3.zero, Vector3.zero);
            return false;
        }

        public static bool SensorPlacePrefix(MotionSensorObject __instance, Vector3 SetPosition, Vector3 SetRotation)
        {
            if (!Mine("sensor")) return true;
            Guard.RequestSensor(__instance, RemoteAction.SensorPlace, SetPosition, SetRotation);
            return false;
        }

        public static bool SensorReturnPrefix()
        {
            if (!Mine("sensor")) return true;
            Guard.RequestSensor(GuardObjects.CarriedSensor(), RemoteAction.SensorReturn, Vector3.zero, Vector3.zero);
            return false;
        }

        public static bool MarkerTakePrefix()
        {
            if (!Mine("marker")) return true;
            Guard.Request(RemoteAction.MarkerTake, 0);
            return false;
        }

        public static bool MarkerPlacePrefix(DollMakerMarkerTrigger __instance)
        {
            if (!Mine("marker")) return true;
            Guard.Request(RemoteAction.MarkerPlace, __instance.UnitNumber);
            return false;
        }

        // ------------------------------------------------------------------ host postfix

        /// <summary>
        /// Host, mode A: DoorTrigger measures how far the local camera is from the door every 0.1 s and closes an open door once
        /// that is more than its close distance (1 m). The guard counts too, so a door does not shut in the guard's face.
        /// </summary>
        public static void DoorDistancePostfix(DoorTrigger __instance)
        {
            if (!GuardHost.Active) return;
            Core.Interp.Vec3 h;
            if (!Plugin.Instance.Ghosts.TryPeerHead(out h)) return;
            float d = (__instance.transform.position - new Vector3(h.X, h.Y, h.Z)).magnitude;
            if (d < DoorDistance(__instance)) DoorDistance(__instance) = d;
        }

        public static void ResetCounters()
        {
            intercepted.Clear();
            Intercepted = 0;
        }
    }
}
