using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using WTTG2MP.Core.Avatar;
using WTTG2MP.Core.Interp;

namespace WTTG2MP.Game.Avatar
{
    /// <summary>
    /// The other player as a human model of the game (decisions R84-R85): an inert copy of the game's Adam model
    /// (<see cref="ModelKit"/>), recoloured per look, posed every frame from the mirrored state. Idle and walk clips play
    /// on a hidden, stripped copy of the hitman's skeleton, the run clip on one of the breather's; each bone's change from
    /// its rest pose is carried over to Adam's bone (Core <see cref="Retarget"/>), because the rigs' bones have other local
    /// axes. On top: sitting and ducking legs (two-bone IK), leaning, the arms at the PC or bracing a door, and the head
    /// turned to where the player looks. No collider, camera, audio or game behaviour; layer "Ignore Raycast".
    /// </summary>
    internal sealed class PlayerModel : MonoBehaviour, IAvatarView
    {
        const int Hips = 0, Spine = 1, Spine1 = 2, Spine2 = 3, Neck = 4, Head = 5;
        const int LArm = 7, LFore = 8, RArm = 11, RFore = 12;
        const int LUpLeg = 14, LLeg = 15, LFoot = 16, RUpLeg = 18, RLeg = 19, RFoot = 20;
        /// <summary>The chair's seat above the floor, and how far a full duck drops the hips (model metres).</summary>
        const float SeatHeight = 0.5f, CrouchHipDrop = 0.42f;

        static readonly string[] ChildOf =
        {
            "Spine", "Spine1", "Spine2", "Neck", "Head", "HeadTop_End",
            "LeftArm", "LeftForeArm", "LeftHand", "LeftHandMiddle1",
            "RightArm", "RightForeArm", "RightHand", "RightHandMiddle1",
            "LeftLeg", "LeftFoot", "LeftToeBase", "LeftToe_End",
            "RightLeg", "RightFoot", "RightToeBase", "RightToe_End",
        };

        sealed class Rig
        {
            public string Name;
            public GameObject Proxy;
            public PlayableGraph Graph;
            public AnimationMixerPlayable Mixer;
            public AnimationClipPlayable[] Clips;
            public float[] Times;
            public float[] Speeds;
            public Transform[] Bones;
            public Quaternion[] Rest;
            public Transform Hips;
            public Vector3 HipsRest;
        }

        readonly int n = ModelKit.Bones.Length;
        Transform body;
        Transform[] bones;
        int[] parent;
        Quaternion[] rest;
        Vector3[] dirLocal;
        float[] lengths;
        Quaternion[] posed, clip;
        Vector3 hipsRest;
        float footRestY;
        Rig walker, runner;
        AvatarMotion motion;
        PoseSample sample;
        bool haveSample;
        MotionPose pose;
        float scale = 1f;
        Transform eyeL, eyeR;
        Vector3 eyeRest;
        Vector3 headUpLocal, headFwdLocal;
        float headTopLen = 0.2f;
        GhostLabel label;
        Light torch;
        Renderer[] renderers;
        /// <summary>Parts hidden on purpose (an eye without its socket bones): never switched on again.</summary>
        readonly HashSet<Renderer> hiddenParts = new HashSet<Renderer>();
        bool drawn = true;
        Camera labelCam;
        readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        bool visible = true;
        bool shown = true;
        float armBlend;
        ArmPose arms = ArmPose.Natural;
        float sitBlend;
        float lastTime = -1f;

        public LookId Look { get; private set; }
        public static string LastProblem { get; private set; }
        public float Scale { get { return scale; } }
        public MotionPose LastPose { get { return pose; } }
        public string Rigs { get { return walker.Name + (runner != null ? "+" + runner.Name : ""); } }

