using System;
using System.Collections.Generic;
using System.IO;

namespace WTTG2MP.Core.Rules
{
    /// <summary>
    /// The situations of mode A in which a threat can involve the guard (plan M6 "Rules v1"). One threat of the plan's table can
    /// be several situations: the hitman searching the apartment, picking the main door's lock, or waiting outside while a door
    /// is opened.
    /// </summary>
    public enum CoopThreat : byte
    {
        /// <summary>The hitman searches the apartment (the hacker hides).</summary>
        HitmanHunt = 1,
        /// <summary>The hitman picks the main door's lock.</summary>
        HitmanLockPick = 2,
        /// <summary>The hitman's visit while the guard opens a door (his hallway ambush jumps).</summary>
        HitmanVisit = 3,
        /// <summary>A cult spawn (normal or dark) picks a target.</summary>
        Cult = 4,
        /// <summary>The cult's lights-out jump at the desk.</summary>
        CultLightsOut = 5,
        /// <summary>A committed police raid.</summary>
        Police = 6,
        /// <summary>Someone enters the dead drop.</summary>
        Breather = 7,
        DollMaker = 8,
        Blackout = 9,
        /// <summary>4 AM: "TIMES UP!".</summary>
        TimesUp = 10,
        /// <summary>The night's ending scene.</summary>
        Ending = 11,
    }

    /// <summary>Where the guard is, as the rules see it (from the game's PLAYER_LOCATION, <see cref="CoopRules.PlaceOf"/>).</summary>
    public enum GuardPlace : byte
    {
        Unknown = 0,
        /// <summary>The apartment's main room.</summary>
        MainRoom = 1,
        Bathroom = 2,
        /// <summary>The apartment's balcony (the game's OUTSIDE).</summary>
        Balcony = 3,
        /// <summary>The corridor of floor 8, outside the main door.</summary>
        Hallway8 = 4,
        /// <summary>Any other corridor, the stairwell, the maintenance room, the lobby and its computer.</summary>
        Building = 5,
        /// <summary>The dead drop (the alley) and its room.</summary>
        DeadDrop = 6,
    }

    /// <summary>What the guard is doing, as the rules see it (from the guard's PLAYER_STATE, flashlight and peek).</summary>
    public enum GuardStance : byte
    {
        /// <summary>Walking or standing, flashlight off (also at the desk).</summary>
        Roaming = 0,
        /// <summary>Walking or standing with the flashlight on.</summary>
        RoamingLit = 1,
        /// <summary>In a hiding spot, not looking out.</summary>
        Hiding = 2,
        /// <summary>In a hiding spot with the flashlight on.</summary>
        HidingLit = 3,
        /// <summary>In a hiding spot, looking out.</summary>
        HidingPeeking = 4,
        /// <summary>At the main door's peephole.</summary>
        Peephole = 5,
        /// <summary>Bracing a door (the game has this only at the dead drop door).</summary>
        Bracing = 6,
        /// <summary>Not in the world: guard down (the console) or respawning.</summary>
        Down = 7,
    }

    public enum CoopOutcome : byte
    {
        /// <summary>The guard is not involved.</summary>
        None = 0,
        /// <summary>The guard is caught and killed (the jump runs on the guard's machine).</summary>
        GuardKilled = 1,
        /// <summary>Hiding but looking out: each check interval with a look counts like the hacker's peeks; at the game's maximum, killed.</summary>
        PeekCounted = 2,
        /// <summary>The hallway ambush jump of the guard's place is armed for the guard (a door of that place opened by the guard).</summary>
        AmbushArmed = 3,
        /// <summary>The guard delays the lock pick (once per visit).</summary>
        DelaysLockPick = 4,
        /// <summary>The guard can be the target of the roll (the spawn runs on the guard's machine when picked).</summary>
        CanBeTarget = 5,
        /// <summary>The run ends; the guard inside the apartment is arrested too.</summary>
        Arrested = 6,
        /// <summary>The run ends (the hacker is arrested); the guard outside survives.</summary>
        RunEndsGuardSafe = 7,
        /// <summary>The run ends for both.</summary>
        RunEnds = 8,
        /// <summary>A shared blackout: either player can flip the breaker.</summary>
        SharedBreaker = 9,
    }

