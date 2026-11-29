using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Game.Modes.Operator;

namespace WTTG2MP.Game.Smoke
{
    /// <summary>
    /// Smoke "survey" (one instance, building cameras step 1): starts an isolated New Game and writes
    /// BepInEx/wttg2mp/building-survey.txt with what the loaded world really contains: scenes, render settings, the
    /// location volumes with the renderers and lights inside each, everything built outside the volumes (by 10 m cell),
    /// lights (switchable, on the breaker, culled by DistanceLOD), DistanceLOD groups, doors, teleports, a floor probe per
    /// storey, the stairwell's landings, objects named like an elevator or a street, and the loaded shaders. Then it
    /// renders a probe camera per area (BepInEx/wttg2mp/survey/*.png with lit pixels and mean brightness), once with the
    /// lights as they are and once with every switchable light of the area off.
    /// </summary>
    internal sealed partial class SmokeRunner
    {

        static string V(Vector3 v) { return "(" + v.x.ToString("0.00", Inv) + ", " + v.y.ToString("0.00", Inv) + ", " + v.z.ToString("0.00", Inv) + ")"; }

        static string PathOf(Transform t)
        {
            string p = t.name;
            for (Transform x = t.parent; x != null; x = x.parent) p = x.name + "/" + p;
            return p;
        }

        static bool InScene(Component c)
        {
            return c != null && c.gameObject.hideFlags == HideFlags.None && c.gameObject.scene.IsValid() && c.gameObject.scene.isLoaded;
        }

