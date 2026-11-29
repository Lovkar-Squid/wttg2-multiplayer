using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.State;
using WTTG2MP.Game.Mirror;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.Patches.Threats;
using WTTG2MP.Game.UI;

namespace WTTG2MP.Game.Modes.Guard
{
    /// <summary>
    /// Guest side of mode A's co-op threat rules (plan M6): a threat the host sends at the guard runs here, in the guard's own
    /// world, through the game's own sequences (decisions D2): the cult's spawn of the guard's place, the hitman's jumps, the
    /// breather at the dead drop. For the time of a sequence the kill-switch lets exactly that threat's methods through and the
    /// actor mirror leaves its figures to the local game. The game's game over at its end is the guard's death ("guard down"):
    /// it is taken (no fade, no scene load, no save touched), the operator console shows the cameras for the host's guard-down
    /// time, then the world reloads through the session's normal join path and the guard is put in the lobby (Core
    /// <see cref="GuardLife"/>). The host's death plays the game's own game over here with the co-op text.
    /// </summary>
    internal sealed class CoopGuest
    {
        static CoopGuest ins;
        static readonly AccessTools.FieldRef<CultManager, CultSpawnDefinition[]> NormalSpawns =
            AccessTools.FieldRefAccess<CultManager, CultSpawnDefinition[]>("normalSpawns");
        static readonly AccessTools.FieldRef<CultManager, CultSpawnDefinition[]> DarkSpawns =
            AccessTools.FieldRefAccess<CultManager, CultSpawnDefinition[]>("darkSpawns");
        static readonly MethodInfo SwitchToRoam = AccessTools.Method(typeof(deskController), "switchToRoamController");

        /// <summary>The kill-switch entries each sequence needs (method ids as <see cref="GuestSchedulers.Count"/> names them).</summary>
        static readonly Dictionary<CoopThreat, string[]> Lifts = new Dictionary<CoopThreat, string[]>
        {
            { CoopThreat.Cult, new[] { "CultManager.StageCloseJump", "CultMaleBehaviour.BodyHit", "CultMaleBehaviour.HeadHit", "CultFemaleBehaviour.HammerHit" } },
            { CoopThreat.HitmanHunt, new[] { "HitManManager.GunFlashGameOver" } },
            { CoopThreat.HitmanVisit, new[] { "HitManManager.GunFlashGameOver" } },
            { CoopThreat.Breather, new[] { "BreatherManager.PlayerSpawnedToDeadDrop", "BreatherBehaviour.KnifeStab", "BreatherBehaviour.QuickKnifeStab", "BreatherBehaviour.KnifeSlash",
                "BreatherBehaviour.TriggerGameOver", "BreatherManager.TriggerDoorMech", "BreatherManager.triggerDoorDoom", "BreatherBraceJumper.TriggerDoorJump", "BreatherPatrolBehaviour.LeftDoorPatrol" } },
        };

        /// <summary>The actor mirror's ids (type tag + ":") each sequence takes over.</summary>
        static readonly Dictionary<CoopThreat, string[]> Figures = new Dictionary<CoopThreat, string[]>
        {
            { CoopThreat.Cult, new[] { "CultMale:", "CultFemale:", "Cult:" } },
            { CoopThreat.HitmanHunt, new[] { "Hitman:" } },
            { CoopThreat.HitmanVisit, new[] { "Hitman:" } },
            { CoopThreat.Breather, new[] { "Breather:", "BreatherPatrol:", "DeadDropDoor" } },
        };

        /// <summary>A hitman jump that has not reached its gun flash by then is ended as a death (the animation event never came).</summary>
        const float HitmanJumpLimit = 8f;

