using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using WTTG2MP.Core.Avatar;
using WTTG2MP.Game.Patches;
using WTTG2MP.Game.Patches.Threats;

namespace WTTG2MP.Game
{
    /// <summary>One game member the mod depends on: a Harmony target, or a member read/written by reflection.</summary>
    internal sealed class HookTarget
    {
        public string Id;
        public string Purpose;
        public Func<MemberInfo> Resolve;
        public MethodInfo Prefix;
        public MethodInfo Postfix;

        public MemberInfo Resolved;
        public string Error;
        public bool Patched;
        /// <summary>An enum value Core copies (<see cref="HookTargets.AvatarEnumProblem"/>).</summary>
        public bool AvatarEnum;

        public bool IsPatch { get { return Prefix != null || Postfix != null; } }
    }

    /// <summary>
    /// Every Harmony target and reflected member in one table (plan 1.7). <see cref="Audit"/> resolves all of them at
    /// plugin start and logs any missing one, so a game update or a typo fails loudly instead of silently.
    /// </summary>
    internal static class HookTargets
    {
        public static readonly List<HookTarget> All = Build();

        static List<HookTarget> Build()
        {
            var l = new List<HookTarget>();

            // Save isolation (plan 1.6).
            l.Add(Patch(typeof(DataManager), "WriteData", "block disk writes for the guest / isolated worlds",
                typeof(SavePatches), "WriteDataPrefix", null));
            l.Add(Patch(typeof(DataManager), "ClearGameData", "block save deletion for the guest / isolated worlds",
                typeof(SavePatches), "ClearGameDataPrefix", null));
            l.Add(Patch(typeof(TitleManager), "loadGame", "force an isolated world whenever a guest starts a game",
                typeof(SavePatches), "LoadGamePrefix", null));
            l.Add(Field(typeof(DataManager), "_dataLookUp", "replaced by an empty lookup for isolated worlds"));
            l.Add(Field(typeof(DataManager), "_continueFile", "set false for isolated worlds"));
            // mode D (plan M8 + M9 step 2): the remote pause raises the game's own pause events (not patched); its menu is hidden
            l.Add(Field(typeof(PauseManager), "GamePaused", "versus: the rival's pause raises the game's pause event"));
            l.Add(Field(typeof(PauseManager), "GameUnPaused", "versus: the end of the rival's pause raises the game's unpause event"));
            l.Add(Field(typeof(PauseMenuHook), "Ins", "versus: the game's pause menu hidden under the rival's pause card"));
            // mode D's coin guard (owner answer 10 Nov 2026, review M8 H-1): the ledger follows the game's own coin paths
            l.Add(Patch(typeof(CurrencyManager), "SetCurrency", "versus: the coin guard follows the stage's coins",
                typeof(Modes.Versus.CoinGuard), "SetPrefix", null));
            l.Add(Patch(typeof(CurrencyManager), "AddCurrency", "versus: the coin guard follows the game's (and the refunds') coins",
                typeof(Modes.Versus.CoinGuard), "AddPrefix", null));
            l.Add(Patch(typeof(CurrencyManager), "RemoveCurrency", "versus: the coin guard follows purchases, losses and payments",
                typeof(Modes.Versus.CoinGuard), "RemovePrefix", null));
            l.Add(Patch(typeof(CurrencyManager), "AddPendingCurrency", "versus: the coin guard follows the remote VPNs' coins",
                typeof(Modes.Versus.CoinGuard), "PendingPrefix", null));
            l.Add(Patch(typeof(CurrencyManager), "processPendingCurrency", "versus: the coin guard follows the pending coins' payment",
                typeof(Modes.Versus.CoinGuard), "PayPendingPrefix", null));
            l.Add(Field(typeof(CurrencyManager), "_currentCurrenyAMT", "versus smoke: a trainer's write of the coin counter"));
            l.Add(Field(typeof(CurrencyManager), "_pendingCurrencyAMT", "versus: the pending coins the game's tick pays"));
            l.Add(Method(typeof(CurrencyManager), "updateCurrencyText", "versus: the coin counter's text rolls back after a take-back"));
            // mode D's police tip-off (owner answer 10 Nov 2026, review M8 H-2): the roll at the trace's end, chance raised once
            l.Add(PatchBoth(typeof(PoliceManager), "attemptAttack", "versus: a tipped-off police roll at the trace's end",
                typeof(Modes.Versus.PoliceTipOff), "AttemptPrefix", "AttemptPostfix"));
            l.Add(Field(typeof(PoliceManager), "currentActiveWifiNetwork", "versus: the network whose roll the tip-off raises"));
            // Pause (plan 1.6, D14).
            l.Add(Patch(typeof(PauseManager), "Update", "guest cannot pause; Esc opens the mod menu",
                typeof(PausePatches), "UpdatePrefix", null));
            l.Add(Patch(typeof(CursorManager), "DisableCursor", "the operator console keeps the mouse free",
                typeof(CursorPatches), "DisableCursorPrefix", null));

            // The game's microphone check: off in a session unless the host's switch (owner answer 23 Oct 2026).
            l.Add(Patch(typeof(MicManager), "gameLive", "the game opens the microphone only with the Mic option: off in a session",
                typeof(MicCheck), "GameLivePrefix", null));
            l.Add(new HookTarget
            {
                Id = "DataManager.WriteOptionData",
                Purpose = "the options file keeps the player's own Mic value while a session overrides it in memory",
                Resolve = () => AccessTools.Method(typeof(DataManager), "WriteOptionData"),
                Prefix = AccessTools.Method(typeof(MicCheck), "WriteOptionDataPrefix"),
                Postfix = AccessTools.Method(typeof(MicCheck), "WriteOptionDataPostfix"),
            });
            l.Add(Field(typeof(OptionDataHook), "Ins", "the game's options in a world (Mic)"));
            l.Add(Property(typeof(Options), "Mic", "the game's microphone check (Lucas' search, the hiding mic meter)"));

            // Session lifecycle.
            l.Add(Patch(typeof(GameManagerHook), "OnDestroy", "game world torn down",
                typeof(LifecyclePatches), "GameManagerHookOnDestroyPostfix", "postfix"));
            l.Add(Event(typeof(StageManager), "TheGameIsLive", "world is live"));
            l.Add(Method(typeof(TitleManager), "DismissTitle", "auto start of New Game"));
            l.Add(Field(typeof(TitleManager), "Ins", "title screen singleton"));

            // Avatar sources (no patch).
            l.Add(Field(typeof(roamController), "Ins", "local player root"));
            l.Add(Method(typeof(CameraManager), "Get", "main camera"));
            l.Add(Property(typeof(FlashLightBehaviour), "LightOn", "flashlight state"));
            l.Add(Property(typeof(StateManager), "PlayerState", "player state"));
            l.Add(Property(typeof(StateManager), "PlayerLocation", "player location"));
            // Core AvatarMotion's copies of the game's enum values (review M2), read from the installed game at run time
            // (a cast like (byte)PLAYER_STATE.BRACE is fixed when the mod is compiled and would not notice an update)
            l.Add(EnumValue(typeof(PLAYER_STATE), "DESK", AvatarMotion.StateDesk));
            l.Add(EnumValue(typeof(PLAYER_STATE), "COMPUTER", AvatarMotion.StateComputer));
            l.Add(EnumValue(typeof(PLAYER_STATE), "PEEPING", AvatarMotion.StatePeeping));
            l.Add(EnumValue(typeof(PLAYER_STATE), "HIDING", AvatarMotion.StateHiding));
            l.Add(EnumValue(typeof(PLAYER_STATE), "BRACE", AvatarMotion.StateBrace));
            l.Add(EnumValue(typeof(GAME_CONTROLLER_STATE), "IDLE", AvatarMotion.CtrlIdle));
            l.Add(EnumValue(typeof(GAME_CONTROLLER_STATE), "WALKING", AvatarMotion.CtrlWalking));
            l.Add(EnumValue(typeof(GAME_CONTROLLER_STATE), "RUNING", AvatarMotion.CtrlRunning));
            l.Add(EnumValue(typeof(GAME_CONTROLLER_STATE), "DUCKING", AvatarMotion.CtrlDucking));

            // Runtime facts dumped by the newgame smoke test.
            l.Add(Field(typeof(TimeKeeper), "secondsToMin", "clock speed (smoke dump)"));
            l.Add(Field(typeof(StageManager), "defaultController", "default controller (smoke dump)"));
            l.Add(Field(typeof(InteractionManager), "Layer", "interaction layer mask (smoke dump)"));
            l.Add(Field(typeof(baseController), "lockMouse", "mouse look lock while the mod menu is open"));
            l.Add(Field(typeof(baseController), "lockControl", "movement lock while the mod menu is open"));
            l.Add(Field(typeof(InteractionManager), "lockInteraction", "click lock while the mod menu is open"));

            // Steam (M11): is the game's Steam up, without creating its SteamManager ourselves.
            l.Add(Field(typeof(SteamManager), "s_instance", "Steam availability check for the Steam lobby"));

            // M2 guest kill-switch (plan 1.7): prefix-false on the guest only.
            Skip(l, typeof(TimeKeeper), "updateClock", "guest clock follows the host (also no time's-up or autosave of its own)");
            Skip(l, typeof(HitManManager), "stageHitmanPatrol", "no hitman on the guest");
            Skip(l, typeof(HitManManager), "keyWasDiscovered", "guest keys do not arm the hitman");
            Skip(l, typeof(HitManManager), "threatsActivated", "threat grace timer");
            Skip(l, typeof(CultManager), "attemptSpawn", "no cult normal spawn on the guest");
            Skip(l, typeof(TutorialManager), "presentStartCall", "no tutorial call from Adam on the guest (nobody can answer it, it rang for ever)");
            Skip(l, typeof(TutorialManager), "PresentProductCall", "no product tutorial call on the guest");
            Skip(l, typeof(CultManager), "powerWentOff", "no cult dark spawn on the guest");
            Skip(l, typeof(CultManager), "attemptLightJump", "no cult lights-out jump on the guest");
            Skip(l, typeof(CultManager), "threatsActivated", "threat grace timer (also the forced-spawn timer)");
            Skip(l, typeof(CultManager), "keyWasDiscovered", "guest keys do not arm the cult");
            Skip(l, typeof(DollMakerManager), "triggerDollMakerSpawn", "no doll maker visit on the guest");
            Skip(l, typeof(DollMakerManager), "triggerMarkerTimesUp", "no doll maker kill on the guest");
            Skip(l, typeof(DollMakerManager), "forcePowerTrip", "no doll maker power trip on the guest");
            Skip(l, typeof(DollMakerManager), "rePlaceMarker", "no doll maker marker on the guest");
            Skip(l, typeof(DollMakerManager), "ReleaseTheDollMaker", "the doll maker is released on the host only");
            Skip(l, typeof(DollMakerManager), "threatsActivated", "threat grace timer");
            Skip(l, typeof(PoliceManager), "Update", "no police trace on the guest");
            Skip(l, typeof(PoliceManager), "threatsActivated", "threat grace timer");
            Skip(l, typeof(BreatherManager), "PlayerSpawnedToDeadDrop", "no breather roll on the guest");
            Skip(l, typeof(BreatherManager), "threatsActivated", "threat grace timer");
            Skip(l, typeof(PowerBehaviour), "Update", "no random blackout on the guest");
            Skip(l, typeof(PowerBehaviour), "threatsActivated", "threat grace timer");
            Skip(l, typeof(HackerManager), "Update", "no hacker attack on the guest");
            Skip(l, typeof(HackerManager), "RollHack", "no hacker roll on the guest");
            Skip(l, typeof(HackerManager), "activateThreats", "threat grace timer");
            Skip(l, typeof(VirusManager), "Update", "no virus ticks on the guest");
            l.Add(Patch(typeof(SteamSlinger), "UnlockSteamAchievement", "replayed host events unlock no achievements",
                typeof(GuestSchedulers), "AchievementPrefix", null));

            // M2 world mirror: host reads, guest applies (Mirror/WorldObjects.cs).
            l.Add(Patch(typeof(PowerBehaviour), "SwitchPowerOn", "host: a power-on by the breaker is replayed with the breaker",
                typeof(PowerPatches), "SwitchPowerOnPostfix", "postfix"));
            l.Add(Property(typeof(LookUp), "Doors", "door ids = LookUp.Doors field names"));
            l.Add(Field(typeof(DoorTrigger), "amOpend", "door open state"));
            l.Add(Field(typeof(DoorTrigger), "amBusy", "door animation state"));
            l.Add(Property(typeof(DoorTrigger), "Locked", "door lock state"));
            l.Add(Method(typeof(DoorTrigger), "rightClickAction", "guest replays a lock toggle"));
            l.Add(Method(typeof(DoorTrigger), "ForceOpenDoor", "guest replays an open"));
            l.Add(Method(typeof(DoorTrigger), "ForceDoorClose", "guest replays a close"));
            l.Add(Property(typeof(DoorTrigger), "LockOutAutoClose", "mirrored doors do not auto-close on the guest"));
            l.Add(Field(typeof(LightTrigger), "myID", "light switch id (the game's own save id)"));
            l.Add(Field(typeof(LightTrigger), "amBusy", "light switch cooldown"));
            l.Add(Method(typeof(LightTrigger), "triggerLights", "guest replays a light switch"));
            l.Add(Method(typeof(PowerBehaviour), "powerOff", "quiet power cycle around light switches in a blackout"));
            l.Add(Method(typeof(PowerBehaviour), "ForcePowerOff", "guest replays a blackout"));
            l.Add(Method(typeof(PowerBehaviour), "ForcePowerOn", "guest replays a power-on"));
            l.Add(Field(typeof(PowerBehaviour), "LockedOut", "power lock-out mirrored"));
            l.Add(Property(typeof(EnvironmentManager), "PowerState", "power state"));
            l.Add(Field(typeof(EnemyManager), "State", "enemy mutex mirrored"));
            l.Add(Field(typeof(TimeKeeper), "gameHour", "guest clock written from the host"));
            l.Add(Field(typeof(TimeKeeper), "gameMin", "guest clock written from the host"));
            l.Add(Field(typeof(TimeKeeper), "curTimeStamp", "guest clock written from the host"));
            l.Add(Field(typeof(TimeKeeper), "UpdateClockEvents", "wall clocks update"));
            l.Add(Event(typeof(StageManager), "ThreatsNowActivated", "threat activation reported to the guest"));
            l.Add(Field(typeof(StageManager), "threatsActivated", "threat activation flag"));
            l.Add(Method(typeof(StageManager), "ManuallyActivateThreats", "smoke: kill-switch audit on the guest"));

            // M3 operator console (Game/Modes/Operator, Patches/OperatorFeed.cs). Host postfixes check HostActive.
            l.Add(Patch(typeof(MotionSensorManager), "motionSensorWasTripped", "host: motion sensor trips for the operator",
                typeof(OperatorFeed), "SensorTrippedPostfix", "postfix"));
            l.Add(Field(typeof(MotionSensorManager), "currentlyOwnedMotionSensors", "host: placed motion sensors for the operator"));
            l.Add(Patch(typeof(HitManManager), "triggerHitmanPatrol", "host: hitman patrol starts (operator log)",
                typeof(OperatorFeed), "HitmanPatrolPostfix", "postfix"));
            l.Add(Patch(typeof(HitManManager), "DeSpawn", "host: hitman gone (operator log)",
                typeof(OperatorFeed), "HitmanDeSpawnPostfix", "postfix"));
            l.Add(Patch(typeof(CultSpawnDefinition), "InvokeSpawnEvent", "host: cult spawn (operator log)",
                typeof(OperatorFeed), "CultSpawnPostfix", "postfix"));
            l.Add(Patch(typeof(CultManager), "DeSpawn", "host: cult gone (operator log)",
                typeof(OperatorFeed), "CultDeSpawnPostfix", "postfix"));
            l.Add(Patch(typeof(DollMakerManager), "triggerDollMakerSpawn", "host: the doll maker's visit waits while the hacker is away from the PC",
                typeof(DollMakerPatches), "SpawnPrefix", "prefix"));
            l.Add(Field(typeof(DollMakerManager), "warningTrigger", "host: threat watchdog (the doll maker waits in the apartment)"));
            l.Add(Field(typeof(EnemyHotZoneTrigger), "isActive", "host: threat watchdog (the doll maker waits in the apartment)"));
            l.Add(Method(typeof(DollMakerManager), "stageDoorSpawn", "host: threat watchdog unhooks a stale doll maker visit"));
            l.Add(Patch(typeof(DollMakerManager), "stageDoorSpawn", "host: doll maker at the door (operator log)",
                typeof(OperatorFeed), "DollMakerDoorPostfix", "postfix"));
            l.Add(Patch(typeof(DollMakerManager), "ClearWarningTrigger", "host: doll maker left the door (operator log)",
                typeof(OperatorFeed), "DollMakerClearPostfix", "postfix"));
            l.Add(PatchBoth(typeof(PoliceManager), "processAttack", "host: police raid and its branch (operator log)",
                typeof(OperatorFeed), "PoliceAttackPrefix", "PoliceAttackPostfix"));
            l.Add(Patch(typeof(PoliceManager), "triggerWarning", "host: police scanner warning (operator log)",
                typeof(OperatorFeed), "PoliceWarningPostfix", "postfix"));
            l.Add(PatchBoth(typeof(BreatherManager), "PlayerSpawnedToDeadDrop", "host: breather roll won (operator log)",
                typeof(OperatorFeed), "BreatherRollPrefix", "BreatherRollPostfix"));
            l.Add(Patch(typeof(BreatherManager), "TriggerSafeDeSpawn", "host: breather gone (operator log)",
                typeof(OperatorFeed), "BreatherSafeDeSpawnPostfix", "postfix"));
            l.Add(Property(typeof(StateManager), "BeingHacked", "host: the hacker is being hacked (operator status)"));
            l.Add(new HookTarget
            {
                Id = "InventoryManager.GetProductCount(HARDWARE_PRODUCTS)()",
                Purpose = "host: police scanner owned (operator banner)",
                Resolve = () => AccessTools.Method(typeof(InventoryManager), "GetProductCount", new[] { typeof(HARDWARE_PRODUCTS) }),
            });
            foreach (string f in new[] { "renderers", "lights", "interactiveLights", "bounds", "cullDistance" })
                l.Add(Field(typeof(DistanceLOD), f, "operator feeds show areas the game hides by distance from Camera.main"));
            l.Add(Method(typeof(PowerBehaviour), "SwitchPowerOn", "host: operator flips the breaker on"));
            l.Add(Field(typeof(PowerBehaviour), "fireWindowActive", "host: operator's power cut disarms the random blackout"));
            l.Add(Property(typeof(DoorTrigger), "AudioHub", "host: operator's fake knock plays at the main door"));
            l.Add(Field(typeof(SoundLookUp), "LoudDoorBang", "fake knock sound"));
            l.Add(Field(typeof(SoundLookUp), "CantBuyItem", "operator ping sound on the host"));
            l.Add(Method(typeof(baseController), "SetMasterLock", "operator: the guest's player is locked"));
            l.Add(Method(typeof(InteractionManager), "LockInteraction", "operator: the guest cannot click the world"));
            l.Add(Method(typeof(crossHairBehaviour), "HideCrossHairGroup", "operator: no crosshair on the console"));
            l.Add(Property(typeof(LocationVolume), "Location", "light switch -> room names and camera dump"));
            l.Add(Method(typeof(MotionSensorManager), "spawnMotionSensor", "smoke: the host gets a motion sensor"));

            // M4 threat mirror. Host: visible steps of each threat and the hacker's death (Patches/Threats). The actors
            // themselves are read and written without patches (Mirror/Threats/ActorRegistry.cs).
            l.Add(Patch(typeof(HitManManager), "SpawnHitman", "host: the hitman walks to the main door (step)",
                typeof(HitmanPatches), "SpawnHitmanPostfix", "postfix"));
            l.Add(Patch(typeof(HitmanBehaviour), "TriggerAnim", "host: lock pick, entering, leaving (steps)",
                typeof(HitmanPatches), "TriggerAnimPostfix", "postfix"));
            l.Add(Patch(typeof(HitmanPatrolBehaviour), "mainRoomHunt", "host: the hitman searches the apartment (step)",
                typeof(HitmanPatches), "MainRoomHuntPostfix", "postfix"));
            l.Add(Patch(typeof(HitManManager), "outSideMainRoomAction", "host: the hitman waits outside (step)",
                typeof(HitmanPatches), "OutsideActionPostfix", "postfix"));
            l.Add(new HookTarget
            {
                Id = "CultSpawner.Spawn(Vector3, Vector3)",
                Purpose = "host: a cult figure appears (step)",
                Resolve = () => AccessTools.Method(typeof(CultSpawner), "Spawn", new[] { typeof(UnityEngine.Vector3), typeof(UnityEngine.Vector3) }),
                Postfix = AccessTools.Method(typeof(CultPatches), "SpawnPostfix"),
            });
            l.Add(Patch(typeof(DollMakerManager), "forcePowerTrip", "host: the doll maker cuts the power (step)",
                typeof(DollMakerPatches), "PowerTripPostfix", "postfix"));
            l.Add(Patch(typeof(DollMakerManager), "DoorPowerTrip", "host: the doll maker cuts the power after the peephole (step)",
                typeof(DollMakerPatches), "PowerTripPostfix", "postfix"));
            l.Add(Patch(typeof(DollMakerManager), "PlayerHitWarningTrigger", "host: the doll maker's talk (step)",
                typeof(DollMakerPatches), "TalkPostfix", "postfix"));
            l.Add(Patch(typeof(DollMakerManager), "MarkerWasPlaced", "host: the doll maker's marker placed (step)",
                typeof(DollMakerPatches), "MarkerPlacedPostfix", "postfix"));
            l.Add(Patch(typeof(PoliceManager), "TriggerRaidRoomRoam", "host: SWAT breaks in (step)",
                typeof(PolicePatches), "RaidRoomRoamPostfix", "postfix"));
            l.Add(Patch(typeof(BreatherManager), "triggerDoorPatrol", "host: the breather walks in (step)",
                typeof(BreatherPatches), "DoorPatrolPostfix", "postfix"));
            l.Add(Patch(typeof(BreatherBehaviour), "TriggerWalkToDoor", "host: the breather at the door (step)",
                typeof(BreatherPatches), "WalkToDoorPostfix", "postfix"));
            l.Add(Patch(typeof(BreatherManager), "triggerOpenDoor", "host: the breather pushes the door (step)",
                typeof(BreatherPatches), "OpenDoorPostfix", "postfix"));
            l.Add(Patch(typeof(BreatherBehaviour), "TriggerWalkAwayFromDoor", "host: the breather walks away (step)",
                typeof(BreatherPatches), "WalkAwayPostfix", "postfix"));
            l.Add(PatchBoth(typeof(BreatherManager), "PlayerLeftDeadDrop", "host: leaving the dead drop ends the breather",
                typeof(BreatherPatches), "LeftDeadDropPrefix", "LeftDeadDropPostfix"));
            l.Add(Patch(typeof(UIManager), "TriggerGameOver", "host: the hacker died (kill); guest: never in a mirror world",
                typeof(ThreatGuards), "GameOverPrefix", null));
            l.Add(Patch(typeof(UIManager), "TriggerHardGameOver", "host: the hacker died (kill); guest: never in a mirror world",
                typeof(ThreatGuards), "GameOverPrefix", null));
            l.Add(Patch(typeof(UIManager), "TriggerLoadEnding", "host: the end of the night; guest: never in a mirror world",
                typeof(ThreatGuards), "LoadEndingPrefix", null));
            l.Add(Patch(typeof(DollMakerBehaviour), "TriggerTheTalk", "guest: the talk's voice only (no speech timers)",
                typeof(ThreatGuards), "TalkPrefix", null));
            // Guest: no kill and no camera hit from a replayed animation event (the plain sound events stay).
            Skip(l, typeof(CultManager), "StageCloseJump", "no cult close jump on the guest (plan M4)");
            Skip(l, typeof(HitManManager), "GunFlashGameOver", "no hitman kill on the guest");
            Skip(l, typeof(CultMaleBehaviour), "BodyHit", "replayed animation event hits the camera");
            Skip(l, typeof(CultMaleBehaviour), "HeadHit", "replayed animation event hits the camera");
            Skip(l, typeof(CultMaleBehaviour), "TriggerLoadEnding", "replayed animation event would load the ending");
            Skip(l, typeof(CultFemaleBehaviour), "HammerHit", "replayed animation event hits the camera");
            Skip(l, typeof(DollMakerBehaviour), "TriggerPower", "replayed animation event would cut the guest's power");
            Skip(l, typeof(DollMakerBehaviour), "TriggerStab", "replayed animation event hits the camera");
            Skip(l, typeof(DollMakerBehaviour), "TriggerSlash", "replayed animation event hits the camera");
            Skip(l, typeof(BreatherBehaviour), "KnifeStab", "replayed animation event hits the camera");
            Skip(l, typeof(BreatherBehaviour), "QuickKnifeStab", "replayed animation event hits the camera");
            Skip(l, typeof(BreatherBehaviour), "KnifeSlash", "replayed animation event hits the camera");
            Skip(l, typeof(BreatherBehaviour), "TriggerGameOver", "replayed animation event would end the run");
            // The breather's animator runs game logic on state exits (BreatherDoorMechBehaviour, BreatherLeftDoorMechBehaviour):
            // the replayed walk to the door would start the door attempts in the guest's world, where nobody braces, so the
            // guest ran the door kill on its own (jump sound, the console's camera pulled onto the breather) while the hacker
            // survived (owner's play session, 11 Oct 2026).
            Skip(l, typeof(BreatherManager), "TriggerDoorMech", "replayed animation state exit would start the door attempts (and their kill) on the guest");
            Skip(l, typeof(BreatherManager), "triggerDoorDoom", "no breather door kill on the guest");
            Skip(l, typeof(BreatherBraceJumper), "TriggerDoorJump", "the breather never takes the guest's camera");
            Skip(l, typeof(BreatherPatrolBehaviour), "LeftDoorPatrol", "replayed animation state exit would start a patrol of the guest's own");
            Skip(l, typeof(SwatManBehaviour), "TossFlashBang", "replayed animation event would blind the guest");
            Skip(l, typeof(SwatManBehaviour), "TakeOverCamera", "a SWAT man never takes the guest's camera");
            // Members the actor mirror and the cues read.
            l.Add(Field(typeof(BreatherManager), "deadDropDoor", "the dead drop door the breather pushes"));
            l.Add(Field(typeof(DollMakerManager), "dollMakerDoorHelperLight", "the light at the door during the doll maker's visit"));
            l.Add(Field(typeof(DollMakerManager), "dollMakerMusic", "guest: the doll maker's music (cue)"));
            l.Add(Field(typeof(DollMakerBehaviour), "hardVoiceSource", "guest: the doll maker's talk (voice only)"));
            l.Add(Field(typeof(DollMakerBehaviour), "theTalkClip", "guest: the doll maker's talk (voice only)"));
            l.Add(Field(typeof(BreatherBehaviour), "voiceAudioHub", "guest: the breathing at the door (cue)"));
            l.Add(Field(typeof(BreatherBehaviour), "breathing", "guest: the breathing at the door (cue)"));
            l.Add(Property(typeof(HitmanBehaviour), "FootStepSounds", "the hitman's footsteps are mirrored"));
            l.Add(Property(typeof(DollMakerBehaviour), "ManikinTransform", "the doll maker's manikin pose is mirrored"));
            l.Add(Field(typeof(SoundLookUp), "DoorKnobSFX", "guest: the door knob while the hitman picks the lock (cue)"));

            // Operator intel: the host reads the hacker's PC for the console (no patches).
            l.Add(Field(typeof(AnnBehaviour), "lastURL", "host: the address in the hacker's browser"));
            l.Add(Field(typeof(WindowBehaviour), "Window", "host: the browser window is open"));
            l.Add(Field(typeof(WindowBehaviour), "IAmMinned", "host: the browser window is minimized"));
            l.Add(Field(typeof(TheCloud), "curWebsiteDef", "host: the site the game resolved the address to"));
            l.Add(Field(typeof(TheCloud), "curWebPageDef", "host: the page the game resolved the address to"));
            l.Add(Field(typeof(TheCloud), "Websites", "host: the timed deep-web sites and their rolled addresses"));
            l.Add(Method(typeof(TheCloud), "SoftValidateURL", "host: a real-web address counts as found"));
            l.Add(Field(typeof(WebSiteDefinition), "HasWindow", "host: a site that answers only part of each hour"));
            l.Add(Field(typeof(WebSiteDefinition), "WindowTime", "host: which part of the hour"));
            l.Add(Field(typeof(ComputerPowerHook), "Ins", "host: the PC is on"));
            l.Add(Method(typeof(WifiManager), "GetCurrentConnectedNetwork", "host: the hacker's wifi network"));
            l.Add(Field(typeof(PoliceManager), "threatsActive", "host: the police trace runs only once the threats began"));
            l.Add(Field(typeof(PoliceManager), "triggerActive", "host: the police trace's countdown runs"));
            l.Add(Field(typeof(PoliceManager), "triggerTimeWindow", "host: the police trace's countdown"));
            l.Add(Field(typeof(PoliceManager), "triggerTimeStamp", "host: the police trace's countdown"));
            l.Add(Field(typeof(PoliceManager), "currentActiveWifiNetwork", "host: the traced network"));
            l.Add(Field(typeof(PoliceManager), "hotNetworks", "host: a network left recently keeps its trace time"));
            l.Add(Field(typeof(BreatherManager), "keyDiscoveryCount", "host: keys found (the counter that always counts)"));
            l.Add(Property(typeof(CurrencyManager), "CurrentCurrency", "host: the hacker's DOS coins"));

            // Operator + anomalies (host): the threats the danger limit sends, the coins, the hitman's re-arm after our visit.
            l.Add(new HookTarget
            {
                Id = "HitManManager.DeSpawn (escalation)",
                Purpose = "host: after a hitman visit our escalation started for an unarmed hitman, disarm him again",
                Resolve = () => AccessTools.Method(typeof(HitManManager), "DeSpawn"),
                Postfix = AccessTools.Method(typeof(Modes.Operator.Anomalies.Escalation), "HitmanDeSpawnPostfix"),
            });
            foreach (string f in new[] { "fireWindow", "fireTimeStamp", "fireWindowActive", "hitmanActivated" })
                l.Add(Field(typeof(HitManManager), f, "host: the danger limit sends the hitman through his own fire window"));
            l.Add(Method(typeof(CultManager), "attemptSpawn", "host: the danger limit sends a cult figure for the hacker's room"));
            l.Add(Field(typeof(CultManager), "normalSpawnLookUp", "host: the cult has a spawn for the hacker's room (gate)"));
            l.Add(Method(typeof(HackerManager), "triggerHack", "host: the danger limit sends a hacker attack (the VPN still rolls)"));
            l.Add(Property(typeof(HackerManager), "OpenForHacks", "host: a hack may be sent (gate)"));
            l.Add(Property(typeof(GameManager), "HackerManager", "host: the hacker attack's manager"));
            l.Add(Method(typeof(CurrencyManager), "AddCurrency", "host: DOS coins for the hacker per correct report"));
            l.Add(Field(typeof(DoorTrigger), "DoorTransform", "anomalies: a door target's own door (open doors end a Door anomaly)"));

            // Cheats (host or single player; Game/Cheats): the game's own entry points and the "no threats" switch.
            l.Add(new HookTarget
            {
                Id = "CultManager.DeSpawn (cheats/escalation)",
                Purpose = "host: a cult figure we sent for an unarmed cult does not leave the cult armed",
                Resolve = () => AccessTools.Method(typeof(CultManager), "DeSpawn"),
                Postfix = AccessTools.Method(typeof(Modes.Operator.Anomalies.Escalation), "CultDeSpawnPostfix"),
            });
            foreach (string m in new[] { "attemptSpawn", "powerWentOff", "attemptLightJump" })
                l.Add(new HookTarget
                {
                    Id = "CultManager." + m + " (no threats)",
                    Purpose = "host: no cult roll while the no-threats cheat is on",
                    Resolve = () => AccessTools.Method(typeof(CultManager), m),
                    Prefix = AccessTools.Method(typeof(Cheats.CheatPatches), m == "attemptSpawn" ? "CultSpawnPrefix" : "CultRollPrefix"),
                });
            l.Add(new HookTarget
            {
                Id = "BreatherManager.PlayerSpawnedToDeadDrop (cheats)",
                Purpose = "host: the breather cheat wins his next roll, no threats loses it",
                Resolve = () => AccessTools.Method(typeof(BreatherManager), "PlayerSpawnedToDeadDrop"),
                Prefix = AccessTools.Method(typeof(Cheats.CheatPatches), "BreatherRollPrefix"),
                Postfix = AccessTools.Method(typeof(Cheats.CheatPatches), "BreatherRollPostfix"),
            });
            l.Add(Field(typeof(CultManager), "normalSpawnTimeStamp", "cheats: no threats holds the cult's window"));
            l.Add(Field(typeof(CultManager), "normalSpawnFireWindowActive", "cheats/escalation: the cult's spawn window"));
            l.Add(Field(typeof(CultManager), "normalSpawnActivated", "cheats/escalation: the game armed the cult's normal spawns"));
            l.Add(Method(typeof(PoliceManager), "triggerWarning", "cheats: the police scanner's warning"));
            l.Add(Field(typeof(PowerBehaviour), "fireWindowTimeStamp", "cheats: no threats holds the random blackout"));
            l.Add(Field(typeof(PowerBehaviour), "fireWindow", "cheats: no threats holds the random blackout"));
            l.Add(Field(typeof(HackerManager), "fireWindow", "cheats: no threats holds the hacker attack"));
            l.Add(Field(typeof(HackerManager), "freezeAddTime", "cheats: no threats holds the hacker attack"));
            l.Add(Field(typeof(CultManager), "normalSpawnFireWindow", "cheats: no threats holds the cult's window"));
            l.Add(Method(typeof(ShadowProductObject), "RefreshMe", "cheats: an open shop shows a free delivery as shipped"));
            l.Add(Field(typeof(HackerManager), "fireWindowTimeStamp", "cheats: no threats holds the hacker attack"));
            l.Add(Field(typeof(HackerManager), "fireWindowActive", "cheats: a hacker attack now"));
            foreach (string f in new[] { "delayTimeStamp", "delayWindow", "markerTimeStamp", "markerWindow", "delayActive", "dollMakerReleased", "dollMakerActivated", "myDollMakerData" })
                l.Add(Field(typeof(DollMakerManager), f, "cheats: the doll maker now (only before his quest)"));
            l.Add(Method(typeof(DollMakerManager), "triggerDollMakerSpawn", "cheats: the doll maker now"));
            l.Add(Method(typeof(DollMakerManager), "ReleaseTheDollMaker", "cheats: the doll maker now"));
            l.Add(Field(typeof(BreatherManager), "threatsActive", "cheats: the breather's rolls have begun"));
            l.Add(Field(typeof(BreatherManager), "firstProductWasPickedUp", "cheats: the breather comes after the first delivery"));
            l.Add(Method(typeof(HitManManager), "stageHitmanPatrol", "cheats: the hitman now"));
            l.Add(Method(typeof(VirusManager), "ForceVirus", "cheats: a virus"));
            l.Add(Field(typeof(VirusManager), "Ins", "cheats: a virus"));
            foreach (string f in new[] { "gameHour", "gameMin", "curTimeStamp", "myTimeData" })
                l.Add(Field(typeof(TimeKeeper), f, "cheats: skip time"));
            l.Add(Method(typeof(TimeKeeper), "GetCurrentTimeString", "cheats: skip time"));
            l.Add(Method(typeof(ProductsManager), "ShipProduct", "cheats: a free delivery"));
            l.Add(Property(typeof(ProductsManager), "ShadowMarketProducts", "cheats: a free delivery"));
            l.Add(Field(typeof(TheCloud), "keys", "cheats: reveal the next key"));
            l.Add(Field(typeof(TextDocManager), "currentTextDocIcons", "cheats: reveal the next key"));
            l.Add(Method(typeof(TextDocManager), "CreateTextDoc", "cheats: reveal the next key"));
            l.Add(Field(typeof(SoundLookUp), "KeyFound", "cheats: reveal the next key"));
            // 0.13.3: the keys the game really shows the hacker (Patches/KeyWatch.cs), for every console's PC panel
            l.Add(Patch(typeof(audioSlinger), "PlaySound", "host: the key-found sound of a click on a key site (keys found)",
                typeof(KeyWatch), "PlaySoundPostfix", "postfix"));
            l.Add(Patch(typeof(TextDocManager), "CreateTextDoc", "host: a Key<N>.txt on the desktop (keys found)",
                typeof(KeyWatch), "CreateTextDocPostfix", "postfix"));
            l.Add(Field(typeof(TextDocManager), "myData", "host: key files of a loaded game count as found"));
            // 0.15.2: the keys that need no click (owner report 10 Nov 2026)
            l.Add(Patch(typeof(AnnBehaviour), "checkToSeeIfPageIsTapped", "host: a plain-sight key written on the page the browser shows (keys found)",
                typeof(KeyWatch), "PageShownPostfix", "postfix"));
            l.Add(Patch(typeof(TheCloud), "GetCurrentPageSourceCode", "host: a source-code key in the source view the hacker opened (keys found)",
                typeof(KeyWatch), "SourceShownPostfix", "postfix"));
            foreach (string m in new[] { "PLAIN_SIGHT", "SOURCE_CODE", "CLICK_TO_FILE", "CLICK_TO_PLAIN_SIGHT" })
                l.Add(Field(typeof(KEY_DISCOVERY_MODES), m, "host: the four ways a page hides its key (keys found)"));
            l.Add(Field(typeof(WebSiteDefinition), "IsTapped", "host: key sites visited"));
            // 0.14.0: the Assistant panel reads the key cue, the cracked networks and the key list
            l.Add(Field(typeof(DesktopUI), "ANN_KEY_CUE", "assistant: the key cue lit up on a page"));
            l.Add(Property(typeof(InventoryManager), "OwnsKeyCue", "assistant: the hacker owns the key cue"));
            l.Add(Field(typeof(SteamSlinger), "crackedWifiNetworks", "assistant: the networks the hacker cracked"));
            l.Add(Field(typeof(WifiNetworkDefinition), "networkPassword", "assistant: the password a cracked network showed"));
            l.Add(Method(typeof(WifiManager), "GetAllWifiNetworks", "assistant: every network of the building"));
            // 0.14.1: the Wifi helper, Tenants, Threats and Lucas trainer tabs
            l.Add(Field(typeof(WifiManager), "wifiHotSpots", "assistant: the dongle spots with the networks each reaches"));
            l.Add(Method(typeof(WifiManager), "GetCurrentWifiNetworks", "assistant: the networks in range of the dongle now"));
            l.Add(Method(typeof(InventoryManager), "GetWifiBoostLevel", "assistant: the bars the dongle adds"));
            l.Add(Property(typeof(DataManager), "LeetMode", "assistant: the difficulty"));
            l.Add(Field(typeof(WifiHotspotObject), "myWifiNetworks", "assistant: the networks of one dongle spot"));
            l.Add(Field(typeof(WifiHotspotObject), "HighlightBase", "assistant: where a dongle spot is (its room)"));
            foreach (string f in new[] { "networkTrackRate", "networkTrackProbability", "networkChannel", "networkStrength", "networkRandPortStart", "networkRandPortEnd",
                "networkInjectionRandStart", "networkInjectionRandEnd", "networkMaxInjectionAmount", "networkInjectionCoolOffTime", "networkCoolOffTime", "networkSecurity" })
                l.Add(Field(typeof(WifiNetworkDefinition), f, "assistant: the wifi helper's numbers"));
            foreach (string f in new[] { "minScanTime", "maxScanTime", "minCrackTime", "maxCrackTime" })
            {
                l.Add(Field(typeof(skyBreakWEPBehavior), f, "assistant: the WEP cracker's times"));
                l.Add(Field(typeof(skyBreakWPABehavior), f, "assistant: the WPA cracker's times"));
                l.Add(Field(typeof(skyBreakWPA2Behavior), f, "assistant: the WPA2 cracker's times"));
            }
            l.Add(Field(typeof(skyBreakBehavior), "wpaCracking", "assistant: is the WPA cracker owned"));
            l.Add(Field(typeof(skyBreakBehavior), "wpa2Cracking", "assistant: is the WPA2 cracker owned"));
            l.Add(Field(typeof(TenantTrackManager), "tenantData", "assistant: the building's tenants"));
            foreach (string f in new[] { "tenantUnit", "tenantName", "tenantAge", "tenantNotes", "tenantSex", "canBeTagged" })
                l.Add(Field(typeof(TenantData), f, "assistant: a tenant of the building"));
            l.Add(Property(typeof(HitManManager), "Data", "assistant: Lucas's numbers"));
            foreach (string f in new[] { "KeysRequiredToTrigger", "FireWindowMin", "FireWindowMax", "LockPickingTime", "MaxPeakCount", "CheckPeakingInterval" })
                l.Add(Field(typeof(HitmanDataDefinition), f, "assistant: Lucas's numbers"));
            foreach (string f in new[] { Core.Assistant.LucasTrainer.LockPickId, "LoudDoorBang", "SlamOpenDoor", "SlamOpenDoor2", "ItemPickUp1", "ItemPickUp2", "ItemPutDown1", "HolyClick",
                "MouseClick", "FloorHit", "BodyHit", "HeadHit", "MenuClick", "PuzzleGoodClick", "PuzzleFailClick", "CantBuyItem" })
                l.Add(Field(typeof(SoundLookUp), f, "assistant: a sound of the Lucas trainer"));
            l.Add(Field(typeof(WebPageDefinition), "KeyDiscoverMode", "host: a key sound on a click-to-show page"));
            l.Add(Method(typeof(TheCloud), "CheckIfSiteWasTapped", "host: a key sound on a tapped page"));
            l.Add(Method(typeof(CurrencyManager), "RemoveCurrency", "cheats: remove coins"));

            // Mode A (M5): the guard's clicks on shared things are requests to the host (guest prefixes, Patches/GuestInteractions.cs);
            // the mirror's own replays pass. The host's doors measure the guard too before they close.
            l.Add(Patch(typeof(DoorTrigger), "leftClickAction", "guard: a door click is a request to the host", typeof(GuestInteractions), "DoorLeftClickPrefix", null));
            l.Add(Patch(typeof(DoorTrigger), "rightClickAction", "guard: a lock click is a request to the host", typeof(GuestInteractions), "DoorRightClickPrefix", null));
            l.Add(Patch(typeof(LightTrigger), "triggerLights", "guard: a light switch is a request to the host", typeof(GuestInteractions), "LightPrefix", null));
            l.Add(Patch(typeof(PowerBehaviour), "SwitchPowerOn", "guard: the breaker is a request to the host", typeof(GuestInteractions), "BreakerPrefix", null));
            l.Add(Patch(typeof(PowerComputerTrigger), "powerOnComputer", "guard: the PC's power button is the hacker's", typeof(GuestInteractions), "PcPrefix", null));
            l.Add(Patch(typeof(switchToComputerController), "switchToComputerCon", "guard: the PC is the hacker's", typeof(GuestInteractions), "PcPrefix", null));
            l.Add(Patch(typeof(ShippedProductObject), "pickUpPackage", "guard: picking up a box is a request (it goes into the hacker's inventory)", typeof(GuestInteractions), "PackagePrefix", null));
            l.Add(Patch(typeof(MotionSensorObject), "enterPlacementMode", "guard: picking up a motion sensor is a request", typeof(GuestInteractions), "SensorTakePrefix", null));
            l.Add(Patch(typeof(MotionSensorObject), "PlaceMe", "guard: placing a motion sensor is a request", typeof(GuestInteractions), "SensorPlacePrefix", null));
            l.Add(Patch(typeof(MotionSensorManager), "ReturnMotionSensor", "guard: putting a sensor back is a request", typeof(GuestInteractions), "SensorReturnPrefix", null));
            l.Add(Patch(typeof(DollMakerMarkerBehaviour), "wasPickedUp", "guard: picking up the doll maker's marker is a request", typeof(GuestInteractions), "MarkerTakePrefix", null));
            l.Add(Patch(typeof(DollMakerMarkerTrigger), "placeMarker", "guard: placing the marker is a request", typeof(GuestInteractions), "MarkerPlacePrefix", null));
            l.Add(Patch(typeof(DoorTrigger), "updatePlayerDistance", "host, mode A: a door does not close while the guard stands in it", typeof(GuestInteractions), "DoorDistancePostfix", "postfix"));
            l.Add(Field(typeof(DoorTrigger), "playersCurrentDistance", "host, mode A: the door's measured distance includes the guard"));
            l.Add(Field(typeof(DoorTrigger), "DoorIsLockedSFX", "guard: a refused door sounds locked"));
            // Mode A: the guard world (Game/Modes/Guard/GuardObjects.cs), read on the host and replayed on the guest.
            foreach (string f in new[] { "currentShippedProducts" })
                l.Add(Field(typeof(ProductsManager), f, "mode A: the delivered boxes"));
            l.Add(Method(typeof(ProductsManager), "directShipProduct", "guest, mode A: a box that is already down"));
            l.Add(Method(typeof(ProductsManager), "productWasPickedUp", "guest, mode A: a picked-up box goes back to the pool"));
            l.Add(Property(typeof(ProductsManager), "ShippedProductParent", "mode A: a box the drone let go of"));
            foreach (string f in new[] { "myProduct", "myInteractionHook", "pickUpPackageSFX" })
                l.Add(Field(typeof(ShippedProductObject), f, "mode A: a delivered box"));
            l.Add(Method(typeof(ShippedProductObject), "pickUpPackage", "host, mode A: the guard's pick-up runs the game's"));
            // 0.12.1 (decisions R104): a box waiting for the busy drone is not landed; a picked-up box stays out of the pool
            // until the pick-up's timer has moved it; the guest's drone lets go of a box picked up on the host
            l.Add(Patch(typeof(ProductsManager), "productWasPickedUp", "host, mode A: a picked-up box stays out of the pool until its timer ran", typeof(Modes.Guard.GuardHost), "PickedUpPostfix", "postfix"));
            l.Add(Field(typeof(ProductsManager), "shippedProductPool", "host, mode A: a picked-up box held back from the pool"));
            l.Add(Property(typeof(BehaviourManager), "DroneBehaviour", "mode A: the delivery drone"));
            foreach (string f in new[] { "pendingProducts", "currentShippingProduct" })
                l.Add(Field(typeof(DroneBehaviour), f, "mode A: a box waiting for the drone or carried by it is not landed"));
            foreach (string f in new[] { "currentActiveMotionSensor", "myData", "MotionSensorPlaced", "MotionSensorWasReturned" })
                l.Add(Field(typeof(MotionSensorManager), f, "mode A: the motion sensors the guard carries and places"));
            foreach (string f in new[] { "amPlaced", "myMeshRenderer", "myInteractionHook" })
                l.Add(Field(typeof(MotionSensorObject), f, "mode A: a motion sensor shown, hidden or placed"));
            l.Add(Method(typeof(MotionSensorObject), "enterPlacementMode", "guest, mode A: the guard picks up a sensor"));
            l.Add(Method(typeof(MotionSensorObject), "SetPlaceMe", "mode A: a sensor placed like a saved one"));
            l.Add(Field(typeof(MotionSensorPlacementBehaviour), "motionSensorObjectMeshRenderer", "guest, mode A: the placement preview"));
            l.Add(Method(typeof(SerTrans), "Convert", "mode A: a placed sensor's transform"));
            foreach (string f in new[] { "theMaker", "markerTriggers", "activeUnitNumber", "markerDefaultSpawnPOS", "markerDefaultSpawnROT" })
                l.Add(Field(typeof(DollMakerManager), f, "mode A: the doll maker's marker"));
            foreach (string f in new[] { "myMesh", "myInteractionHook" })
                l.Add(Field(typeof(DollMakerMarkerBehaviour), f, "mode A: the doll maker's marker"));
            l.Add(Field(typeof(DollMakerMarkerTrigger), "lockedOut", "mode A: the tenant doors that still take the marker"));

            // Mode A co-op threat rules (M6, Game/Modes/Guard/CoopHost.cs and CoopGuest.cs): the host picks when a threat goes for
            // the guard, the guard's machine runs it with the kill-switch lifted for that threat only.
            l.Add(Patch(typeof(CultSpawnDefinition), "InvokeSpawnEvent", "host, mode A: a cult spawn rolls its target (the guard gets one of the guard's place)", typeof(Modes.Guard.CoopHost), "CultSpawnPrefix", null));
            l.Add(Patch(typeof(HitmanPatrolBehaviour), "mainRoomHunt", "host, mode A: the hitman's search watches the guard", typeof(Modes.Guard.CoopHost), "HuntPostfix", "postfix"));
            l.Add(Patch(typeof(HitmanPatrolBehaviour), "ReachedPatrolExitPoint", "host, mode A: the search is over", typeof(Modes.Guard.CoopHost), "HuntEndPostfix", "postfix"));
            l.Add(Patch(typeof(HitManManager), "DeSpawn", "host, mode A: the hitman's visit is over", typeof(Modes.Guard.CoopHost), "HuntEndPostfix", "postfix"));
            l.Add(Patch(typeof(HitManManager), "outSideMainRoomAction", "host, mode A: he waits behind the hacker's doors (held shut for the guard)", typeof(Modes.Guard.CoopHost), "OutsidePostfix", "postfix"));
            l.Add(Patch(typeof(HitmanBehaviour), "TriggerAnim", "host, mode A: the lock pick (the guard at the peephole delays it)", typeof(Modes.Guard.CoopHost), "HitmanAnimPostfix", "postfix"));
            l.Add(Patch(typeof(BreatherManager), "PlayerSpawnedToDeadDrop", "guard: arriving at the dead drop asks the host's breather roll", typeof(Modes.Guard.CoopGuest), "EnteredDeadDropPostfix", "postfix"));
            l.Add(Patch(typeof(BreatherManager), "PlayerLeftDeadDrop", "guard: leaving the dead drop", typeof(Modes.Guard.CoopGuest), "LeftDeadDropPostfix", "postfix"));
            l.Add(Patch(typeof(BreatherManager), "TriggerSafeDeSpawn", "guard: the breather walked away (survived)", typeof(Modes.Guard.CoopGuest), "BreatherGonePostfix", "postfix"));
            l.Add(Patch(typeof(CultManager), "DeSpawn", "guard: the cult figure left (survived)", typeof(Modes.Guard.CoopGuest), "CultGonePostfix", "postfix"));
            foreach (string f in new[] { "normalSpawns", "darkSpawns", "normalSpawnLookUp", "darkSpawnLookUp" })
                l.Add(Field(typeof(CultManager), f, "mode A: the cult spawn the guard's machine runs"));
            l.Add(Method(typeof(CultSpawnDefinition), "InvokeSpawnEvent", "guard: the cult spawn of the guard's place"));
            l.Add(Property(typeof(HitManManager), "LockPickTimer", "host, mode A: the guard at the peephole delays the lock pick"));
            l.Add(Property(typeof(HitManManager), "Data", "host, mode A: the hitman's peek rules for the guard"));
            foreach (string f in new[] { "CheckPeakingInterval", "MaxPeakCount", "LockPickingTime" })
                l.Add(Field(typeof(HitmanDataDefinition), f, "host, mode A: the hitman's rules for the guard"));
            l.Add(Field(typeof(Timer), "duration", "host, mode A: the lock pick's timer grows by the guard's delay"));
            l.Add(Method(typeof(HitManManager), "GunFlashGameOver", "guard: the hitman's jump ends in the game's own shot"));
            l.Add(Field(typeof(HitmanBehaviour), "GunFlashDoneEvents", "guard: the hitman's jump ends in the game's own shot"));
            l.Add(Field(typeof(hideController), "PlayerPeakingEvent", "guard: a look out of a hiding spot (the host's search counts it)"));
            foreach (string f in new[] { "doubleVis", "lensDistBlurPost" })
                l.Add(Field(typeof(MainCameraHook), f, "guard down: the jump's camera effects are switched off for the console"));
            l.Add(Method(typeof(deskController), "switchToRoamController", "guard: the respawn stands the guard up"));
            l.Add(Field(typeof(SpawnToLobbyTrigger), "LobbyPOS", "guard: the respawn puts the guard in the lobby"));
            l.Add(Method(typeof(roamController), "SpawnMeTo", "guard: the respawn puts the guard in the lobby"));
            foreach (string j in new[] { "HitmanFloor1Jump", "HitmanFloor3Jump", "HitmanFloor5Jump", "HitmanFloor6Jump", "HitmanFloor8Jump", "HitmanFloor10Jump",
                "HitmanStairWayDoor1Jump", "HitmanStairWayDoor3Jump", "HitmanStairWayDoor5Jump", "HitmanStairWayDoor6Jump", "HitmanStairWayDoor8Jump", "HitmanStairWayDoor10Jump" })
                l.Add(TypeNamed(j, "guard: the hitman's hallway ambush (the game's jump class)"));
            // Core CoopRules' copies of the game's enum values (the rules table reads the guard's mirrored location and state)
            string[] locs = { "UNKNOWN", "MAIN_ROON", "BATH_ROOM", "HALL_WAY10", "HALL_WAY8", "HALL_WAY6", "HALL_WAY5", "HALL_WAY3", "HALL_WAY1", "STAIR_WAY",
                "MAINTENANCE_ROOM", "LOBBY", "OUTSIDE", "DEAD_DROP", "LOBBY_COMPUTER", "DEAD_DROP_ROOM" };
            for (int i = 0; i < locs.Length; i++) l.Add(RuleEnum(typeof(PLAYER_LOCATION), locs[i], (byte)i));
            l.Add(RuleEnum(typeof(PLAYER_STATE), "ROAMING", Core.Rules.CoopRules.StateRoaming));
            l.Add(RuleEnum(typeof(PLAYER_STATE), "DESK", Core.Rules.CoopRules.StateDesk));
            l.Add(RuleEnum(typeof(PLAYER_STATE), "PEEPING", Core.Rules.CoopRules.StatePeeping));
            l.Add(RuleEnum(typeof(PLAYER_STATE), "HIDING", Core.Rules.CoopRules.StateHiding));
            l.Add(RuleEnum(typeof(PLAYER_STATE), "BRACE", Core.Rules.CoopRules.StateBrace));

            // Building cameras: a feed lights what Camera.main's distance culling would show at its spot (no patches).
            foreach (string f in new[] { "renderers", "lights", "interactiveLights", "bounds", "cullDistance" })
                l.Add(Field(typeof(DistanceLOD), f, "guest: a camera feed switches on the area hidden by distance"));
            foreach (string f in new[] { "enableForceEnableHotZones", "enableHotZones" })
                l.Add(Field(typeof(DistanceLOD), f, "guest: a camera in a hot zone shows what the game shows a player standing there"));
            foreach (string f in new[] { "lodLight", "center", "beginFadeDistance", "endFadeDistance", "defaultIntensity", "defaultRange", "intensity", "range", "defaultShadows" })
                l.Add(Field(typeof(LightFadeLOD), f, "guest: a camera feed lights the stairwell lamps as seen from its spot"));
            return l;
        }

