using UnityEngine;
using WTTG2MP.Core.Interp;

namespace WTTG2MP.Game.Avatar
{
    /// <summary>
    /// The other player as a ghost built from primitives (D11; since the player model chunk only the fallback when no game
    /// model can be built, decisions R84): capsule body, head cube, a name tag (a small world-space
    /// uGUI canvas, <see cref="GhostLabel"/>) and an optional
    /// flashlight. No collider, camera, AudioListener or CharacterController; layer "Ignore Raycast", so the game's
    /// interaction raycasts, door checks and hot zones never see it. It lives in the game scene and dies with it.
    /// </summary>
    internal sealed class GhostAvatar : MonoBehaviour, IAvatarView
    {
        // from the game enum, so a game change breaks the build instead of the ghost
        const byte StateDesk = (byte)PLAYER_STATE.DESK;
        const byte StateComputer = (byte)PLAYER_STATE.COMPUTER;
        const byte StateHiding = (byte)PLAYER_STATE.HIDING;

        static readonly Color GhostColor = new Color(0.45f, 0.9f, 1f, 0.8f);

        public static string ShaderUsed { get; private set; }

        Transform body;
        Transform head;
        GhostLabel label;
        Light torch;
        Renderer[] renderers;
        Material bodyMaterial;
        Material visorMaterial;
        bool visible = true;
        float feetBelowRoot = 0.9f;

        public static GhostAvatar Create(string playerName)
        {
            var root = new GameObject("WTTG2MP_Ghost");
            var g = root.AddComponent<GhostAvatar>();
            g.Build(playerName);
            return g;
        }

        void Build(string playerName)
        {
            bodyMaterial = MakeMaterial();
            body = Primitive(PrimitiveType.Capsule, "Body", bodyMaterial).transform;
            body.SetParent(transform, false);
            body.localScale = new Vector3(0.45f, 0.8f, 0.45f);
            head = Primitive(PrimitiveType.Cube, "Head", bodyMaterial).transform;
            head.SetParent(transform, false);
            head.localScale = new Vector3(0.24f, 0.26f, 0.26f);
            // a small "visor" so the facing direction is readable
            visorMaterial = MakeVisorMaterial();
            Transform visor = Primitive(PrimitiveType.Cube, "Visor", visorMaterial).transform;
            visor.SetParent(head, false);
            visor.localPosition = new Vector3(0f, 0.1f, 0.5f);
            visor.localScale = new Vector3(0.8f, 0.25f, 0.1f);

            label = GhostLabel.Build(transform, playerName);

            var torchGo = new GameObject("Torch");
            torchGo.transform.SetParent(head, false);
            torch = torchGo.AddComponent<Light>();
            torch.type = LightType.Spot;
            torch.range = 12f;
            torch.spotAngle = 55f;
            torch.intensity = 1.2f;
            torch.shadows = LightShadows.None;
            torch.enabled = false;

            int layer = LayerMask.NameToLayer("Ignore Raycast");
            if (layer < 0) layer = 2;
            SetLayer(transform, layer);
            renderers = GetComponentsInChildren<Renderer>(true);

            // Feet offset from the local player's CharacterController (same prefab on both machines).
            if (roamController.Ins != null)
            {
                var cc = roamController.Ins.GetComponent<CharacterController>();
                if (cc != null) feetBelowRoot = cc.height * 0.5f - cc.center.y;
            }
        }

        static GameObject Primitive(PrimitiveType type, string name, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Collider c = go.GetComponent<Collider>();
            if (c != null) DestroyImmediate(c); // never a physics object
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go;
        }

        static Shader FindShader()
        {
            string[] names = { "Unlit/Color", "Sprites/Default", "Legacy Shaders/Diffuse", "Standard" };
            for (int i = 0; i < names.Length; i++)
            {
                Shader s = Shader.Find(names[i]);
                if (s != null)
                {
                    ShaderUsed = names[i];
                    return s;
                }
            }
            ShaderUsed = "none";
            return null;
        }

        static Material MakeMaterial()
        {
            Shader s = FindShader();
            var m = s != null ? new Material(s) : new Material(Shader.Find("Hidden/Internal-Colored"));
            m.color = GhostColor;
            return m;
        }

        static Material MakeVisorMaterial()
        {
            Material m = MakeMaterial();
            m.color = new Color(0.05f, 0.1f, 0.15f, 1f);
            return m;
        }

        static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i), layer);
        }

        public void SetName(string playerName)
        {
            if (label != null) label.SetName(playerName);
        }

        public void SetVisible(bool v)
        {
            if (v == visible) return;
            visible = v;
            for (int i = 0; i < renderers.Length; i++) renderers[i].enabled = v;
            if (label != null) label.SetVisible(v && !labelHidden);
            if (!v) torch.enabled = false;
        }

        public bool Visible { get { return visible; } }

        public Vector3 HeadPosition { get { return head.position; } }

        public GameObject Root { get { return gameObject; } }

        public string Kind { get { return "ghost"; } }

        bool labelHidden;

        public void SetLabelHidden(bool hidden)
        {
            labelHidden = hidden;
            if (label != null) label.SetVisible(visible && !hidden);
        }

        public bool FaceBox(out Vector3 center, out Quaternion rotation, out Vector3 half)
        {
            center = head.position;
            rotation = head.rotation;
            half = new Vector3(0.14f, 0.15f, 0.15f);
            return visible;
        }

        public void Apply(PoseSample p)
        {
            if (p.PlayerState == StateHiding)
            {
                SetVisible(false); // hidden in a hiding spot: the ghost is hidden too
                return;
            }
            SetVisible(true);

            var headPos = new Vector3(p.Head.X, p.Head.Y, p.Head.Z);
            var root = new Vector3(p.Body.X, p.Body.Y, p.Body.Z);
            bool seated = p.PlayerState == StateDesk || p.PlayerState == StateComputer;

            float feetY = seated ? headPos.y - 1.25f : root.y - feetBelowRoot;
            float top = headPos.y - 0.18f; // neck
            float height = Mathf.Max(0.5f, top - feetY);
            Vector3 bodyBase = seated ? new Vector3(headPos.x, feetY, headPos.z) : new Vector3(root.x, feetY, root.z);

            transform.position = bodyBase;
            transform.rotation = Quaternion.Euler(0f, p.Yaw, 0f);
            body.position = bodyBase + Vector3.up * (height * 0.5f);
            body.localScale = new Vector3(0.45f, height * 0.5f, 0.45f); // capsule mesh is 2 units tall
            head.position = headPos;
            head.rotation = Quaternion.Euler(Angles.Wrap180(p.Pitch), p.Yaw, 0f);
            torch.enabled = p.FlashlightOn;
            label.transform.position = headPos + Vector3.up * 0.3f;
        }

        void OnDestroy()
        {
            // materials made with new Material() are not owned by the scene and would leak
            if (bodyMaterial != null) Destroy(bodyMaterial);
            if (visorMaterial != null) Destroy(visorMaterial);
        }

        void LateUpdate()
        {
            Camera cam = Camera.main;
            if (cam == null || label == null) return;
            // billboard: face the local viewer
            label.transform.rotation = Quaternion.LookRotation(label.transform.position - cam.transform.position);
        }
    }
}
