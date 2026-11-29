using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Game.Patches;

namespace WTTG2MP.Game
{
    /// <summary>
    /// Everything that reads or drives the game itself: phase tracking (title -> loading -> live), the isolated
    /// New Game start for guests, the save-file probe and the local avatar pose.
    /// Scene indices come from the code map (part A section 1): 0 splash, 1 title, 2 game bootstrap (worlds are
    /// loaded additively on top), 5/7 ending loaders.
    /// </summary>
    internal static class GameBridge
    {
        public const int SceneSplash = 0;
        public const int SceneTitle = 1;
        public const int SceneGame = 2;

        static GamePhase phase = GamePhase.Unknown;
        static float titleLoadedAt = -1f;
        static bool titlePresented;
        static bool startRequested;
        static StageManager subscribedStage;

        public static GamePhase Phase { get { return phase; } }
        /// <summary>StageManager.ThreatsNowActivated fired in the current world (also covers 1337 mode, which fires it
        /// without setting the StageManager's own flag).</summary>
        public static bool ThreatsActivatedInWorld { get; private set; }
        public static float PhaseSince { get; private set; }
        public static event Action<GamePhase> PhaseChanged;

        /// <summary>The MVID of the game's Assembly-CSharp: identical builds have identical ids.</summary>
        public static string GameBuildId
        {
            get { return typeof(GameManager).Assembly.ManifestModule.ModuleVersionId.ToString(); }
        }

        public static void Init()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            LifecyclePatches.WorldDestroyed += OnWorldDestroyed;
        }

        static void SetPhase(GamePhase p)
        {
            if (p == phase) return;
            phase = p;
            PhaseSince = Time.realtimeSinceStartup;
            MpLog.Info("phase -> " + p);
            if (PhaseChanged != null) PhaseChanged(p);
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            MpLog.Info("scene loaded: #" + scene.buildIndex + " '" + scene.name + "' (" + mode + ")");
            if (mode == LoadSceneMode.Additive) return; // world chunks of the game scene
            switch (scene.buildIndex)
            {
                case SceneTitle:
                    // GameManagerHook.OnDestroy has re-read the real save (DataManager.Reset) by now.
                    if (SaveGuard.IsolatedWorld) MpLog.Info("isolated world ended; saves are normal again");
                    SaveGuard.IsolatedWorld = false;
                    startRequested = false;
                    titleLoadedAt = Time.realtimeSinceStartup;
                    titlePresented = false;
                    if (TitleManager.Ins != null)
                        TitleManager.Ins.TitlePresented.Event += OnTitlePresented;
                    SetPhase(GamePhase.Title);
                    break;
                case SceneGame:
                    startRequested = false;
                    ResetSeat(); // the remembered seated head belongs to the previous world
                    if (SaveGuard.IsolatedWorld) ApplyIsolation("game scene loaded"); // belt and braces
                    // mode D: the prepared save (the web seed or a knock-out's copy) is in this world's lookup now; the next world starts empty
                    PendingLookUp = null;
                    PendingContinue = false;
                    SubscribeLive();
                    SetPhase(GamePhase.Loading);
                    break;
                case SceneSplash:
                    SetPhase(GamePhase.Unknown);
                    break;
                default:
                    SetPhase(GamePhase.Ended); // ending loaders
                    break;
            }
        }

        static void OnTitlePresented()
        {
            titlePresented = true;
            if (TitleManager.Ins != null) TitleManager.Ins.TitlePresented.Event -= OnTitlePresented;
        }

        static void SubscribeLive()
        {
            StageManager sm = GameManager.StageManager;
            if (sm == null)
            {
                MpLog.Warn("game scene loaded but GameManager.StageManager is null; live detection falls back to polling");
                return;
            }
            if (subscribedStage == sm) return;
            subscribedStage = sm;
            ThreatsActivatedInWorld = false;
            sm.TheGameIsLive += OnGameLive;
            sm.ThreatsNowActivated += OnThreatsActivated;
        }

        static void OnThreatsActivated()
        {
            ThreatsActivatedInWorld = true;
            MpLog.Info("threats activated in this world");
        }

        static void OnGameLive()
        {
            SetPhase(GamePhase.Live);
        }

        static void OnWorldDestroyed()
        {
            subscribedStage = null;
            if (phase == GamePhase.Live || phase == GamePhase.Loading) SetPhase(GamePhase.Ended);
        }

        /// <summary>Per-frame fallback for the live detection.</summary>
        public static void Update()
        {
            if (phase == GamePhase.Loading)
            {
                StageManager sm = GameManager.StageManager;
                if (sm != null && subscribedStage != sm) SubscribeLive();
                if (sm != null && sm.GameIsLive) SetPhase(GamePhase.Live);
            }
        }

        public static bool LeetMode { get { return DataManager.LeetMode; } }

        /// <summary>The title screen is up and can start a game.</summary>
        public static bool TitleReady
        {
            get
            {
                if (phase != GamePhase.Title || startRequested || TitleManager.Ins == null) return false;
                float since = Time.realtimeSinceStartup - titleLoadedAt;
                return (titlePresented && since > 1f) || since > 8f;
            }
        }

        public static bool StartRequested { get { return startRequested; } }

        /// <summary>
        /// Gives the next game world an empty in-memory save so it is generated fresh (plan 1.6): the save file on
        /// disk is not touched, and WriteData/ClearGameData stay blocked until the title screen loads again.
        /// </summary>
        /// <summary>
        /// Mode D: the in-memory save the next isolated world starts from instead of an empty one (the guest's copy of the host's web,
        /// decisions R119; or a knock-out's copy of the player's own world, which is then loaded as a Continue). Never written to disk;
        /// cleared when the game scene has loaded.
        /// </summary>
        public static DataLookUp PendingLookUp;
        /// <summary>The pending save is loaded as a continued game (a knock-out), not as a new one with a prepared web.</summary>
        public static bool PendingContinue;