        /// <summary>A model for <paramref name="playerName"/> in <paramref name="look"/>; null (with <see cref="LastProblem"/>) when it cannot be built.</summary>
        public static PlayerModel TryCreate(string playerName, PlayerLook look)
        {
            LastProblem = HookTargets.AvatarEnumProblem();
            if (LastProblem != null) return null; // the pose mapping would read the game's states wrong (review M2)
            if (!ModelKit.Ensure())
            {
                LastProblem = ModelKit.Problem;
                return null;
            }
            var root = new GameObject("WTTG2MP_PlayerModel");
            PlayerModel m = null;
            try
            {
                m = root.AddComponent<PlayerModel>();
                m.Build(playerName, look);
                return m;
            }
            catch (Exception e)
            {
                LastProblem = e.GetType().Name + ": " + e.Message;
                MpLog.Warn("player model could not be built: " + e);
                UnityEngine.Object.Destroy(root);
                return null;
            }
        }

        void Build(string playerName, PlayerLook look)
        {
            Look = look.Id;
            GameObject copy = InertClone.Make(ModelKit.Body, "Body");
            body = copy.transform;
            body.SetParent(transform, false);
            body.localPosition = Vector3.zero;
            body.localRotation = Quaternion.identity;
            body.localScale = Vector3.one;

            bones = new Transform[n];
            for (int i = 0; i < n; i++)
            {
                bones[i] = ModelKit.Find(body, ModelKit.Bones[i]);
                if (bones[i] == null && (i <= Head || i >= LUpLeg && i != 17 && i != 21)) throw new InvalidOperationException("the model has no bone " + ModelKit.Bones[i]);
            }
            parent = new int[n];
            for (int i = 0; i < n; i++)
            {
                parent[i] = -1;
                if (bones[i] == null) continue;
                for (Transform p = bones[i].parent; p != null && p != body; p = p.parent)
                {
                    int k = Array.IndexOf(bones, p);
                    if (k >= 0) { parent[i] = k; break; }
                }
            }
            ApplyRestPose();
            // the game's controller would keep playing Adam's clap on the bones the pose leaves alone (fingers, face):
            // switched off before it ever ran, they stay at the bind pose (review L2)
            foreach (Animator a in body.GetComponentsInChildren<Animator>(true)) a.enabled = false;
            FixEyes();
            rest = new Quaternion[n];
            dirLocal = new Vector3[n];
            lengths = new float[n];
            for (int i = 0; i < n; i++)
            {
                if (bones[i] == null) continue;
                rest[i] = bones[i].rotation;
                Transform c = ModelKit.Find(bones[i], ChildOf[i]);
                if (c != null && c != bones[i])
                {
                    Vector3 d = c.position - bones[i].position;
                    lengths[i] = d.magnitude;
                    dirLocal[i] = Quaternion.Inverse(bones[i].rotation) * (lengths[i] > 1e-5f ? d / lengths[i] : Vector3.up);
                }
            }
            hipsRest = bones[Hips].localPosition;
            footRestY = bones[LFoot].position.y;
            eyeL = ModelKit.Find(body, "L_Eye");
            eyeR = ModelKit.Find(body, "R_Eye");
            eyeRest = EyePoint();
            Transform top = ModelKit.Find(bones[Head], "HeadTop_End");
            headUpLocal = top != null && lengths[Head] > 0.05f ? dirLocal[Head] : Quaternion.Inverse(rest[Head]) * Vector3.up;
            if (top != null && lengths[Head] > 0.05f) headTopLen = lengths[Head];
            headFwdLocal = Quaternion.Inverse(rest[Head]) * Vector3.forward;

            Paint(look);
            var shown = new List<Renderer>();
            foreach (Renderer r in body.GetComponentsInChildren<Renderer>(true))
            {
                if (hiddenParts.Contains(r)) continue;
                r.enabled = true;
                var s = r as SkinnedMeshRenderer;
                if (s != null) s.updateWhenOffscreen = true;
                shown.Add(r);
            }
            renderers = shown.ToArray();

            walker = MakeRig(ModelKit.Walker);
            runner = ModelKit.Runner != null ? MakeRig(ModelKit.Runner) : null;

            float feet = 0.915f, eye = 1.62f;
            roamController roam = roamController.Ins;
            if (roam != null)
            {
                var cc = roam.GetComponent<CharacterController>();
                if (cc != null) feet = cc.height * 0.5f - cc.center.y;
                if (roam.HeadTiltHolder != null)
                    eye = roam.transform.InverseTransformPoint(roam.HeadTiltHolder.TransformPoint(roam.DefaultCameraPOS)).y + feet;
            }
            motion = new AvatarMotion(feet, Mathf.Clamp(eye, 1.3f, 1.95f));
            scale = Mathf.Clamp(motion.StandEye / Mathf.Max(0.5f, eyeRest.y), 0.85f, 1.1f);
            transform.localScale = Vector3.one * scale;

            label = GhostLabel.Build(transform, playerName);
            label.transform.localScale /= scale;
            var torchGo = new GameObject("Torch");
            torchGo.transform.SetParent(transform, false);
            torch = torchGo.AddComponent<Light>();
            torch.type = LightType.Spot;
            torch.range = 12f;
            torch.spotAngle = 55f;
            torch.intensity = 1.2f;
            torch.shadows = LightShadows.None;
            torch.enabled = false;

            int layer = LayerMask.NameToLayer("Ignore Raycast");
            SetLayer(transform, layer < 0 ? 2 : layer);
            posed = new Quaternion[n];
            clip = new Quaternion[n];
            copy.SetActive(true);
            MpLog.Info("player model built for " + playerName + ": " + Look + " look, rigs " + Rigs + ", eye " + eyeRest.y.ToString("0.00")
                + " m, scale " + scale.ToString("0.00") + " (camera eye " + motion.StandEye.ToString("0.00") + " m), " + renderers.Length + " renderers");
        }

