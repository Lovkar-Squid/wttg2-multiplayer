using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.State;

namespace WTTG2MP.Game.Mirror.Threats
{
    /// <summary>One enemy actor of the world: the transform that moves, its animator, its renderers and lights.</summary>
    internal sealed class ActorDef
    {
        public string Id;
        public Transform Root;
        public Animator Animator;
        /// <summary>Renderers first, then lights: bit i of <see cref="ActorState.Parts"/>.</summary>
        public Renderer[] Renderers = new Renderer[0];
        public Light[] Lights = new Light[0];
        public Transform[] Subs = new Transform[0];
        /// <summary>Host: whether the guest should move this actor now (null = always).</summary>
        public Func<bool> DrivenOnHost;
        public bool Local;
        public Func<byte> ReadFlags;
        public Action<byte> WriteFlags;
        /// <summary>The animator's non-trigger parameters, in controller order.</summary>
        public AnimatorControllerParameter[] Params = new AnimatorControllerParameter[0];
        public int Depth;
        /// <summary>Guest: root motion was switched off (the host's pose drives the actor).</summary>
        public bool RootMotionOff;

        public int PartCount { get { return Math.Min(ActorState.MaxParts, Renderers.Length + Lights.Length); } }

        public bool PartOn(int i)
        {
            if (i < Renderers.Length) return Renderers[i] != null && Renderers[i].enabled && Renderers[i].gameObject.activeInHierarchy;
            Light l = Lights[i - Renderers.Length];
            return l != null && l.enabled && l.gameObject.activeInHierarchy;
        }

        public void SetPart(int i, bool on)
        {
            if (i < Renderers.Length)
            {
                if (Renderers[i] != null && Renderers[i].enabled != on) Renderers[i].enabled = on;
                return;
            }
            Light l = Lights[i - Renderers.Length];
            if (l != null && l.enabled != on) l.enabled = on;
        }
    }

    /// <summary>
    /// The enemy actors of a world (plan M4), found the same way in the host's and the guest's world so both give each
    /// actor the same id: a type tag plus the object's path in the scene (pooled clones with the same path are told apart
    /// by creation order). Covers the hitman and his proxy walker, the cult figures, the doll maker and its marker, the
    /// SWAT men, the breather and its patrol body, plus the dead drop door (moved by the breather, driven only while the
    /// breather holds the enemy mutex) and the doll maker's door light.
    /// </summary>
    internal sealed class ActorRegistry
    {
        static readonly AccessTools.FieldRef<BreatherManager, Transform> DeadDropDoor =
            AccessTools.FieldRefAccess<BreatherManager, Transform>("deadDropDoor");
        static readonly AccessTools.FieldRef<DollMakerManager, Light> DoorHelperLight =
            AccessTools.FieldRefAccess<DollMakerManager, Light>("dollMakerDoorHelperLight");

        readonly List<ActorDef> actors = new List<ActorDef>();
        readonly Dictionary<string, ActorDef> byId = new Dictionary<string, ActorDef>(StringComparer.Ordinal);

        public List<ActorDef> All { get { return actors; } }
        public int Count { get { return actors.Count; } }

        public ActorDef Get(string id)
        {
            ActorDef d;
            return id != null && byId.TryGetValue(id, out d) ? d : null;
        }

        public void Clear()
        {
            actors.Clear();
            byId.Clear();
        }