    /// <summary>
    /// The host's co-op settings of mode A (plan M6, "M6 defaults (owner may change)" in docs/decisions.md). All the numbers of the
    /// rules live here; the host's config file (<c>[Coop]</c>) fills them, the guest gets them in <see cref="Protocol.CoopStateMsg"/>.
    /// </summary>
    public sealed class CoopSettings
    {
        /// <summary>A guard death ends the run for both (the host's game over; no save is touched either way).</summary>
        public bool DeathEndsRun;
        /// <summary>How long the dead guard watches the operator console before the respawn.</summary>
        public float DownSeconds = 60f;
        /// <summary>The hitman kills a guard he finds in the apartment during his search.</summary>
        public bool HitmanHuntsGuard = true;
        /// <summary>The hitman's hallway ambush jumps arm for the guard's place.</summary>
        public bool HitmanAmbushesGuard = true;
        /// <summary>The guard at the peephole adds this to the lock pick, once per visit (the game's own lock pick is 10 s).</summary>
        public float LockPickDelaySeconds = 10f;
        /// <summary>A guard just stepping into a hiding spot when the search begins is not caught at once.</summary>
        public float HuntGraceSeconds = 2f;
        /// <summary>The cult's roll: the guard's weight against the hacker's 1 (1 = 50/50).</summary>
        public float CultGuardWeight = 1f;
        /// <summary>The guard's weight when alone in a room (not where the hacker is).</summary>
        public float CultGuardAloneWeight = 1.5f;
        /// <summary>The breather rolls for the guard entering the dead drop.</summary>
        public bool BreatherHuntsGuard = true;

        public const float MinDown = 10f, MaxDown = 600f, MaxDelay = 60f, MaxWeight = 10f;

        public CoopSettings Clone()
        {
            return (CoopSettings)MemberwiseClone();
        }

        public bool SameAs(CoopSettings o)
        {
            return o != null && DeathEndsRun == o.DeathEndsRun && DownSeconds == o.DownSeconds && HitmanHuntsGuard == o.HitmanHuntsGuard
                && HitmanAmbushesGuard == o.HitmanAmbushesGuard && LockPickDelaySeconds == o.LockPickDelaySeconds && HuntGraceSeconds == o.HuntGraceSeconds
                && CultGuardWeight == o.CultGuardWeight && CultGuardAloneWeight == o.CultGuardAloneWeight && BreatherHuntsGuard == o.BreatherHuntsGuard;
        }

        /// <summary>Every number into its range (a config typo or a modified peer cannot break the rules).</summary>
        public CoopSettings Clamped()
        {
            CoopSettings c = Clone();
            c.DownSeconds = Clamp(c.DownSeconds, MinDown, MaxDown, 60f);
            c.LockPickDelaySeconds = Clamp(c.LockPickDelaySeconds, 0f, MaxDelay, 10f);
            c.HuntGraceSeconds = Clamp(c.HuntGraceSeconds, 0f, 10f, 2f);
            c.CultGuardWeight = Clamp(c.CultGuardWeight, 0f, MaxWeight, 1f);
            c.CultGuardAloneWeight = Clamp(c.CultGuardAloneWeight, 0f, MaxWeight, 1.5f);
            return c;
        }

        static float Clamp(float v, float lo, float hi, float bad)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return bad;
            return v < lo ? lo : v > hi ? hi : v;
        }

        public void Write(BinaryWriter w)
        {
            byte flags = 0;
            if (DeathEndsRun) flags |= 1;
            if (HitmanHuntsGuard) flags |= 2;
            if (HitmanAmbushesGuard) flags |= 4;
            if (BreatherHuntsGuard) flags |= 8;
            w.Write(flags);
            w.Write(DownSeconds);
            w.Write(LockPickDelaySeconds);
            w.Write(HuntGraceSeconds);
            w.Write(CultGuardWeight);
            w.Write(CultGuardAloneWeight);
        }

        public static CoopSettings Read(BinaryReader r)
        {
            byte flags = r.ReadByte();
            var s = new CoopSettings
            {
                DeathEndsRun = (flags & 1) != 0,
                HitmanHuntsGuard = (flags & 2) != 0,
                HitmanAmbushesGuard = (flags & 4) != 0,
                BreatherHuntsGuard = (flags & 8) != 0,
                DownSeconds = r.ReadSingle(),
                LockPickDelaySeconds = r.ReadSingle(),
                HuntGraceSeconds = r.ReadSingle(),
                CultGuardWeight = r.ReadSingle(),
                CultGuardAloneWeight = r.ReadSingle(),
            };
            return s.Clamped();
        }

