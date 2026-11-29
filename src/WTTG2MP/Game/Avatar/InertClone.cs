using System;
using System.Collections.Generic;
using UnityEngine;

namespace WTTG2MP.Game.Avatar
{
    /// <summary>
    /// A copy of a game model that does nothing but render (decisions R84): the original is instantiated under an inactive
    /// holder, so no Awake/OnEnable of the game's behaviours ever runs on the copy (no singleton is overwritten, no event
    /// subscribed), then everything but transforms, mesh renderers and the animator is destroyed: behaviours, colliders,
    /// rigid bodies, NavMesh agents, audio, lights, cameras, particles. The model's meshes, materials and clips stay in the
    /// player's own install; nothing is copied to disk.
    /// </summary>
    internal static class InertClone
    {
        /// <summary>
        /// Copies <paramref name="source"/> as an inactive, stripped object (the caller activates it). The copy's
        /// animator keeps the source's avatar and controller with events switched off.
        /// </summary>
        public static GameObject Make(GameObject source, string name)
        {
            if (source == null) return null;
            var holder = new GameObject("WTTG2MP_CloneHolder");
            holder.SetActive(false);
            GameObject copy = null;
            try
            {
                copy = UnityEngine.Object.Instantiate(source, holder.transform, false);
                copy.name = name;
                Strip(copy);
                copy.SetActive(false);
                copy.transform.SetParent(null, false);
            }
            finally
            {
                UnityEngine.Object.Destroy(holder);
            }
            Animator a = copy.GetComponent<Animator>();
            if (a != null)
            {
                a.fireEvents = false; // the game's clips call methods of behaviours that are gone
                a.applyRootMotion = false;
                a.cullingMode = AnimatorCullingMode.AlwaysAnimate; // the feeds render with disabled cameras
            }
            return copy;
        }

        static bool Keep(Component c)
        {
            return c is Transform || c is SkinnedMeshRenderer || c is MeshRenderer || c is MeshFilter || (c is Animator);
        }

        /// <summary>Destroys every component <see cref="Keep"/> does not keep, dependents before what they require.</summary>
        public static int Strip(GameObject root)
        {
            int removed = 0;
            for (int pass = 0; pass < 6; pass++)
            {
                var all = root.GetComponentsInChildren<Component>(true);
                var required = new HashSet<Type>();
                foreach (Component c in all)
                {
                    if (c == null || Keep(c)) continue;
                    foreach (object o in c.GetType().GetCustomAttributes(typeof(RequireComponent), true))
                    {
                        var rc = (RequireComponent)o;
                        if (rc.m_Type0 != null) required.Add(rc.m_Type0);
                        if (rc.m_Type1 != null) required.Add(rc.m_Type1);
                        if (rc.m_Type2 != null) required.Add(rc.m_Type2);
                    }
                }
                int before = removed;
                bool left = false;
                foreach (Component c in all)
                {
                    if (c == null || Keep(c)) continue;
                    left = true;
                    if (IsRequired(c.GetType(), required)) continue;
                    UnityEngine.Object.DestroyImmediate(c);
                    removed++;
                }
                if (!left) break;
                if (removed == before)
                {
                    // a cycle of requirements: break it by force (logs one error per component at worst)
                    foreach (Component c in all) if (c != null && !Keep(c)) { UnityEngine.Object.DestroyImmediate(c); removed++; }
                }
            }
            return removed;
        }

        static bool IsRequired(Type t, HashSet<Type> required)
        {
            foreach (Type r in required) if (r.IsAssignableFrom(t)) return true;
            return false;
        }
    }
}
