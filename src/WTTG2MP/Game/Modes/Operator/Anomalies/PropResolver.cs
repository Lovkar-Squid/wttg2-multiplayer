using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace WTTG2MP.Game.Modes.Operator.Anomalies
{
    /// <summary>
    /// Finds the curated table's objects in the guest's own world (decisions R60): a scene path of the game's <c>apartment</c>
    /// scene, "#n" picking the n-th object with that path (0-based, in hierarchy order). The index is built once per world.
    /// </summary>
    internal static class PropResolver
    {
        static readonly Dictionary<string, List<GameObject>> byPath = new Dictionary<string, List<GameObject>>();
        static int builtFor = -1;

        public static void Reset()
        {
            byPath.Clear();
            builtFor = -1;
            meshByName = null;
        }

        static void Build()
        {
            Scene s = SceneManager.GetSceneByName("apartment");
            int handle = s.IsValid() ? s.GetHashCode() : -1;
            if (handle == builtFor && byPath.Count > 0) return;
            byPath.Clear();
            builtFor = handle;
            if (!s.IsValid() || !s.isLoaded) return;
            foreach (GameObject root in s.GetRootGameObjects()) Add(root.transform, root.name);
        }

        static void Add(Transform t, string path)
        {
            List<GameObject> l;
            if (!byPath.TryGetValue(path, out l)) byPath[path] = l = new List<GameObject>();
            l.Add(t.gameObject);
            for (int i = 0; i < t.childCount; i++)
            {
                Transform c = t.GetChild(i);
                Add(c, path + "/" + c.name);
            }
        }

        /// <summary>The object at <paramref name="path"/> ("A/B/C" or "A/B/C#2"), or null.</summary>
        public static GameObject Find(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            Build();
            int index = 0;
            int hash = path.LastIndexOf('#');
            if (hash > 0 && int.TryParse(path.Substring(hash + 1), out index)) path = path.Substring(0, hash);
            else index = 0;
            List<GameObject> l;
            if (!byPath.TryGetValue(path, out l) || index < 0 || index >= l.Count) return null;
            return l[index];
        }

        static Dictionary<string, Mesh> meshByName;

        /// <summary>
        /// The mesh a proxy of <paramref name="r"/> draws, in <paramref name="r"/>'s own space: its own mesh when it is not static-
        /// batched; for a batched one (its filter holds the scene's "Combined Mesh") the original mesh kept by its own MeshCollider,
        /// or the mesh asset of the same name if the game keeps it in memory; null when only hiding is possible.
        /// </summary>
        public static Mesh CopyMesh(Renderer r)
        {
            if (r is SkinnedMeshRenderer) return null; // baked separately
            var mf = r.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return null;
            Mesh m = mf.sharedMesh;
            bool combined = r.isPartOfStaticBatch || m.name.StartsWith("Combined Mesh", StringComparison.Ordinal);
            if (!combined) return m;
            var mc = r.GetComponent<MeshCollider>();
            if (mc != null && mc.sharedMesh != null && !mc.sharedMesh.name.StartsWith("Combined", StringComparison.Ordinal)) return mc.sharedMesh;
            if (meshByName == null)
            {
                meshByName = new Dictionary<string, Mesh>();
                foreach (Mesh x in Resources.FindObjectsOfTypeAll<Mesh>())
                    if (x != null && !x.name.StartsWith("Combined", StringComparison.Ordinal) && !meshByName.ContainsKey(x.name)) meshByName[x.name] = x;
            }
            Mesh named;
            return meshByName.TryGetValue(r.name, out named) ? named : null;
        }

        /// <summary>"own", "collider", "named" or "" (see <see cref="CopyMesh"/>; the props smoke writes it).</summary>
        public static string CopySource(Renderer r)
        {
            Mesh m = CopyMesh(r);
            if (m == null) return "";
            var mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh == m) return "own";
            var mc = r.GetComponent<MeshCollider>();
            return mc != null && mc.sharedMesh == m ? "collider" : "named";
        }

        /// <summary>The path of <paramref name="t"/> with "#n" when other objects share it (the props smoke writes these).</summary>
        public static string PathOf(Transform t)
        {
            string p = t.name;
            for (Transform x = t.parent; x != null; x = x.parent) p = x.name + "/" + p;
            Build();
            List<GameObject> l;
            if (byPath.TryGetValue(p, out l) && l.Count > 1)
            {
                int i = l.IndexOf(t.gameObject);
                if (i > 0) return p + "#" + i;
            }
            return p;
        }
    }
}