        public override string ToString()
        {
            return "death " + (DeathEndsRun ? "ends the run" : "= guard down " + DownSeconds + " s") + ", hunt " + HitmanHuntsGuard + ", ambush " + HitmanAmbushesGuard
                + ", lock pick +" + LockPickDelaySeconds + " s, cult weight " + CultGuardWeight + "/" + CultGuardAloneWeight + " alone, breather " + BreatherHuntsGuard;
        }
    }

    /// <summary>One hallway ambush the hitman arms for a place: opening that door stages that jump (the game's jump class by name).</summary>
    public struct AmbushDoor
    {
        /// <summary>The door id (a <c>LookUp.Doors</c> field name, as the M2 mirror names doors).</summary>
        public string Door;
        /// <summary>The game's jump class (a <c>Jump</c> subclass) the game arms on that door for that place.</summary>
        public string Jump;

        public AmbushDoor(string door, string jump)
        {
            Door = door;
            Jump = jump;
        }
    }

    /// <summary>
    /// Mode A's co-op threat rules (plan M6 "Rules v1" with the owner's defaults): the table "threat x guard place x guard stance ->
    /// outcome", the guard's place and stance from what the guard's avatar reports, the hitman's ambush doors per place, and the
    /// cult's target roll. No Unity, no game types: the game's enum values are copied here and checked against the installed game
    /// by the hook audit.
    /// </summary>
    public static class CoopRules
    {
        // PLAYER_LOCATION (the game's values, checked by the hook audit)
        public const byte LocUnknown = 0, LocMainRoom = 1, LocBathroom = 2, LocHallway10 = 3, LocHallway8 = 4, LocHallway6 = 5, LocHallway5 = 6,
            LocHallway3 = 7, LocHallway1 = 8, LocStairway = 9, LocMaintenance = 10, LocLobby = 11, LocOutside = 12, LocDeadDrop = 13,
            LocLobbyComputer = 14, LocDeadDropRoom = 15;
        public const byte LocationCount = 16;

        // PLAYER_STATE (the game's values, checked by the hook audit)
        public const byte StateBusy = 0, StateRoaming = 1, StateDesk = 2, StateComputer = 3, StatePeeping = 7, StateHiding = 8, StateBrace = 11;

        /// <summary>Every situation, place and stance (the unit tests walk the whole table).</summary>
        public static readonly CoopThreat[] Threats = (CoopThreat[])Enum.GetValues(typeof(CoopThreat));
        public static readonly GuardPlace[] Places = (GuardPlace[])Enum.GetValues(typeof(GuardPlace));
        public static readonly GuardStance[] Stances = (GuardStance[])Enum.GetValues(typeof(GuardStance));

        public static GuardPlace PlaceOf(byte location)
        {
            switch (location)
            {
                case LocMainRoom: return GuardPlace.MainRoom;
                case LocBathroom: return GuardPlace.Bathroom;
                case LocOutside: return GuardPlace.Balcony;
                case LocHallway8: return GuardPlace.Hallway8;
                case LocHallway10:
                case LocHallway6:
                case LocHallway5:
                case LocHallway3:
                case LocHallway1:
                case LocStairway:
                case LocMaintenance:
                case LocLobby:
                case LocLobbyComputer:
                    return GuardPlace.Building;
                case LocDeadDrop:
                case LocDeadDropRoom:
                    return GuardPlace.DeadDrop;
                default: return GuardPlace.Unknown;
            }
        }

        /// <summary>The guard's stance from the avatar's player state, flashlight and the guest's peek report; a guard not in the world is Down.</summary>
        public static GuardStance StanceOf(bool inWorld, byte playerState, bool flashlight, bool peeking)
        {
            if (!inWorld) return GuardStance.Down;
            switch (playerState)
            {
                case StateHiding: return flashlight ? GuardStance.HidingLit : peeking ? GuardStance.HidingPeeking : GuardStance.Hiding;
                case StatePeeping: return GuardStance.Peephole;
                case StateBrace: return GuardStance.Bracing;
                default: return flashlight ? GuardStance.RoamingLit : GuardStance.Roaming;
            }
        }

        public static bool InApartment(GuardPlace p) { return p == GuardPlace.MainRoom || p == GuardPlace.Bathroom; }

        /// <summary>
        /// The room Lucas searches: the hacker's room (owner answer 12 Oct 2026). The game's patrol picks its points by the hacker's
        /// <c>PLAYER_LOCATION</c> (<c>HitmanPatrolBehaviour.pickPatrolPoint</c>: the main room's or the bathroom's); Unknown when the
        /// hacker is in neither.
        /// </summary>
        public static GuardPlace SearchedRoom(byte hackerLocation)
        {
            GuardPlace p = PlaceOf(hackerLocation);
            return InApartment(p) ? p : GuardPlace.Unknown;
        }

        /// <summary>The rules table (plan M6 "Rules v1", decisions "M6 defaults"), for every row but the hitman's search.</summary>
        public static CoopOutcome Outcome(CoopThreat threat, GuardPlace place, GuardStance stance, CoopSettings s)
        {
            return Outcome(threat, place, stance, s, GuardPlace.Unknown);
        }

        /// <summary>
        /// The rules table (plan M6 "Rules v1", decisions "M6 defaults", owner answers 12 Oct 2026). <paramref name="searched"/> is
        /// the room the hitman searches (<see cref="SearchedRoom"/>); only the search row reads it, and Unknown catches nobody.
        /// </summary>
        public static CoopOutcome Outcome(CoopThreat threat, GuardPlace place, GuardStance stance, CoopSettings s, GuardPlace searched)
        {
            bool down = stance == GuardStance.Down;
            switch (threat)
            {
                case CoopThreat.HitmanHunt:
                    // He searches only the hacker's room (the game's patrol points of that room). A guard there must hide, unlit and
                    // without looking out too often, like the hacker; in the other apartment room or anywhere else he does not see the guard.
                    if (down || !s.HitmanHuntsGuard || !InApartment(place) || place != searched) return CoopOutcome.None;
                    if (stance == GuardStance.Hiding) return CoopOutcome.None;
                    if (stance == GuardStance.HidingPeeking) return CoopOutcome.PeekCounted;
                    return CoopOutcome.GuardKilled;
                case CoopThreat.HitmanLockPick:
                    // The peephole is the only way to hold the main door in the real game (bracing exists only at the dead drop door).
                    return !down && place == GuardPlace.MainRoom && stance == GuardStance.Peephole && s.LockPickDelaySeconds > 0f
                        ? CoopOutcome.DelaysLockPick : CoopOutcome.None;
                case CoopThreat.HitmanVisit:
                    if (down || !s.HitmanAmbushesGuard) return CoopOutcome.None;
                    return place == GuardPlace.Hallway8 || place == GuardPlace.Building || place == GuardPlace.DeadDrop ? CoopOutcome.AmbushArmed : CoopOutcome.None;
                case CoopThreat.Cult:
                    return down || place == GuardPlace.Unknown ? CoopOutcome.None : CoopOutcome.CanBeTarget;
                case CoopThreat.CultLightsOut:
                    return CoopOutcome.None; // the desk jump stays on the hacker
                case CoopThreat.Police:
                    if (down) return CoopOutcome.RunEndsGuardSafe;
                    return InApartment(place) || place == GuardPlace.Balcony ? CoopOutcome.Arrested : CoopOutcome.RunEndsGuardSafe;
                case CoopThreat.Breather:
                    return !down && s.BreatherHuntsGuard && place == GuardPlace.DeadDrop ? CoopOutcome.CanBeTarget : CoopOutcome.None;
                case CoopThreat.DollMaker:
                    return CoopOutcome.None; // his visit and his kill are the hacker's; the guard may carry and place the marker (M5)
                case CoopThreat.Blackout:
                    return down ? CoopOutcome.None : CoopOutcome.SharedBreaker;
                case CoopThreat.TimesUp:
                case CoopThreat.Ending:
                    return CoopOutcome.RunEnds;
                default:
                    return CoopOutcome.None;
            }
        }

        /// <summary>
        /// The hitman's hallway ambushes for a place, as the game arms them for the hacker in <c>HitManManager.outSideMainRoomAction</c>
        /// (the stairwell and the maintenance room arm the stairwell doors of every floor; the lobby, the lobby computer and the
        /// dead drop the floor 1 door; each corridor its own floor's door). The apartment, the balcony and floor 8's main door are
        /// not in the list: the main door is the hacker's (see <see cref="HackerDoors"/>).
        /// </summary>
        public static List<AmbushDoor> AmbushDoors(byte location)
        {
            var l = new List<AmbushDoor>();
            switch (location)
            {
                case LocHallway1:
                case LocLobby:
                case LocLobbyComputer:
                case LocDeadDrop:
                case LocDeadDropRoom:
                    l.Add(new AmbushDoor("Door1", "HitmanFloor1Jump"));
                    break;
                case LocHallway3: l.Add(new AmbushDoor("Door3", "HitmanFloor3Jump")); break;
                case LocHallway5: l.Add(new AmbushDoor("Door5", "HitmanFloor5Jump")); break;
                case LocHallway6: l.Add(new AmbushDoor("Door6", "HitmanFloor6Jump")); break;
                case LocHallway8: l.Add(new AmbushDoor("Door8", "HitmanFloor8Jump")); break;
                case LocHallway10: l.Add(new AmbushDoor("Door10", "HitmanFloor10Jump")); break;
                case LocStairway:
                case LocMaintenance:
                    foreach (int f in StairFloors) l.Add(new AmbushDoor("Door" + f, "HitmanStairWayDoor" + f + "Jump"));
                    break;
            }
            return l;
        }

        static readonly int[] StairFloors = { 1, 3, 5, 6, 8, 10 };

        /// <summary>The bathroom door's id in the mirror (the field name in the game's <c>LookUp.Doors</c>).</summary>
        public const string BathroomDoor = "BathroomDoor";

        /// <summary>The ambush for this door at this place, if the hitman arms one (false: none).</summary>
        public static bool AmbushFor(byte location, string door, out AmbushDoor ambush)
        {
            foreach (AmbushDoor a in AmbushDoors(location))
                if (a.Door == door)
                {
                    ambush = a;
                    return true;
                }
            ambush = default(AmbushDoor);
            return false;
        }

        /// <summary>
        /// The doors the game has armed with a jump for the hacker during a hitman visit: the main door while he comes to it (the
        /// hacker inside), the bathroom door while the hacker is in the bathroom (he waits at it: <c>HitManManager.mainRoomAttackAction</c>
        /// and <c>checkBathroomDoorJump</c>, review m6 M2), and while he waits outside (the hacker outside) the main door plus the
        /// doors of the hacker's place. The guard's click on such a door would open it in the host's world and fire the hacker's
        /// jump, so the host holds it shut for the guard (<see cref="RequestReason.HeldShut"/>).
        /// </summary>
        public static bool HackerDoor(string door, bool approachArmed, bool outsideArmed, byte hackerLocation)
        {
            if (door == null) return false;
            if ((approachArmed || outsideArmed) && door == "MainDoor") return true;
            if (approachArmed && hackerLocation == LocBathroom && door == BathroomDoor) return true;
            if (!outsideArmed) return false;
            AmbushDoor unused;
            return AmbushFor(hackerLocation, door, out unused);
        }

        /// <summary>The doors of <see cref="HackerDoor"/> (for the docs and tests).</summary>
        public static List<string> HackerDoors(bool approachArmed, bool outsideArmed, byte hackerLocation)
        {
            var l = new List<string>();
            if (approachArmed || outsideArmed) l.Add("MainDoor");
            if (approachArmed && hackerLocation == LocBathroom) l.Add(BathroomDoor);
            if (outsideArmed) foreach (AmbushDoor a in AmbushDoors(hackerLocation)) l.Add(a.Door);
            return l;
        }

        /// <summary>The guard's chance to be the cult's target (0..1): the guard's weight against the hacker's 1.</summary>
        public static double CultGuardChance(bool guardAlone, CoopSettings s)
        {
            double g = guardAlone ? s.CultGuardAloneWeight : s.CultGuardWeight;
            if (g <= 0) return 0;
            return g / (g + 1.0);
        }

        /// <summary>
        /// The cult's target for one spawn: the guard when eligible (in the world, a place with a spawn of that kind) and the roll
        /// (<paramref name="roll"/> in [0, 1)) falls under the guard's chance. Alone = not in the hacker's place.
        /// </summary>
        public static bool CultPicksGuard(double roll, bool guardEligible, bool guardAlone, CoopSettings s)
        {
            return guardEligible && roll < CultGuardChance(guardAlone, s);
        }

        /// <summary>The game-over text the guard's game shows when the hacker's run ends (police: the guard inside is arrested too).</summary>
        public static string RunEndText(CoopThreat threat, GuardPlace place, GuardStance stance, string hostReason)
        {
            string reason = string.IsNullOrEmpty(hostReason) ? "DEAD" : hostReason;
            if (threat == CoopThreat.Police)
                return Outcome(CoopThreat.Police, place, stance, new CoopSettings()) == CoopOutcome.Arrested ? "ARRESTED" : "THE HACKER WAS ARRESTED";
            if (threat == CoopThreat.TimesUp) return reason;
            return "THE HACKER: " + reason;
        }

        /// <summary>The game's game-over text names the killer; "ARRESTED" is the police, "TIMES UP!" the clock.</summary>
        public static CoopThreat ThreatOfReason(string reason)
        {
            if (reason == null) return CoopThreat.Ending;
            string r = reason.ToUpperInvariant();
            if (r.Contains("ARREST")) return CoopThreat.Police;
            if (r.Contains("TIME")) return CoopThreat.TimesUp;
            if (r.Contains("ASSASSINATED")) return CoopThreat.HitmanHunt;
            if (r.Contains("DOLL")) return CoopThreat.DollMaker;
            if (r.Contains("KILLED")) return r.Contains("YOU WERE") ? CoopThreat.Breather : CoopThreat.Cult;
            return CoopThreat.Ending;
        }
    }

    /// <summary>
    /// The host's watch over the guard while the hitman searches the apartment (plan M6): the table decides each look; a guard
    /// hiding but looking out is counted every check interval like the hacker's peeks (the game's <c>CheckPeakingInterval</c> and
    /// <c>MaxPeakCount</c>), and a grace at the start lets a guard who is stepping into a hiding spot finish. One kill per search.
    /// </summary>
    public sealed class HuntWatch
    {
        double startedAt = -1, lastCheck;
        int peeks;
        bool fired;

        public bool Active { get { return startedAt >= 0; } }
        public int Peeks { get { return peeks; } }
        public bool Fired { get { return fired; } }

        public void Start(double now)
        {
            startedAt = now;
            lastCheck = now;
            peeks = 0;
            fired = false;
        }

        public void Stop()
        {
            startedAt = -1;
        }

        /// <summary>True once when the guard is caught. <paramref name="searched"/>: the room he searches (<see cref="CoopRules.SearchedRoom"/>).</summary>
        public bool Observe(double now, GuardPlace place, GuardStance stance, GuardPlace searched, CoopSettings s, float checkInterval, int maxPeeks)
        {
            if (!Active || fired) return false;
            CoopOutcome o = CoopRules.Outcome(CoopThreat.HitmanHunt, place, stance, s, searched);
            bool due = now - lastCheck >= Math.Max(0.1, checkInterval);
            if (due) lastCheck = now;
            if (o == CoopOutcome.PeekCounted && due) peeks++;
            bool caught = o == CoopOutcome.GuardKilled && now - startedAt >= s.HuntGraceSeconds;
            if (maxPeeks > 0 && peeks >= maxPeeks) caught = true;
            if (caught) fired = true;
            return caught;
        }
    }

    /// <summary>One hitman visit's limits for the guard: the lock-pick delay and the hallway ambush happen at most once per visit.</summary>
    public sealed class VisitLimits
    {
        public bool Delayed { get; private set; }
        public bool Ambushed { get; private set; }

        public void NewVisit()
        {
            Delayed = false;
            Ambushed = false;
        }

        public bool TryDelay()
        {
            if (Delayed) return false;
            Delayed = true;
            return true;
        }

        public bool TryAmbush()
        {
            if (Ambushed) return false;
            Ambushed = true;
            return true;
        }
    }
}
