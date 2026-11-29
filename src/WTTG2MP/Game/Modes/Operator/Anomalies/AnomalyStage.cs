using System;
using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Core.Anomaly;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.Protocol;

namespace WTTG2MP.Game.Modes.Operator.Anomalies
{
    /// <summary>
    /// The guest's anomalies, render-scoped (decisions R52): each anomaly is resolved once against the guest's own world into
    /// pieces (renderers to hide, a proxy of our own, tinted material copies, a lamp's light) that are applied right before an
    /// operator camera renders - the main camera's <c>Camera.onPreCull</c> and the feed rig's hook after its LOD switch-on - and
    /// put back in the same render's <c>onPostRender</c> / after-hook. Between renders nothing is changed, so the M2 mirror, the
    /// M4 actors, DistanceLOD, LightFadeLOD, physics and the game's scripts never see an anomaly. Camera faults are not in the
    /// world: <see cref="FaultOf"/> tells the console and the rig what to show. Nothing here touches the host.
    /// </summary>
    internal sealed class AnomalyStage
    {
        abstract class Piece
        {
            public abstract void Apply(Vector3 cam, float t);
            public abstract void Restore();
            public virtual bool CheckRestored() { return true; }
            public virtual void Destroy() { }
        }

        /// <summary>Renderers off for the render (Missing, and the original of every proxy).</summary>
        sealed class HidePiece : Piece
        {
            public readonly List<Renderer> Renderers = new List<Renderer>();
            bool[] saved = new bool[0];

            public override void Apply(Vector3 cam, float t)
            {
                if (saved.Length != Renderers.Count) saved = new bool[Renderers.Count];
                for (int i = 0; i < Renderers.Count; i++)
                {
                    Renderer r = Renderers[i];
                    if (r == null) continue;
                    saved[i] = r.enabled;
                    r.enabled = false;
                }
            }

            public override void Restore()
            {
                for (int i = 0; i < Renderers.Count && i < saved.Length; i++)
                    if (Renderers[i] != null) Renderers[i].enabled = saved[i];
            }

            public override bool CheckRestored()
            {
                for (int i = 0; i < Renderers.Count && i < saved.Length; i++)
                    if (Renderers[i] != null && Renderers[i].enabled != saved[i]) return false;
                return true;
            }
        }

        /// <summary>Our own object (a copy of a prop or a door leaf, or the figure), active only inside renders.</summary>
        sealed class ProxyPiece : Piece
        {
            public GameObject Root;
            public Vector3 BasePos;
            public Quaternion BaseRot;
            public float Bob;
            public bool FaceCamera;

            public override void Apply(Vector3 cam, float t)
            {
                if (Root == null) return;
                Vector3 p = BasePos;
                if (Bob > 0f) p += Vector3.up * Mathf.Sin(t * 1.3f) * Bob;
                Root.transform.position = p;
                if (FaceCamera)
                {
                    Vector3 d = cam - p;
                    d.y = 0f;
                    if (d.sqrMagnitude > 0.01f) Root.transform.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
                }
                else Root.transform.rotation = BaseRot;
                Root.SetActive(true);
            }

            public override void Restore()
            {
                if (Root != null) Root.SetActive(false);
            }

            public override bool CheckRestored() { return Root == null || !Root.activeSelf; }

            public override void Destroy()
            {
                if (Root != null) UnityEngine.Object.Destroy(Root);
                Root = null;
            }
        }

        /// <summary>Material copies with another colour for the render (Changed).</summary>
        sealed class MaterialPiece : Piece
        {
            public readonly List<Renderer> Renderers = new List<Renderer>();
            public readonly List<Material[]> Originals = new List<Material[]>();
            public readonly List<Material[]> Tinted = new List<Material[]>();

            public override void Apply(Vector3 cam, float t)
            {
                for (int i = 0; i < Renderers.Count; i++) if (Renderers[i] != null) Renderers[i].sharedMaterials = Tinted[i];
            }

            public override void Restore()
            {
                for (int i = 0; i < Renderers.Count; i++) if (Renderers[i] != null) Renderers[i].sharedMaterials = Originals[i];
            }

            public override bool CheckRestored()
            {
                for (int i = 0; i < Renderers.Count; i++)
                {
                    if (Renderers[i] == null) continue;
                    Material[] now = Renderers[i].sharedMaterials;
                    if (now.Length != Originals[i].Length) return false;
                    for (int k = 0; k < now.Length; k++) if (now[k] != Originals[i][k]) return false;
                }
                return true;
            }