        /// <summary>
        /// Puts every skinned bone at its bind pose (the scene copy's bones hold whatever the game left in them). A bone is
        /// placed relative to its nearest skinned ancestor through a mesh that holds both (the smallest such mesh first), so
        /// meshes bound in different poses (the hands) stay attached.
        /// </summary>
        void ApplyRestPose()
        {
            var skins = new List<SkinnedMeshRenderer>(body.GetComponentsInChildren<SkinnedMeshRenderer>(true));
            skins.RemoveAll(s => s.sharedMesh == null);
            // the mesh with the fewest bones first: a bone's own small mesh (an eye) or the body binds it for real, while a
            // bigger mesh may carry it unweighted with a stale bind pose (the hands mesh's arms, the head mesh's eyes)
            skins.Sort((a, b) => a.bones.Length.CompareTo(b.bones.Length));
            var bindOf = new Dictionary<Transform, List<KeyValuePair<int, Matrix4x4>>>();
            for (int s = 0; s < skins.Count; s++)
            {
                Matrix4x4 skinToBody = body.worldToLocalMatrix * skins[s].transform.localToWorldMatrix;
                Transform[] bs = skins[s].bones;
                Matrix4x4[] bp = skins[s].sharedMesh.bindposes;
                for (int i = 0; i < bs.Length && i < bp.Length; i++)
                {
                    if (bs[i] == null) continue;
                    List<KeyValuePair<int, Matrix4x4>> l;
                    if (!bindOf.TryGetValue(bs[i], out l)) bindOf[bs[i]] = l = new List<KeyValuePair<int, Matrix4x4>>();
                    l.Add(new KeyValuePair<int, Matrix4x4>(s, skinToBody * bp[i].inverse));
                }
            }
            Place(body, bindOf);
        }

        void Place(Transform t, Dictionary<Transform, List<KeyValuePair<int, Matrix4x4>>> bindOf)
        {
            List<KeyValuePair<int, Matrix4x4>> mine;
            if (t != body && bindOf.TryGetValue(t, out mine))
            {
                // only through the bone's preferred mesh: an eye is placed by its own eye mesh, never through the head mesh
                Matrix4x4 world = body.localToWorldMatrix * mine[0].Value;
                for (Transform a = t.parent; a != null && a != body; a = a.parent)
                {
                    List<KeyValuePair<int, Matrix4x4>> theirs;
                    if (!bindOf.TryGetValue(a, out theirs)) continue;
                    int k = theirs.FindIndex(p => p.Key == mine[0].Key);
                    if (k < 0) continue;
                    world = a.localToWorldMatrix * (theirs[k].Value.inverse * mine[0].Value);
                    break;
                }
                t.SetPositionAndRotation(world.GetColumn(3), ModelKit.RotationOf(world));
            }
            for (int i = 0; i < t.childCount; i++) Place(t.GetChild(i), bindOf);
        }