        IEnumerator Survey()
        {
            CommonFacts();
            bool ok = false;
            IEnumerator w = Wait(() => GameBridge.TitleReady, 120f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("title_ready", ok, null);
            if (!ok) yield break;
            report.Add("auto_new_game_started", GameBridge.StartIsolatedNewGame(false, "smoke survey"), null);
            w = Wait(() => GameBridge.Phase == GamePhase.Live, 240f, r => ok = r);
            while (w.MoveNext()) yield return null;
            report.Add("live", ok, null);
            if (!ok) yield break;
            IEnumerator d = Delay(6f);
            while (d.MoveNext()) yield return null;

            var sb = new StringBuilder();
            List<Rooms.Volume> vols = Rooms.ReadVolumes();
            SurveyWorld(sb, vols);
            string path = Path.Combine(Plugin.DataDir, "building-survey.txt");
            File.WriteAllText(path, sb.ToString());
            report.Add("survey_written", true, path);

            IEnumerator p = SurveyProbes(vols);
            while (p.MoveNext()) yield return null;
            IEnumerator c = SurveyCameras();
            while (c.MoveNext()) yield return null;
        }

        /// <summary>
        /// Every default camera rendered as a thumbnail, normal and infrared, with the lights as they are and again with every
        /// light switch off (BepInEx/wttg2mp/survey-cams/*.png): checks the spots and the night-vision look.
        /// </summary>
        IEnumerator SurveyCameras()
        {
            Camera main;
            CameraManager.Get(CAMERA_ID.MAIN, out main);
            List<AnchorSpec> cams = CameraTable.Defaults();
            var nv = new NightVision();
            nv.Build();
            report.Add("night_vision_available", nv.Available, nv.Problem);
            var rig = new FeedRig();
            rig.Build(cams, main, nv, long.MaxValue);
            string dir = Path.Combine(Plugin.DataDir, "survey-cams");
            Directory.CreateDirectory(dir);
            foreach (string f in Directory.GetFiles(dir, "*.png")) File.Delete(f);
            var lines = new StringBuilder();
            for (int pass = 0; pass < 2; pass++)
            {
                if (pass == 1)
                {
                    int n = 0;
                    foreach (LightTrigger t in UnityEngine.Object.FindObjectsOfType<LightTrigger>())
                        if (t.LightsAreOn)
                        {
                            AccessTools.Method(typeof(LightTrigger), "triggerLights").Invoke(t, null);
                            n++;
                        }
                    report.Fact("survey_switches_turned_off", n);
                    IEnumerator d = Delay(1.5f);
                    while (d.MoveNext()) yield return null;
                }
                for (int i = 0; i < cams.Count; i++)
                {
                    string tag = (pass == 0 ? "on-" : "off-") + i.ToString("00") + "-" + cams[i].Name.Replace(' ', '_').Replace("(", "").Replace(")", "");
                    float mean, irMean;
                    int lit = rig.Capture(i, false, Path.Combine(dir, tag + ".png"), out mean);
                    int irLit = rig.Capture(i, true, Path.Combine(dir, tag + "-ir.png"), out irMean);
                    float probe = rig.ProbeMean(i);
                    lines.Append(tag).Append(": lit ").Append(lit).Append(" mean ").Append(mean.ToString("0.000", Inv)).Append(" probe ").Append(probe.ToString("0.000", Inv))
                        .Append(" | IR lit ").Append(irLit).Append(" mean ").Append(irMean.ToString("0.000", Inv)).Append('\n');
                    report.Fact("cam." + tag, "mean " + mean.ToString("0.000", Inv) + ", probe " + probe.ToString("0.000", Inv) + ", IR mean " + irMean.ToString("0.000", Inv));
                    if (i % 3 == 2) yield return null;
                }
            }
            // The IR chain stage by stage on a dark room, the stairwell and the dark end of the alley.
            var rt = new RenderTexture(FeedRig.Width, FeedRig.Height, 16, RenderTextureFormat.ARGB32);
            rt.Create();
            foreach (int i in new[] { 0, 5, 23 })
            {
                int cam = i;
                rig.RenderStages(cam, rt, (stage, tex) => SavePng(tex, Path.Combine(dir, "stage-" + cam.ToString("00") + "-" + stage + ".png")));
            }
            rt.Release();
            UnityEngine.Object.Destroy(rt);
            rig.Destroy();
            nv.Destroy();
            File.AppendAllText(Path.Combine(Plugin.DataDir, "building-survey.txt"), "\n# default cameras (256x144; lights as they are, then every switch off)\n" + lines);
            report.Add("cameras_rendered", true, cams.Count + " cameras x 2 light states x normal/IR in " + dir);
        }

        void SurveyWorld(StringBuilder sb, List<Rooms.Volume> vols)
        {
            sb.Append("# scenes\n");
            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                Scene s = SceneManager.GetSceneAt(i);
                sb.Append("scene ").Append(i).Append(": '").Append(s.name).Append("' build ").Append(s.buildIndex).Append(" roots ").Append(s.rootCount).Append('\n');
                foreach (GameObject g in s.GetRootGameObjects()) sb.Append("  root ").Append(g.name).Append(g.activeSelf ? "" : " (inactive)").Append('\n');
            }

            sb.Append("\n# render settings\n");
            sb.Append("ambientMode ").Append(RenderSettings.ambientMode).Append(" ambientLight ").Append(RenderSettings.ambientLight)
                .Append(" ambientIntensity ").Append(RenderSettings.ambientIntensity).Append(" sky ").Append(RenderSettings.ambientSkyColor)
                .Append(" equator ").Append(RenderSettings.ambientEquatorColor).Append(" ground ").Append(RenderSettings.ambientGroundColor).Append('\n');
            sb.Append("fog ").Append(RenderSettings.fog).Append(" mode ").Append(RenderSettings.fogMode).Append(" color ").Append(RenderSettings.fogColor)
                .Append(" density ").Append(RenderSettings.fogDensity).Append(" start ").Append(RenderSettings.fogStartDistance).Append(" end ").Append(RenderSettings.fogEndDistance).Append('\n');
            sb.Append("lightmaps ").Append(LightmapSettings.lightmaps.Length).Append(" lightmapsMode ").Append(LightmapSettings.lightmapsMode)
                .Append(" lightProbes ").Append(LightmapSettings.lightProbes != null ? LightmapSettings.lightProbes.count : 0).Append('\n');
            sb.Append("quality ").Append(QualitySettings.names[QualitySettings.GetQualityLevel()]).Append(" pixelLights ").Append(QualitySettings.pixelLightCount)
                .Append(" shadows ").Append(QualitySettings.shadows).Append(" colorSpace ").Append(QualitySettings.activeColorSpace).Append('\n');
            report.Fact("ambient", RenderSettings.ambientMode + " " + RenderSettings.ambientLight + " x" + RenderSettings.ambientIntensity);
            report.Fact("lightmaps", LightmapSettings.lightmaps.Length);

            sb.Append("\n# location volumes (centre, size)\n");
            for (int i = 0; i < vols.Count; i++)
                sb.Append(vols[i].Location).Append(" c=").Append(V(vols[i].Bounds.center)).Append(" s=").Append(V(vols[i].Bounds.size))
                    .Append(" min=").Append(V(vols[i].Bounds.min)).Append(" max=").Append(V(vols[i].Bounds.max)).Append('\n');

            // Renderers per volume and outside them.
            var perVol = new Dictionary<PLAYER_LOCATION, int>();
            var perVolOff = new Dictionary<PLAYER_LOCATION, int>();
            var perVolLm = new Dictionary<PLAYER_LOCATION, int>();
            var cells = new Dictionary<string, List<Renderer>>();
            int total = 0, lightmapped = 0;
            foreach (Renderer r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (!InScene(r) || r.GetType().Name == "ParticleSystemRenderer") continue;
                total++;
                Vector3 c = r.bounds.center;
                if (r.lightmapIndex >= 0 && r.lightmapIndex < 0xFFFE) lightmapped++;
                PLAYER_LOCATION l = Rooms.LocationOf(c, vols);
                if (l != PLAYER_LOCATION.UNKNOWN)
                {
                    Inc(perVol, l);
                    if (!r.enabled || !r.gameObject.activeInHierarchy) Inc(perVolOff, l);
                    if (r.lightmapIndex >= 0 && r.lightmapIndex < 0xFFFE) Inc(perVolLm, l);
                    continue;
                }
                string key = Mathf.FloorToInt(c.x / 10f) * 10 + "," + Mathf.FloorToInt(c.y / 10f) * 10 + "," + Mathf.FloorToInt(c.z / 10f) * 10;
                List<Renderer> list;
                if (!cells.TryGetValue(key, out list)) cells[key] = list = new List<Renderer>();
                list.Add(r);
            }
            sb.Append("\n# renderers: ").Append(total).Append(" in the scenes, ").Append(lightmapped).Append(" lightmapped\n");
            foreach (KeyValuePair<PLAYER_LOCATION, int> kv in perVol)
            {
                int off, lm;
                perVolOff.TryGetValue(kv.Key, out off);
                perVolLm.TryGetValue(kv.Key, out lm);
                sb.Append("in ").Append(kv.Key).Append(": ").Append(kv.Value).Append(" (").Append(off).Append(" off now, ").Append(lm).Append(" lightmapped)\n");
            }
            var keys = new List<string>(cells.Keys);
            keys.Sort((a, b) => cells[b].Count.CompareTo(cells[a].Count));
            sb.Append("outside every volume, by 10 m cell (x,y,z of the cell's low corner): renderers, bounds, sample objects\n");
            foreach (string k in keys)
            {
                List<Renderer> list = cells[k];
                Bounds b = list[0].bounds;
                foreach (Renderer r in list) b.Encapsulate(r.bounds);
                var names = new List<string>();
                foreach (Renderer r in list)
                {
                    string n = r.transform.root.name + "/" + r.name;
                    if (!names.Contains(n)) names.Add(n);
                    if (names.Count >= 4) break;
                }
                sb.Append("cell ").Append(k).Append(": ").Append(list.Count).Append(" min=").Append(V(b.min)).Append(" max=").Append(V(b.max)).Append("  ").Append(string.Join("; ", names.ToArray())).Append('\n');
            }
            report.Fact("renderers", total + " (" + lightmapped + " lightmapped), " + keys.Count + " outside cells");

            // Lights.
            var power = new HashSet<Light>();
            PowerBehaviour pb = EnvironmentManager.PowerBehaviour;
            if (pb != null)
            {
                InteractiveLight[] pl = Traverse.Create(pb).Field("Lights").GetValue<InteractiveLight[]>() ?? new InteractiveLight[0];
                foreach (InteractiveLight il in pl) if (il != null && il.MyLight != null) power.Add(il.MyLight);
                sb.Append("\n# breaker: PowerBehaviour at ").Append(V(pb.transform.position)).Append(" in ").Append(Rooms.LocationOf(pb.transform.position, vols))
                    .Append(", ").Append(pl.Length).Append(" InteractiveLights on its list\n");
            }
            var lodLights = new HashSet<Light>();
            foreach (DistanceLOD lod in Resources.FindObjectsOfTypeAll<DistanceLOD>())
            {
                if (!InScene(lod)) continue;
                foreach (Light l in Traverse.Create(lod).Field("lights").GetValue<Light[]>() ?? new Light[0]) if (l != null) lodLights.Add(l);
                foreach (InteractiveLight il in Traverse.Create(lod).Field("interactiveLights").GetValue<InteractiveLight[]>() ?? new InteractiveLight[0])
                    if (il != null && il.MyLight != null) lodLights.Add(il.MyLight);
            }
            var switched = new HashSet<Light>();
            foreach (LightTrigger t in Resources.FindObjectsOfTypeAll<LightTrigger>())
            {
                if (!InScene(t)) continue;
                foreach (InteractiveLight il in t.Lights ?? new InteractiveLight[0]) if (il != null && il.MyLight != null) switched.Add(il.MyLight);
            }
            int fades = 0;
            var faded = new HashSet<Light>();
            foreach (LightFadeLOD f in Resources.FindObjectsOfTypeAll<LightFadeLOD>())
            {
                if (!InScene(f)) continue;
                fades++;
                Light l = f.GetComponent<Light>();
                if (l != null) faded.Add(l);
            }
            sb.Append("\n# lights (position, location, type, range, intensity, colour, flags: on = enabled and active, sw = behind a wall switch, pw = on the breaker, lod = DistanceLOD, fade = LightFadeLOD, baked/mixed/realtime)\n");
            var lightsPer = new Dictionary<PLAYER_LOCATION, int>();
            var lightsOnPer = new Dictionary<PLAYER_LOCATION, int>();
            int nLights = 0;
            foreach (Light l in Resources.FindObjectsOfTypeAll<Light>())
            {
                if (!InScene(l)) continue;
                nLights++;
                PLAYER_LOCATION loc = Rooms.LocationOf(l.transform.position, vols);
                Inc(lightsPer, loc);
                bool on = l.enabled && l.gameObject.activeInHierarchy;
                if (on) Inc(lightsOnPer, loc);
                sb.Append(V(l.transform.position)).Append(' ').Append(loc).Append(' ').Append(l.type).Append(" r=").Append(l.range.ToString("0.0", Inv))
                    .Append(" i=").Append(l.intensity.ToString("0.00", Inv)).Append(" c=").Append(l.color.ToString()).Append(on ? " on" : " off")
                    .Append(l.GetComponent<InteractiveLight>() != null ? " interactive" : "").Append(switched.Contains(l) ? " sw" : "").Append(power.Contains(l) ? " pw" : "")
                    .Append(lodLights.Contains(l) ? " lod" : "").Append(faded.Contains(l) ? " fade" : "").Append(' ').Append(l.bakingOutput.lightmapBakeType)
                    .Append("  ").Append(PathOf(l.transform)).Append('\n');
            }
            sb.Append("lights per location (total / on now):");
            foreach (KeyValuePair<PLAYER_LOCATION, int> kv in lightsPer)
            {
                int on;
                lightsOnPer.TryGetValue(kv.Key, out on);
                sb.Append(' ').Append(kv.Key).Append(' ').Append(kv.Value).Append('/').Append(on);
            }
            sb.Append("\nLightFadeLOD: ").Append(fades).Append('\n');
            report.Fact("lights", nLights + " lights, " + power.Count + " on the breaker, " + switched.Count + " behind switches, " + lodLights.Count + " in DistanceLOD groups");

            sb.Append("\n# DistanceLOD groups (bounds centre, size, cull distance, renderers, lights, location of the centre)\n");
            foreach (DistanceLOD lod in Resources.FindObjectsOfTypeAll<DistanceLOD>())
            {
                if (!InScene(lod)) continue;
                Bounds b = Traverse.Create(lod).Field("bounds").GetValue<Bounds>();
                float cull = Traverse.Create(lod).Field("cullDistance").GetValue<float>();
                Renderer[] rr = Traverse.Create(lod).Field("renderers").GetValue<Renderer[]>() ?? new Renderer[0];
                Light[] ll = Traverse.Create(lod).Field("lights").GetValue<Light[]>() ?? new Light[0];
                sb.Append(V(b.center)).Append(" s=").Append(V(b.size)).Append(" cull=").Append(cull.ToString("0.0", Inv)).Append(" r=").Append(rr.Length).Append(" l=").Append(ll.Length)
                    .Append(' ').Append(Rooms.LocationOf(b.center, vols)).Append("  ").Append(PathOf(lod.transform)).Append('\n');
            }

            sb.Append("\n# doors\n");
            foreach (DoorTrigger door in Resources.FindObjectsOfTypeAll<DoorTrigger>())
                if (InScene(door)) sb.Append("DoorTrigger ").Append(V(door.transform.position)).Append(' ').Append(Rooms.LocationOf(door.transform.position, vols)).Append("  ").Append(PathOf(door.transform)).Append('\n');
            var fakeByY = new SortedDictionary<int, List<float>>();
            foreach (FakeDoorTrigger f in Resources.FindObjectsOfTypeAll<FakeDoorTrigger>())
            {
                if (!InScene(f)) continue;
                int y = Mathf.RoundToInt(f.transform.position.y);
                List<float> xs;
                if (!fakeByY.TryGetValue(y, out xs)) fakeByY[y] = xs = new List<float>();
                xs.Add(f.transform.position.x);
                sb.Append("FakeDoor ").Append(V(f.transform.position)).Append(' ').Append(Rooms.LocationOf(f.transform.position, vols)).Append('\n');
            }
            foreach (KeyValuePair<int, List<float>> kv in fakeByY) sb.Append("fake doors at y~").Append(kv.Key).Append(": ").Append(kv.Value.Count).Append('\n');

            sb.Append("\n# teleports\n");
            foreach (SpawnToLobbyTrigger t in Resources.FindObjectsOfTypeAll<SpawnToLobbyTrigger>())
                if (InScene(t)) sb.Append("SpawnToLobbyTrigger at ").Append(V(t.transform.position)).Append(" -> ").Append(V(t.LobbyPOS)).Append('\n');
            foreach (SpawnToDeadDropTrigger t in Resources.FindObjectsOfTypeAll<SpawnToDeadDropTrigger>())
                if (InScene(t)) sb.Append("SpawnToDeadDropTrigger at ").Append(V(t.transform.position)).Append(" -> ").Append(V(t.DeadDropPOS)).Append('\n');

            sb.Append("\n# objects by name (keyword: count, first positions)\n");
            string[] words = { "elev", "lift", "street", "road", "car", "alley", "exit", "window", "stair", "sign", "lobby", "entrance", "lamp", "fence", "dumpster", "building", "sky", "city", "floor" };
            var all = Resources.FindObjectsOfTypeAll<Transform>();
            foreach (string word in words)
            {
                int n = 0;
                var sample = new List<string>();
                foreach (Transform t in all)
                {
                    if (!InScene(t) || t.name.IndexOf(word, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    n++;
                    if (sample.Count < 8) sample.Add(t.name + V(t.position));
                }
                sb.Append(word).Append(": ").Append(n).Append("  ").Append(string.Join("; ", sample.ToArray())).Append('\n');
            }

            sb.Append("\n# floor probe: a ray down at five points along each storey's hallway line (z -6.2), y = hall 1 + (n-1) * 5.65 + 1.5\n");
            int mask = ~((1 << 2) | (1 << 8) | (1 << 12) | (1 << 14) | (1 << 15) | (1 << 16) | (1 << 17));
            for (int n = 1; n <= 11; n++)
            {
                float y = 1.46f + (n - 1) * 5.65f + 1.5f;
                sb.Append("storey ").Append(n).Append(" (y ").Append(y.ToString("0.0", Inv)).Append("):");
                foreach (float x in new[] { -22f, -10f, 0f, 10f, 22f })
                {
                    RaycastHit hit;
                    bool h = Physics.Raycast(new Vector3(x, y, -6.2f), Vector3.down, out hit, 4f, mask, QueryTriggerInteraction.Ignore);
                    sb.Append(" x").Append(x.ToString("0", Inv)).Append(h ? "=" + hit.point.y.ToString("0.00", Inv) : "=none");
                }
                sb.Append('\n');
            }

            sb.Append("\n# stairwell: every surface hit by a ray down from y 62 (grid over the STAIR_WAY volume)\n");
            foreach (Rooms.Volume v in vols)
            {
                if (v.Location != PLAYER_LOCATION.STAIR_WAY) continue;
                for (float x = v.Bounds.min.x + 0.75f; x < v.Bounds.max.x; x += 1.5f)
                    for (float z = v.Bounds.min.z + 0.75f; z < v.Bounds.max.z; z += 1.5f)
                    {
                        RaycastHit[] hits = Physics.RaycastAll(new Vector3(x, 62f, z), Vector3.down, 70f, mask, QueryTriggerInteraction.Ignore);
                        Array.Sort(hits, (a, b) => b.point.y.CompareTo(a.point.y));
                        sb.Append("x").Append(x.ToString("0.0", Inv)).Append(" z").Append(z.ToString("0.0", Inv)).Append(':');
                        foreach (RaycastHit h in hits) sb.Append(' ').Append(h.point.y.ToString("0.0", Inv));
                        sb.Append('\n');
                    }
            }

            sb.Append("\n# particle systems and transparent effects (position, layer, active, material shader)\n");
            foreach (Renderer r in Resources.FindObjectsOfTypeAll<Renderer>())
            {
                if (!InScene(r) || r.GetType().Name != "ParticleSystemRenderer") continue;
                sb.Append(V(r.transform.position)).Append(" layer ").Append(r.gameObject.layer).Append(' ').Append(LayerMask.LayerToName(r.gameObject.layer))
                    .Append(r.gameObject.activeInHierarchy && r.enabled ? " on" : " off").Append(' ').Append(r.sharedMaterial != null ? r.sharedMaterial.shader.name : "-")
                    .Append("  ").Append(PathOf(r.transform)).Append('\n');
            }

            sb.Append("\n# shaders loaded\n");
            var shaders = new List<string>();
            foreach (Shader s in Resources.FindObjectsOfTypeAll<Shader>()) if (!shaders.Contains(s.name)) shaders.Add(s.name);
            shaders.Sort(StringComparer.Ordinal);
            foreach (string s in shaders) sb.Append(s).Append(Shader.Find(s) != null ? "" : " (not findable)").Append('\n');
            var colorful = new List<string>();
            foreach (string s in shaders) if (s.StartsWith("Hidden/Colorful", StringComparison.Ordinal)) colorful.Add(s.Substring(16));
            report.Fact("shaders", shaders.Count + " loaded; Colorful: " + string.Join(", ", colorful.ToArray()));

            Camera main;
            if (CameraManager.Get(CAMERA_ID.MAIN, out main) && main != null)
            {
                sb.Append("\n# main camera components\n");
                foreach (Component c in main.GetComponents<Component>()) sb.Append(c.GetType().FullName).Append(c is Behaviour && !((Behaviour)c).enabled ? " (disabled)" : "").Append('\n');
                sb.Append("hdr ").Append(main.allowHDR).Append(" path ").Append(main.actualRenderingPath).Append(" far ").Append(main.farClipPlane).Append('\n');
            }
        }

        static void Inc<T>(Dictionary<T, int> d, T k)
        {
            int n;
            d.TryGetValue(k, out n);
            d[k] = n + 1;
        }

        /// <summary>A probe camera per area, rendered with the lights as they are and with the area's switchable lights off.</summary>
        IEnumerator SurveyProbes(List<Rooms.Volume> vols)
        {
            var probes = new List<AnchorSpec>();
            foreach (Rooms.Volume v in vols)
            {
                Bounds b = v.Bounds;
                string n = v.Location.ToString();
                if (n.StartsWith("HALL_WAY", StringComparison.Ordinal))
                {
                    float y = b.max.y - 0.35f, z = b.max.z - 0.4f;
                    probes.Add(new AnchorSpec(n + " west", b.min.x + 0.6f, y, z, 12f, 95f, 80f));
                    probes.Add(new AnchorSpec(n + " east", b.max.x - 0.6f, y, z, 12f, -85f, 80f));
                    probes.Add(new AnchorSpec(n + " mid", b.center.x, y, b.min.z + 0.4f, 25f, 20f, 90f));
                }
                else if (v.Location == PLAYER_LOCATION.STAIR_WAY)
                {
                    foreach (float y in new[] { 3.5f, 14.5f, 26f, 31.5f, 43f, 54f })
                    {
                        probes.Add(new AnchorSpec(n + " y" + y.ToString("0", Inv) + " corner", b.max.x - 0.5f, y, b.max.z - 0.5f, 30f, -125f, 90f));
                        probes.Add(new AnchorSpec(n + " y" + y.ToString("0", Inv) + " door", b.min.x + 0.5f, y, b.min.z + 0.5f, 25f, 55f, 90f));
                    }
                    probes.Add(new AnchorSpec(n + " shaft down", b.center.x, 58f, b.center.z, 89f, 0f, 70f));
                }
                else if (v.Location == PLAYER_LOCATION.LOBBY)
                {
                    probes.Add(new AnchorSpec(n + " SW", b.min.x + 0.5f, b.max.y - 0.3f, b.min.z + 0.5f, 12f, 35f, 85f));
                    probes.Add(new AnchorSpec(n + " NE", b.max.x - 0.5f, b.max.y - 0.3f, b.max.z - 0.5f, 12f, -145f, 85f));
                    probes.Add(new AnchorSpec(n + " SE", b.max.x - 0.5f, b.max.y - 0.3f, b.min.z + 0.5f, 12f, -35f, 85f));
                    probes.Add(new AnchorSpec(n + " NW", b.min.x + 0.5f, b.max.y - 0.3f, b.max.z - 0.5f, 12f, 145f, 85f));
                    probes.Add(new AnchorSpec(n + " out south", b.center.x, b.max.y - 0.3f, b.min.z - 6f, 10f, 180f, 85f));
                    probes.Add(new AnchorSpec(n + " look south", b.center.x, b.max.y - 0.3f, b.min.z + 1f, 8f, 180f, 85f));
                }
                else if (v.Location == PLAYER_LOCATION.DEAD_DROP)
                {
                    probes.Add(new AnchorSpec(n + " west", b.min.x + 1f, b.max.y - 1f, b.center.z, 15f, 90f, 80f));
                    probes.Add(new AnchorSpec(n + " east", b.max.x - 1f, b.max.y - 1f, b.center.z, 15f, -90f, 80f));
                }
                else if (v.Location == PLAYER_LOCATION.OUTSIDE || v.Location == PLAYER_LOCATION.MAINTENANCE_ROOM)
                {
                    probes.Add(new AnchorSpec(n, b.min.x + 0.4f, Mathf.Min(b.max.y, b.min.y + 3f), b.max.z - 0.4f, 20f, 135f, 85f));
                }
            }
            Camera main;
            CameraManager.Get(CAMERA_ID.MAIN, out main);
            var rig = new FeedRig();
            rig.Build(probes, main, null, long.MaxValue);
            string dir = Path.Combine(Plugin.DataDir, "survey");
            Directory.CreateDirectory(dir);
            foreach (string f in Directory.GetFiles(dir, "*.png")) File.Delete(f);
            var lines = new StringBuilder();
            for (int i = 0; i < probes.Count; i++)
            {
                string tag = i.ToString("00") + "-" + probes[i].Name.Replace(' ', '_');
                float lum;
                int lit = Probe(rig, i, Path.Combine(dir, tag + ".png"), out lum);
                lines.Append(AnchorFile.FormatLine(probes[i])).Append("   lit ").Append(lit).Append(" mean ").Append(lum.ToString("0.000", Inv)).Append('\n');
                report.Fact("probe." + tag, lit + " lit, mean " + lum.ToString("0.000", Inv));
                if (i % 4 == 3) yield return null;
            }
            rig.Destroy();
            File.AppendAllText(Path.Combine(Plugin.DataDir, "building-survey.txt"), "\n# probe cameras (256x144; lit pixels > 12/255, mean brightness 0..1)\n" + lines);
            report.Add("probes_rendered", probes.Count > 0, probes.Count + " probes in " + dir);
        }

        static void SavePng(RenderTexture rt, string path)
        {
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(path, ImageConversion.EncodeToPNG(tex));
            UnityEngine.Object.Destroy(tex);
        }

        static int Probe(FeedRig rig, int i, string png, out float mean)
        {
            return rig.Capture(i, false, png, out mean);
        }
    }
}