            public override void Destroy()
            {
                foreach (Material[] arr in Tinted)
                    foreach (Material m in arr)
                        if (m != null && !Originals.Exists(o => Array.IndexOf(o, m) >= 0)) UnityEngine.Object.Destroy(m);
                Tinted.Clear();
            }
        }

        /// <summary>A lamp dead, coloured or flickering for the render (never Light.enabled, never a switch).</summary>
        sealed class LightPiece : Piece
        {
            public Light Light;
            public byte Variant;
            public int Seed;
            float savedIntensity;
            Color savedColor;
            public Color OriginalColor;

            public override void Apply(Vector3 cam, float t)
            {
                if (Light == null) return;
                savedIntensity = Light.intensity;
                savedColor = Light.color;
                switch (Variant)
                {
                    case AnomalyVariant.LightDead:
                        Light.intensity = 0f;
                        break;
                    case AnomalyVariant.LightRed:
                        Light.color = new Color(1f, 0.06f, 0.04f);
                        break;
                    case AnomalyVariant.LightBlue:
                        Light.color = new Color(0.12f, 0.3f, 1f);
                        break;
                    default:
                        // a seeded flicker: off most of a 9 Hz step now and then
                        int step = (int)(t * 9f);
                        uint h = (uint)(step * 73856093) ^ (uint)Seed;
                        h ^= h >> 13;
                        h *= 0x5bd1e995;
                        h ^= h >> 15;
                        if ((h & 255) < 110) Light.intensity = savedIntensity * 0.05f;
                        break;
                }
            }

            public override void Restore()
            {
                if (Light == null) return;
                Light.intensity = savedIntensity;
                Light.color = savedColor;
            }

            public override bool CheckRestored() { return Light == null || Light.color == OriginalColor; }
        }

        sealed class Rendered
        {
            public AnomalyInfo Info;
            public readonly List<Piece> Pieces = new List<Piece>();
            /// <summary>Camera faults: the camera it is on and, for "wrong room", the camera shown instead.</summary>
            public int FaultCamera = -1, FaultSource = -1;
            public Texture Frozen;
        }

        readonly Dictionary<uint, Rendered> rendered = new Dictionary<uint, Rendered>();
        readonly List<Rendered> applied = new List<Rendered>();
        IList<AnchorSpec> cameras = new AnchorSpec[0];
        Camera main;
        FeedRig feeds;
        bool inRender;
        Camera.CameraCallback pre, post;

        public AnomalySettings Settings = new AnomalySettings();
        /// <summary>A camera is in IR on the console right now (the frozen fault's still is taken in the same light).</summary>
        public Func<int, bool> InfraredOf;
        /// <summary>No anomaly in the next renders (the reference view's clean captures).</summary>
        public bool Suppressed;
        public int Applies { get; private set; }
        public int Restores { get; private set; }
        public int Mismatches { get; private set; }
        public int Count { get { return rendered.Count; } }
        public string LastFailure { get; private set; }

        public void Attach(Camera mainCamera, FeedRig rig, IList<AnchorSpec> anchors)
        {
            Detach();
            main = mainCamera;
            feeds = rig;
            cameras = anchors;
            pre = c =>
            {
                if (c == main && c != null) Begin(c.transform.position);
            };
            post = c =>
            {
                if (c == main && c != null) End();
            };
            Camera.onPreCull += pre;
            Camera.onPostRender += post;
            feeds.BeforeRender = (i, cam) => Begin(cam.transform.position);
            feeds.AfterRender = (i, cam) => End();
        }

        public void Detach()
        {
            End();
            if (pre != null) Camera.onPreCull -= pre;
            if (post != null) Camera.onPostRender -= post;
            pre = post = null;
            if (feeds != null)
            {
                feeds.BeforeRender = null;
                feeds.AfterRender = null;
            }
            foreach (Rendered r in rendered.Values) DestroyRendered(r);
            rendered.Clear();
            main = null;
            feeds = null;
            Silhouette.Reset();
            PropResolver.Reset();
        }

