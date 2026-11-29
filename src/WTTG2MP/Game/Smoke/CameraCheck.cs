using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Config;
using WTTG2MP.Game.Modes.Operator;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Measures where an operator camera sits in the scene's colliders (smokes <c>camaudit</c> and <c>building</c>): an overlap
    /// test for its body and a ray grid through its view, each ray cast once against front faces and once with back faces,
    /// so a ray whose first surface is a back face (the camera stands behind or inside a wall) is counted. The player's
    /// own capsule and triggers are ignored. It also lists the game's DistanceLOD groups whose box is within
    /// <see cref="CameraFit.LodMargin"/> of the spot while the spot does not switch them on (<see cref="ViewLods.Shows"/>).
    /// <see cref="CameraFit"/> judges the numbers.
    /// </summary>
    internal static class CameraCheck
    {
        public const int Cols = 32, Rows = 18;
        const float Reach = 250f;

        public static CameraFit Measure(AnchorSpec a, float aspect)
        {
            var fit = new CameraFit { Name = a.Name };
            Vector3 p = CameraAnchors.Position(a);
            Quaternion r = CameraAnchors.Rotation(a);
            fit.Outdoor = CameraFit.OutdoorAt(p.x, p.y, p.z);
            foreach (DistanceLOD lod in Object.FindObjectsOfType<DistanceLOD>())
            {
                float near = Mathf.Min(ViewLods.BoxDistance(lod, p), ViewLods.BoxDistance(lod, p + Vector3.down));
                if (CameraFit.NearlyShown(near, ViewLods.CullDistance(lod), ViewLods.Shows(lod, p)))
                    fit.LodGaps.Add(ShortPath(lod.transform) + " " + near.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " m");
            }
            foreach (Collider c in Physics.OverlapSphere(p, CameraFit.BodyRadius, ~0, QueryTriggerInteraction.Ignore))
                if (!IsPlayer(c))
                {
                    fit.Inside = true;
                    fit.InsideOf = ShortPath(c.transform);
                    break;
                }

            bool hitBack = Physics.queriesHitBackfaces;
            var distances = new List<float>();
            var back = new Dictionary<string, int>();
            try
            {
                foreach (float[] d in CameraFit.GridDirections(a.Fov, aspect, Cols, Rows))
                {
                    Vector3 dir = r * new Vector3(d[0], d[1], d[2]);
                    Physics.queriesHitBackfaces = false;
                    RaycastHit front;
                    bool hasFront = First(p, dir, out front);
                    Physics.queriesHitBackfaces = true;
                    RaycastHit any;
                    bool hasAny = First(p, dir, out any);
                    fit.Rays++;
                    if (!hasAny)
                    {
                        fit.Escaped++;
                        continue;
                    }
                    if (!hasFront || any.distance < front.distance - 0.01f)
                    {
                        fit.BackFirst++;
                        string n = ShortPath(any.collider.transform);
                        int k;
                        back.TryGetValue(n, out k);
                        back[n] = k + 1;
                        continue;
                    }
                    distances.Add(front.distance);
                    if (front.distance < CameraFit.NearDistance) fit.Near++;
                }
            }
            finally
            {
                Physics.queriesHitBackfaces = hitBack;
            }
            distances.Sort();
            fit.MedianDistance = distances.Count > 0 ? distances[distances.Count / 2] : 0f;
            var names = new List<KeyValuePair<string, int>>(back);
            names.Sort((x, y) => y.Value.CompareTo(x.Value));
            for (int i = 0; i < names.Count && i < 3; i++) fit.BackOf.Add(names[i].Key + " x" + names[i].Value);
            return fit;
        }

        /// <summary>The nearest solid hit along the ray that is not the player.</summary>
        static bool First(Vector3 p, Vector3 dir, out RaycastHit best)
        {
            best = default(RaycastHit);
            bool found = false;
            foreach (RaycastHit h in Physics.RaycastAll(p, dir, Reach, ~0, QueryTriggerInteraction.Ignore))
            {
                if (IsPlayer(h.collider)) continue;
                if (!found || h.distance < best.distance)
                {
                    best = h;
                    found = true;
                }
            }
            return found;
        }

        /// <summary>The last three parts of an object's scene path.</summary>
        public static string ShortPath(Transform t)
        {
            string p = t.name;
            int n = 1;
            for (Transform x = t.parent; x != null && n < 3; x = x.parent, n++) p = x.name + "/" + p;
            return p;
        }

        static bool IsPlayer(Collider c)
        {
            if (c is CharacterController) return true;
            roamController roam = roamController.Ins;
            return roam != null && c.transform.IsChildOf(roam.transform);
        }

        /// <summary>Distances to the first surface in eight horizontal directions, up and down (the room around a spot).</summary>
        public static string Surroundings(Vector3 p)
        {
            var sb = new System.Text.StringBuilder();
            string[] names = { "+z", "+x+z", "+x", "+x-z", "-z", "-x-z", "-x", "-x+z" };
            for (int i = 0; i < 8; i++)
            {
                float yaw = i * 45f * Mathf.Deg2Rad;
                Append(sb, names[i], p, new Vector3(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw)));
            }
            Append(sb, "up", p, Vector3.up);
            Append(sb, "down", p, Vector3.down);
            return sb.ToString();
        }

        static void Append(System.Text.StringBuilder sb, string label, Vector3 p, Vector3 dir)
        {
            RaycastHit h;
            bool hitBack = Physics.queriesHitBackfaces;
            Physics.queriesHitBackfaces = true;
            bool any;
            try
            {
                any = First(p, dir, out h);
            }
            finally
            {
                Physics.queriesHitBackfaces = hitBack;
            }
            sb.Append(label).Append(' ');
            if (any)
                sb.Append(h.distance.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)).Append(Vector3.Dot(h.normal, dir) > 0f ? "(back " : "(").Append(ShortPath(h.collider.transform)).Append(") ");
            else sb.Append("open ");
        }
    }
}
