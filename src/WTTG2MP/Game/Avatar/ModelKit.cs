using System.Collections.Generic;
using UnityEngine;

namespace WTTG2MP.Game.Avatar
{
    /// <summary>
    /// One rig that lends its clips to the player model (decisions R85): the game object whose stripped copy plays them, the
    /// rest rotations of its bones (from its mesh's bind poses, in its root frame) and the clips it lends.
    /// </summary>
    internal sealed class ClipSource
    {
        public string Name;
        public GameObject Template;
        public readonly Dictionary<string, Quaternion> Rest = new Dictionary<string, Quaternion>();
        public Vector3 HipsRest;
        public readonly List<AnimationClip> Clips = new List<AnimationClip>();
        /// <summary>The clips' walking speed in metres per second (their root motion, or a measured default).</summary>
        public readonly List<float> Speeds = new List<float>();
    }

    /// <summary>
    /// Where the player model comes from, found once per world in the player's own install (decisions R84): the body is
    /// <c>EnemyPool/AdamLOL/Adam</c> (the game's ending NPC, a man in a suit with short dark hair and a real face, kept hidden
    /// in every world by <see cref="AdamLOLHook"/>); its only clip is a clap, so idle and walking come from the hitman's
    /// rig and running from the breather's (all four are Mixamo rigs with the same bone names). Nothing is copied to disk.
    /// </summary>
    internal static class ModelKit
    {
        /// <summary>The bones the model drives, parents before children (Mixamo names).</summary>
        public static readonly string[] Bones =
        {
            "Hips", "Spine", "Spine1", "Spine2", "Neck", "Head",
            "LeftShoulder", "LeftArm", "LeftForeArm", "LeftHand",
            "RightShoulder", "RightArm", "RightForeArm", "RightHand",
            "LeftUpLeg", "LeftLeg", "LeftFoot", "LeftToeBase",
            "RightUpLeg", "RightLeg", "RightFoot", "RightToeBase",
        };

        static GameObject body;
        static ClipSource walker, runner;

        public static string Problem { get; private set; }
        public static GameObject Body { get { return body; } }
        /// <summary>Idle (clip 0) and walk (clip 1).</summary>
        public static ClipSource Walker { get { return walker; } }
        /// <summary>Run (clip 0).</summary>
        public static ClipSource Runner { get { return runner; } }

        /// <summary>Finds the sources in the loaded world (again after a world change); false with <see cref="Problem"/> set.</summary>
        public static bool Ensure()
        {
            if (body != null && walker != null && walker.Template != null) return true;
            body = null;
            walker = runner = null;
            AdamLOLHook adam = AdamLOLHook.Ins;
            Transform t = adam != null ? adam.transform.Find("Adam") : null;
            if (t == null || t.GetComponentsInChildren<SkinnedMeshRenderer>(true).Length == 0)
            {
                Problem = "the game's AdamLOL model is not in this world";
                return false;
            }
            HitmanBehaviour hitman = HitmanBehaviour.Ins;
            if (hitman == null)
            {
                Problem = "the hitman's rig (idle and walk clips) is not in this world";
                return false;
            }
            walker = Source("Hitman", hitman.gameObject, new[] { "idle", "walkSlow1" }, new[] { 0f, 1.15f });
            if (walker == null) return false;
            BreatherBehaviour breather = BreatherBehaviour.Ins;
            runner = breather != null ? Source("Breather", breather.gameObject, new[] { "rush" }, new[] { 4.2f }) : null;
            if (runner == null) MpLog.Warn("player model: no running clip (" + Problem + "); running uses a fast walk");
            body = t.gameObject;
            Problem = null;
            return true;
        }

        static ClipSource Source(string name, GameObject go, string[] clipNames, float[] defaults)
        {
            Animator a = go.GetComponent<Animator>();
            SkinnedMeshRenderer skin = null;
            foreach (SkinnedMeshRenderer r in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (skin == null || r.bones.Length > skin.bones.Length) skin = r;
            if (a == null || a.runtimeAnimatorController == null || skin == null || skin.sharedMesh == null)
            {
                Problem = name + " has no animator or skin";
                return null;
            }
            var s = new ClipSource { Name = name, Template = go };
            RestRotations(go.transform, skin, s.Rest);
            Transform hips = Find(go.transform, "Hips");
            if (hips == null || !s.Rest.ContainsKey("Hips"))
            {
                Problem = name + " has no Hips bone";
                return null;
            }
            s.HipsRest = hips.localPosition;
            AnimationClip[] all = a.runtimeAnimatorController.animationClips;
            for (int i = 0; i < clipNames.Length; i++)
            {
                AnimationClip c = null;
                foreach (AnimationClip x in all) if (x != null && x.name == clipNames[i]) { c = x; break; }
                if (c == null)
                {
                    Problem = name + " has no clip '" + clipNames[i] + "'";
                    return null;
                }
                s.Clips.Add(c);
                float speed = new Vector3(c.averageSpeed.x, 0f, c.averageSpeed.z).magnitude;
                s.Speeds.Add(speed > 0.3f ? speed : defaults[i]);
            }
            return s;
        }

        /// <summary>Rest rotations of the driven bones in <paramref name="root"/>'s frame, from <paramref name="skin"/>'s bind poses.</summary>
        public static void RestRotations(Transform root, SkinnedMeshRenderer skin, Dictionary<string, Quaternion> into)
        {
            Matrix4x4 skinToRoot = root.worldToLocalMatrix * skin.transform.localToWorldMatrix;
            Transform[] bones = skin.bones;
            Matrix4x4[] bind = skin.sharedMesh.bindposes;
            var wanted = new HashSet<string>(Bones);
            for (int i = 0; i < bones.Length && i < bind.Length; i++)
            {
                if (bones[i] == null || !wanted.Contains(bones[i].name) || into.ContainsKey(bones[i].name)) continue;
                into[bones[i].name] = RotationOf(skinToRoot * bind[i].inverse);
            }
        }

        public static Quaternion RotationOf(Matrix4x4 m)
        {
            Vector3 f = m.GetColumn(2), u = m.GetColumn(1);
            if (f.sqrMagnitude < 1e-12f || u.sqrMagnitude < 1e-12f) return Quaternion.identity;
            return Quaternion.LookRotation(f, u);
        }

        public static Transform Find(Transform t, string name)
        {
            if (t.name == name) return t;
            for (int i = 0; i < t.childCount; i++)
            {
                Transform r = Find(t.GetChild(i), name);
                if (r != null) return r;
            }
            return null;
        }
    }
}