        void Begin(Vector3 cam)
        {
            if (inRender) End(); // a render without its end (should not happen): never leave anything applied
            if (Suppressed || rendered.Count == 0) return;
            inRender = true;
            float t = Time.unscaledTime;
            applied.Clear();
            foreach (Rendered r in rendered.Values)
            {
                applied.Add(r);
                foreach (Piece p in r.Pieces) p.Apply(cam, t);
            }
            Applies++;
        }

        void End()
        {
            if (!inRender) return;
            inRender = false;
            // reverse order, so two pieces on one object unwind correctly
            for (int i = applied.Count - 1; i >= 0; i--)
                for (int k = applied[i].Pieces.Count - 1; k >= 0; k--) applied[i].Pieces[k].Restore();
            applied.Clear();
            Restores++;
        }

        /// <summary>Called in Update: everything the renders touched is back to the state it had (smoke check, R52).</summary>
        public bool VerifyRestored()
        {
            bool ok = !inRender;
            foreach (Rendered r in rendered.Values)
                foreach (Piece p in r.Pieces)
                    if (!p.CheckRestored()) ok = false;
            if (!ok) Mismatches++;
            return ok;
        }

        public bool Has(uint id) { return rendered.ContainsKey(id); }

        // ---- camera faults

        /// <summary>The fault on camera <paramref name="camera"/> (None when there is none).</summary>
        public byte FaultOf(int camera, out bool any, out int source, out Texture frozen)
        {
            foreach (Rendered r in rendered.Values)
                if (r.FaultCamera == camera)
                {
                    any = true;
                    source = r.FaultSource;
                    frozen = r.Frozen;
                    return r.Info.Variant;
                }
            any = false;
            source = -1;
            frozen = null;
            return 0;
        }

        /// <summary>Whose spot camera <paramref name="camera"/> shows (a "wrong room" fault shows another camera).</summary>
        public int SourceOf(int camera)
        {
            bool any;
            int src;
            Texture f;
            byte v = FaultOf(camera, out any, out src, out f);
            return any && v == AnomalyVariant.FaultWrongRoom && src >= 0 ? src : camera;
        }

        public bool Frozen(int camera)
        {
            bool any;
            int src;
            Texture f;
            return FaultOf(camera, out any, out src, out f) == AnomalyVariant.FaultFrozen && any;
        }

        public bool Static(int camera)
        {
            bool any;
            int src;
            Texture f;
            byte v = FaultOf(camera, out any, out src, out f);
            return any && v == AnomalyVariant.FaultStatic;
        }

        // ---- resolve and drop

        /// <summary>Resolves a new anomaly in the guest's world; false (with <see cref="LastFailure"/>) when it cannot be rendered.</summary>
        public bool Add(AnomalyInfo a, AnomalyCatalog catalog)
        {
            if (rendered.ContainsKey(a.Id)) return true;
            LastFailure = null;
            var r = new Rendered { Info = a };
            string why = null;
            try
            {
                why = Resolve(r, catalog);
            }
            catch (Exception e)
            {
                why = "exception: " + e.Message;
                MpLog.Warn("anomaly " + a.Id + " (" + a.Type + " " + a.Target + "): " + e);
            }
            if (why != null)
            {
                DestroyRendered(r);
                LastFailure = why;
                return false;
            }
            rendered[a.Id] = r;
            return true;
        }

        public void Remove(uint id)
        {
            Rendered r;
            if (!rendered.TryGetValue(id, out r)) return;
            if (inRender) End();
            rendered.Remove(id);
            DestroyRendered(r);
        }

        /// <summary>Drops every anomaly that is not on <paramref name="keep"/> (after a snapshot).</summary>
        public void Retain(ICollection<uint> keep)
        {
            var drop = new List<uint>();
            foreach (uint id in rendered.Keys) if (!keep.Contains(id)) drop.Add(id);
            foreach (uint id in drop) Remove(id);
        }

        void DestroyRendered(Rendered r)
        {
            foreach (Piece p in r.Pieces) p.Destroy();
            r.Pieces.Clear();
            if (r.Frozen != null) UnityEngine.Object.Destroy(r.Frozen);
            r.Frozen = null;
        }

        int CameraIndex(string name)
        {
            for (int i = 0; i < cameras.Count; i++) if (cameras[i].Name == name) return i;
            return -1;
        }