        readonly GuardLife life = new GuardLife();
        readonly HostToasts toasts;
        readonly HashSet<string> lifted = new HashSet<string>();
        readonly List<string> figures = new List<string>();
        CoopSettings settings = new CoopSettings();
        VictimStartMsg running;
        float runningSince;
        Jump ambushJump;
        bool ambushExecuted;
        // the cult female's spawn behind the guard: her in-mesh re-rolls, and the colliders switched off when she is stuck
        CultSpawner femaleSpawner;
        int femaleBlocked, femaleFree;
        readonly List<Collider> femaleOff = new List<Collider>();
        Action onFemaleBlocked, onFemaleFree;
        bool hostHunt;
        GuardPlace huntRoom, huntNoticedIn;
        bool wasModeA, wasLive, callingGame, replayedRunEnd;
        float seatedSince = -1f;
        int placeStep = -1;
        float placeAt;
        GuardStatus sentStatus = GuardStatus.Alive;
        bool sentPeek;
        float sentAt = -10f;
        float peek;
        hideController peekHooked;

        public GuardLife Life { get { return life; } }
        public CoopSettings Settings { get { return settings; } }
        public bool HostHunt { get { return hostHunt; } }
        public GuardPlace HuntRoom { get { return huntRoom; } }
        public VictimStartMsg Running { get { return running; } }
        public int Sequences { get; private set; }
        public int SequenceErrors { get; private set; }
        public int GameOversTaken { get; private set; }
        public int RunEndsReplayed { get; private set; }
        public string LastRunEndText { get; private set; }
        public string LastError { get; private set; }
        public Vector3 LobbySpot { get; private set; }

        /// <summary>The guard is in the world (also during a sequence); false while down or respawning.</summary>
        public bool InWorld { get { return life.InWorld; } }

        /// <summary>The operator console stands in for the guard's eyes (the guard is down).</summary>
        public bool ConsoleView { get { return wasModeA && wasLive && life.Status == GuardStatus.Down; } }

        public CoopGuest(HostToasts toasts)
        {
            this.toasts = toasts;
            ins = this;
        }

        static bool ModeA(MpSession s) { return s.Role == Role.Guest && s.Mode == ModeId.Guard; }

        public void Handle(MpSession s, IMessage msg)
        {
            if (!ModeA(s)) return;
            switch (msg.Type)
            {
                case MsgType.CoopState:
                    var c = (CoopStateMsg)msg;
                    if (!c.Settings.SameAs(settings)) MpLog.Info("coop settings from the host: " + c.Settings);
                    settings = c.Settings;
                    hostHunt = c.Hunt;
                    huntRoom = c.HuntRoom;
                    if (!hostHunt) huntNoticedIn = GuardPlace.Unknown;
                    break;
                case MsgType.VictimStart:
                    StartVictim(s, (VictimStartMsg)msg);
                    break;
                case MsgType.ThreatEvent:
                    var e = (ThreatEventMsg)msg;
                    if (e.Phase == ThreatPhase.Kill) ReplayRunEnd(e.Detail);
                    break;
            }
        }

