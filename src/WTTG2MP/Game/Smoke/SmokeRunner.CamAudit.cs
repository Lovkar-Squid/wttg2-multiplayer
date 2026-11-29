using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Game.Modes.Operator;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "camaudit" (one instance, camera fixes of 11 Oct 2026): every default camera, and the cameras of
    /// BepInEx/wttg2mp/camaudit-cams.txt after them when that file exists (same format as wttg2mp.cameras.cfg; for trying spots), is
    /// measured against the scene's colliders (<see cref="CameraCheck"/>: inside geometry, a wall seen from behind, a surface
    /// in the near-clip zone) and rendered at 1920x1080 with the lights as they are, and the breaker cameras again with
    /// every switch off (normal and infrared), into BepInEx/wttg2mp/camaudit/. Contact sheets of six cameras each
    /// (sheet-on-N.png, sheet-off-N.png, in list order) and camaudit.txt (the verdict and the distances around each spot)
    /// sit beside them. Fails when a camera does not fit.
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        const int SheetCellW = 640, SheetCellH = 360, SheetCols = 2, SheetRows = 3;

        IEnumerator CameraAudit()
        {
            CommonFacts();
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.TitleReady, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("title_ready", ok, null);
            if (!ok) yield break;
            report.Add("auto_new_game_started", GameBridge.StartIsolatedNewGame(false, "smoke camaudit"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("live", ok, null);
            if (!ok) yield break;
            IEnumerator d = Delay(6f);
            while (d.MoveNext()) yield return null;

            List<AnchorSpec> cams = CameraTable.Defaults();
            string custom = Path.Combine(Plugin.DataDir, "camaudit-cams.txt");
            if (File.Exists(custom))
            {
                var errors = new List<string>();
                List<AnchorSpec> list = AnchorFile.Parse(File.ReadAllText(custom), errors);
                foreach (string e in errors) report.Fact("camaudit_cams_error", e);
                AnchorFile.Complete(list);
                cams.AddRange(list);
            }
            report.Fact("cameras", CameraTable.Defaults().Count + " defaults + " + (cams.Count - CameraTable.Defaults().Count) + " from camaudit-cams.txt");
            try
            {
                report.Fact("door.main", V(LookUp.Doors.MainDoor.transform.position));
                report.Fact("door.balcony", V(LookUp.Doors.BalconyDoor.transform.position));
                report.Fact("door.bathroom", V(LookUp.Doors.BathroomDoor.transform.position));
            }
            catch (System.Exception e)
            {
                report.Fact("doors", e.Message);
            }

            string dir = Path.Combine(Plugin.DataDir, "camaudit");
            Directory.CreateDirectory(dir);
            foreach (string f in Directory.GetFiles(dir, "*.png")) File.Delete(f);
            var text = new StringBuilder();
            var failed = new List<string>();
            for (int i = 0; i < cams.Count; i++)
            {
                CameraFit fit = CameraCheck.Measure(cams[i], 16f / 9f);
                if (!fit.Fits) failed.Add(cams[i].Name);
                text.Append(i.ToString("00")).Append(' ').Append(AnchorFile.FormatLine(cams[i])).Append('\n')
                    .Append("   ").Append(fit.Summary()).Append('\n')
                    .Append("   around: ").Append(CameraCheck.Surroundings(CameraAnchors.Position(cams[i]))).Append('\n');
                report.Fact("fit." + i.ToString("00") + "." + cams[i].Name, fit.Summary());
            }
            report.Add("every_camera_fits_its_space", failed.Count == 0, failed.Count == 0 ? cams.Count + " cameras clear of walls, floors and ceilings"
                : "does not fit: " + string.Join(", ", failed.ToArray()));

            Camera main;
            CameraManager.Get(CAMERA_ID.MAIN, out main);
            var nv = new NightVision();
            nv.Build();
            var rig = new FeedRig();
            rig.Build(cams, main, nv, long.MaxValue);
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1)
                {
                    foreach (LightTrigger t in Object.FindObjectsOfType<LightTrigger>())
                        if (t.LightsAreOn) AccessTools.Method(typeof(LightTrigger), "triggerLights").Invoke(t, null);
                    d = Delay(1.5f);
                    while (d.MoveNext()) yield return null;
                }
                var cells = new List<Texture2D>();
                int sheet = 0;
                for (int i = 0; i < cams.Count; i++)
                {
                    bool breaker = cams[i].PowerOrBuilding == CameraPower.Breaker;
                    if (pass == 1 && !breaker) continue;
                    string tag = (pass == 0 ? "on-" : "off-") + i.ToString("00") + "-" + cams[i].Name.Replace(' ', '_').Replace("(", "").Replace(")", "");
                    SaveTexture(rig.CaptureTexture(i, false, -1, 1920, 1080), Path.Combine(dir, tag + ".png"));
                    if (pass == 1) SaveTexture(rig.CaptureTexture(i, true, -1, 1920, 1080), Path.Combine(dir, tag + "-ir.png"));
                    cells.Add(rig.CaptureTexture(i, pass == 1, -1, SheetCellW, SheetCellH));
                    text.Append(pass == 0 ? "sheet-on-" : "sheet-off-").Append(sheet).Append(" cell ").Append(cells.Count - 1).Append(": ").Append(i.ToString("00")).Append(' ').Append(cams[i].Name).Append('\n');
                    if (cells.Count == SheetCols * SheetRows)
                    {
                        WriteSheet(cells, Path.Combine(dir, (pass == 0 ? "sheet-on-" : "sheet-off-") + sheet + ".png"));
                        sheet++;
                    }
                    yield return null;
                }
                if (cells.Count > 0) WriteSheet(cells, Path.Combine(dir, (pass == 0 ? "sheet-on-" : "sheet-off-") + sheet + ".png"));
            }
            rig.Destroy();
            nv.Destroy();
            File.WriteAllText(Path.Combine(dir, "camaudit.txt"), text.ToString());
            report.Add("cameras_rendered", true, cams.Count + " cameras in " + dir);
        }

        static void SaveTexture(Texture2D tex, string path)
        {
            if (tex == null) return;
            File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex));
            Object.Destroy(tex);
        }

        /// <summary>Lays the cells out left to right, top to bottom (a 2 px gap) and empties the list.</summary>
        static void WriteSheet(List<Texture2D> cells, string path)
        {
            int w = SheetCols * SheetCellW + (SheetCols - 1) * 2, h = SheetRows * SheetCellH + (SheetRows - 1) * 2;
            var sheet = new Texture2D(w, h, TextureFormat.RGB24, false);
            var fill = new Color32[w * h];
            for (int i = 0; i < fill.Length; i++) fill[i] = new Color32(255, 0, 255, 255);
            sheet.SetPixels32(fill);
            for (int k = 0; k < cells.Count; k++)
            {
                int col = k % SheetCols, row = k / SheetCols;
                int x = col * (SheetCellW + 2), y = h - (row + 1) * SheetCellH - row * 2;
                sheet.SetPixels(x, y, SheetCellW, SheetCellH, cells[k].GetPixels());
                Object.Destroy(cells[k]);
            }
            sheet.Apply();
            File.WriteAllBytes(path, ImageConversion.EncodeToPNG(sheet));
            Object.Destroy(sheet);
            cells.Clear();
        }
    }
}