        /// <summary>The operator's camera file must still have one of the target's cameras at its default spot (R60).</summary>
        bool SeenHere(string[] cams)
        {
            List<AnchorSpec> defaults = CameraTable.Defaults();
            foreach (string c in cams)
            {
                int i = CameraIndex(c);
                AnchorSpec d = defaults.Find(x => x.Name == c);
                if (i >= 0 && d != null && cameras[i].SamePlace(d)) return true;
            }
            return false;
        }

        string Resolve(Rendered r, AnomalyCatalog catalog)
        {
            AnomalyInfo a = r.Info;
            AnomalyTarget t = catalog.Get(a.Target);
            if (t == null) return "unknown target " + a.Target;
            var rng = new System.Random(a.Seed);
            if (a.Type == AnomalyType.CameraFault)
            {
                r.FaultCamera = CameraIndex(t.Cameras.Length > 0 ? t.Cameras[0] : "");
                if (r.FaultCamera < 0) return "no camera named " + (t.Cameras.Length > 0 ? t.Cameras[0] : "?") + " in the operator's camera file";
                if (a.Variant == AnomalyVariant.FaultWrongRoom)
                {
                    r.FaultSource = CameraIndex(a.Extra);
                    if (r.FaultSource < 0 || r.FaultSource == r.FaultCamera) return "no source camera " + a.Extra;
                }
                if (a.Variant == AnomalyVariant.FaultFrozen && feeds != null)
                    r.Frozen = feeds.CaptureTexture(r.FaultCamera, InfraredOf != null && InfraredOf(r.FaultCamera), -1, FeedRig.StillWidth, FeedRig.StillHeight);
                return null;
            }
            string[] seenBy = a.Type == AnomalyType.Extra ? catalog.Get(a.Extra) != null ? catalog.Get(a.Extra).Cameras : new string[0] : t.Cameras;
            if (!SeenHere(seenBy)) return "none of its cameras is in the operator's camera file";

            switch (a.Type)
            {
                case AnomalyType.Missing:
                    return Hide(r, t);
                case AnomalyType.Changed:
                    return Tint(r, t, rng);
                case AnomalyType.Light:
                {
                    GameObject go = PropResolver.Find(t.Path);
                    Light l = go != null ? go.GetComponent<Light>() : null;
                    if (l == null) return "no lamp at " + t.Path;
                    r.Pieces.Add(new LightPiece { Light = l, Variant = a.Variant, Seed = a.Seed, OriginalColor = l.color });
                    return null;
                }
                case AnomalyType.Figure:
                {
                    GameObject fig = Silhouette.Create("WTTG2MP_Figure_" + a.Id);
                    if (fig == null) return "no figure";
                    r.Pieces.Add(new ProxyPiece { Root = fig, BasePos = new Vector3(t.X, t.Y, t.Z), BaseRot = Quaternion.identity, FaceCamera = true });
                    return null;
                }
                case AnomalyType.Moved:
                case AnomalyType.Strange:
                case AnomalyType.Extra:
                case AnomalyType.Door:
                    if (a.Type == AnomalyType.Door && DoorOpen(t)) return "the door is open";
                    return Proxy(r, t, catalog, rng);
            }
            return "unknown type " + a.Type;
        }

        static readonly HarmonyLib.AccessTools.FieldRef<DoorTrigger, bool> DoorOpened = HarmonyLib.AccessTools.FieldRefAccess<DoorTrigger, bool>("amOpend");

        /// <summary>The door target's own door (a DoorTrigger above it or within 1.5 m), null for a fake door.</summary>
        public static DoorTrigger DoorOf(GameObject go)
        {
            if (go == null) return null;
            DoorTrigger d = go.GetComponentInParent<DoorTrigger>();
            if (d != null) return d;
            DoorTrigger best = null;
            float bestD = 1.5f;
            foreach (DoorTrigger x in UnityEngine.Object.FindObjectsOfType<DoorTrigger>())
            {
                float dist = (x.transform.position - go.transform.position).magnitude;
                if (dist < bestD)
                {
                    bestD = dist;
                    best = x;
                }
            }
            return best;
        }

        public static bool DoorOpen(AnomalyTarget t)
        {
            DoorTrigger d = DoorOf(PropResolver.Find(t.Path));
            return d != null && DoorOpened(d);
        }

        static List<Renderer> RenderersOf(GameObject go)
        {
            var l = new List<Renderer>();
            foreach (Renderer x in go.GetComponentsInChildren<Renderer>())
                if (x is MeshRenderer || x is SkinnedMeshRenderer) l.Add(x);
            return l;
        }