        public void Update(MpSession s, GuestMirror gm)
        {
            bool modeA = ModeA(s);
            if (!modeA)
            {
                if (wasModeA)
                {
                    wasModeA = false;
                    EndSequence();
                    life.Reset();
                }
                return;
            }
            wasModeA = true;
            bool live = GameBridge.Phase == GamePhase.Live && gm.MirrorWorld;
            if (!live)
            {
                if (wasLive)
                {
                    wasLive = false;
                    EndSequence();
                    life.WorldEnded();
                    replayedRunEnd = false;
                    peekHooked = null;
                    peek = 0f;
                }
                seatedSince = -1f;
                placeStep = -1;
                // the run ended while the guard was down or reloading: no respawn into the next run
                if (GameBridge.Phase == GamePhase.Title && life.Status != GuardStatus.Alive && s.Guest != null && s.Guest.IsConnected && s.Guest.HostPhase == GamePhase.Title)
                {
                    MpLog.Info("coop: the host's run ended while the guard was " + life.Status + "; no respawn");
                    life.Reset();
                }
                return;
            }
            wasLive = true;
            HookPeek();
            double now = MpSession.Now;
            float t = Time.realtimeSinceStartup;

            if (running != null && life.Status == GuardStatus.Dying)
            {
                if (running.Threat == CoopThreat.Cult && femaleBlocked >= FemaleRerolls && femaleFree == 0 && femaleOff.Count == 0) UnblockFemale();
                // the hitman's jumps: the door has opened in the guard's world (or a moment passed): the jump's second half
                if (ambushJump != null && !ambushExecuted && (t - runningSince > 1.2f || DoorOpen(running.Door)))
                {
                    ambushExecuted = true;
                    Safe(() => ambushJump.Execute(), "the ambush's second half");
                }
                if ((running.Threat == CoopThreat.HitmanHunt || running.Threat == CoopThreat.HitmanVisit) && t - runningSince > HitmanJumpLimit)
                {
                    MpLog.Warn("coop: the hitman's jump did not end in his shot within " + HitmanJumpLimit + " s; the guard is down anyway");
                    TakeDeath("ASSASSINATED");
                }
            }

            switch (life.Tick(now))
            {
                case GuardLifeAction.Survived:
                    if (running != null)
                    {
                        MpLog.Warn("coop: the guard's " + running.Threat + " never ended; given up");
                        SendOutcome(running.Seq, VictimResult.Failed, "the sequence never ended");
                    }
                    EndSequence();
                    break;
                case GuardLifeAction.Reload:
                    MpLog.Info("coop: the guard's " + settings.DownSeconds.ToString("0") + " s are over; the world reloads for the respawn");
                    GameBridge.ReturnToTitle("the guard respawns (guard down is over)");
                    break;
                case GuardLifeAction.PlaceInLobby:
                    placeStep = 0;
                    placeAt = t;
                    break;
            }

            if (life.Status == GuardStatus.Respawning && placeStep < 0)
            {
                // the intro hands the guard to the desk controller (decisions R95): a moment seated, then the guard can stand up
                PLAYER_STATE ps = StateManager.PlayerState;
                if (ps == PLAYER_STATE.ROAMING) life.WorldReady();
                else if (ps != PLAYER_STATE.DESK) seatedSince = -1f;
                else if (seatedSince < 0f) seatedSince = t;
                else if (t - seatedSince > 1.5f) life.WorldReady();
            }
            if (placeStep >= 0) Place(t);
            if (life.Status == GuardStatus.Down) ClearJumpLook();

            GuardPlace here = CoopRules.PlaceOf((byte)StateManager.PlayerLocation);
            if (hostHunt && life.Status == GuardStatus.Alive && CoopRules.InApartment(here) && here != huntNoticedIn)
            {
                // he searches only the hacker's room (owner answers 12 Oct 2026); a 0.12.0 host does not say which
                huntNoticedIn = here;
                if (huntRoom == GuardPlace.Unknown) toasts.ShowCue("Lucas is searching the apartment - hide, keep the light off and do not look out");
                else if (huntRoom == here) toasts.ShowCue("Lucas is searching this room - hide, keep the light off and do not look out");
                else toasts.ShowCue("Lucas is searching the " + (huntRoom == GuardPlace.Bathroom ? "bathroom" : "main room") + " - stay out of it");
            }
            SendStatus(s, t, now);
        }

        /// <summary>
        /// The jump's camera effects stay on the main camera after the death (the cult's head and body hits turn on the game's
        /// double vision, the hitman's flash a lens blur); the console's camera pictures must not carry them, so they are switched
        /// off every frame while the guard is down (the jump's own tweens could turn them on again for a few seconds).
        /// </summary>
        static void ClearJumpLook()
        {
            MainCameraHook h = MainCameraHook.Ins;
            if (h == null) return;
            var tr = Traverse.Create(h);
            foreach (string f in new[] { "doubleVis", "lensDistBlurPost" })
            {
                var b = tr.Field(f).GetValue() as Behaviour;
                if (b != null && b.enabled) b.enabled = false;
            }
        }