        /// <summary>Finds every actor of the loaded world (inactive ones too); keeps the guest's root-motion switch.</summary>
        public void Scan()
        {
            var old = new Dictionary<string, ActorDef>(byId, StringComparer.Ordinal);
            Clear();
            var seen = new HashSet<GameObject>();
            var found = new List<KeyValuePair<string, Component>>();
            Collect<HitmanBehaviour>("Hitman", seen, found);
            Collect<HitmanProxyBehaviour>("HitmanProxy", seen, found);
            Collect<CultMaleBehaviour>("CultMale", seen, found);
            Collect<CultFemaleBehaviour>("CultFemale", seen, found);
            Collect<CultSpawner>("Cult", seen, found);
            Collect<DollMakerBehaviour>("DollMaker", seen, found);
            Collect<DollMakerMarkerBehaviour>("DollMakerMarker", seen, found);
            Collect<SwatManBehaviour>("Swat", seen, found);
            Collect<BreatherBehaviour>("Breather", seen, found);
            Collect<BreatherPatrolBehaviour>("BreatherPatrol", seen, found);

            // Same tag + path: number them by creation order (pooled clones are created in the same order everywhere).
            var groups = new Dictionary<string, List<Component>>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (KeyValuePair<string, Component> kv in found)
            {
                string key = kv.Key + ":" + PathOf(kv.Value.transform);
                List<Component> g;
                if (!groups.TryGetValue(key, out g))
                {
                    g = new List<Component>();
                    groups[key] = g;
                    order.Add(key);
                }
                g.Add(kv.Value);
            }
            foreach (string key in order)
            {
                List<Component> g = groups[key];
                if (g.Count > 1) g.Sort((a, b) => Math.Abs(a.GetInstanceID()).CompareTo(Math.Abs(b.GetInstanceID())));
                for (int i = 0; i < g.Count; i++) Add(Make(g.Count > 1 ? key + "#" + i : key, g[i]));
            }

            BreatherManager bm = EnemyManager.BreatherManager;
            Transform door = bm != null ? DeadDropDoor(bm) : null;
            if (door != null)
            {
                Add(new ActorDef
                {
                    Id = "DeadDropDoor",
                    Root = door,
                    Local = true,
                    DrivenOnHost = () => EnemyManager.State == ENEMY_STATE.BREATHER,
                    Depth = DepthOf(door),
                });
            }
            DollMakerManager dm = EnemyManager.DollMakerManager;
            Light helper = dm != null ? DoorHelperLight(dm) : null;
            if (helper != null)
            {
                Add(new ActorDef
                {
                    Id = "DollMakerDoorLight",
                    Root = helper.transform,
                    Lights = new[] { helper },
                    DrivenOnHost = () => false,
                    Depth = DepthOf(helper.transform),
                });
            }
            actors.Sort((a, b) => a.Depth != b.Depth ? a.Depth.CompareTo(b.Depth) : string.CompareOrdinal(a.Id, b.Id));
            foreach (ActorDef d in actors)
            {
                ActorDef was;
                if (old.TryGetValue(d.Id, out was) && was.Root == d.Root) d.RootMotionOff = was.RootMotionOff;
            }
        }

        void Add(ActorDef d)
        {
            if (byId.ContainsKey(d.Id))
            {
                MpLog.Warn("actor id used twice: " + d.Id);
                return;
            }
            byId[d.Id] = d;
            actors.Add(d);
        }

        static void Collect<T>(string tag, HashSet<GameObject> seen, List<KeyValuePair<string, Component>> found) where T : Component
        {
            foreach (T c in Resources.FindObjectsOfTypeAll<T>())
            {
                if (c == null) continue;
                GameObject go = c.gameObject;
                if (go.hideFlags != HideFlags.None || !go.scene.IsValid() || !go.scene.isLoaded) continue; // prefabs and assets
                if (!seen.Add(go)) continue;
                found.Add(new KeyValuePair<string, Component>(tag, c));
            }
        }

        static ActorDef Make(string id, Component c)
        {
            GameObject go = c.gameObject;
            var d = new ActorDef
            {
                Id = id,
                Root = go.transform,
                Animator = go.GetComponent<Animator>(),
                Renderers = go.GetComponentsInChildren<Renderer>(true),
                Lights = go.GetComponentsInChildren<Light>(true),
                Depth = DepthOf(go.transform),
            };
            if (d.Animator != null && d.Animator.runtimeAnimatorController != null)
            {
                var ps = new List<AnimatorControllerParameter>();
                try
                {
                    foreach (AnimatorControllerParameter p in d.Animator.parameters)
                        if (p.type != AnimatorControllerParameterType.Trigger && ps.Count < ActorState.MaxParams) ps.Add(p);
                }
                catch (Exception e)
                {
                    MpLog.Warn("actor " + id + ": animator parameters not readable: " + e.Message);
                }
                d.Params = ps.ToArray();
            }
            var hitman = c as HitmanBehaviour;
            if (hitman != null)
            {
                d.ReadFlags = () => (byte)(hitman.FootStepSounds ? 1 : 0);
                d.WriteFlags = f => hitman.FootStepSounds = (f & 1) != 0;
            }
            var doll = c as DollMakerBehaviour;
            if (doll != null && doll.ManikinTransform != null && doll.ManikinTransform.IsChildOf(doll.transform)) d.Subs = new[] { doll.ManikinTransform };
            return d;
        }