        /// <summary>
        /// Adam's eye bones are bound away from the sockets (the game's own clip moves them in), so each eye mesh gets a bone
        /// of its own under the head that holds it in its socket: halfway between that side's middle brow and cheek bones, a
        /// little behind them. Without those bones the eyes are hidden rather than left floating.
        /// </summary>
        void FixEyes()
        {
            Transform headBone = bones[Head];
            foreach (SkinnedMeshRenderer s in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (s.sharedMesh == null || s.bones.Length != 1 || s.name.IndexOf("Eye", StringComparison.OrdinalIgnoreCase) < 0) continue;
                Transform eye = s.bones[0];
                string side = eye != null && eye.name.StartsWith("R", StringComparison.Ordinal) ? "R_" : "L_";
                Transform brow = ModelKit.Find(headBone, side + "Brow02"), cheek = ModelKit.Find(headBone, side + "Cheeck");
                if (eye == null || brow == null || cheek == null)
                {
                    s.enabled = false;
                    hiddenParts.Add(s);
                    continue;
                }
                Vector3 socket = (brow.position + cheek.position) * 0.5f;
                Vector3 back = headBone.position - socket;
                back.y = 0f;
                // a twin of the eye bone (same rotation and scale: the eye meshes are bound in another unit), moved so the
                // eye mesh's centre sits in the socket, then hung under the head
                var fix = new GameObject("WTTG2MP_" + side + "EyeFix").transform;
                fix.SetParent(eye.parent, false);
                fix.localPosition = eye.localPosition;
                fix.localRotation = eye.localRotation;
                fix.localScale = eye.localScale;
                Vector3 centreInBone = s.sharedMesh.bindposes[0].MultiplyPoint3x4(s.sharedMesh.bounds.center);
                // the brow-cheek midpoint is on the skin: the eyeball's centre sits most of its radius behind it
                Vector3 e = s.sharedMesh.bounds.extents;
                Matrix4x4 toWorld = fix.localToWorldMatrix * s.sharedMesh.bindposes[0];
                float radius = Mathf.Max(toWorld.MultiplyVector(new Vector3(e.x, 0f, 0f)).magnitude, toWorld.MultiplyVector(new Vector3(0f, e.y, 0f)).magnitude, toWorld.MultiplyVector(new Vector3(0f, 0f, e.z)).magnitude);
                socket += back.normalized * Mathf.Clamp(radius * 0.85f, 0.005f, 0.03f);
                fix.position += socket - fix.TransformPoint(centreInBone);
                fix.SetParent(headBone, true);
                s.bones = new[] { fix };
                s.rootBone = fix;
            }
        }

        /// <summary>
        /// Recolours the look's textures ahead of time (review pmodel L3): called when a session's world goes live, behind the
        /// start cinematic, so the other player's first appearance does not stall for the ~0.1 s texture work. False when the
        /// model cannot be made (the ghost will be used; nothing to warm).
        /// </summary>
        public static bool Prewarm(PlayerLook look)
        {
            if (HookTargets.AvatarEnumProblem() != null || !ModelKit.Ensure()) return false;
            foreach (Renderer r in ModelKit.Body.GetComponentsInChildren<Renderer>(true))
                foreach (Material src in r.sharedMaterials)
                {
                    if (src == null) continue;
                    bool head = src.name.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0;
                    Texture tex = src.HasProperty("_MainTex") ? src.mainTexture : null;
                    if (tex != null && (!head || look.Hair.HasValue)) Recolorer.Get(tex, look, head);
                }
            return true;
        }

        void Paint(PlayerLook look)
        {
            var copies = new Dictionary<Material, Material>();
            foreach (Renderer r in body.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material src = mats[i];
                    if (src == null) continue;
                    Material dst;
                    if (!copies.TryGetValue(src, out dst))
                    {
                        bool head = src.name.IndexOf("Head", StringComparison.OrdinalIgnoreCase) >= 0;
                        Texture tex = src.HasProperty("_MainTex") ? src.mainTexture : null;
                        dst = new Material(src) { name = src.name + " (WTTG2MP " + look.Id + ")" };
                        owned.Add(dst);
                        if (tex != null && (!head || look.Hair.HasValue))
                        {
                            Texture2D re = Recolorer.Get(tex, look, head);
                            if (re != null) dst.mainTexture = re;
                        }
                        copies[src] = dst;
                    }
                    mats[i] = dst;
                }
                r.sharedMaterials = mats;
            }
        }

