using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace WTTG2MP.Game.Modes.Operator
{
    /// <summary>
    /// Which of the game's DistanceLOD groups a camera at a spot must see. The game switches a group on by the distance of
    /// Camera.main (the hacker's eyes, about 1.7 m above the floor) to the group's box, and the apartment's group also while
    /// the player stands in one of its hot zones (<c>enableForceEnableHotZones</c>). A CCTV camera hangs higher and the hacker's
    /// body stays elsewhere, so a camera just outside a box with a tiny cull distance saw the area switched off: the balcony
    /// was a dark plane under the skyline (CAM 21 of 11 Oct 2026; the group "Outside" has a cull distance of 0.1 m). A group is
    /// on for a camera when the spot or the eye point 1 m below it is within the cull distance, or when a player standing
    /// under the camera would be in one of its hot zones. The big view forces those groups on with the game's own
    /// <c>OverwriteCulling</c> while it stands there; the feeds switch them on for each render (<see cref="FeedRig"/>).
    /// </summary>
    internal sealed class ViewLods
    {
        static readonly AccessTools.FieldRef<DistanceLOD, bool> UsesHotZones = AccessTools.FieldRefAccess<DistanceLOD, bool>("enableForceEnableHotZones");
        static readonly AccessTools.FieldRef<DistanceLOD, HotZoneTrigger[]> HotZones = AccessTools.FieldRefAccess<DistanceLOD, HotZoneTrigger[]>("enableHotZones");
        static readonly AccessTools.FieldRef<DistanceLOD, Bounds> LodBounds = AccessTools.FieldRefAccess<DistanceLOD, Bounds>("bounds");
        static readonly AccessTools.FieldRef<DistanceLOD, float> LodCull = AccessTools.FieldRefAccess<DistanceLOD, float>("cullDistance");

        /// <summary>The heights below the camera that stand for the hacker's eyes and body.</summary>
        static readonly float[] Below = { 0f, 1f, 2f };

        readonly List<DistanceLOD> forced = new List<DistanceLOD>();
        Vector3 at;
        bool standing;

        /// <summary>How many groups the big view holds on.</summary>
        public int Forced { get { return forced.Count; } }

        /// <summary>True when the group must be on for a camera at <paramref name="p"/> (see the class comment).</summary>
        public static bool Shows(DistanceLOD lod, Vector3 p)
        {
            if (lod == null) return false;
            Bounds b = LodBounds(lod);
            float cull = LodCull(lod);
            for (int i = 0; i < 2; i++)
            {
                Vector3 q = p + Vector3.down * Below[i];
                float d = b.Contains(q) ? 0f : (b.ClosestPoint(q) - q).magnitude;
                if (d < cull) return true;
            }
            return ZoneHolds(lod, p);
        }

        /// <summary>The distance from <paramref name="p"/> to the group's box (0 inside).</summary>
        public static float BoxDistance(DistanceLOD lod, Vector3 p)
        {
            Bounds b = LodBounds(lod);
            return b.Contains(p) ? 0f : (b.ClosestPoint(p) - p).magnitude;
        }

        public static float CullDistance(DistanceLOD lod) { return LodCull(lod); }

        /// <summary>True when one of the group's hot zones holds a player standing under the camera.</summary>
        public static bool ZoneHolds(DistanceLOD lod, Vector3 p)
        {
            if (lod == null || !UsesHotZones(lod)) return false;
            foreach (HotZoneTrigger z in HotZones(lod) ?? new HotZoneTrigger[0])
            {
                if (z == null) continue;
                BoxCollider box = z.GetComponent<BoxCollider>();
                if (box == null) continue;
                Vector3 half = box.size * 0.5f;
                foreach (float h in Below)
                {
                    Vector3 local = z.transform.InverseTransformPoint(p + Vector3.down * h) - box.center;
                    if (Mathf.Abs(local.x) <= half.x && Mathf.Abs(local.y) <= half.y && Mathf.Abs(local.z) <= half.z) return true;
                }
            }
            return false;
        }

        /// <summary>The big view stands at <paramref name="p"/>: the groups of that spot on, the others back to the game.</summary>
        public void StandAt(Vector3 p)
        {
            if (standing && p == at) return;
            Release();
            standing = true;
            at = p;
            foreach (DistanceLOD lod in Object.FindObjectsOfType<DistanceLOD>())
                if (!lod.OverwriteCulling && Shows(lod, p))
                {
                    lod.OverwriteCulling = true;
                    forced.Add(lod);
                }
        }

        /// <summary>Gives every forced group back to the game's culling.</summary>
        public void Release()
        {
            foreach (DistanceLOD lod in forced) if (lod != null) lod.OverwriteCulling = false;
            forced.Clear();
            standing = false;
        }
    }
}