        void HookPeek()
        {
            hideController h = hideController.Ins;
            if (h == null || h == peekHooked) return;
            peekHooked = h;
            h.PlayerPeakingEvent.Event += v => peek = v;
        }

        bool Peeking { get { return StateManager.PlayerState == PLAYER_STATE.HIDING && peek >= 0.5f; } }

        void SendStatus(MpSession s, float t, double now)
        {
            if (s.Guest == null || !s.Guest.IsConnected) return;
            bool peeking = Peeking;
            bool changed = life.Status != sentStatus || peeking != sentPeek;
            if (!changed && !(life.Status == GuardStatus.Down && t - sentAt > 1f) && t - sentAt < 5f) return;
            var m = new GuardStatusMsg { Status = life.Status, SecondsLeft = (float)life.SecondsLeft(now), Peeking = peeking, Deaths = (ushort)Math.Min(life.Deaths, ushort.MaxValue) };
            if (!s.Guest.Send(m)) return;
            sentStatus = life.Status;
            sentPeek = peeking;
            sentAt = t;
        }

        // ------------------------------------------------------------------ a sequence of the host's

        void StartVictim(MpSession s, VictimStartMsg v)
        {
            bool live = GameBridge.Phase == GamePhase.Live && Plugin.Instance.GuestMirror.MirrorWorld;
            if (!live || !life.StartVictim(v.Seq, MpSession.Now))
            {
                MpLog.Info("coop: the host's " + v + " cannot run here (" + life.Status + ", live " + live + ")");
                SendOutcome(v.Seq, VictimResult.Failed, "the guard is " + life.Status.ToString().ToLowerInvariant());
                return;
            }
            running = v;
            runningSince = Time.realtimeSinceStartup;
            Sequences++;
            MpLog.Info("coop: " + v + " runs in the guard's world");
            string[] l;
            if (Lifts.TryGetValue(v.Threat, out l)) foreach (string id in l) lifted.Add(id);
            if (Figures.TryGetValue(v.Threat, out l)) figures.AddRange(l);
            try
            {
                switch (v.Threat)
                {
                    case CoopThreat.Cult: RunCult(v); break;
                    case CoopThreat.HitmanHunt: RunCaught(); break;
                    case CoopThreat.HitmanVisit: RunAmbush(v); break;
                    case CoopThreat.Breather: RunBreather(); break;
                    default: throw new InvalidOperationException("not a sequence for the guard: " + v.Threat);
                }
            }
            catch (Exception e)
            {
                SequenceErrors++;
                LastError = (e.InnerException ?? e).Message;
                MpLog.Error("coop: " + v + " could not start: " + (e.InnerException ?? e));
                SendOutcome(v.Seq, VictimResult.Failed, LastError);
                life.Survived();
                EndSequence();
            }
        }

        /// <summary>Re-rolls of the cult female's spawn behind the guard (0.2 s each) before her trigger is switched off.</summary>
        const int FemaleRerolls = 10;

        void RunCult(VictimStartMsg v)
        {
            WatchFemale();
            CultManager cm = EnemyManager.CultManager;
            if (cm == null) throw new InvalidOperationException("no cult manager");
            CultSpawnDefinition[] list = v.Dark ? DarkSpawns(cm) : NormalSpawns(cm);
            if (v.Index < 0 || v.Index >= list.Length || list[v.Index] == null) throw new InvalidOperationException("no " + (v.Dark ? "dark" : "normal") + " cult spawn " + v.Index);
            // the scene-wired listeners of the definition stage the spawner, the figure's senses and the manager (decisions R29)
            list[v.Index].InvokeSpawnEvent();
        }