        Rig MakeRig(ClipSource src)
        {
            GameObject proxy = InertClone.Make(src.Template, "WTTG2MP_PlayerModelRig_" + src.Name);
            foreach (Renderer r in proxy.GetComponentsInChildren<Renderer>(true)) UnityEngine.Object.DestroyImmediate(r);
            foreach (MeshFilter f in proxy.GetComponentsInChildren<MeshFilter>(true)) UnityEngine.Object.DestroyImmediate(f);
            proxy.transform.SetParent(transform, false);
            proxy.transform.localPosition = Vector3.zero;
            proxy.transform.localRotation = Quaternion.identity;
            Animator anim = proxy.GetComponent<Animator>();
            anim.runtimeAnimatorController = null;
            proxy.SetActive(true);
            var rig = new Rig { Name = src.Name, Proxy = proxy, HipsRest = src.HipsRest };
            rig.Graph = PlayableGraph.Create("WTTG2MP " + src.Name);
            try
            {
                Connect(rig, src, anim);
            }
            catch
            {
                rig.Graph.Destroy(); // not yet in a field OnDestroy cleans up
                throw;
            }
            return rig;
        }

        void Connect(Rig rig, ClipSource src, Animator anim)
        {
            rig.Graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(rig.Graph, "pose", anim);
            int count = src.Clips.Count;
            rig.Mixer = AnimationMixerPlayable.Create(rig.Graph, count);
            rig.Clips = new AnimationClipPlayable[count];
            rig.Times = new float[count];
            rig.Speeds = src.Speeds.ToArray();
            for (int i = 0; i < count; i++)
            {
                rig.Clips[i] = AnimationClipPlayable.Create(rig.Graph, src.Clips[i]);
                rig.Clips[i].SetApplyFootIK(false);
                rig.Graph.Connect(rig.Clips[i], 0, rig.Mixer, i);
                rig.Mixer.SetInputWeight(i, i == 0 ? 1f : 0f);
            }
            output.SetSourcePlayable(rig.Mixer);
            rig.Bones = new Transform[n];
            rig.Rest = new Quaternion[n];
            for (int i = 0; i < n; i++)
            {
                rig.Bones[i] = ModelKit.Find(rig.Proxy.transform, ModelKit.Bones[i]);
                Quaternion q;
                if (rig.Bones[i] != null && src.Rest.TryGetValue(ModelKit.Bones[i], out q)) rig.Rest[i] = q;
                else rig.Bones[i] = null;
            }
            rig.Hips = rig.Bones[Hips];
        }

        Vector3 EyePoint()
        {
            if (eyeL != null && eyeR != null) return body.InverseTransformPoint((eyeL.position + eyeR.position) * 0.5f);
            return body.InverseTransformPoint(bones[Head].position) + new Vector3(0f, 0.1f, 0.08f);
        }