        string Hide(Rendered r, AnomalyTarget t)
        {
            GameObject go = PropResolver.Find(t.Path);
            if (go == null) return "no object at " + t.Path;
            var h = new HidePiece();
            h.Renderers.AddRange(RenderersOf(go));
            if (h.Renderers.Count == 0) return "no renderer at " + t.Path;
            r.Pieces.Add(h);
            return null;
        }

        static readonly Color[] Tints =
        {
            // saturated colours only: black on a dark prop in a dim room did not show (smoke anomaly, decisions R65)
            new Color(1f, 0.04f, 0.03f), new Color(0.08f, 0.9f, 0.12f), new Color(0.1f, 0.2f, 1f),
        };

        string Tint(Rendered r, AnomalyTarget t, System.Random rng)
        {
            GameObject go = PropResolver.Find(t.Path);
            if (go == null) return "no object at " + t.Path;
            var piece = new MaterialPiece();
            Color tint = Tints[rng.Next(Tints.Length)];
            int changed = 0;
            foreach (Renderer x in RenderersOf(go))
            {
                Material[] orig = x.sharedMaterials;
                var tinted = new Material[orig.Length];
                for (int k = 0; k < orig.Length; k++)
                {
                    Material m = orig[k];
                    if (m != null && m.HasProperty("_Color"))
                    {
                        tinted[k] = new Material(m) { name = m.name + " (WTTG2MP tint)", hideFlags = HideFlags.HideAndDontSave };
                        tinted[k].color = tint;
                        // painted over: a dark texture would swallow the colour in a dim room (smoke anomaly, R65)
                        if (tinted[k].HasProperty("_MainTex")) tinted[k].mainTexture = Texture2D.whiteTexture;
                        changed++;
                    }
                    else tinted[k] = m;
                }
                piece.Renderers.Add(x);
                piece.Originals.Add(orig);
                piece.Tinted.Add(tinted);
            }
            if (changed == 0) return "no material with a colour at " + t.Path;
            r.Pieces.Add(piece);
            return null;
        }

        /// <summary>A copy of the target (prop or door leaf) placed by the type; the original hidden (except for Extra).</summary>
        string Proxy(Rendered r, AnomalyTarget t, AnomalyCatalog catalog, System.Random rng)
        {
            AnomalyInfo a = r.Info;
            GameObject go = PropResolver.Find(t.Path);
            if (go == null) return "no object at " + t.Path;
            List<Renderer> originals = RenderersOf(go);
            if (originals.Count == 0) return "no renderer at " + t.Path;
            Bounds b;
            GameObject root = Copy(go, originals, "WTTG2MP_Anomaly_" + a.Id, out b);
            if (root == null) return "no copy of the mesh (static-batched)";
            var proxy = new ProxyPiece { Root = root, BasePos = root.transform.position, BaseRot = Quaternion.identity };
            r.Pieces.Add(proxy);
            if (a.Type != AnomalyType.Extra)
            {
                var h = new HidePiece();
                h.Renderers.AddRange(originals);
                r.Pieces.Insert(0, h);
            }
            var own = new HashSet<Collider>(go.GetComponentsInChildren<Collider>());
            switch (a.Type)
            {
                case AnomalyType.Moved:
                    if (a.Variant == AnomalyVariant.MovedShift && Shift(proxy, b, t, own, rng)) return null;
                    proxy.BaseRot = Quaternion.AngleAxis((rng.Next(2) == 0 ? 1f : -1f) * (70f + (float)rng.NextDouble() * 110f), Vector3.up);
                    return null;
                case AnomalyType.Strange:
                    return Strange(proxy, b, a.Variant, rng);
                case AnomalyType.Extra:
                {
                    AnomalyTarget spot = catalog.Get(a.Extra);
                    if (spot == null) return "unknown spot " + a.Extra;
                    // the host's spot first, then the other spots of the area that a camera of the prop sees
                    var spots = new List<AnomalyTarget> { spot };
                    foreach (AnomalyTarget o in catalog.SpotsFor(t)) if (o != spot) spots.Add(o);
                    foreach (AnomalyTarget at in spots)
                        for (int tries = 0; tries < 8; tries++)
                        {
                            Quaternion yaw = Quaternion.AngleAxis((float)rng.NextDouble() * 360f, Vector3.up);
                            Vector3 pos = new Vector3(at.X, at.Y + b.extents.y + 0.01f, at.Z);
                            if (Free(pos, b.extents, yaw, own))
                            {
                                proxy.BasePos = pos;
                                proxy.BaseRot = yaw;
                                return null;
                            }
                        }
                    if (Mathf.Max(b.size.x, b.size.z) <= 1.2f)
                    {
                        // a person fits on the spot (the survey's capsule test): a prop this small does too
                        proxy.BasePos = new Vector3(spot.X, spot.Y + b.extents.y + 0.01f, spot.Z);
                        proxy.BaseRot = Quaternion.AngleAxis((float)rng.NextDouble() * 360f, Vector3.up);
                        return null;
                    }
                    return "no room for a copy at " + a.Extra;
                }
                case AnomalyType.Door:
                    return Door(r, proxy, b, a.Variant, rng);
            }
            return null;
        }