        /// <summary>
        /// The close jump puts the cult female 0.85 m behind the guard and re-rolls every 0.2 s while her trigger capsule touches
        /// anything (CultSpawner.OnTriggerStay). In the guard's world the apartment's own room volume (a trigger on layer Delta)
        /// kept her "in the mesh" for good (smoke coop-death), so the jump never came; after <see cref="FemaleRerolls"/> re-rolls
        /// her colliders are switched off until the sequence ends, and the game's next roll goes ahead with its own jump.
        /// </summary>
        void WatchFemale()
        {
            CultFemaleBehaviour f = CultFemaleBehaviour.Ins;
            femaleSpawner = f != null ? f.GetComponent<CultSpawner>() : null;
            femaleBlocked = 0;
            femaleFree = 0;
            if (femaleSpawner == null) return;
            onFemaleBlocked = () => femaleBlocked++;
            onFemaleFree = () => femaleFree++;
            femaleSpawner.InMeshEvents.Event += onFemaleBlocked;
            femaleSpawner.NotInMeshEvents.Event += onFemaleFree;
        }

        void UnblockFemale()
        {
            if (femaleSpawner == null) return;
            var hits = new List<string>();
            foreach (Collider c in femaleSpawner.GetComponentsInChildren<Collider>())
            {
                if (!c.enabled) continue;
                var cap = c as CapsuleCollider;
                if (cap != null)
                {
                    Vector3 centre = cap.transform.TransformPoint(cap.center);
                    foreach (Collider o in Physics.OverlapCapsule(centre - Vector3.up * 0.6f, centre + Vector3.up * 0.6f, cap.radius, ~0, QueryTriggerInteraction.Collide))
                        if (o != null && o != c) hits.Add(o.name + "[" + LayerMask.LayerToName(o.gameObject.layer) + (Physics.GetIgnoreLayerCollision(c.gameObject.layer, o.gameObject.layer) ? ", ignored" : ", collides") + "]");
                }
                c.enabled = false;
                femaleOff.Add(c);
            }
            MpLog.Info("coop: the cult female's spawn behind the guard was blocked " + femaleBlocked + " times (her layer " + LayerMask.LayerToName(femaleSpawner.gameObject.layer)
                + ", touching " + (hits.Count == 0 ? "nothing" : string.Join(" ", hits.ToArray())) + "); her trigger is off for the jump");
        }

        void ReleaseFemale()
        {
            foreach (Collider c in femaleOff) if (c != null) c.enabled = true;
            femaleOff.Clear();
            if (femaleSpawner != null)
            {
                if (onFemaleBlocked != null) femaleSpawner.InMeshEvents.Event -= onFemaleBlocked;
                if (onFemaleFree != null) femaleSpawner.NotInMeshEvents.Event -= onFemaleFree;
            }
            femaleSpawner = null;
            onFemaleBlocked = onFemaleFree = null;
        }

        /// <summary>
        /// Caught in the apartment: the game has no jump for a player standing in the room during the search (the hacker hides),
        /// so the guard gets the hitman's hallway-door jump where the guard stands: he appears a step in front of the guard, raises
        /// the gun and fires (his animation's gun flash ends in the game's own <c>GunFlashGameOver</c>).
        /// </summary>
        static void RunCaught()
        {
            HitmanBehaviour h = HitmanBehaviour.Ins;
            roamController roam = roamController.Ins;
            Camera cam;
            if (h == null || roam == null || !CameraManager.Get(CAMERA_ID.MAIN, out cam) || cam == null) throw new InvalidOperationException("no hitman or player in this world");
            DataManager.LockSave = true;
            PauseManager.LockPause();
            GameManager.InteractionManager.LockInteraction();
            roam.SetMasterLock(true);
            Vector3 fwd = cam.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.01f) fwd = roam.transform.forward;
            fwd.Normalize();
            Vector3 feet = roam.transform.position - Vector3.up * 0.915f;
            Vector3 at = feet + fwd * 1.1f;
            RaycastHit hit;
            // not inside a wall: closer if something stands in the way
            if (Physics.Raycast(feet + Vector3.up * 1.2f, fwd, out hit, 1.1f, ~((1 << 2) | (1 << 12) | (1 << 9) | (1 << 14) | (1 << 15) | (1 << 16)), QueryTriggerInteraction.Ignore))
                at = feet + fwd * Mathf.Max(0.6f, hit.distance - 0.3f);
            float yaw = Mathf.Atan2(-fwd.x, -fwd.z) * Mathf.Rad2Deg;
            cam.transform.localRotation = Quaternion.identity;
            h.GunFlashDoneEvents.Event += EnemyManager.HitManManager.GunFlashGameOver;
            h.ActivateGunMesh();
            h.TriggerAnim("hallDoorJumpIdle");
            h.Spawn(at, new Vector3(0f, yaw, 0f));
            GameManager.TimeSlinger.FireTimer(0.4f, () =>
            {
                if (MainCameraHook.Ins != null) MainCameraHook.Ins.TriggerHitManJump();
                GameManager.AudioSlinger.PlaySound(LookUp.SoundLookUp.JumpHit3);
                if (HitmanBehaviour.Ins != null) HitmanBehaviour.Ins.TriggerAnim("hallDoorJump");
            });
        }

