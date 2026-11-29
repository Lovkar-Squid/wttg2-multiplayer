using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Game.Modes.Operator;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "cameras" (one instance, plan M3: anchors picked at runtime): starts an isolated New Game, dumps the room
    /// volumes, doors and light switches with their rooms, proposes a corner camera per operator room (a ray from the
    /// room's centre into each upper corner, the longest free one wins) and renders every proposal and every camera of
    /// wttg2mp.cameras.cfg to PNG files next to the result, twice: as a thumbnail (main camera at the desk) and as the
    /// selected view (main camera moved there first, as the operator console does).
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        static readonly PLAYER_LOCATION[] OperatorRooms =
        {
            PLAYER_LOCATION.MAIN_ROON, PLAYER_LOCATION.BATH_ROOM, PLAYER_LOCATION.HALL_WAY10,
            PLAYER_LOCATION.STAIR_WAY, PLAYER_LOCATION.LOBBY, PLAYER_LOCATION.DEAD_DROP_ROOM,
        };

        IEnumerator CameraDump()
        {
            CommonFacts();
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.TitleReady, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("title_ready", ok, null);
            if (!ok) yield break;
            report.Add("auto_new_game_started", GameBridge.StartIsolatedNewGame(false, "smoke cameras"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("live", ok, null);
            if (!ok) yield break;
            IEnumerator d = Delay(6f);
            while (d.MoveNext()) yield return null;

            List<Rooms.Volume> vols = Rooms.ReadVolumes();
            report.Add("location_volumes_found", vols.Count > 0, vols.Count + " volumes");
            for (int i = 0; i < vols.Count; i++)
                report.Fact("volume." + i, vols[i].Location + " c=" + vols[i].Bounds.center.ToString("F2") + " s=" + vols[i].Bounds.size.ToString("F2"));
            Doors table = LookUp.Doors;
            if (table != null)
                foreach (System.Reflection.FieldInfo f in typeof(Doors).GetFields())
                {
                    var door = f.GetValue(table) as DoorTrigger;
                    if (door != null) report.Fact("door." + f.Name, door.transform.position.ToString("F2") + " fwd=" + door.transform.forward.ToString("F2") + " in " + Rooms.LocationOf(door.transform.position, vols));
                }
            foreach (LightTrigger l in Object.FindObjectsOfType<LightTrigger>())
                report.Fact("switch." + l.transform.position.GetHashCode(), l.transform.position.ToString("F2") + " in " + Rooms.LocationOf(l.transform.position, vols) + (l.LightsAreOn ? " on" : " off"));
            Camera main;
            CameraManager.Get(CAMERA_ID.MAIN, out main);
            report.Fact("main_camera", main.transform.position.ToString("F2") + " rot=" + main.transform.eulerAngles.ToString("F1") + " fov=" + main.fieldOfView + " mask=" + main.cullingMask + " far=" + main.farClipPlane);
            if (roamController.Ins != null) report.Fact("player_root", roamController.Ins.transform.position.ToString("F2"));

            var proposals = new List<AnchorSpec>();
            foreach (PLAYER_LOCATION room in OperatorRooms)
            {
                AnchorSpec a = ProposeAnchor(room, vols);
                if (a == null)
                {
                    report.Fact("proposal." + room, "no volume");
                    continue;
                }
                proposals.Add(a);
                report.Fact("proposal." + room, AnchorFile.FormatLine(a));
            }
            report.Add("a_camera_proposed_for_every_room", proposals.Count == OperatorRooms.Length, proposals.Count + "/" + OperatorRooms.Length);

            List<AnchorSpec> configured = CameraAnchors.Load();
            var all = new List<AnchorSpec>(configured);
            all.AddRange(proposals);
            IEnumerator r2 = RenderAnchors(all, configured.Count, main);
            while (r2.MoveNext()) yield return null;
        }

        /// <summary>A camera high in the corner of the room's largest volume that sees the most of it.</summary>
        static AnchorSpec ProposeAnchor(PLAYER_LOCATION room, List<Rooms.Volume> vols)
        {
            Bounds best = default(Bounds);
            bool found = false;
            foreach (Rooms.Volume v in vols)
            {
                if (v.Location != room) continue;
                if (!found || v.Bounds.size.sqrMagnitude > best.size.sqrMagnitude) best = v.Bounds;
                found = true;
            }
            if (!found) return null;
            int mask = ~((1 << 2) | (1 << 8) | (1 << 12) | (1 << 14) | (1 << 15) | (1 << 16) | (1 << 17));
            Vector3 c = best.center;
            Vector3 eyeTarget = c - new Vector3(0, best.extents.y * 0.4f, 0);
            Vector3 bestPos = c;
            float bestLen = -1f;
            foreach (Vector3 dir in new[] { new Vector3(1, 0.6f, 1), new Vector3(-1, 0.6f, 1), new Vector3(1, 0.6f, -1), new Vector3(-1, 0.6f, -1) })
            {
                Vector3 n = Vector3.Scale(dir, best.extents).normalized;
                float max = Vector3.Scale(dir, best.extents).magnitude;
                RaycastHit hit;
                float len = Physics.Raycast(c, n, out hit, max, mask, QueryTriggerInteraction.Ignore) ? hit.distance : max;
                len = Mathf.Max(0f, len - 0.3f);
                if (len > bestLen)
                {
                    bestLen = len;
                    bestPos = c + n * len;
                }
            }
            Quaternion look = Quaternion.LookRotation(eyeTarget - bestPos, Vector3.up);
            Vector3 e = look.eulerAngles;
            return new AnchorSpec("auto " + Rooms.Name(room), bestPos.x, bestPos.y, bestPos.z, Wrap(e.x), Wrap(e.y), 75f);
        }

        static float Wrap(float d)
        {
            d %= 360f;
            return d > 180f ? d - 360f : d;
        }

        IEnumerator RenderAnchors(List<AnchorSpec> anchors, int configuredCount, Camera main)
        {
            var rig = new FeedRig(480, 270);
            rig.Build(anchors, main, null, long.MaxValue);
            string dir = Path.Combine(Plugin.DataDir, "cameras");
            Directory.CreateDirectory(dir);
            for (int i = 0; i < anchors.Count; i++)
            {
                string tag = (i < configuredCount ? "cfg" : "auto") + i + "-" + anchors[i].Name.Replace(' ', '_');
                int thumb = rig.LitPixels(i, Path.Combine(dir, tag + "-thumb.png"));
                report.Fact("thumb." + tag, thumb + " lit px of " + (480 * 270));
            }

            // As the console does it: the main camera moves to the anchor (LightFadeLOD, audio), then render it.
            Transform parent = main.transform.parent;
            Vector3 pos = main.transform.position;
            Quaternion rot = main.transform.rotation;
            float fov = main.fieldOfView;
            var rt = new RenderTexture(640, 360, 24, RenderTextureFormat.ARGB32);
            rt.Create();
            try
            {
                main.transform.SetParent(null, true);
                for (int i = 0; i < anchors.Count; i++)
                {
                    main.transform.position = CameraAnchors.Position(anchors[i]);
                    main.transform.rotation = CameraAnchors.Rotation(anchors[i]);
                    main.fieldOfView = anchors[i].Fov;
                    IEnumerator d = Delay(0.6f);
                    while (d.MoveNext()) yield return null;
                    string tag = (i < configuredCount ? "cfg" : "auto") + i + "-" + anchors[i].Name.Replace(' ', '_');
                    main.targetTexture = rt;
                    main.Render();
                    main.targetTexture = null;
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
                    tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                    tex.Apply();
                    RenderTexture.active = prev;
                    File.WriteAllBytes(Path.Combine(dir, tag + "-main.png"), ImageConversion.EncodeToPNG(tex));
                    Object.Destroy(tex);
                    report.Fact("main." + tag, "location seen by the game: " + StateManager.PlayerLocation);
                }
            }
            finally
            {
                main.targetTexture = null;
                main.transform.SetParent(parent, true);
                main.transform.position = pos;
                main.transform.rotation = rot;
                main.fieldOfView = fov;
                Object.Destroy(rt);
                rig.Destroy();
            }
            report.Add("anchors_rendered", true, anchors.Count + " cameras rendered to " + dir);
        }
    }
}