        /// <summary>
        /// A copy of <paramref name="go"/>'s renderers as children of a new inactive root at the bounds centre (so rotations and
        /// scaling act about the middle); each child keeps its renderer's world pose, mesh and materials; no collider, no script.
        /// </summary>
        static GameObject Copy(GameObject go, List<Renderer> originals, string name, out Bounds bounds)
        {
            bounds = new Bounds();
            bool first = true;
            foreach (Renderer x in originals)
            {
                if (first) bounds = x.bounds;
                else bounds.Encapsulate(x.bounds);
                first = false;
            }
            var root = new GameObject(name);
            root.transform.position = bounds.center;
            root.layer = go.layer;
            int parts = 0;
            foreach (Renderer x in originals)
            {
                Mesh mesh = null;
                var skinned = x as SkinnedMeshRenderer;
                if (skinned != null)
                {
                    mesh = new Mesh { name = "WTTG2MP baked copy" };
                    skinned.BakeMesh(mesh);
                }
                else mesh = PropResolver.CopyMesh(x);
                if (mesh == null) continue;
                var child = new GameObject(x.name);
                child.layer = x.gameObject.layer;
                child.transform.SetParent(root.transform, false);
                child.transform.position = x.transform.position;
                child.transform.rotation = x.transform.rotation;
                child.transform.localScale = skinned != null ? Vector3.one : x.transform.lossyScale;
                child.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = child.AddComponent<MeshRenderer>();
                mr.sharedMaterials = x.sharedMaterials;
                mr.shadowCastingMode = x.shadowCastingMode;
                mr.receiveShadows = x.receiveShadows;
                parts++;
            }
            root.SetActive(false);
            if (parts == 0)
            {
                UnityEngine.Object.Destroy(root);
                return null;
            }
            return root;
        }

        const int Mask = ~((1 << 12) | (1 << 2)); // not the player, not Ignore Raycast

        /// <summary>Somewhere else on the same surface, 0.6-2.5 m away (preset minimum), free and in a camera's picture.</summary>
        bool Shift(ProxyPiece p, Bounds b, AnomalyTarget t, HashSet<Collider> own, System.Random rng)
        {
            float min = Settings.Rules.MinMoveDistance;
            float bottom = b.min.y;
            for (int tries = 0; tries < 24; tries++)
            {
                float ang = (float)rng.NextDouble() * Mathf.PI * 2f;
                float dist = min + (float)rng.NextDouble() * Mathf.Max(0.1f, 2.5f - min);
                Vector3 c = b.center + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * dist;
                RaycastHit hit;
                if (!RayDown(new Vector3(c.x, b.max.y + 1.0f, c.z), 3f, own, out hit)) continue;
                if (hit.normal.y < 0.85f || Mathf.Abs(hit.point.y - bottom) > 0.3f) continue;
                Vector3 pos = new Vector3(c.x, hit.point.y + b.extents.y + 0.01f, c.z);
                BuildingArea area = BuildingModel.AreaAt(pos.x, pos.y, pos.z);
                if (area == null || area.Id != t.Area) continue;
                if (!Free(pos, b.extents, Quaternion.identity, own) || !InPicture(pos, t.Cameras)) continue;
                p.BasePos = pos;
                return true;
            }
            return false;
        }

