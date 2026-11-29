using System.Collections.Generic;
using System.Globalization;

namespace WTTG2MP.Core.Config
{
    /// <summary>
    /// What a ray grid through one operator camera's view found in the scene's colliders (measured in the game by
    /// <c>CameraCheck</c>, judged here so the thresholds are unit-tested). A camera fits when its body is clear of every
    /// collider, no surface sits inside the near-clip zone, and almost no ray meets the back of a surface first: the
    /// renderer culls back faces, so a wall seen from behind is invisible and the city backdrop shows where it stands
    /// (the CAM 22 picture of 11 Oct 2026). Two more faults the colliders cannot show: an indoor camera whose rays mostly
    /// hit nothing (a wall with a renderer but no collider, or none at all), and a camera just outside one of the game's
    /// DistanceLOD boxes that its spot does not switch on (the CAM 21 picture: the fire escape culled). Walls with a
    /// renderer and no collider are otherwise out of scope.
    /// </summary>
    public sealed class CameraFit
    {
        /// <summary>
        /// The radius of the camera's body for the overlap test (metres). Not the near plane's reach (its far corners at a
        /// 0.05 m near clip lie 0.10 m from the lens at an 80 degree vertical view and 16:9, 0.12 m at 95 degrees): a camera
        /// tucked into a corner (the desk camera, 0.09 m from the wall behind it) must pass. A surface that really cuts
        /// into the picture is caught by the front rays (<see cref="NearDistance"/>).
        /// </summary>
        public const float BodyRadius = 0.08f;

        /// <summary>A front hit closer than this cuts the picture (the feed's near clip is 0.05 m; this leaves a margin).</summary>
        public const float NearDistance = 0.2f;

        /// <summary>The share of rays that may meet a back face or a too-near surface first (grid noise at seams).</summary>
        public const float MaxBackShare = 0.01f;
        public const float MaxNearShare = 0.01f;

        /// <summary>The share of rays of an indoor camera that may hit nothing (the audit: 0-3 % indoors, 33 % on the balcony).</summary>
        public const float MaxOpenShareIndoors = 0.1f;

        /// <summary>
        /// A DistanceLOD box closer than this (metres) to the camera or the point 1 m below it, whose group that spot does not
        /// switch on: the camera stands just outside an area the game hides by the viewer's distance (the balcony of 0.9.3
        /// stood 0.2 m outside the group "Outside", cull distance 0.1 m).
        /// </summary>
        public const float LodMargin = 1.5f;

        public string Name = "";
        public bool Inside;
        public string InsideOf = "";
        public int Rays;
        public int BackFirst;
        public int Near;
        public int Escaped;
        public float MedianDistance;
        /// <summary>The camera hangs outdoors (the balcony, the street and alley): open sky is expected.</summary>
        public bool Outdoor;

        /// <summary>The DistanceLOD groups the camera stands just outside of (see <see cref="LodMargin"/>).</summary>
        public readonly List<string> LodGaps = new List<string>();

        /// <summary>The colliders whose back faces the rays met first, most often first.</summary>
        public readonly List<string> BackOf = new List<string>();

        public float BackShare { get { return Rays > 0 ? (float)BackFirst / Rays : 0f; } }
        public float NearShare { get { return Rays > 0 ? (float)Near / Rays : 0f; } }
        public float EscapedShare { get { return Rays > 0 ? (float)Escaped / Rays : 0f; } }

        public bool Fits { get { return Problem == null; } }

        /// <summary>Null when the camera fits, else why not.</summary>
        public string Problem
        {
            get
            {
                if (Inside) return "inside geometry (" + InsideOf + ")";
                if (Rays <= 0) return "not measured";
                if (BackShare > MaxBackShare)
                    return "sees through a wall from behind: " + Pct(BackShare) + " of the view" + (BackOf.Count > 0 ? " (" + string.Join(", ", BackOf.ToArray()) + ")" : "");
                if (NearShare > MaxNearShare) return "a surface closer than " + NearDistance.ToString("0.00", CultureInfo.InvariantCulture) + " m: " + Pct(NearShare) + " of the view";
                if (!Outdoor && EscapedShare > MaxOpenShareIndoors) return "an indoor camera whose view hits nothing in " + Pct(EscapedShare) + " (a wall without a collider?)";
                // Indoors the game culls for the hacker's own eyes in the same rooms (the main room camera stands 0.55 m from the
                // balcony's group, as the hacker does), so only an outdoor camera beside a culled box is a fault.
                if (Outdoor && LodGaps.Count > 0) return "just outside an area the game culls by distance: " + string.Join(", ", LodGaps.ToArray());
                return null;
            }
        }

        public string Summary()
        {
            return (Fits ? "fits" : "FAILS: " + Problem) + "; rays " + Rays + ", back first " + Pct(BackShare) + ", near " + Pct(NearShare)
                + ", open " + Pct(EscapedShare) + ", median distance " + MedianDistance.ToString("0.0", CultureInfo.InvariantCulture) + " m";
        }

        /// <summary>
        /// True when a DistanceLOD group <paramref name="distance"/> metres from the camera (or the point below it) stays off
        /// for it although it is that close: not switched on by the spot (<paramref name="shown"/>) and the box nearer than
        /// <see cref="LodMargin"/>; the camera then looks at an area the game culls.
        /// </summary>
        public static bool NearlyShown(float distance, float cullDistance, bool shown)
        {
            return !shown && distance >= cullDistance && distance < LodMargin;
        }

        /// <summary>The camera at this spot hangs outdoors: the balcony, or the street level outside the dead drop room.</summary>
        public static bool OutdoorAt(float x, float y, float z)
        {
            BuildingArea a = BuildingModel.AreaAt(x, y, z);
            return a != null && (a.Lane == MapLane.Outside || (a.Floor == 0 && a.Lane != MapLane.Rooms));
        }

        static string Pct(float f) { return (f * 100f).ToString("0.0", CultureInfo.InvariantCulture) + " %"; }

        /// <summary>The view directions of a <paramref name="cols"/> x <paramref name="rows"/> grid, in camera space (z forward).</summary>
        public static List<float[]> GridDirections(float fovDeg, float aspect, int cols, int rows)
        {
            var list = new List<float[]>();
            double tanY = System.Math.Tan(fovDeg * System.Math.PI / 360.0), tanX = tanY * aspect;
            for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    double u = (c + 0.5) / cols * 2.0 - 1.0, v = (r + 0.5) / rows * 2.0 - 1.0;
                    double x = u * tanX, y = v * tanY, len = System.Math.Sqrt(x * x + y * y + 1.0);
                    list.Add(new[] { (float)(x / len), (float)(y / len), (float)(1.0 / len) });
                }
            return list;
        }
    }
}
