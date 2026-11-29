using System.Collections.Generic;
using UnityEngine;
using WTTG2MP.Game.Mirror.Threats;

namespace WTTG2MP.Game.Modes.Operator.Anomalies
{
    /// <summary>
    /// The Figure anomaly's dark person (plan "Figure"): one human model of the guest's own enemy pool baked into a static mesh
    /// (a model in the player's install, never shipped), drawn flat near-black so it reads as "a person", never as a specific
    /// enemy. A model whose baked pose is not a standing person (a T-pose or a crouch) is not used; then a person is built from
    /// primitives in code (head, torso, arms, legs). Built once per world.
    /// </summary>
    internal static class Silhouette
    {
        static Mesh mesh;
        static Material material;

        /// <summary>Where the mesh came from ("baked CultMale", "primitives"), for the log and the smoke.</summary>
        public static string Source { get; private set; }

        public static void Reset()
        {
            if (mesh != null) Object.Destroy(mesh);
            if (material != null) Object.Destroy(material);
            mesh = null;
            material = null;
            Source = null;
        }

        /// <summary>A new figure object (inactive), its feet at the origin; null when no shader is available.</summary>
        public static GameObject Create(string name)
        {
            if (mesh == null) Build();
            if (mesh == null || material == null) return null;
            var go = new GameObject(name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            go.SetActive(false);
            return go;
        }

        static void Build()
        {
            Shader s = Shader.Find("Unlit/Color");
            if (s == null) return;
            material = new Material(s) { hideFlags = HideFlags.HideAndDontSave };
            material.color = new Color(0.012f, 0.012f, 0.014f, 1f);
            mesh = Bake();
            if (mesh == null)
            {
                mesh = Primitives();
                Source = "primitives";
            }
            MpLog.Info("anomaly figure: " + Source + ", " + mesh.vertexCount + " vertices, " + mesh.bounds.size.ToString("F2"));
        }

        /// <summary>The first actor whose skinned parts bake into a standing person (1.45-2.1 m tall, at most 0.95 m wide).</summary>
        static Mesh Bake()
        {
            ThreatActorsGuest actors = Plugin.Instance != null ? Plugin.Instance.ActorsGuest : null;
            if (actors == null) return null;
            string[] prefer = { "CultMale", "Breather", "CultFemale", "Hitman", "DollMaker" };
            foreach (string p in prefer)
                foreach (ActorDef d in actors.Registry.All)
                {
                    if (d.Root == null || !d.Id.StartsWith(p, System.StringComparison.Ordinal)) continue;
                    Mesh m = BakeActor(d.Root);
                    if (m == null) continue;
                    Vector3 size = m.bounds.size;
                    if (size.y >= 1.45f && size.y <= 2.1f && Mathf.Max(size.x, size.z) <= 0.95f)
                    {
                        Source = "baked " + d.Id;
                        return m;
                    }
                    Object.Destroy(m);
                }
            return null;
        }

        static Mesh BakeActor(Transform root)
        {
            SkinnedMeshRenderer[] parts = root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (parts.Length == 0) return null;
            var combine = new List<CombineInstance>();
            var temp = new List<Mesh>();
            try
            {
                foreach (SkinnedMeshRenderer r in parts)
                {
                    if (r.sharedMesh == null) continue;
                    var baked = new Mesh();
                    r.BakeMesh(baked);
                    temp.Add(baked);
                    Matrix4x4 m = root.worldToLocalMatrix * Matrix4x4.TRS(r.transform.position, r.transform.rotation, Vector3.one);
                    for (int sub = 0; sub < baked.subMeshCount; sub++) combine.Add(new CombineInstance { mesh = baked, subMeshIndex = sub, transform = m });
                }
                if (combine.Count == 0) return null;
                var all = new Mesh { name = "WTTG2MP figure" };
                all.CombineMeshes(combine.ToArray(), true, true);
                // feet at the origin, centred
                Bounds b = all.bounds;
                Vector3 shift = new Vector3(-b.center.x, -b.min.y, -b.center.z);
                Vector3[] v = all.vertices;
                for (int i = 0; i < v.Length; i++) v[i] += shift;
                all.vertices = v;
                all.RecalculateBounds();
                return all;
            }
            finally
            {
                foreach (Mesh t in temp) Object.Destroy(t);
            }
        }

        /// <summary>A person from primitives (1.8 m, arms down, a slight hunch), feet at the origin.</summary>
        static Mesh Primitives()
        {
            var parts = new List<CombineInstance>();
            var made = new List<GameObject>();
            System.Action<PrimitiveType, Vector3, Vector3, Vector3> add = (type, pos, euler, scale) =>
            {
                GameObject g = GameObject.CreatePrimitive(type);
                made.Add(g);
                parts.Add(new CombineInstance { mesh = g.GetComponent<MeshFilter>().sharedMesh, transform = Matrix4x4.TRS(pos, Quaternion.Euler(euler), scale) });
            };
            add(PrimitiveType.Sphere, new Vector3(0f, 1.66f, 0.04f), Vector3.zero, new Vector3(0.21f, 0.25f, 0.23f));      // head
            add(PrimitiveType.Capsule, new Vector3(0f, 1.47f, 0.02f), Vector3.zero, new Vector3(0.11f, 0.06f, 0.11f));     // neck
            add(PrimitiveType.Capsule, new Vector3(0f, 1.17f, 0f), new Vector3(6f, 0f, 0f), new Vector3(0.4f, 0.33f, 0.24f)); // torso
            add(PrimitiveType.Capsule, new Vector3(-0.25f, 1.12f, 0.02f), new Vector3(4f, 0f, 6f), new Vector3(0.11f, 0.34f, 0.11f));  // arms
            add(PrimitiveType.Capsule, new Vector3(0.25f, 1.12f, 0.02f), new Vector3(4f, 0f, -6f), new Vector3(0.11f, 0.34f, 0.11f));
            add(PrimitiveType.Capsule, new Vector3(-0.1f, 0.44f, 0f), Vector3.zero, new Vector3(0.15f, 0.45f, 0.15f));     // legs
            add(PrimitiveType.Capsule, new Vector3(0.1f, 0.44f, 0f), Vector3.zero, new Vector3(0.15f, 0.45f, 0.15f));
            var m = new Mesh { name = "WTTG2MP figure" };
            m.CombineMeshes(parts.ToArray(), true, true);
            foreach (GameObject g in made) Object.Destroy(g);
            return m;
        }
    }
}