        static int DepthOf(Transform t)
        {
            int n = 0;
            for (Transform p = t.parent; p != null; p = p.parent) n++;
            return n;
        }

        static string PathOf(Transform t)
        {
            var parts = new List<string>();
            for (Transform p = t; p != null; p = p.parent) parts.Add(p.name);
            parts.Reverse();
            return string.Join("/", parts.ToArray());
        }

        // ------------------------------------------------------------------ host: read

        /// <summary>Reads every actor into <paramref name="into"/> (reusing its entries).</summary>
        public void Read(List<ActorState> into)
        {
            while (into.Count < actors.Count) into.Add(new ActorState());
            while (into.Count > actors.Count) into.RemoveAt(into.Count - 1);
            for (int i = 0; i < actors.Count; i++) Read(actors[i], into[i]);
        }

        static void Read(ActorDef d, ActorState s)
        {
            s.Id = d.Id;
            s.Local = d.Local;
            s.Driven = d.DrivenOnHost == null || d.DrivenOnHost();
            s.Layers.Clear();
            s.Params.Clear();
            s.Subs.Clear();
            s.Parts = 0;
            if (d.Root == null)
            {
                s.PartCount = 0;
                return;
            }
            Vector3 p = d.Local ? d.Root.localPosition : d.Root.position;
            Quaternion q = d.Local ? d.Root.localRotation : d.Root.rotation;
            s.Pos = new Vec3(p.x, p.y, p.z);
            s.Rot = new Quat(q.x, q.y, q.z, q.w);
            int n = d.PartCount;
            s.PartCount = (byte)n;
            for (int i = 0; i < n; i++) if (d.PartOn(i)) s.Parts |= 1UL << i;
            s.Flags = d.ReadFlags != null ? d.ReadFlags() : (byte)0;
            Animator a = d.Animator;
            s.AnimSpeed = 1f;
            if (a != null && a.isActiveAndEnabled && a.runtimeAnimatorController != null)
            {
                s.AnimSpeed = a.speed;
                int layers = Math.Min(a.layerCount, ActorState.MaxLayers);
                for (int l = 0; l < layers; l++)
                {
                    AnimatorStateInfo info = a.IsInTransition(l) ? a.GetNextAnimatorStateInfo(l) : a.GetCurrentAnimatorStateInfo(l);
                    s.Layers.Add(new AnimLayer { Hash = info.fullPathHash, Time = info.normalizedTime });
                }
                foreach (AnimatorControllerParameter par in d.Params)
                {
                    switch (par.type)
                    {
                        case AnimatorControllerParameterType.Float: s.Params.Add(a.GetFloat(par.nameHash)); break;
                        case AnimatorControllerParameterType.Int: s.Params.Add(a.GetInteger(par.nameHash)); break;
                        case AnimatorControllerParameterType.Bool: s.Params.Add(a.GetBool(par.nameHash) ? 1f : 0f); break;
                    }
                }
            }
            foreach (Transform t in d.Subs)
            {
                if (t == null || s.Subs.Count >= ActorState.MaxSubs) continue;
                s.Subs.Add(new SubPose { Pos = new Vec3(t.localPosition.x, t.localPosition.y, t.localPosition.z), Rot = new Quat(t.localRotation.x, t.localRotation.y, t.localRotation.z, t.localRotation.w) });
            }
        }

        // ------------------------------------------------------------------ guest: apply

        public struct ApplyStats
        {
            public int Plays;
            public int Fades;
        }