        static HookTarget PatchBoth(Type t, string method, string purpose, Type patchClass, string prefix, string postfix)
        {
            return new HookTarget
            {
                Id = t.Name + "." + method + " (pre+post)",
                Purpose = purpose,
                Resolve = () => AccessTools.Method(t, method),
                Prefix = AccessTools.Method(patchClass, prefix),
                Postfix = AccessTools.Method(patchClass, postfix),
            };
        }

        static void Skip(List<HookTarget> l, Type t, string method, string purpose)
        {
            l.Add(Patch(t, method, "guest kill-switch: " + purpose, typeof(GuestSchedulers), "SkipPrefix", null));
        }

        static HookTarget Patch(Type t, string method, string purpose, Type patchClass, string patchMethod, string kind)
        {
            MethodInfo pm = AccessTools.Method(patchClass, patchMethod);
            return new HookTarget
            {
                Id = t.Name + "." + method,
                Purpose = purpose,
                Resolve = () => AccessTools.Method(t, method),
                Prefix = kind == "postfix" ? null : pm,
                Postfix = kind == "postfix" ? pm : null,
            };
        }

        static HookTarget Method(Type t, string name, string purpose)
        {
            return new HookTarget { Id = t.Name + "." + name + "()", Purpose = purpose, Resolve = () => AccessTools.Method(t, name) };
        }