        /// <summary>The hallway ambush: the game's own jump class for that door and place, staged now, executed once the door is open.</summary>
        void RunAmbush(VictimStartMsg v)
        {
            Type t = AccessTools.TypeByName(v.Jump);
            if (t == null || !typeof(Jump).IsAssignableFrom(t) || t.IsAbstract) throw new InvalidOperationException("no hitman jump named " + v.Jump);
            ambushJump = (Jump)Activator.CreateInstance(t);
            ambushExecuted = false;
            ambushJump.Stage();
        }

        /// <summary>The breather: the game's own roll at the dead drop, won (the host's roll was won), and everything after it local.</summary>
        void RunBreather()
        {
            BreatherManager bm = EnemyManager.BreatherManager;
            if (bm == null) throw new InvalidOperationException("no breather manager");
            var tr = Traverse.Create(bm);
            tr.Field("firstProductWasPickedUp").SetValue(true);
            tr.Field("threatsActive").SetValue(true);
            UnityEngine.Random.State saved = UnityEngine.Random.state;
            callingGame = true;
            try
            {
                EnemyManager.State = ENEMY_STATE.IDLE; // the game rolls only from idle; the mirror holds the host's BREATHER again next frame
                UnityEngine.Random.InitState(Cheats.CheatPatches.BreatherWinSeed);
                bm.PlayerSpawnedToDeadDrop();
            }
            finally
            {
                callingGame = false;
                UnityEngine.Random.state = saved;
            }
            if (EnemyManager.State != ENEMY_STATE.BREATHER) throw new InvalidOperationException("the breather's roll did not take");
        }

        bool DoorOpen(string id)
        {
            DoorTrigger d;
            return !string.IsNullOrEmpty(id) && Plugin.Instance.GuestMirror.Objects.Doors.TryGetValue(id, out d) && d != null && WorldObjects.IsOpen(d);
        }

        static void Safe(Action a, string what)
        {
            try
            {
                a();
            }
            catch (Exception e)
            {
                MpLog.Warn("coop: " + what + " failed: " + (e.InnerException ?? e).Message);
            }
        }

        void SendOutcome(ushort seq, VictimResult r, string reason)
        {
            MpSession s = Plugin.Instance.Session;
            bool sent = s.Guest != null && s.Guest.Send(new VictimOutcomeMsg { Seq = seq, Result = r, Reason = reason ?? "" });
            MpLog.Info("coop: outcome of sequence " + seq + ": " + r + (string.IsNullOrEmpty(reason) ? "" : " (" + reason + ")") + (sent ? "" : " - not sent (no connection)"));
        }

        void EndSequence()
        {
            ReleaseFemale();
            lifted.Clear();
            figures.Clear();
            running = null;
            ambushJump = null;
        }