        string Strange(ProxyPiece p, Bounds b, byte variant, System.Random rng)
        {
            switch (variant)
            {
                case AnomalyVariant.StrangeUpsideDown:
                    p.BaseRot = Quaternion.AngleAxis(180f, Vector3.forward);
                    break;
                case AnomalyVariant.StrangeFloating:
                    p.BasePos = b.center + Vector3.up * (0.4f + (float)rng.NextDouble() * 0.4f);
                    p.Bob = 0.06f;
                    break;
                case AnomalyVariant.StrangeOnItsSide:
                {
                    Quaternion rot = Quaternion.AngleAxis(90f, rng.Next(2) == 0 ? Vector3.forward : Vector3.right);
                    p.BaseRot = rot;
                    // rest on the floor: the half height of the turned box
                    Vector3 e = b.extents;
                    float half = Mathf.Abs((rot * new Vector3(e.x, 0f, 0f)).y) + Mathf.Abs((rot * new Vector3(0f, e.y, 0f)).y) + Mathf.Abs((rot * new Vector3(0f, 0f, e.z)).y);
                    p.BasePos = new Vector3(b.center.x, b.min.y + half, b.center.z);
                }
                    break;
                default:
                    p.Root.transform.localScale = Vector3.one * 1.6f;
                    p.BasePos = new Vector3(b.center.x, b.min.y + b.extents.y * 1.6f, b.center.z);
                    break;
            }
            return null;
        }

        /// <summary>
        /// The leaf turned about a vertical hinge at one end of its width (30-70 degrees ajar, about 90 wide open): the proxy's
        /// root moves to the hinge line, so the root's rotation swings the copy like a door.
        /// </summary>
        string Door(Rendered r, ProxyPiece p, Bounds b, byte variant, System.Random rng)
        {
            bool alongX = b.size.x >= b.size.z;
            float side = rng.Next(2) == 0 ? -1f : 1f;
            Vector3 hinge = alongX ? new Vector3(b.center.x + side * b.extents.x, b.center.y, b.center.z) : new Vector3(b.center.x, b.center.y, b.center.z + side * b.extents.z);
            // re-root the copy at the hinge, children keep their world poses
            GameObject root = p.Root;
            var kids = new List<Transform>();
            foreach (Transform c in root.transform) kids.Add(c);
            foreach (Transform c in kids) c.SetParent(null, true);
            root.transform.position = hinge;
            foreach (Transform c in kids) c.SetParent(root.transform, true);
            float angle = variant == AnomalyVariant.DoorWide ? 85f + (float)rng.NextDouble() * 15f : 30f + (float)rng.NextDouble() * 40f;
            p.BasePos = hinge;
            p.BaseRot = Quaternion.AngleAxis((rng.Next(2) == 0 ? 1f : -1f) * angle, Vector3.up);
            return null;
        }

        static bool RayDown(Vector3 from, float length, HashSet<Collider> own, out RaycastHit best)
        {
            best = new RaycastHit();
            float bestD = float.MaxValue;
            bool found = false;
            foreach (RaycastHit h in Physics.RaycastAll(from, Vector3.down, length, Mask, QueryTriggerInteraction.Ignore))
            {
                if (own.Contains(h.collider) || h.distance >= bestD) continue;
                best = h;
                bestD = h.distance;
                found = true;
            }
            return found;
        }

        static bool Free(Vector3 center, Vector3 extents, Quaternion rot, HashSet<Collider> own)
        {
            Vector3 half = new Vector3(extents.x * 0.85f, Mathf.Max(0.02f, extents.y - 0.04f), extents.z * 0.85f);
            foreach (Collider c in Physics.OverlapBox(center + Vector3.up * 0.03f, half, rot, Mask, QueryTriggerInteraction.Ignore))
                if (!own.Contains(c)) return false;
            return true;
        }

        bool InPicture(Vector3 p, string[] cams)
        {
            foreach (string name in cams)
            {
                int i = CameraIndex(name);
                if (i < 0) continue;
                AnchorSpec a = cameras[i];
                Vector3 cp = CameraAnchors.Position(a);
                Vector3 local = Quaternion.Inverse(CameraAnchors.Rotation(a)) * (p - cp);
                if (local.z < 0.3f) continue;
                float tan = Mathf.Tan(a.Fov * 0.5f * Mathf.Deg2Rad);
                if (Mathf.Abs(local.y / local.z) > tan * 0.85f || Mathf.Abs(local.x / local.z) > tan * 16f / 9f * 0.85f) continue;
                return true;
            }
            return false;
        }
    }
}