        static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i), layer);
        }

        // ---------------------------------------------------------------- IAvatarView

        public GameObject Root { get { return gameObject; } }
        public string Kind { get { return "model"; } }
        public bool Visible { get { return visible && shown; } }
        public Vector3 HeadPosition { get { return bones[Head].position; } }

        public void SetName(string playerName)
        {
            if (label != null) label.SetName(playerName);
        }

        public void SetVisible(bool v)
        {
            visible = v;
            Show(visible && shown);
        }

        bool labelHidden;

        public void SetLabelHidden(bool hidden)
        {
            labelHidden = hidden;
            if (label != null) label.SetVisible(Visible && !hidden);
        }

        void Show(bool on)
        {
            if (renderers == null) return;
            if (label != null) label.SetVisible(on && !labelHidden);
            if (drawn == on) return;
            drawn = on;
            foreach (Renderer r in renderers) if (r != null) r.enabled = on;
            if (!on && torch != null) torch.enabled = false;
        }

        public void Apply(PoseSample p)
        {
            sample = p;
            haveSample = true;
        }

        public bool FaceBox(out Vector3 center, out Quaternion rotation, out Vector3 half)
        {
            Transform h = bones[Head];
            Vector3 up = h.rotation * headUpLocal, fwd = h.rotation * headFwdLocal;
            rotation = Quaternion.LookRotation(fwd, up);
            center = h.position + up * (headTopLen * 0.45f * scale) + fwd * (0.02f * scale);
            half = new Vector3(0.11f, 0.14f, 0.125f) * scale;
            return Visible;
        }

        // ---------------------------------------------------------------- posing

        void LateUpdate()
        {
            if (!haveSample) return;
            float now = Time.realtimeSinceStartup;
            float dt = lastTime < 0f ? 1f / 60f : Mathf.Clamp(now - lastTime, 0.0001f, 0.25f);
            lastTime = now;
            var input = new MotionInput
            {
                Body = sample.Body,
                Head = sample.Head,
                Yaw = sample.Yaw,
                Pitch = sample.Pitch,
                PlayerState = sample.PlayerState,
                ControllerState = sample.ControllerState,
            };
            pose = motion.Step(input, dt);
            shown = pose.Pose != BodyPose.Hidden;
            Show(visible && shown);
            if (!Visible) return;

            transform.rotation = Quaternion.Euler(0f, pose.BodyYaw, 0f);
            Animate(dt);
            sitBlend = Mathf.MoveTowards(sitBlend, pose.Pose == BodyPose.Sit ? 1f : 0f, dt / 0.35f);
            if (pose.Arms != arms && armBlend <= 0.001f) arms = pose.Arms;
            armBlend = Mathf.MoveTowards(armBlend, pose.Arms == arms && arms != ArmPose.Natural ? 1f : 0f, dt / 0.3f);
            Pose();

            // feet on the controller's floor; seated, the eyes go to the sender's eyes (the roam root means nothing at the desk)
            var head = new Vector3(sample.Head.X, sample.Head.Y, sample.Head.Z);
            var root = new Vector3(sample.Body.X, sample.Body.Y - motion.FeetBelowRoot, sample.Body.Z);
            transform.position = root;
            if (sitBlend > 0f)
            {
                Vector3 eye = transform.TransformPoint(EyePoint());
                Vector3 shift = head - eye;
                if (shift.magnitude > 1.5f) shift = shift.normalized * 1.5f;
                transform.position = root + shift * sitBlend;
            }

            if (label != null)
            {
                label.transform.position = bones[Head].position + Vector3.up * (0.38f * scale);
                if (labelCam == null || !labelCam.isActiveAndEnabled) labelCam = Camera.main;
                Camera cam = labelCam;
                if (cam != null) label.transform.rotation = Quaternion.LookRotation(label.transform.position - cam.transform.position);
            }
            torch.enabled = sample.FlashlightOn;
            if (torch.enabled)
            {
                torch.transform.position = head;
                torch.transform.rotation = Quaternion.Euler(Angles.Wrap180(sample.Pitch), sample.Yaw, 0f);
            }
        }

        void Animate(float dt)
        {
            float runW = runner != null ? pose.Run : 0f;
            float walkW = pose.Walk + pose.Run; // the walk also swings the arms while running
            float idleW = pose.Idle;
            float sum = idleW + walkW;
            Rig w = walker;
            w.Mixer.SetInputWeight(0, sum > 1e-4f ? idleW / sum : 1f);
            w.Mixer.SetInputWeight(1, sum > 1e-4f ? walkW / sum : 0f);
            float sign = pose.Backwards ? -1f : 1f;
            float walkRate = pose.Speed > 0.05f ? Mathf.Clamp(pose.Speed / w.Speeds[1], 0.6f, 2.4f) : 1f;
            Step(w, 0, dt);
            Step(w, 1, dt * walkRate * sign);
            w.Graph.Evaluate(0f);
            if (runner != null && runW > 0.001f)
            {
                runner.Mixer.SetInputWeight(0, 1f);
                Step(runner, 0, dt * Mathf.Clamp(pose.Speed / runner.Speeds[0], 0.7f, 1.5f) * sign);
                runner.Graph.Evaluate(0f);
            }
        }

        static void Step(Rig r, int i, float dt)
        {
            float len = Mathf.Max(0.01f, r.Clips[i].GetAnimationClip().length);
            r.Times[i] = Mathf.Repeat(r.Times[i] + dt, len);
            r.Clips[i].SetTime(r.Times[i]);
        }

        /// <summary>The source rig's pose of bone <paramref name="i"/> carried over to the model (root frame), or the rest local.</summary>
        Quaternion FromRig(Rig r, int i, Quaternion parentGlobal)
        {
            if (r == null || r.Bones[i] == null)
            {
                Quaternion restParent = parent[i] >= 0 ? rest[parent[i]] : Quaternion.identity;
                return parentGlobal * (Quaternion.Inverse(restParent) * rest[i]);
            }
            Quaternion ps = Quaternion.Inverse(r.Proxy.transform.rotation) * r.Bones[i].rotation;
            return ps * Quaternion.Inverse(r.Rest[i]) * rest[i];
        }

        void Pose()
        {
            float runW = runner != null ? pose.Run : 0f;
            float crouch = pose.Crouch * (1f - sitBlend);
            Quaternion bodyRot = Quaternion.identity; // the root frame (the model's own yaw is on the root)
            for (int i = 0; i < n; i++)
            {
                if (bones[i] == null) continue;
                Quaternion pg = parent[i] >= 0 ? posed[parent[i]] : bodyRot;
                Quaternion pc = parent[i] >= 0 ? clip[parent[i]] : bodyRot;
                Quaternion q = FromRig(walker, i, pc);
                // the run clip (the breather's charge) for the legs and hips; its arms reach for a knife, so they and half of
                // the spine keep the walk's swing, which runs faster meanwhile
                float rw = runW * RunShare(i);
                if (rw > 0.001f) q = Quaternion.Slerp(q, FromRig(runner, i, pc), rw);
                clip[i] = q;
                // the parent's overlay carries over to the child
                Quaternion carry = pg * Quaternion.Inverse(pc);
                Quaternion g = carry * q;
                g = Overlay(i, g, crouch);
                posed[i] = g;
                bones[i].localRotation = Quaternion.Inverse(pg) * g;
                if (i == Hips) bones[i].localPosition = HipsPosition(crouch, runW);
            }
        }

        static float RunShare(int i)
        {
            if (i == Hips || i >= LUpLeg) return 1f;
            if (i == Spine || i == Spine1 || i == Spine2) return 0.45f;
            if (i == Neck || i == Head) return 0.5f;
            return 0f;
        }

        Vector3 HipsPosition(float crouch, float runW)
        {
            Vector3 p = hipsRest;
            Rig src = walker;
            if (src.Hips != null)
            {
                float ratio = hipsRest.y / Mathf.Max(0.3f, src.HipsRest.y);
                Vector3 d = (src.Hips.localPosition - src.HipsRest) * ratio;
                if (runW > 0.001f && runner != null && runner.Hips != null)
                {
                    float rr = hipsRest.y / Mathf.Max(0.3f, runner.HipsRest.y);
                    d = Vector3.Lerp(d, (runner.Hips.localPosition - runner.HipsRest) * rr, runW);
                }
                p += new Vector3(d.x * 0.5f, d.y, d.z * 0.5f); // the clip's bob, but no drift away from the controller
            }
            p.y -= crouch * CrouchHipDrop;
            if (sitBlend > 0f) p = Vector3.Lerp(p, new Vector3(0f, SeatHeight + (hipsRest.y - SeatHeight) * 0.1f, -0.05f), sitBlend);
            return p;
        }

        Quaternion Overlay(int i, Quaternion g, float crouch)
        {
            switch (i)
            {
                case Hips:
                    if (sitBlend > 0f) g = Quaternion.Slerp(g, Quaternion.AngleAxis(-6f, Vector3.right) * rest[Hips], sitBlend);
                    return g;
                case Spine:
                case Spine1:
                case Spine2:
                {
                    float fwd = pose.LeanForward + crouch * 18f + (arms == ArmPose.Typing ? 8f * armBlend : 0f);
                    return Quaternion.AngleAxis(-pose.LeanSide / 3f, Vector3.forward) * Quaternion.AngleAxis(fwd / 3f, Vector3.right) * g;
                }
                case Neck:
                    return LookTurn(0.35f) * g;
                case Head:
                {
                    // the head follows the look; a touch of the clip's motion stays
                    Quaternion want = LookTurn(1f) * rest[Head];
                    return Quaternion.Slerp(want, g, 0.12f);
                }
                case LArm:
                case RArm:
                case LFore:
                case RFore:
                    if (armBlend <= 0f) return g;
                    return Quaternion.Slerp(g, AimBone(g, i, ArmDirection(i)), armBlend);
                case LUpLeg:
                case RUpLeg:
                case LLeg:
                case RLeg:
                case LFoot:
                case RFoot:
                {
                    float w = Mathf.Max(crouch, sitBlend);
                    if (w <= 0.001f) return g;
                    return Quaternion.Slerp(g, AimBone(g, i, LegDirection(i, crouch)), w);
                }
            }
            return g;
        }

        /// <summary>The look's turn (yaw then pitch, relative to the body), or a share of it.</summary>
        Quaternion LookTurn(float share)
        {
            return Quaternion.AngleAxis(pose.HeadYaw * share, Vector3.up) * Quaternion.AngleAxis(pose.HeadPitch * share, Vector3.right);
        }

        Quaternion AimBone(Quaternion g, int i, Vector3 desired)
        {
            if (lengths[i] <= 1e-5f || desired.sqrMagnitude < 1e-8f) return g;
            Vector3 now = g * dirLocal[i];
            return Quaternion.FromToRotation(now, desired) * g;
        }

        /// <summary>Arm directions in the root frame (+X right) for the seated and bracing poses.</summary>
        Vector3 ArmDirection(int i)
        {
            bool left = i == LArm || i == LFore;
            bool upper = i == LArm || i == RArm;
            float s = left ? -1f : 1f;
            switch (arms)
            {
                case ArmPose.Typing: return upper ? new Vector3(0.22f * s, -0.8f, 0.55f) : new Vector3(-0.22f * s, 0.12f, 1f);
                case ArmPose.Desk: return upper ? new Vector3(0.12f * s, -0.93f, 0.3f) : new Vector3(-0.3f * s, -0.3f, 0.9f);
                case ArmPose.Brace: return upper ? new Vector3(0.18f * s, -0.45f, 0.85f) : new Vector3(-0.1f * s, 0.25f, 1f);
            }
            return Vector3.zero;
        }

        /// <summary>Leg directions from two-bone IK: the hips where they are now, the feet on the floor under them (ducking) or in front (seated).</summary>
        Vector3 LegDirection(int i, float crouch)
        {
            bool left = i == LUpLeg || i == LLeg || i == LFoot;
            int up = left ? LUpLeg : RUpLeg, low = left ? LLeg : RLeg, foot = left ? LFoot : RFoot;
            if (i == foot) return new Vector3(0f, -0.25f, 1f); // flat, toes forward
            Vector3 hip = transform.InverseTransformPoint(bones[up].position);
            Vector3 seated = new Vector3(hip.x * 1.25f, footRestY, 0.42f);
            Vector3 ducked = new Vector3(hip.x * 1.1f, footRestY, 0.1f);
            Vector3 target = Vector3.Lerp(ducked, seated, sitBlend);
            Vec3 k = Retarget.Knee(V(hip), V(target), lengths[up], lengths[low], new Vec3(0f, 0.15f, 1f));
            Vector3 knee = new Vector3(k.X, k.Y, k.Z);
            return i == up ? knee - hip : target - knee;
        }

        static Vec3 V(Vector3 v) { return new Vec3(v.x, v.y, v.z); }

        void OnDestroy()
        {
            foreach (Rig r in new[] { walker, runner })
                if (r != null && r.Graph.IsValid()) r.Graph.Destroy();
            foreach (UnityEngine.Object o in owned) if (o != null) Destroy(o);
            owned.Clear();
        }
    }
}