        void Survived(string what)
        {
            if (running == null || life.Status != GuardStatus.Dying) return;
            MpLog.Info("coop: the guard survived the " + what);
            ushort seq = running.Seq;
            life.Survived();
            EndSequence();
            SendOutcome(seq, VictimResult.Survived, null);
            toasts.ShowCue("You got away");
        }

        /// <summary>The game's game over during a sequence: the guard is down. True = the game over is taken (not played).</summary>
        bool TakeDeath(string reason)
        {
            if (life.Status != GuardStatus.Dying) return false;
            ushort seq = running != null ? running.Seq : life.Victim;
            GuardLifeAction a = life.Died(reason, MpSession.Now, settings.DownSeconds);
            if (a != GuardLifeAction.EnterConsole) return false;
            GameOversTaken++;
            EndSequence();
            SendOutcome(seq, VictimResult.Died, reason);
            MpLog.Info("coop: the guard is down (" + reason + "); the operator console for " + settings.DownSeconds.ToString("0") + " s" + (settings.DeathEndsRun ? " (the host's option ends the run)" : ""));
            return true;
        }

        void Place(float t)
        {
            try
            {
                switch (placeStep)
                {
                    case 0:
                        if (StateManager.PlayerState == PLAYER_STATE.DESK)
                        {
                            SwitchToRoam.Invoke(ControllerManager.Get<deskController>(GAME_CONTROLLER.DESK), null);
                            placeStep = 1;
                        }
                        else placeStep = 2;
                        placeAt = t;
                        break;
                    case 1:
                        if (StateManager.PlayerState == PLAYER_STATE.ROAMING || t - placeAt > 10f) placeStep = 2;
                        break;
                    case 2:
                    {
                        SpawnToLobbyTrigger lobby = LobbyTrigger();
                        roamController roam = roamController.Ins;
                        if (lobby == null || roam == null)
                        {
                            MpLog.Warn("coop: no lobby spawn point in this world; the guard starts at the desk");
                            Done("at the desk");
                            return;
                        }
                        LobbySpot = lobby.LobbyPOS;
                        roam.SpawnMeTo(lobby.LobbyPOS, lobby.LobbyROT, 1f); // the game's own teleport (the dead drop's way back): fade, move, fade in
                        placeStep = 3;
                        placeAt = t;
                        break;
                    }
                    case 3:
                        if (t - placeAt > 2.5f) Done("in the lobby");
                        break;
                }
            }
            catch (Exception e)
            {
                MpLog.Warn("coop: the respawn could not move the guard: " + (e.InnerException ?? e).Message);
                Done("where the world started");
            }
        }

        void Done(string where)
        {
            placeStep = -1;
            life.Placed();
            MpLog.Info("coop: the guard respawned " + where + " (" + StateManager.PlayerLocation + ")");
            toasts.ShowCue("You are back, " + where);
        }

        static SpawnToLobbyTrigger LobbyTrigger()
        {
            foreach (SpawnToLobbyTrigger t in Resources.FindObjectsOfTypeAll<SpawnToLobbyTrigger>())
                if (t != null && t.gameObject.scene.IsValid()) return t;
            return null;
        }

