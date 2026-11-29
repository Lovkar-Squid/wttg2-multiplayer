using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace WTTG2MP.Core.Config
{
    /// <summary>
    /// One operator camera: world position, Euler rotation (degrees), field of view, and where it hangs: its floor (0 = the
    /// street), its power (the apartment's breaker or the building's) and the console page it is shown on.
    /// </summary>
    public sealed class AnchorSpec
    {
        public string Name = "";
        public float X, Y, Z;
        public float Pitch, Yaw, Roll;
        public float Fov = 70f;
        /// <summary>Floor number, 0 = street; -1 = not given (taken from the position by <see cref="AnchorFile.Complete"/>).</summary>
        public int Floor = -1;
        /// <summary>Null = not given (taken from the position).</summary>
        public CameraPower? Power;
        /// <summary>Console page (a group of up to nine cameras); empty = the default page.</summary>
        public string Page = "";

        public AnchorSpec() { }

        public AnchorSpec(string name, float x, float y, float z, float pitch, float yaw, float fov, int floor, CameraPower power, string page)
            : this(name, x, y, z, pitch, yaw, fov)
        {
            Floor = floor;
            Power = power;
            Page = page;
        }

        public CameraPower PowerOrBuilding { get { return Power ?? CameraPower.Building; } }

        public bool SamePlace(AnchorSpec o)
        {
            return o != null && Name == o.Name && Near(X, o.X) && Near(Y, o.Y) && Near(Z, o.Z) && Near(Pitch, o.Pitch) && Near(Yaw, o.Yaw) && Near(Roll, o.Roll) && Near(Fov, o.Fov);
        }

        static bool Near(float a, float b) { return Math.Abs(a - b) < 0.01f; }

        public AnchorSpec(string name, float x, float y, float z, float pitch, float yaw, float fov)
        {
            Name = name;
            X = x;
            Y = y;
            Z = z;
            Pitch = pitch;
            Yaw = yaw;
            Fov = fov;
        }
    }

    /// <summary>
    /// The operator's camera list, BepInEx/config/wttg2mp.cameras.cfg (our own data, picked in the game with the dev
    /// key). One camera per line: <c>Name = x, y, z | pitch, yaw, roll | fov | floor | power | page</c>; the last four
    /// parts are optional (floor: a number or "street"; power: "breaker" or "building"; page: the console page's name).
    /// '#' starts a comment; numbers use a dot. Order in the file = order in the console.
    /// </summary>
    public static class AnchorFile
    {
        /// <summary>At most this many cameras (five console pages of nine).</summary>
        public const int MaxAnchors = 45;
        /// <summary>The console shows one page of up to nine feeds with the keys 1-9.</summary>
        public const int PageSize = 9;
        /// <summary>The page of a camera whose line names none.</summary>
        public const string DefaultPage = "Cameras";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// The camera closest to a point (plan M4: the operator's view cuts to the camera nearest to where the hacker
        /// died). Height counts three times, so a camera on another floor loses against one in the same room; -1 when
        /// there is no camera.
        /// </summary>
        public static int Nearest(IList<AnchorSpec> anchors, float x, float y, float z)
        {
            int best = -1;
            double bestD = double.MaxValue;
            for (int i = 0; anchors != null && i < anchors.Count; i++)
            {
                AnchorSpec a = anchors[i];
                double dx = a.X - x, dy = (a.Y - y) * 3.0, dz = a.Z - z;
                double d = dx * dx + dy * dy + dz * dz;
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
            return best;
        }

        /// <summary>Parses the file; bad lines are skipped and reported in <paramref name="errors"/>.</summary>
        public static List<AnchorSpec> Parse(string text, List<string> errors)
        {
            var list = new List<AnchorSpec>();
            if (string.IsNullOrEmpty(text)) return list;
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int hash = line.IndexOf('#');
                if (hash >= 0) line = line.Substring(0, hash);
                line = line.Trim();
                if (line.Length == 0) continue;
                AnchorSpec a;
                string err;
                if (TryParseLine(line, out a, out err))
                {
                    if (list.Count >= MaxAnchors)
                    {
                        if (errors != null) errors.Add("line " + (i + 1) + ": more than " + MaxAnchors + " cameras, ignored");
                        continue;
                    }
                    list.Add(a);
                }
                else if (errors != null)
                {
                    errors.Add("line " + (i + 1) + ": " + err);
                }
            }
            return list;
        }

        public static bool TryParseLine(string line, out AnchorSpec a, out string error)
        {
            a = null;
            error = null;
            int eq = line.IndexOf('=');
            if (eq <= 0)
            {
                error = "expected 'Name = x, y, z | pitch, yaw, roll | fov | floor | power | page'";
                return false;
            }
            string name = line.Substring(0, eq).Trim();
            string[] parts = line.Substring(eq + 1).Split('|');
            if (name.Length == 0 || name.Length > 32)
            {
                error = "the name must have 1-32 characters";
                return false;
            }
            if (parts.Length < 2 || parts.Length > 6)
            {
                error = "expected position | rotation [| fov [| floor [| power [| page]]]]";
                return false;
            }
            float[] pos, rot;
            if (!TryFloats(parts[0], 3, out pos) || !TryFloats(parts[1], 3, out rot))
            {
                error = "position and rotation need three numbers each";
                return false;
            }
            float fov = 70f;
            if (parts.Length >= 3)
            {
                float[] f;
                if (!TryFloats(parts[2], 1, out f) || f[0] < 10f || f[0] > 120f)
                {
                    error = "the field of view must be a number from 10 to 120";
                    return false;
                }
                fov = f[0];
            }
            a = new AnchorSpec { Name = name, X = pos[0], Y = pos[1], Z = pos[2], Pitch = rot[0], Yaw = rot[1], Roll = rot[2], Fov = fov };
            if (parts.Length >= 4)
            {
                string f = parts[3].Trim().ToLowerInvariant();
                if (f.StartsWith("floor", StringComparison.Ordinal)) f = f.Substring(5).Trim();
                int floor;
                if (f == "street") a.Floor = 0;
                else if (int.TryParse(f, NumberStyles.Integer, Inv, out floor) && floor >= 0 && floor <= BuildingModel.TopFloor) a.Floor = floor;
                else if (f.Length > 0)
                {
                    error = "the floor must be 0-" + BuildingModel.TopFloor + " or 'street'";
                    a = null;
                    return false;
                }
            }
            if (parts.Length >= 5)
            {
                string p = parts[4].Trim().ToLowerInvariant();
                if (p == "breaker") a.Power = CameraPower.Breaker;
                else if (p == "building") a.Power = CameraPower.Building;
                else if (p.Length > 0)
                {
                    error = "the power must be 'breaker' or 'building'";
                    a = null;
                    return false;
                }
            }
            if (parts.Length >= 6)
            {
                string page = parts[5].Trim();
                if (page.Length > 24)
                {
                    error = "the page name must have at most 24 characters";
                    a = null;
                    return false;
                }
                a.Page = page;
            }
            return true;
        }

        /// <summary>Fills what the lines left out: the floor and the power from the position, the default page.</summary>
        public static void Complete(IList<AnchorSpec> anchors)
        {
            foreach (AnchorSpec a in anchors)
            {
                if (a.Floor < 0) a.Floor = BuildingModel.FloorAt(a.X, a.Y, a.Z);
                if (a.Power == null) a.Power = BuildingModel.PowerAt(a.X, a.Y, a.Z);
                if (string.IsNullOrEmpty(a.Page)) a.Page = DefaultPage;
            }
        }

        /// <summary>The same cameras in the same order (names, places, views; floors, power and pages are not compared).</summary>
        public static bool SameList(IList<AnchorSpec> a, IList<AnchorSpec> b)
        {
            if (a == null || b == null || a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (!a[i].SamePlace(b[i])) return false;
            return true;
        }

        static bool TryFloats(string s, int n, out float[] values)
        {
            values = new float[n];
            string[] p = s.Split(',');
            if (p.Length != n) return false;
            for (int i = 0; i < n; i++)
            {
                if (!float.TryParse(p[i].Trim(), NumberStyles.Float, Inv, out values[i])) return false;
                if (float.IsNaN(values[i]) || float.IsInfinity(values[i]) || Math.Abs(values[i]) > 100000f) return false;
            }
            return true;
        }

        public static string FormatLine(AnchorSpec a)
        {
            string line = a.Name + " = " + F(a.X) + ", " + F(a.Y) + ", " + F(a.Z) + " | " + F(a.Pitch) + ", " + F(a.Yaw) + ", " + F(a.Roll) + " | " + F(a.Fov);
            if (a.Floor < 0 && a.Power == null && string.IsNullOrEmpty(a.Page)) return line;
            line += " | " + (a.Floor < 0 ? "" : a.Floor == 0 ? "street" : "floor " + a.Floor);
            line += " | " + (a.Power == null ? "" : a.Power == CameraPower.Breaker ? "breaker" : "building");
            return line + " | " + (a.Page ?? "");
        }

        public static string Format(IList<AnchorSpec> anchors, string header)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrEmpty(header))
                foreach (string h in header.Replace("\r\n", "\n").Split('\n')) sb.Append("# ").Append(h).Append('\n');
            foreach (AnchorSpec a in anchors) sb.Append(FormatLine(a)).Append('\n');
            return sb.ToString();
        }

        static string F(float v)
        {
            return v.ToString("0.###", Inv);
        }
    }
}
