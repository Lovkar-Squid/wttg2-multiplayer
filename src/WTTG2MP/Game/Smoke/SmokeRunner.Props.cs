using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Game.Modes.Operator;
using WTTG2MP.Game.Modes.Operator.Anomalies;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "props" (one instance, "Operator + anomalies" step 1, decisions R60): starts an isolated New Game and measures
    /// what an anomaly can use. Every renderer of the apartment scene (path, area, size, static batching, mesh, materials and
    /// whether their shader has a colour, collider, animator, DistanceLOD group); per default camera an ID-colour render
    /// (every renderer drawn in its own flat colour) gives each renderer's visible pixels; door leaves; every building lamp
    /// with the brightness change its loss makes on the cameras that see it; free floor spots per area with the cameras that
    /// see a person standing there. Writes BepInEx/wttg2mp/prop-survey.txt and a proposed table
    /// (anomaly-props-proposed.txt) that the builder curates into Core/Config/AnomalyProps.cs, and checks the curated table
    /// against the world. Also the plan's spike: a render-scoped hide on the main camera (onPreCull/onPostRender).
    /// </summary>
    internal sealed partial class SmokeRunner
    {
        const int IdW = 256, IdH = 144;
        /// <summary>0.4 % of a 256x144 frame (the plan's minimum for a listed camera).</summary>
        const int MinPixels = 148;
        /// <summary>The curated table's floor: 100 px (0.27 %), about 80x50 px of the big view at 1080p (decisions R61).</summary>
        const int CuratedPixels = 100;

        sealed class PropRow
        {
            public int Id;
            public Renderer R;
            public string Path, Area, Mesh, Materials;
            public float Size;
            public Vector3 Center;
            public bool Batched, Collider, Animator, NonStatic, ColorProp;
            /// <summary>Where a proxy's mesh comes from: "own" (not batched), "collider" (its own MeshCollider), "named" (the mesh asset of the same name), "" (only hiding).</summary>
            public string Copy = "";
            public string Lod = "";
            public int[] Pixels;
        }

        IEnumerator PropsSurvey()
        {
            CommonFacts();
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.TitleReady, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("title_ready", ok, null);
            if (!ok) yield break;
            report.Add("auto_new_game_started", GameBridge.StartIsolatedNewGame(false, "smoke props"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("live", ok, null);
            if (!ok) yield break;
            IEnumerator d = Delay(6f);
            while (d.MoveNext()) yield return null;

            Camera main;
            CameraManager.Get(CAMERA_ID.MAIN, out main);
            List<AnchorSpec> cams = CameraTable.Defaults();
            var rig = new FeedRig();
            rig.Build(cams, main, null, long.MaxValue);
            var sb = new StringBuilder();

            // ---- every renderer
            var rows = new List<PropRow>();
            var lodOf = new Dictionary<Renderer, string>();
            foreach (DistanceLOD lod in UnityEngine.Object.FindObjectsOfType<DistanceLOD>())
                foreach (Renderer r in Traverse.Create(lod).Field<Renderer[]>("renderers").Value ?? new Renderer[0])
                    if (r != null) lodOf[r] = lod.name;
            foreach (Renderer r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (r == null || !r.gameObject.scene.IsValid() || r.gameObject.scene.name != "apartment" || !r.gameObject.activeInHierarchy) continue;
                var row = new PropRow { Id = rows.Count + 1, R = r, Path = PropResolver.PathOf(r.transform) };
                Bounds b = r.bounds;
                row.Center = b.center;
                row.Size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
                BuildingArea area = BuildingModel.AreaAt(b.center.x, b.center.y, b.center.z);
                row.Area = area != null ? area.Id : "";
                var mf = r.GetComponent<MeshFilter>();
                row.Mesh = mf != null && mf.sharedMesh != null ? mf.sharedMesh.name : r.GetType().Name;
                row.Batched = r.isPartOfStaticBatch || row.Mesh.StartsWith("Combined Mesh", StringComparison.Ordinal);
                var mats = new List<string>();
                bool colour = true;
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null) continue;
                    mats.Add(m.name + "[" + (m.shader != null ? m.shader.name : "?") + "]");
                    if (!m.HasProperty("_Color")) colour = false;
                }
                row.Materials = string.Join(", ", mats.ToArray());
                row.ColorProp = colour && mats.Count > 0;
                row.Collider = r.GetComponentInParent<Collider>() != null;
                row.Animator = r.GetComponentInParent<Animator>() != null;
                row.NonStatic = row.Path.IndexOf("NonStatic", StringComparison.Ordinal) >= 0;
                string lodName;
                if (lodOf.TryGetValue(r, out lodName)) row.Lod = lodName;
                row.Pixels = new int[cams.Count];
                row.Copy = PropResolver.CopySource(r);
                rows.Add(row);
            }
            report.Fact("renderers", rows.Count);
            BatchProbe(rows);
            report.Add("renderers_found", rows.Count > 300, rows.Count + " renderers in the apartment scene");

            // ---- ID render per default camera
            Shader unlit = Shader.Find("Unlit/Color");
            report.Add("unlit_shader", unlit != null, "Unlit/Color for the ID render and the figure");
            if (unlit == null) yield break;
            var idMats = new Material[rows.Count + 1];
            for (int k = 1; k <= rows.Count; k++)
            {
                idMats[k] = new Material(unlit) { hideFlags = HideFlags.HideAndDontSave };
                idMats[k].color = IdColor(k).gamma; // linear space: the colour lands in a linear target as written
            }
            var rt = new RenderTexture(IdW, IdH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { antiAliasing = 1 };
            rt.Create();
            var tex = new Texture2D(IdW, IdH, TextureFormat.RGBA32, false, true);
            var saved = new Material[rows.Count][];
            bool fog = RenderSettings.fog;
            string idDir = Path.Combine(Plugin.DataDir, "props");
            Directory.CreateDirectory(idDir);
            for (int c = 0; c < cams.Count; c++)
            {
                int cam = c;
                rig.RenderCustom(cam, rt, camera =>
                {
                    RenderSettings.fog = false;
                    camera.renderingPath = RenderingPath.Forward;
                    camera.clearFlags = CameraClearFlags.SolidColor;
                    camera.backgroundColor = Color.black;
                    for (int k = 0; k < rows.Count; k++)
                    {
                        Renderer r = rows[k].R;
                        if (r == null) continue;
                        saved[k] = r.sharedMaterials;
                        var arr = new Material[Mathf.Max(1, saved[k].Length)];
                        for (int m = 0; m < arr.Length; m++) arr[m] = idMats[k + 1];
                        r.sharedMaterials = arr;
                    }
                }, camera =>
                {
                    for (int k = 0; k < rows.Count; k++)
                        if (rows[k].R != null && saved[k] != null) rows[k].R.sharedMaterials = saved[k];
                    RenderSettings.fog = fog;
                });
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, IdW, IdH), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                if (c < 9) File.WriteAllBytes(Path.Combine(idDir, "id-" + c.ToString("00") + ".png"), ImageConversion.EncodeToPNG(tex));
                foreach (Color32 px in tex.GetPixels32())
                {
                    int id = DecodeId(px);
                    if (id > 0 && id <= rows.Count) rows[id - 1].Pixels[cam]++;
                }
                yield return null;
            }

            // ---- lamps of the building (never the apartment's or corridor 8's: the hacker's switches and breaker)
            var lampLines = new StringBuilder();
            var lamps = new List<KeyValuePair<Light, string>>();
            int lampCount = 0, lampMeasured = 0;
            foreach (Light l in Resources.FindObjectsOfTypeAll<Light>())
            {
                if (l == null || !l.gameObject.scene.IsValid() || l.gameObject.scene.name != "apartment" || !l.gameObject.activeInHierarchy) continue;
                if (l.type == LightType.Directional) continue;
                Vector3 p = l.transform.position;
                BuildingArea area = BuildingModel.AreaAt(p.x, p.y, p.z);
                string a = area != null ? area.Id : "";
                if (a == "" || a == "apartment" || a == "bathroom" || a == "hall8" || a == "balcony") continue;
                if (PathOf(l.transform).IndexOf("EnemyPool", StringComparison.Ordinal) >= 0) continue;
                lampCount++;
                var seen = new List<string>();
                float best = 0f;
                for (int c = 0; c < cams.Count; c++)
                {
                    AnchorSpec ac = cams[c];
                    BuildingArea camArea = BuildingModel.AreaAt(ac.X, ac.Y, ac.Z);
                    if ((camArea == null || camArea.Id != a) && (CameraAnchors.Position(ac) - p).magnitude > 14f) continue;
                    float on = MeanOf(rig, c, rt, tex, null), off = MeanOf(rig, c, rt, tex, l);
                    float delta = on - off;
                    if (delta >= 0.004f) seen.Add(ac.Name);
                    best = Mathf.Max(best, delta);
                }
                if (seen.Count > 0) lampMeasured++;
                lamps.Add(new KeyValuePair<Light, string>(l, a));
                lampLines.Append("lamp ").Append(PropResolver.PathOf(l.transform)).Append(" area ").Append(a).Append(" at ").Append(V(p)).Append(' ').Append(l.type)
                    .Append(" intensity ").Append(l.intensity.ToString("0.00", Inv)).Append(" range ").Append(l.range.ToString("0.0", Inv))
                    .Append(" best delta ").Append(best.ToString("0.0000", Inv)).Append(" cams ").Append(string.Join("|", seen.ToArray())).Append('\n');
                if (lampCount % 4 == 0) yield return null;
            }
            report.Fact("lamps", lampCount + " building lamps, " + lampMeasured + " with a measurable loss on a camera");

            // ---- spots: free floor where a person could stand, seen by a camera
            var spotLines = new StringBuilder();
            var spots = new List<KeyValuePair<string, Vector3>>();
            var spotCams = new List<string[]>();
            int mask = ~((1 << LayerMask.NameToLayer("Player")) | (1 << LayerMask.NameToLayer("Ignore Raycast")));
            foreach (BuildingArea area in BuildingModel.Areas)
            {
                var cands = new List<KeyValuePair<Vector3, string[]>>();
                float floorY = area.MinY + 0.5f;
                for (float x = area.MinX + 0.4f; x < area.MaxX - 0.4f; x += 0.5f)
                    for (float z = area.MinZ + 0.4f; z < area.MaxZ - 0.4f; z += 0.5f)
                    {
                        float top = area.Id == "stairwell" || area.Id == "street" || area.Id == "balcony" ? area.MaxY : Mathf.Min(area.MaxY, floorY + 2.8f);
                        RaycastHit hit;
                        if (!Physics.Raycast(new Vector3(x, top, z), Vector3.down, out hit, top - area.MinY + 0.5f, mask, QueryTriggerInteraction.Ignore)) continue;
                        if (hit.normal.y < 0.9f) continue;
                        if (area.Id != "stairwell" && area.Id != "balcony" && Mathf.Abs(hit.point.y - floorY) > 0.35f) continue;
                        Vector3 f = hit.point;
                        if (Physics.CheckCapsule(f + Vector3.up * 0.4f, f + Vector3.up * 1.6f, 0.3f, mask, QueryTriggerInteraction.Ignore)) continue;
                        var seenBy = new List<string>();
                        foreach (AnchorSpec ac in cams)
                            if (SeesPerson(ac, f, mask)) seenBy.Add(ac.Name);
                        if (seenBy.Count > 0) cands.Add(new KeyValuePair<Vector3, string[]>(f, seenBy.ToArray()));
                    }
                // up to 6 spots per area, spread out (farthest point sampling)
                var picked = new List<KeyValuePair<Vector3, string[]>>();
                while (picked.Count < 6 && cands.Count > 0)
                {
                    int bestI = 0;
                    float bestD = -1f;
                    for (int i = 0; i < cands.Count; i++)
                    {
                        float dmin = float.MaxValue;
                        foreach (var pk in picked) dmin = Mathf.Min(dmin, (pk.Key - cands[i].Key).magnitude);
                        if (picked.Count == 0) dmin = cands[i].Value.Length; // the first: the most seen
                        if (dmin > bestD)
                        {
                            bestD = dmin;
                            bestI = i;
                        }
                    }
                    if (picked.Count > 0 && bestD < 1.2f) break;
                    picked.Add(cands[bestI]);
                    cands.RemoveAt(bestI);
                }
                foreach (var pk in picked)
                {
                    spots.Add(new KeyValuePair<string, Vector3>(area.Id, pk.Key));
                    spotCams.Add(pk.Value);
                    spotLines.Append("spot ").Append(area.Id).Append(' ').Append(V(pk.Key)).Append(" cams ").Append(string.Join("|", pk.Value)).Append('\n');
                }
                yield return null;
            }
            report.Fact("spots", spots.Count);

            // ---- the dump
            sb.Append("# prop survey ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm", Inv)).Append(", ").Append(rows.Count).Append(" renderers, ").Append(cams.Count).Append(" cameras\n");
            sb.Append("# cameras: ");
            for (int c = 0; c < cams.Count; c++) sb.Append(c).Append('=').Append(cams[c].Name).Append(c + 1 < cams.Count ? ", " : "\n");
            foreach (PropRow r in rows)
            {
                int total = 0;
                var seen = new List<string>();
                for (int c = 0; c < cams.Count; c++)
                {
                    total += r.Pixels[c];
                    if (r.Pixels[c] > 0) seen.Add(c + ":" + r.Pixels[c]);
                }
                if (total == 0 && r.Size < 0.25f) continue;
                sb.Append(r.Path).Append(" | area ").Append(r.Area).Append(" | size ").Append(r.Size.ToString("0.00", Inv)).Append(" | ").Append(V(r.Center))
                    .Append(r.Batched ? " | BATCHED" : "").Append(r.Copy.Length > 0 ? " | copy " + r.Copy : " | no copy").Append(" | mesh ").Append(r.Mesh).Append(" | ").Append(r.Materials).Append(r.ColorProp ? "" : " | NO _Color")
                    .Append(r.Collider ? " | collider" : "").Append(r.Animator ? " | animator" : "").Append(r.NonStatic ? " | NonStatic" : "")
                    .Append(r.Lod.Length > 0 ? " | lod " + r.Lod : "").Append(" | px ").Append(string.Join(" ", seen.ToArray())).Append('\n');
            }
            sb.Append("\n# lamps\n").Append(lampLines).Append("\n# spots\n").Append(spotLines);
            File.WriteAllText(Path.Combine(Plugin.DataDir, "prop-survey.txt"), sb.ToString());

            // ---- the proposed table
            var prop = new StringBuilder();
            var perArea = new Dictionary<string, int>();
            var sorted = new List<PropRow>(rows);
            sorted.Sort((a, b) => Sum(b.Pixels).CompareTo(Sum(a.Pixels)));
            foreach (PropRow r in sorted)
            {
                if (r.Area.Length == 0 || r.Size < 0.25f || r.Size > 3.2f || BoringName(r.Path) || !(r.R is MeshRenderer)) continue;
                if (r.Path.IndexOf("EnemyPool", StringComparison.Ordinal) >= 0) continue;
                string[] seen = CamsWith(r.Pixels, cams, MinPixels);
                if (seen.Length == 0) continue;
                bool door = r.Path.IndexOf("door", StringComparison.OrdinalIgnoreCase) >= 0;
                int n;
                perArea.TryGetValue(r.Area + (door ? ":door" : ""), out n);
                if (n >= 25) continue;
                perArea[r.Area + (door ? ":door" : "")] = n + 1;
                prop.Append("                T(\"").Append(r.Area).Append('.').Append(Short(r.Path)).Append("\", TargetKind.").Append(door ? "Door" : "Prop").Append(", \"").Append(r.Area).Append("\", \"")
                    .Append(r.Path).Append("\", ").Append(F(r.Size)).Append(", ").Append(r.Copy.Length == 0 ? "true" : "false").Append(", ")
                    .Append(F(r.Center.x)).Append(", ").Append(F(r.Center.y)).Append(", ").Append(F(r.Center.z));
                foreach (string c in seen) prop.Append(", \"").Append(c).Append('"');
                prop.Append("), // px ").Append(Sum(r.Pixels)).Append(" copy ").Append(r.Copy.Length > 0 ? r.Copy : "none").Append(r.ColorProp ? "" : " no _Color").Append('\n');
            }
            prop.Append("\n// lamps: see prop-survey.txt (best delta >= 0.004)\n");
            for (int i = 0; i < spots.Count; i++)
            {
                Vector3 p = spots[i].Value;
                prop.Append("                T(\"").Append(spots[i].Key).Append(".spot").Append(i).Append("\", TargetKind.Spot, \"").Append(spots[i].Key).Append("\", \"\", 0.5f, false, ")
                    .Append(F(p.x)).Append(", ").Append(F(p.y)).Append(", ").Append(F(p.z));
                foreach (string c in spotCams[i]) prop.Append(", \"").Append(c).Append('"');
                prop.Append("),\n");
            }
            File.WriteAllText(Path.Combine(Plugin.DataDir, "anomaly-props-proposed.txt"), prop.ToString());

            // ---- the curated table against this world
            IEnumerator check = CheckCuratedTable(rig, cams, rows);
            while (check.MoveNext()) yield return null;

            // ---- the spike: a render-scoped hide on the main camera
            IEnumerator spike = MainCameraSpike(main, cams, rows);
            while (spike.MoveNext()) yield return null;

            rig.Destroy();
            foreach (Material m in idMats) if (m != null) UnityEngine.Object.Destroy(m);
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            UnityEngine.Object.Destroy(tex);
            report.Add("survey_written", true, "prop-survey.txt, anomaly-props-proposed.txt");
        }

        /// <summary>The curated targets resolve and their cameras see them (plan "Smoke props").</summary>
        IEnumerator CheckCuratedTable(FeedRig rig, List<AnchorSpec> cams, List<PropRow> rows)
        {
            List<AnomalyTarget> table = AnomalyProps.Targets();
            if (table.Count == 0)
            {
                report.Fact("curated_table", "empty (first survey run)");
                yield break;
            }
            var byPath = new Dictionary<Renderer, PropRow>();
            foreach (PropRow r in rows) byPath[r.R] = r;
            var areas = new Dictionary<string, int>();
            var missing = new List<string>();
            var unseen = new List<string>();
            int props = 0, doors = 0, lampsOk = 0, spotsN = 0;
            foreach (AnomalyTarget t in table)
            {
                if (t.Kind == TargetKind.Spot)
                {
                    spotsN++;
                    continue;
                }
                GameObject go = PropResolver.Find(t.Path);
                if (go == null)
                {
                    missing.Add(t.Key);
                    continue;
                }
                if (t.Kind == TargetKind.Lamp)
                {
                    if (go.GetComponent<Light>() != null) lampsOk++;
                    else missing.Add(t.Key + " (no light)");
                    continue;
                }
                int px = 0;
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
                {
                    PropRow row;
                    if (!byPath.TryGetValue(r, out row)) continue;
                    foreach (string c in t.Cameras)
                    {
                        int ci = cams.FindIndex(a => a.Name == c);
                        if (ci >= 0) px = Mathf.Max(px, row.Pixels[ci]);
                    }
                }
                if (px < CuratedPixels) unseen.Add(t.Key + " (" + px + " px)");
                if (t.Kind == TargetKind.Door) doors++;
                else
                {
                    props++;
                    int n;
                    areas.TryGetValue(t.Area, out n);
                    areas[t.Area] = n + 1;
                }
            }
            int rich = 0;
            foreach (KeyValuePair<string, int> kv in areas) if (kv.Value >= 8) rich++;
            report.Fact("curated_table", props + " props, " + doors + " doors, " + lampsOk + " lamps, " + spotsN + " spots");
            report.Add("curated_targets_resolve", missing.Count == 0, missing.Count == 0 ? table.Count + " targets" : "missing: " + string.Join(", ", missing.ToArray()));
            report.Add("curated_cameras_see_their_props", unseen.Count == 0, unseen.Count == 0 ? "each prop or door is seen by a listed camera (>= " + CuratedPixels + " px of 36864)" : string.Join(", ", unseen.ToArray()));
            // The plan asked for six areas with eight props; the building has four (the corridors are empty, decisions R61).
            report.Add("areas_with_8_props", rich >= 4, rich + " areas with >= 8 props (the real building: apartment, bathroom, lobby, dead drop room)");
            yield return null;
        }

        /// <summary>
        /// The plan's step 1 spike: the main camera renders once normally and once with the biggest prop of camera 1 hidden by an
        /// onPreCull/onPostRender pair; the picture must differ and the renderer must be enabled again right after.
        /// </summary>
        IEnumerator MainCameraSpike(Camera main, List<AnchorSpec> cams, List<PropRow> rows)
        {
            PropRow target = null;
            foreach (PropRow r in rows)
                if (!r.Batched && r.Size >= 0.3f && r.Size < 2.5f && !BoringName(r.Path) && (target == null || r.Pixels[0] > target.Pixels[0])) target = r;
            if (target == null || main == null)
            {
                report.Add("spike_render_scoped_hide", false, "no prop or no main camera");
                yield break;
            }
            Transform t = main.transform;
            Transform parent = t.parent;
            Vector3 pos = t.position;
            Quaternion rot = t.rotation;
            float fov = main.fieldOfView;
            var rt = new RenderTexture(IdW, IdH, 24, RenderTextureFormat.ARGB32);
            rt.Create();
            Texture2D a = null, b = null;
            bool enabledDuring = true, hidden = false;
            Camera.CameraCallback pre = c =>
            {
                if (c != main) return;
                hidden = true;
                target.R.enabled = false;
            };
            Camera.CameraCallback post = c =>
            {
                if (c != main || !hidden) return;
                target.R.enabled = true;
                hidden = false;
            };
            float t0 = Time.realtimeSinceStartup;
            try
            {
                t.SetParent(null, true);
                t.position = CameraAnchors.Position(cams[0]);
                t.rotation = CameraAnchors.Rotation(cams[0]);
                main.fieldOfView = cams[0].Fov;
                bool was = target.R.enabled;
                target.R.enabled = true;
                main.targetTexture = rt;
                main.Render();
                a = Grab(rt);
                Camera.onPreCull += pre;
                Camera.onPostRender += post;
                main.Render();
                Camera.onPreCull -= pre;
                Camera.onPostRender -= post;
                enabledDuring = target.R.enabled;
                b = Grab(rt);
                target.R.enabled = was;
            }
            finally
            {
                Camera.onPreCull -= pre;
                Camera.onPostRender -= post;
                main.targetTexture = null;
                t.SetParent(parent, true);
                t.position = pos;
                t.rotation = rot;
                main.fieldOfView = fov;
            }
            float ms = (Time.realtimeSinceStartup - t0) * 1000f;
            int diff = 0;
            if (a != null && b != null)
            {
                Color32[] pa = a.GetPixels32(), pb = b.GetPixels32();
                for (int i = 0; i < pa.Length; i++)
                    if (Mathf.Abs(pa[i].r - pb[i].r) + Mathf.Abs(pa[i].g - pb[i].g) + Mathf.Abs(pa[i].b - pb[i].b) > 24) diff++;
                File.WriteAllBytes(Path.Combine(Path.Combine(Plugin.DataDir, "props"), "spike-before.png"), ImageConversion.EncodeToPNG(a));
                File.WriteAllBytes(Path.Combine(Path.Combine(Plugin.DataDir, "props"), "spike-after.png"), ImageConversion.EncodeToPNG(b));
                UnityEngine.Object.Destroy(a);
                UnityEngine.Object.Destroy(b);
            }
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            yield return null;
            report.Add("spike_render_scoped_hide", diff > 50 && enabledDuring, target.Path + ": " + diff + " pixels differ (id px " + target.Pixels[0] + "), renderer enabled again right after: " + enabledDuring
                + ", two main-camera renders " + ms.ToString("0.0", Inv) + " ms (deferred + PPv2)");
        }

        /// <summary>What a static-batched prop offers for a copy: the combined mesh (readable?), a mesh collider, a mesh asset by name.</summary>
        void BatchProbe(List<PropRow> rows)
        {
            var meshes = new Dictionary<string, Mesh>();
            foreach (Mesh m in Resources.FindObjectsOfTypeAll<Mesh>()) if (m != null && !meshes.ContainsKey(m.name)) meshes[m.name] = m;
            report.Fact("batch.meshes_in_memory", meshes.Count);
            int n = 0, readable = 0, colliders = 0, byName = 0;
            foreach (PropRow r in rows)
            {
                if (!r.Batched) continue;
                n++;
                var mf = r.R.GetComponent<MeshFilter>();
                bool read = mf != null && mf.sharedMesh != null && mf.sharedMesh.isReadable;
                if (read) readable++;
                var mc = r.R.GetComponent<MeshCollider>();
                if (mc != null && mc.sharedMesh != null && !mc.sharedMesh.name.StartsWith("Combined", StringComparison.Ordinal)) colliders++;
                string leaf = r.R.name;
                if (meshes.ContainsKey(leaf)) byName++;
                if (n <= 6)
                    report.Fact("batch.sample." + n, r.Path + ": filter mesh '" + (mf != null && mf.sharedMesh != null ? mf.sharedMesh.name + "' readable " + mf.sharedMesh.isReadable + " submeshes " + mf.sharedMesh.subMeshCount + " verts " + mf.sharedMesh.vertexCount : "none'")
                        + ", collider " + (mc != null && mc.sharedMesh != null ? mc.sharedMesh.name + " readable " + mc.sharedMesh.isReadable : "none") + ", mesh named '" + leaf + "' " + meshes.ContainsKey(leaf));
            }
            report.Fact("batch.summary", n + " batched renderers: combined mesh readable " + readable + ", own mesh collider " + colliders + ", a mesh asset with the object's name " + byName);
        }

        static float MeanOf(FeedRig rig, int c, RenderTexture rt, Texture2D tex, Light off)
        {
            float saved = 0f;
            bool wasOn = false;
            var nrt = new RenderTexture(64, 36, 16, RenderTextureFormat.ARGB32);
            nrt.Create();
            rig.RenderCustom(c, nrt, cam =>
            {
                if (off == null) return;
                saved = off.intensity;
                wasOn = off.enabled;
                off.intensity = 0f;
            }, cam =>
            {
                if (off == null) return;
                off.intensity = saved;
                off.enabled = wasOn;
            });
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = nrt;
            var t = new Texture2D(64, 36, TextureFormat.RGB24, false);
            t.ReadPixels(new Rect(0, 0, 64, 36), 0, 0);
            RenderTexture.active = prev;
            float mean = FeedRig.MeanOf(t.GetPixels32());
            UnityEngine.Object.Destroy(t);
            nrt.Release();
            UnityEngine.Object.Destroy(nrt);
            return mean;
        }

        /// <summary>A person (0.3 m to 1.7 m above the spot) is in the camera's picture and nothing blocks the view.</summary>
        static bool SeesPerson(AnchorSpec ac, Vector3 f, int mask)
        {
            Vector3 cp = CameraAnchors.Position(ac);
            Quaternion rot = CameraAnchors.Rotation(ac);
            float dist = (f - cp).magnitude;
            if (dist > 22f || dist < 1.2f) return false;
            float aspect = 16f / 9f;
            foreach (float h in new[] { 0.3f, 1.0f, 1.6f })
            {
                Vector3 p = f + Vector3.up * h;
                Vector3 local = Quaternion.Inverse(rot) * (p - cp);
                if (local.z <= 0.2f) return false;
                float tanV = Mathf.Tan(ac.Fov * 0.5f * Mathf.Deg2Rad);
                if (Mathf.Abs(local.y / local.z) > tanV * 0.92f || Mathf.Abs(local.x / local.z) > tanV * aspect * 0.92f) return false;
                if (Physics.Linecast(cp, p, mask, QueryTriggerInteraction.Ignore)) return false;
            }
            return true;
        }

        static Color IdColor(int k)
        {
            return new Color((k & 31) * 8 / 255f, ((k >> 5) & 31) * 8 / 255f, ((k >> 10) & 31) * 8 / 255f, 1f);
        }

        static int DecodeId(Color32 c)
        {
            int r = (c.r + 4) / 8, g = (c.g + 4) / 8, b = (c.b + 4) / 8;
            if (Mathf.Abs(c.r - r * 8) > 2 || Mathf.Abs(c.g - g * 8) > 2 || Mathf.Abs(c.b - b * 8) > 2) return 0; // an edge or a blend
            return (r & 31) | ((g & 31) << 5) | ((b & 31) << 10);
        }

        static int Sum(int[] a)
        {
            int s = 0;
            foreach (int v in a) s += v;
            return s;
        }

        static string[] CamsWith(int[] px, List<AnchorSpec> cams, int min)
        {
            var l = new List<string>();
            for (int c = 0; c < cams.Count; c++) if (px[c] >= min) l.Add(cams[c].Name);
            return l.ToArray();
        }

        static readonly string[] Boring = { "wall", "floor", "ceiling", "ceil", "window", "frame", "trim", "baseboard", "base_board", "stair", "step", "rail", "pipe", "beam", "column", "glass", "molding", "moulding", "skirting", "carpet", "rug", "tile", "roof", "building", "backdrop", "terrain", "ground", "road", "sidewalk", "street", "brick", "plane", "quad", "cube", "light", "lamp", "bulb", "collider", "shadow", "decal", "elevator", "vent" };

        static bool BoringName(string path)
        {
            string leaf = path.Substring(path.LastIndexOf('/') + 1).ToLowerInvariant();
            foreach (string b in Boring) if (leaf.Contains(b)) return true;
            return false;
        }

        static string Short(string path)
        {
            string leaf = path.Substring(path.LastIndexOf('/') + 1);
            var sb = new StringBuilder();
            foreach (char ch in leaf) if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            return sb.Length > 0 ? sb.ToString() : "x";
        }

        static string F(float v) { return v.ToString("0.###", Inv) + "f"; }
    }
}