        /// <summary>The host's run ended (its game over or the ending): the guard's game plays the same end, with the co-op text.</summary>
        void ReplayRunEnd(string detail)
        {
            if (replayedRunEnd || !wasLive || !life.InWorld) return; // a guard down watches it on the console
            replayedRunEnd = true;
            RunEndsReplayed++;
            try
            {
                if (detail == ThreatText.Ending)
                {
                    LastRunEndText = "the ending";
                    MpLog.Info("coop: the host reached the night's ending; the guard's game plays it too");
                    ThreatGuards.AllowOnce = true;
                    UIManager.TriggerLoadEnding();
                    return;
                }
                CoopThreat threat = CoopRules.ThreatOfReason(detail);
                GuardPlace place = CoopRules.PlaceOf((byte)StateManager.PlayerLocation);
                GuardStance stance = CoopRules.StanceOf(true, (byte)StateManager.PlayerState, FlashLightBehaviour.Ins != null && FlashLightBehaviour.Ins.LightOn, Peeking);
                LastRunEndText = detail == CoopHost.GuardKilledText ? detail : CoopRules.RunEndText(threat, place, stance, detail);
                MpLog.Info("coop: the host's run ended (" + detail + "); the guard's game over: " + LastRunEndText);
                ThreatGuards.AllowOnce = true;
                UIManager.TriggerGameOver(LastRunEndText);
            }
            catch (Exception e)
            {
                MpLog.Warn("coop: could not play the run's end: " + e.Message);
            }
            finally
            {
                ThreatGuards.AllowOnce = false;
            }
        }

        // ------------------------------------------------------------------ hooks (guest, mode A)

        /// <summary>The kill-switch lets this method through for the running sequence.</summary>
        public static bool IsLifted(MethodBase m)
        {
            return ins != null && ins.lifted.Count > 0 && m != null && ins.lifted.Contains(m.DeclaringType.Name + "." + m.Name);
        }

        /// <summary>The actor mirror leaves this figure to the local game (the running sequence moves it).</summary>
        public static bool FigureTaken(string actorId)
        {
            if (ins == null || ins.figures.Count == 0 || actorId == null) return false;
            foreach (string f in ins.figures) if (actorId.StartsWith(f, StringComparison.Ordinal)) return true;
            return false;
        }

        /// <summary>A game over in the guard's world: the guard's death when a sequence of the host's runs. True = taken.</summary>
        public static bool TakeGameOver(string reason)
        {
            return ins != null && ins.wasModeA && ins.TakeDeath(reason ?? "");
        }

        // BreatherManager.PlayerSpawnedToDeadDrop (postfix): the guard arrived at the dead drop (the guest's roll is switched off).
        public static void EnteredDeadDropPostfix()
        {
            if (ins == null || ins.callingGame || !GuestInteractions.Active() || Replay.Active) return;
            ins.SendEvent(GuardEventKind.EnteredDeadDrop);
        }

        // BreatherManager.PlayerLeftDeadDrop (postfix): the guard went back to the lobby.
        public static void LeftDeadDropPostfix()
        {
            if (ins == null || !GuestInteractions.Active() || Replay.Active) return;
            ins.SendEvent(GuardEventKind.LeftDeadDrop);
            if (ins.running != null && ins.running.Threat == CoopThreat.Breather) ins.Survived("breather (left the dead drop)");
        }

        // BreatherManager.TriggerSafeDeSpawn (postfix): the breather walked away.
        public static void BreatherGonePostfix()
        {
            if (ins == null || !GuestInteractions.Active()) return;
            if (ins.running != null && ins.running.Threat == CoopThreat.Breather) ins.Survived("breather");
        }

        // CultManager.DeSpawn (postfix): the figure the guard faced is gone without a kill.
        public static void CultGonePostfix()
        {
            if (ins == null || !GuestInteractions.Active()) return;
            if (ins.running != null && ins.running.Threat == CoopThreat.Cult) ins.Survived("cult");
        }

        void SendEvent(GuardEventKind e)
        {
            MpSession s = Plugin.Instance.Session;
            bool sent = s.Guest != null && s.Guest.IsConnected && s.Guest.Send(new GuardEventMsg { Event = e });
            MpLog.Info("coop: guard event " + e + (sent ? "" : " (not sent)"));
        }

        /// <summary>For the smoke: the guard's status line.</summary>
        public string Describe()
        {
            return life.Status + (running != null ? " running " + running : "") + ", deaths " + life.Deaths + ", respawns " + life.Respawns + ", sequences " + Sequences
                + (LastError != null ? ", last error " + LastError : "");
        }
    }
}
