using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using WTTG2MP.Core.Ui;

namespace WTTG2MP.Game.UI.Kit
{
    /// <summary>
    /// The one Screen Space Overlay canvas all mod UI lives on (uGUI from the game's own UnityEngine.UI, built from
    /// code). A CanvasScaler fits the 1600x900 reference into any window ("shrink", see Core ConsoleLayout), so 720p,
    /// 1080p and 4K look the same. Each screen gets its own nested canvas (layer), so a text that changes rebuilds only
    /// its own layer's batch. Clicks go through whichever EventSystem the scene has (the game has one for its computer);
    /// the mod adds its own only while there is none, and switches it off again when the game brings one.
    /// </summary>
    internal sealed class UiRoot
    {
        public const int SortingOrder = 32000;
        static UiRoot instance;

        GameObject root;
        Canvas canvas;
        CanvasScaler scaler;
        RectTransform rect;
        EventSystem ownEvents;
        float nextEventCheck;
        UTooltip tip;

        public static UiRoot Get()
        {
            if (instance == null || instance.root == null)
            {
                instance = new UiRoot();
                instance.Build();
            }
            return instance;
        }

        public Canvas Canvas { get { return canvas; } }
        public RectTransform Rect { get { return rect; } }
        /// <summary>Canvas units to screen pixels.</summary>
        public float Scale { get { return canvas != null ? canvas.scaleFactor : 1f; } }
        public float Width { get { return rect.rect.width; } }
        public float Height { get { return rect.rect.height; } }
        public UTooltip Tooltip { get { return tip; } }
        /// <summary>The mod created its own EventSystem because the scene had none.</summary>
        public bool OwnEventSystemActive { get { return ownEvents != null && ownEvents.isActiveAndEnabled; } }

        void Build()
        {
            root = new GameObject("WTTG2MP_UI");
            UnityEngine.Object.DontDestroyOnLoad(root);
            root.layer = LayerMask.NameToLayer("UI") >= 0 ? LayerMask.NameToLayer("UI") : 5;
            canvas = root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = SortingOrder;
            canvas.pixelPerfect = false;
            scaler = root.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(ConsoleLayout.RefWidth, ConsoleLayout.RefHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Shrink;
            scaler.referencePixelsPerUnit = 100f;
            root.AddComponent<GraphicRaycaster>();
            rect = (RectTransform)root.transform;
            UiTheme.ResolveFonts(true);
            SceneManager.sceneLoaded += (s, m) => UiTheme.ResolveFonts(false);
            tip = UTooltip.Build(Layer("Tooltip", 100));
            CheckEventSystem();
            MpLog.Info("ui: overlay canvas built (" + Screen.width + "x" + Screen.height + ", scale " + Scale.ToString("0.00") + ")");
        }

        /// <summary>
        /// A full-canvas layer with its own nested canvas; a higher <paramref name="order"/> draws on top (console 0,
        /// banners 10, toasts 20, lobby 30, debug 40, tooltip 100).
        /// </summary>
        public RectTransform Layer(string name, int order)
        {
            var go = new GameObject("WTTG2MP_" + name, typeof(RectTransform));
            go.layer = root.layer;
            go.transform.SetParent(root.transform, false);
            var c = go.AddComponent<Canvas>();
            c.overrideSorting = true;
            c.sortingOrder = SortingOrder + order;
            go.AddComponent<GraphicRaycaster>();
            var rt = (RectTransform)go.transform;
            Ui.Fill(rt);
            return rt;
        }

        /// <summary>Once a second: an EventSystem must exist for clicks; ours only while the scene has none.</summary>
        public void Update()
        {
            if (Time.realtimeSinceStartup < nextEventCheck) return;
            nextEventCheck = Time.realtimeSinceStartup + 1f;
            CheckEventSystem();
        }

        void CheckEventSystem()
        {
            bool other = false;
            foreach (EventSystem e in UnityEngine.Object.FindObjectsOfType<EventSystem>())
                if (e != ownEvents && e.isActiveAndEnabled) other = true;
            if (other)
            {
                if (ownEvents != null && ownEvents.gameObject.activeSelf) ownEvents.gameObject.SetActive(false);
                return;
            }
            if (ownEvents == null)
            {
                var go = new GameObject("WTTG2MP_EventSystem");
                UnityEngine.Object.DontDestroyOnLoad(go);
                ownEvents = go.AddComponent<EventSystem>();
                go.AddComponent<StandaloneInputModule>();
                MpLog.Info("ui: the scene has no EventSystem, the mod added its own");
            }
            if (!ownEvents.gameObject.activeSelf) ownEvents.gameObject.SetActive(true);
        }

        /// <summary>A text field of the mod has the keyboard (hotkeys must not fire while typing).</summary>
        public static bool Typing
        {
            get
            {
                EventSystem es = EventSystem.current;
                if (es == null || es.currentSelectedGameObject == null) return false;
                InputField f = es.currentSelectedGameObject.GetComponent<InputField>();
                return f != null && f.isFocused;
            }
        }

        /// <summary>Drops the keyboard focus (after a click on a camera, Enter in a field, ...).</summary>
        public static void Unfocus()
        {
            EventSystem es = EventSystem.current;
            if (es != null && es.currentSelectedGameObject != null && !es.alreadySelecting) es.SetSelectedGameObject(null);
        }

        /// <summary>
        /// The mod UI element under a screen point (smoke check of the click path: the same raycast the EventSystem does).
        /// </summary>
        public static GameObject Hit(Vector2 screen)
        {
            EventSystem es = EventSystem.current;
            if (es == null) return null;
            var data = new PointerEventData(es) { position = screen };
            var hits = new System.Collections.Generic.List<RaycastResult>();
            es.RaycastAll(data, hits);
            return hits.Count > 0 ? hits[0].gameObject : null;
        }
    }
}