        /// <summary>
        /// Puts the guest's actor where the host has it: interpolated pose (when driven), parts, switches, sub poses and,
        /// when the host reported something new, the animator's states and parameters.
        /// </summary>
        public static void Apply(ActorDef d, ActorMirror.Entry e, double now, ref int appliedVersion, ref ApplyStats stats)
        {
            ActorState s = e.Latest;
            if (s == null || d.Root == null) return;
            Vec3 p;
            Quat q;
            if (s.Driven && e.Track.Sample(now, out p, out q))
            {
                var pos = new Vector3(p.X, p.Y, p.Z);
                var rot = new Quaternion(q.X, q.Y, q.Z, q.W);
                if (d.Local)
                {
                    d.Root.localPosition = pos;
                    d.Root.localRotation = rot;
                }
                else
                {
                    d.Root.SetPositionAndRotation(pos, rot);
                }
            }
            int n = Math.Min(d.PartCount, s.PartCount);
            for (int i = 0; i < n; i++) d.SetPart(i, (s.Parts & (1UL << i)) != 0);
            if (d.WriteFlags != null) d.WriteFlags(s.Flags);
            for (int i = 0; i < d.Subs.Length && i < s.Subs.Count; i++)
            {
                if (d.Subs[i] == null) continue;
                SubPose sp = s.Subs[i];
                d.Subs[i].localPosition = new Vector3(sp.Pos.X, sp.Pos.Y, sp.Pos.Z);
                d.Subs[i].localRotation = new Quaternion(sp.Rot.X, sp.Rot.Y, sp.Rot.Z, sp.Rot.W);
            }
            if (appliedVersion == e.Version && !e.Snap) return;
            appliedVersion = e.Version;
            Animator a = d.Animator;
            if (a == null || !a.isActiveAndEnabled || a.runtimeAnimatorController == null) return;
            if (!d.RootMotionOff)
            {
                a.applyRootMotion = false;
                d.RootMotionOff = true;
            }
            if (Math.Abs(a.speed - s.AnimSpeed) > 0.001f) a.speed = s.AnimSpeed;
            if (s.Params.Count == d.Params.Length)
            {
                for (int i = 0; i < d.Params.Length; i++)
                {
                    AnimatorControllerParameter par = d.Params[i];
                    switch (par.type)
                    {
                        case AnimatorControllerParameterType.Float: a.SetFloat(par.nameHash, s.Params[i]); break;
                        case AnimatorControllerParameterType.Int: a.SetInteger(par.nameHash, (int)s.Params[i]); break;
                        case AnimatorControllerParameterType.Bool: a.SetBool(par.nameHash, s.Params[i] > 0.5f); break;
                    }
                }
            }
            int layers = Math.Min(a.layerCount, s.Layers.Count);
            while (e.AppliedHash.Count < layers) e.AppliedHash.Add(0);
            for (int l = 0; l < layers; l++)
            {
                AnimLayer hl = s.Layers[l];
                AnimatorStateInfo cur = a.GetCurrentAnimatorStateInfo(l);
                int next = a.IsInTransition(l) ? a.GetNextAnimatorStateInfo(l).fullPathHash : 0;
                AnimAction act = AnimSync.Decide(hl.Hash, e.AppliedHash[l], cur.fullPathHash, next, e.Snap);
                if (act == AnimAction.Play)
                {
                    a.Play(hl.Hash, l, Mathf.Repeat(hl.Time, 1f));
                    stats.Plays++;
                }
                else if (act == AnimAction.CrossFade)
                {
                    a.CrossFade(hl.Hash, 0.1f, l, Mathf.Repeat(hl.Time, 1f));
                    stats.Fades++;
                }
                if (hl.Hash != 0) e.AppliedHash[l] = hl.Hash;
            }
            e.Snap = false;
        }

        /// <summary>A short description of every actor (smoke dump and the trace run).</summary>
        public string Describe()
        {
            var sb = new StringBuilder();
            foreach (ActorDef d in actors)
            {
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(d.Id).Append(" [").Append(d.Renderers.Length).Append(" renderers, ").Append(d.Lights.Length).Append(" lights");
                if (d.Animator != null) sb.Append(", animator ").Append(d.Animator.layerCount).Append(" layers ").Append(d.Params.Length).Append(" params");
                if (d.Root != null) sb.Append(", layer ").Append(LayerMask.LayerToName(d.Root.gameObject.layer));
                sb.Append("]");
            }
            return sb.ToString();
        }
    }
}
