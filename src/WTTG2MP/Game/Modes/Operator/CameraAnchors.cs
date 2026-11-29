using System;
using System.Collections.Generic;
using System.IO;
using BepInEx;
using UnityEngine;
using WTTG2MP.Core.Config;

namespace WTTG2MP.Game.Modes.Operator
{
    /// <summary>
    /// The operator's cameras from BepInEx/config/wttg2mp.cameras.cfg (written with the defaults on first use). The dev
    /// key (F10 by default, config "Debug/CameraPickKey") appends the current view as a new camera so better spots can
    /// be picked in the game: walk there in a normal session, look, press the key, then edit the names in the file.
    /// </summary>
    internal static class CameraAnchors
    {
        public const string FileName = "wttg2mp.cameras.cfg";

        static readonly string Header =
            "WTTG2 Multiplayer: operator cameras (mode Operator), " + CameraTable.FormatMark + ". One camera per line, shown in this order:\n" +
            "Name = x, y, z | pitch, yaw, roll | field of view | floor (1-10, street) | power (breaker, building) | console page\n" +
            "World coordinates of the game's apartment scene. 'breaker' cameras lose their picture in a blackout (the apartment's breaker\n" +
            "also feeds the corridor of floor 8); 'building' cameras stay on. A page holds up to " + AnchorFile.PageSize + " cameras (keys 1-" + AnchorFile.PageSize + ").\n" +
            "The camera pick key (F10, see wttg2mp.cfg) appends the current view. At most " + AnchorFile.MaxAnchors + " cameras. Delete this file to get the defaults back.";

        /// <summary>The defaults (decisions R19 and R37, docs/building-survey.md).</summary>
        public static List<AnchorSpec> Defaults() { return CameraTable.Defaults(); }

        public static string FilePath { get { return Path.Combine(Paths.ConfigPath, FileName); } }

        /// <summary>
        /// Reads the camera file, creating it with the defaults when absent or empty. A file that still holds exactly the nine
        /// defaults of 0.4-0.6 is replaced by the building cameras; a file someone edited is kept (missing floors, power and
        /// pages are taken from the positions), only its untouched lines of the cameras 0.9.4 moved are updated.
        /// </summary>
        public static List<AnchorSpec> Load()
        {
            string path = FilePath;
            List<AnchorSpec> result = null;
            try
            {
                if (File.Exists(path))
                {
                    string text = File.ReadAllText(path);
                    var errors = new List<string>();
                    List<AnchorSpec> list = AnchorFile.Parse(text, errors);
                    foreach (string e in errors) MpLog.Warn(FileName + " " + e);
                    if (text.IndexOf(CameraTable.FormatMark, StringComparison.Ordinal) < 0 && AnchorFile.SameList(list, CameraTable.OldDefaults()))
                    {
                        File.WriteAllText(path, AnchorFile.Format(Defaults(), Header));
                        MpLog.Info(FileName + " had the old nine default cameras: replaced by the " + Defaults().Count + " building cameras");
                    }
                    else if (list.Count > 0)
                    {
                        int moved = CameraTable.Migrate(list);
                        if (moved > 0)
                        {
                            // The rewrite drops comments and the order of a hand-edited file: keep the old one (review camfix L-5).
                            if (!File.Exists(path + ".bak")) File.Copy(path, path + ".bak");
                            File.WriteAllText(path, AnchorFile.Format(list, Header));
                            MpLog.Info(FileName + ": " + moved + " default cameras of 0.9.3 moved or dropped (balcony, maintenance room, street)");
                        }
                        result = list;
                    }
                    else
                    {
                        MpLog.Warn(FileName + " has no valid camera; using the defaults");
                    }
                }
                else
                {
                    File.WriteAllText(path, AnchorFile.Format(Defaults(), Header));
                    MpLog.Info("wrote the default operator cameras to " + path);
                }
            }
            catch (Exception e)
            {
                MpLog.Warn("could not read or write " + path + ": " + e.Message);
            }
            if (result == null) result = Defaults();
            AnchorFile.Complete(result);
            return result;
        }

        /// <summary>Appends the given view as a new camera line and logs it.</summary>
        public static AnchorSpec AppendView(Transform t, float fov)
        {
            Vector3 p = t.position, e = t.eulerAngles;
            var a = new AnchorSpec
            {
                Name = "Picked " + DateTime.Now.ToString("HHmmss"),
                X = p.x, Y = p.y, Z = p.z,
                Pitch = Wrap(e.x), Yaw = Wrap(e.y), Roll = Wrap(e.z),
                Fov = Mathf.Clamp(fov, 10f, 120f),
                Floor = BuildingModel.FloorAt(p.x, p.y, p.z),
                Power = BuildingModel.PowerAt(p.x, p.y, p.z),
                Page = "Picked",
            };
            string line = AnchorFile.FormatLine(a);
            MpLog.Info("camera pick: " + line + " (location " + StateManager.PlayerLocation + ")");
            try
            {
                int count = File.Exists(FilePath) ? AnchorFile.Parse(File.ReadAllText(FilePath), null).Count : Load().Count;
                File.AppendAllText(FilePath, line + "\n");
                if (count >= AnchorFile.MaxAnchors)
                    MpLog.Warn(FileName + " already has " + AnchorFile.MaxAnchors + " cameras: the new line is ignored until you delete or replace one");
            }
            catch (Exception ex)
            {
                MpLog.Warn("could not append to " + FilePath + ": " + ex.Message);
            }
            return a;
        }

        static float Wrap(float deg)
        {
            deg %= 360f;
            if (deg > 180f) deg -= 360f;
            return deg;
        }

        public static Vector3 Position(AnchorSpec a) { return new Vector3(a.X, a.Y, a.Z); }

        public static Quaternion Rotation(AnchorSpec a) { return Quaternion.Euler(a.Pitch, a.Yaw, a.Roll); }
    }
}