        static HookTarget Field(Type t, string name, string purpose)
        {
            return new HookTarget { Id = t.Name + "." + name, Purpose = purpose, Resolve = () => AccessTools.Field(t, name) };
        }

        static HookTarget Property(Type t, string name, string purpose)
        {
            return new HookTarget { Id = t.Name + "." + name, Purpose = purpose, Resolve = () => AccessTools.Property(t, name) };
        }

        /// <summary>An enum member of the game that must still have <paramref name="expected"/> as its value.</summary>
        static HookTarget EnumValue(Type t, string name, byte expected)
        {
            return new HookTarget
            {
                Id = t.Name + "." + name + " = " + expected,
                Purpose = "player model: the other player's pose from the mirrored states (Core AvatarMotion)",
                AvatarEnum = true,
                Resolve = () =>
                {
                    FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.Static);
                    if (f == null) return null;
                    long v = Convert.ToInt64(f.GetValue(null));
                    if (v != expected) throw new InvalidOperationException("the game has " + v + ", Core AvatarMotion uses " + expected);
                    return f;
                },
            };
        }

        /// <summary>An enum member of the game whose value Core CoopRules copies (M6); a mismatch fails the audit.</summary>
        static HookTarget RuleEnum(Type t, string name, byte expected)
        {
            return new HookTarget
            {
                Id = t.Name + "." + name + " = " + expected + " (co-op rules)",
                Purpose = "mode A: the co-op rules read the guard's mirrored location and state (Core CoopRules)",
                Resolve = () =>
                {
                    FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.Static);
                    if (f == null) return null;
                    long v = Convert.ToInt64(f.GetValue(null));
                    if (v != expected) throw new InvalidOperationException("the game has " + v + ", Core CoopRules uses " + expected);
                    return f;
                },
            };
        }

        /// <summary>A game type the mod creates by name (the hitman's jump classes).</summary>
        static HookTarget TypeNamed(string name, string purpose)
        {
            return new HookTarget { Id = name + " (type)", Purpose = purpose, Resolve = () => AccessTools.TypeByName(name) };
        }

        /// <summary>
        /// Why the game model cannot read the mirrored states (an enum value changed or is missing), or null; the other player
        /// is then the primitive ghost.
        /// </summary>
        public static string AvatarEnumProblem()
        {
            foreach (HookTarget h in All)
            {
                if (!h.AvatarEnum) continue;
                if (h.Resolved == null && h.Error == null) Resolve(h);
                if (h.Error != null) return "game enum " + h.Id + ": " + h.Error;
            }
            return null;
        }

        static void Resolve(HookTarget h)
        {
            try
            {
                h.Resolved = h.Resolve();
                if (h.Resolved == null) h.Error = "not found";
                else if (h.IsPatch && (h.Prefix ?? h.Postfix) == null) h.Error = "patch method missing";
            }
            catch (Exception e)
            {
                h.Error = e.GetType().Name + ": " + e.Message;
            }
        }

        static HookTarget Event(Type t, string name, string purpose)
        {
            return new HookTarget
            {
                Id = t.Name + "." + name + " (event)",
                Purpose = purpose,
                Resolve = () => t.GetEvent(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic),
            };
        }

        /// <summary>Resolves every entry; returns the number of failures.</summary>
        public static int Audit()
        {
            int failed = 0;
            foreach (HookTarget h in All)
            {
                Resolve(h);
                if (h.Error != null)
                {
                    failed++;
                    MpLog.Error("hook audit: MISSING " + h.Id + " (" + h.Purpose + "): " + h.Error);
                }
            }
            MpLog.Info("hook audit: " + (All.Count - failed) + "/" + All.Count + " resolved" + (failed == 0 ? " (all green)" : ""));
            return failed;
        }

        public static void ApplyPatches(Harmony harmony)
        {
            foreach (HookTarget h in All)
            {
                if (!h.IsPatch || h.Error != null) continue;
                var original = h.Resolved as MethodBase;
                if (original == null) continue;
                try
                {
                    harmony.Patch(original,
                        h.Prefix != null ? new HarmonyMethod(h.Prefix) : null,
                        h.Postfix != null ? new HarmonyMethod(h.Postfix) : null);
                    h.Patched = true;
                }
                catch (Exception e)
                {
                    h.Error = "patch failed: " + e.Message;
                    MpLog.Error("could not patch " + h.Id + ": " + e);
                }
            }
        }

        public static bool AllGreen
        {
            get
            {
                foreach (HookTarget h in All)
                    if (h.Error != null || (h.IsPatch && !h.Patched)) return false;
                return true;
            }
        }
    }
}