        public static void ApplyIsolation(string reason)
        {
            AccessTools.Field(typeof(DataManager), "_dataLookUp").SetValue(null, PendingLookUp ?? new DataLookUp());
            AccessTools.Field(typeof(DataManager), "_continueFile").SetValue(null, PendingLookUp != null && PendingContinue);
            if (!SaveGuard.IsolatedWorld) MpLog.Info("isolated world (" + reason + "): empty in-memory save, disk writes blocked");
            SaveGuard.IsolatedWorld = true;
        }

        /// <summary>Starts a fresh game from the title without the "are you sure" dialog (which deletes the save).</summary>
        public static bool StartIsolatedNewGame(bool leet, string reason)
        {
            if (!TitleReady) return false;
            ApplyIsolation(reason);
            DataManager.LeetMode = leet;
            startRequested = true;
            if (TitleMainMenuHook.Ins != null) TitleMainMenuHook.Ins.Dismiss(); // menu stops taking clicks
            TitleManager.Ins.DismissTitle();
            MpLog.Info("auto New Game (" + (leet ? "1337" : "normal") + "): " + reason);
            return true;
        }

        /// <summary>
        /// Mode D's knock-out: loads <paramref name="world"/> (a copy of the player's own world, taken at the death) from the title as the
        /// game's own Continue would, in an isolated world (nothing is written to disk).
        /// </summary>
        public static bool StartIsolatedContinue(DataLookUp world, bool leet, string reason)
        {
            if (!TitleReady || world == null) return false;
            PendingLookUp = world;
            PendingContinue = true;
            ApplyIsolation(reason);
            DataManager.LeetMode = leet;
            DataManager.LockSave = false;
            startRequested = true;
            if (TitleMainMenuHook.Ins != null) TitleMainMenuHook.Ins.Dismiss();
            TitleManager.Ins.DismissTitle();
            MpLog.Info("auto Continue of an isolated copy (" + (leet ? "1337" : "normal") + "): " + reason);
            return true;
        }

        /// <summary>Leaves the game world for the title screen, like the pause menu's "exit to main menu".</summary>
        public static void ReturnToTitle(string reason)
        {
            if (phase != GamePhase.Live && phase != GamePhase.Loading) return;
            MpLog.Info("returning to the title: " + reason);
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneTitle);
        }

        public struct SaveFileState
        {
            public bool Exists;
            public long Length;
            public DateTime WriteTimeUtc;
            /// <summary>SHA-256 of the file's bytes (hex), null when absent.</summary>
            public string Hash;

            public override string ToString()
            {
                return Exists ? ("exists, " + Length + " bytes, written " + WriteTimeUtc.ToString("u") + ", sha256 " + Hash.Substring(0, 12)) : "absent";
            }

            public bool SameAs(SaveFileState o)
            {
                return Exists == o.Exists && Length == o.Length && WriteTimeUtc == o.WriteTimeUtc && Hash == o.Hash;
            }
        }

        /// <summary>The game's save file (DataManager writes Application.persistentDataPath + "/WTTG2.gd").</summary>
        public static string SaveFilePath { get { return Path.Combine(Application.persistentDataPath, "WTTG2.gd"); } }

        public static SaveFileState ProbeSaveFile()
        {
            var s = new SaveFileState();
            try
            {
                var fi = new FileInfo(SaveFilePath);
                s.Exists = fi.Exists;
                if (fi.Exists)
                {
                    s.Length = fi.Length;
                    s.WriteTimeUtc = fi.LastWriteTimeUtc;
                    using (var sha = new SHA256Managed())
                    {
                        byte[] h = sha.ComputeHash(File.ReadAllBytes(fi.FullName));
                        var sb = new StringBuilder(h.Length * 2);
                        for (int i = 0; i < h.Length; i++) sb.Append(h[i].ToString("x2"));
                        s.Hash = sb.ToString();
                    }
                }
            }
            catch (Exception e)
            {
                MpLog.Warn("save probe failed: " + e.Message);
            }
            return s;
        }

        static Vector3 seatHead;
        static bool haveSeatHead;

        /// <summary>Samples the local player's pose; false while there is no player (not live).</summary>
        public static bool TrySampleAvatar(AvatarStateMsg m)
        {
            roamController roam = roamController.Ins;
            if (roam == null) return false;
            Camera cam;
            if (!CameraManager.Get(CAMERA_ID.MAIN, out cam) || cam == null) return false;

            PLAYER_STATE ps = StateManager.PlayerState;
            Vector3 head = cam.transform.position;
            // At the PC the main camera zooms towards the monitor; keep showing the seated head instead.
            if (ps == PLAYER_STATE.DESK)
            {
                seatHead = head;
                haveSeatHead = true;
            }
            else if (ps == PLAYER_STATE.COMPUTER && haveSeatHead)
            {
                head = seatHead;
            }

            Vector3 body = roam.transform.position;
            Vector3 e = cam.transform.eulerAngles;
            m.Body = new Vec3(body.x, body.y, body.z);
            m.Head = new Vec3(head.x, head.y, head.z);
            m.Yaw = e.y;
            m.Pitch = e.x;
            m.ControllerState = (byte)roam.MyState;
            m.PlayerState = (byte)ps;
            m.Location = (byte)StateManager.PlayerLocation;
            m.FlashlightOn = FlashLightBehaviour.Ins != null && FlashLightBehaviour.Ins.LightOn;
            return true;
        }

        public static void ResetSeat()
        {
            haveSeatHead = false;
        }
    }
}
