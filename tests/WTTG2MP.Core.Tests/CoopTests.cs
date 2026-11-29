using System;
using System.Collections.Generic;
using System.IO;
using WTTG2MP.Core.Protocol;
using WTTG2MP.Core.Rules;
using WTTG2MP.Core.Session;
using WTTG2MP.Core.Transport;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>Mode A's co-op threat rules (plan M6): the whole table, the places, the stances, the ambush doors, the cult's roll.</summary>
    public class CoopRulesTests
    {
        static readonly CoopSettings Defaults = new CoopSettings();

        /// <summary>
        /// The plan's "Rules v1" written out a second way (by row, from the plan's words and the owner's answers), so the table in
        /// Core is checked against a second statement of every threat x place x stance x searched room. It catches an accidental
        /// edit of the table, not a different reading of the plan (review m6 L9); the owner's readings have their own cases below.
        /// </summary>
        static CoopOutcome Expected(CoopThreat t, GuardPlace p, GuardStance s, GuardPlace searched)
        {
            bool down = s == GuardStance.Down;
            bool apartment = p == GuardPlace.MainRoom || p == GuardPlace.Bathroom;
            switch (t)
            {
                case CoopThreat.HitmanHunt:
                    // owner answers 12 Oct 2026: only in the room he really searches (the hacker's)
                    if (down || !apartment || p != searched) return CoopOutcome.None;
                    if (s == GuardStance.Hiding) return CoopOutcome.None;
                    if (s == GuardStance.HidingPeeking) return CoopOutcome.PeekCounted;
                    return CoopOutcome.GuardKilled; // exposed, lit (also lit in a hiding spot), at the peephole, bracing
                case CoopThreat.HitmanLockPick:
                    return p == GuardPlace.MainRoom && s == GuardStance.Peephole ? CoopOutcome.DelaysLockPick : CoopOutcome.None;
                case CoopThreat.HitmanVisit:
                    if (down) return CoopOutcome.None;
                    return p == GuardPlace.Hallway8 || p == GuardPlace.Building || p == GuardPlace.DeadDrop ? CoopOutcome.AmbushArmed : CoopOutcome.None;
                case CoopThreat.Cult:
                    return down || p == GuardPlace.Unknown ? CoopOutcome.None : CoopOutcome.CanBeTarget;
                case CoopThreat.CultLightsOut:
                case CoopThreat.DollMaker:
                    return CoopOutcome.None;
                case CoopThreat.Police:
                    return !down && (apartment || p == GuardPlace.Balcony) ? CoopOutcome.Arrested : CoopOutcome.RunEndsGuardSafe;
                case CoopThreat.Breather:
                    return !down && p == GuardPlace.DeadDrop ? CoopOutcome.CanBeTarget : CoopOutcome.None;
                case CoopThreat.Blackout:
                    return down ? CoopOutcome.None : CoopOutcome.SharedBreaker;
                case CoopThreat.TimesUp:
                case CoopThreat.Ending:
                    return CoopOutcome.RunEnds;
            }
            throw new InvalidOperationException("no row for " + t);
        }

        static readonly GuardPlace[] Searched = { GuardPlace.Unknown, GuardPlace.MainRoom, GuardPlace.Bathroom };

        [Fact]
        public void Every_threat_place_and_stance_has_the_plans_outcome()
        {
            int n = 0;
            foreach (CoopThreat t in CoopRules.Threats)
                foreach (GuardPlace p in CoopRules.Places)
                    foreach (GuardStance s in CoopRules.Stances)
                        foreach (GuardPlace room in Searched)
                        {
                            Assert.True(Expected(t, p, s, room) == CoopRules.Outcome(t, p, s, Defaults, room), t + " / " + p + " / " + s + " / search " + room);
                            n++;
                        }
            Assert.Equal(11 * 7 * 8 * 3, n);
            // the four-argument table is the same with no search room
            foreach (CoopThreat t in CoopRules.Threats)
                foreach (GuardPlace p in CoopRules.Places)
                    foreach (GuardStance s in CoopRules.Stances)
                        Assert.Equal(CoopRules.Outcome(t, p, s, Defaults, GuardPlace.Unknown), CoopRules.Outcome(t, p, s, Defaults));
        }

        [Fact]
        public void Lucas_kills_the_guard_only_in_the_room_he_searches()
        {
            // owner answers 12 Oct 2026 (review m6 I1): the hacker's room
            Assert.Equal(CoopOutcome.GuardKilled, CoopRules.Outcome(CoopThreat.HitmanHunt, GuardPlace.MainRoom, GuardStance.Roaming, Defaults, GuardPlace.MainRoom));
            Assert.Equal(CoopOutcome.None, CoopRules.Outcome(CoopThreat.HitmanHunt, GuardPlace.Bathroom, GuardStance.Roaming, Defaults, GuardPlace.MainRoom));
            Assert.Equal(CoopOutcome.None, CoopRules.Outcome(CoopThreat.HitmanHunt, GuardPlace.Bathroom, GuardStance.RoamingLit, Defaults, GuardPlace.MainRoom));
            Assert.Equal(CoopOutcome.GuardKilled, CoopRules.Outcome(CoopThreat.HitmanHunt, GuardPlace.Bathroom, GuardStance.HidingLit, Defaults, GuardPlace.Bathroom));
            Assert.Equal(CoopOutcome.PeekCounted, CoopRules.Outcome(CoopThreat.HitmanHunt, GuardPlace.Bathroom, GuardStance.HidingPeeking, Defaults, GuardPlace.Bathroom));
            Assert.Equal(CoopOutcome.None, CoopRules.Outcome(CoopThreat.HitmanHunt, GuardPlace.MainRoom, GuardStance.Peephole, Defaults, GuardPlace.Bathroom));
            Assert.Equal(CoopOutcome.None, CoopRules.Outcome(CoopThreat.HitmanHunt, GuardPlace.MainRoom, GuardStance.Roaming, Defaults, GuardPlace.Unknown));
            Assert.Equal(CoopOutcome.None, CoopRules.Outcome(CoopThreat.HitmanHunt, GuardPlace.Balcony, GuardStance.Roaming, Defaults, GuardPlace.Balcony));
        }

        [Theory]
        [InlineData(CoopRules.LocMainRoom, GuardPlace.MainRoom)]
        [InlineData(CoopRules.LocBathroom, GuardPlace.Bathroom)]
        [InlineData(CoopRules.LocOutside, GuardPlace.Unknown)]
        [InlineData(CoopRules.LocHallway8, GuardPlace.Unknown)]
        [InlineData(CoopRules.LocDeadDrop, GuardPlace.Unknown)]
        [InlineData(CoopRules.LocUnknown, GuardPlace.Unknown)]
        public void The_searched_room_is_the_hackers(byte hackerLocation, GuardPlace room)
        {
            Assert.Equal(room, CoopRules.SearchedRoom(hackerLocation));
        }

        [Fact]
        public void A_down_guard_is_never_hurt_and_never_a_target()
        {
            foreach (CoopThreat t in CoopRules.Threats)
                foreach (GuardPlace p in CoopRules.Places)
                {
                    CoopOutcome o = CoopRules.Outcome(t, p, GuardStance.Down, Defaults, p);
                    Assert.NotEqual(CoopOutcome.GuardKilled, o);
                    Assert.NotEqual(CoopOutcome.PeekCounted, o);
                    Assert.NotEqual(CoopOutcome.CanBeTarget, o);
                    Assert.NotEqual(CoopOutcome.AmbushArmed, o);
                    Assert.NotEqual(CoopOutcome.Arrested, o);
                }
        }

        [Fact]
        public void The_switches_turn_their_rows_off()
        {
            var s = new CoopSettings { HitmanHuntsGuard = false, HitmanAmbushesGuard = false, BreatherHuntsGuard = false, LockPickDelaySeconds = 0f };
            foreach (GuardPlace p in CoopRules.Places)
                foreach (GuardStance st in CoopRules.Stances)
                {
                    Assert.Equal(CoopOutcome.None, CoopRules.Outcome(CoopThreat.HitmanHunt, p, st, s, p));
                    Assert.Equal(CoopOutcome.None, CoopRules.Outcome(CoopThreat.HitmanVisit, p, st, s));
                    Assert.Equal(CoopOutcome.None, CoopRules.Outcome(CoopThreat.Breather, p, st, s));
                    Assert.Equal(CoopOutcome.None, CoopRules.Outcome(CoopThreat.HitmanLockPick, p, st, s));
                    // the cult and police rows have no switch
                    Assert.Equal(CoopRules.Outcome(CoopThreat.Cult, p, st, Defaults), CoopRules.Outcome(CoopThreat.Cult, p, st, s));
                }
        }

        [Theory]
        [InlineData(CoopRules.LocUnknown, GuardPlace.Unknown)]
        [InlineData(CoopRules.LocMainRoom, GuardPlace.MainRoom)]
        [InlineData(CoopRules.LocBathroom, GuardPlace.Bathroom)]
        [InlineData(CoopRules.LocOutside, GuardPlace.Balcony)]
        [InlineData(CoopRules.LocHallway8, GuardPlace.Hallway8)]
        [InlineData(CoopRules.LocHallway10, GuardPlace.Building)]
        [InlineData(CoopRules.LocHallway1, GuardPlace.Building)]
        [InlineData(CoopRules.LocStairway, GuardPlace.Building)]
        [InlineData(CoopRules.LocMaintenance, GuardPlace.Building)]
        [InlineData(CoopRules.LocLobby, GuardPlace.Building)]
        [InlineData(CoopRules.LocLobbyComputer, GuardPlace.Building)]
        [InlineData(CoopRules.LocDeadDrop, GuardPlace.DeadDrop)]
        [InlineData(CoopRules.LocDeadDropRoom, GuardPlace.DeadDrop)]
        [InlineData(200, GuardPlace.Unknown)]
        public void Every_game_location_has_a_place(byte loc, GuardPlace place)
        {
            Assert.Equal(place, CoopRules.PlaceOf(loc));
        }

        [Fact]
        public void Every_location_value_is_mapped()
        {
            for (byte l = 1; l < CoopRules.LocationCount; l++) Assert.NotEqual(GuardPlace.Unknown, CoopRules.PlaceOf(l));
        }

        [Fact]
        public void The_stance_comes_from_the_avatar_state()
        {
            Assert.Equal(GuardStance.Down, CoopRules.StanceOf(false, CoopRules.StateHiding, false, false));
            Assert.Equal(GuardStance.Roaming, CoopRules.StanceOf(true, CoopRules.StateRoaming, false, false));
            Assert.Equal(GuardStance.Roaming, CoopRules.StanceOf(true, CoopRules.StateDesk, false, true)); // a peek means nothing outside a hiding spot
            Assert.Equal(GuardStance.RoamingLit, CoopRules.StanceOf(true, CoopRules.StateRoaming, true, false));
            Assert.Equal(GuardStance.Hiding, CoopRules.StanceOf(true, CoopRules.StateHiding, false, false));
            Assert.Equal(GuardStance.HidingPeeking, CoopRules.StanceOf(true, CoopRules.StateHiding, false, true));
            Assert.Equal(GuardStance.HidingLit, CoopRules.StanceOf(true, CoopRules.StateHiding, true, true)); // the light gives the guard away first
            Assert.Equal(GuardStance.Peephole, CoopRules.StanceOf(true, CoopRules.StatePeeping, false, false));
            Assert.Equal(GuardStance.Bracing, CoopRules.StanceOf(true, CoopRules.StateBrace, false, false));
        }

        [Fact]
        public void The_ambush_doors_are_the_games_per_place()
        {
            Assert.Empty(CoopRules.AmbushDoors(CoopRules.LocMainRoom));
            Assert.Empty(CoopRules.AmbushDoors(CoopRules.LocBathroom));
            Assert.Empty(CoopRules.AmbushDoors(CoopRules.LocOutside));
            Assert.Empty(CoopRules.AmbushDoors(CoopRules.LocUnknown));
            AmbushDoor a = Assert.Single(CoopRules.AmbushDoors(CoopRules.LocHallway8));
            Assert.Equal("Door8", a.Door);
            Assert.Equal("HitmanFloor8Jump", a.Jump);
            foreach (byte l in new[] { CoopRules.LocHallway1, CoopRules.LocLobby, CoopRules.LocLobbyComputer, CoopRules.LocDeadDrop, CoopRules.LocDeadDropRoom })
                Assert.Equal("Door1", Assert.Single(CoopRules.AmbushDoors(l)).Door);
            List<AmbushDoor> stairs = CoopRules.AmbushDoors(CoopRules.LocStairway);
            Assert.Equal(6, stairs.Count);
            Assert.Contains(stairs, d => d.Door == "Door10" && d.Jump == "HitmanStairWayDoor10Jump");
            Assert.Equal(6, CoopRules.AmbushDoors(CoopRules.LocMaintenance).Count);
            AmbushDoor found;
            Assert.True(CoopRules.AmbushFor(CoopRules.LocHallway3, "Door3", out found));
            Assert.Equal("HitmanFloor3Jump", found.Jump);
            Assert.False(CoopRules.AmbushFor(CoopRules.LocHallway3, "Door5", out found));
            Assert.False(CoopRules.AmbushFor(CoopRules.LocHallway3, "MainDoor", out found));
        }

        [Fact]
        public void The_hackers_armed_doors_are_held_shut()
        {
            Assert.False(CoopRules.HackerDoor("MainDoor", false, false, CoopRules.LocMainRoom)); // no visit
            Assert.True(CoopRules.HackerDoor("MainDoor", true, false, CoopRules.LocMainRoom)); // he comes to the main door
            Assert.False(CoopRules.HackerDoor("Door8", true, false, CoopRules.LocMainRoom));
            Assert.True(CoopRules.HackerDoor("Door8", false, true, CoopRules.LocHallway8)); // he waits behind the hacker's floor door
            Assert.True(CoopRules.HackerDoor("MainDoor", false, true, CoopRules.LocHallway8));
            Assert.False(CoopRules.HackerDoor("Door1", false, true, CoopRules.LocHallway8));
            Assert.True(CoopRules.HackerDoor("Door1", false, true, CoopRules.LocStairway));
            Assert.False(CoopRules.HackerDoor(null, true, true, CoopRules.LocStairway));
            Assert.Equal(new[] { "MainDoor", "Door1" }, CoopRules.HackerDoors(false, true, CoopRules.LocLobby).ToArray());
            // he waits at the bathroom door for a hacker in the bathroom who did not hide (review m6 M2)
            Assert.True(CoopRules.HackerDoor("BathroomDoor", true, false, CoopRules.LocBathroom));
            Assert.False(CoopRules.HackerDoor("BathroomDoor", true, false, CoopRules.LocMainRoom));
            Assert.False(CoopRules.HackerDoor("BathroomDoor", false, false, CoopRules.LocBathroom)); // no visit, or the search (the hacker hides)
            Assert.Equal(new[] { "MainDoor", "BathroomDoor" }, CoopRules.HackerDoors(true, false, CoopRules.LocBathroom).ToArray());
        }

        [Fact]
        public void The_cult_picks_the_guard_by_weight()
        {
            Assert.Equal(0.5, CoopRules.CultGuardChance(false, Defaults), 6);
            Assert.Equal(0.6, CoopRules.CultGuardChance(true, Defaults), 6);
            Assert.Equal(0.0, CoopRules.CultGuardChance(true, new CoopSettings { CultGuardAloneWeight = 0f }), 6);
            Assert.True(CoopRules.CultPicksGuard(0.49, true, false, Defaults));
            Assert.False(CoopRules.CultPicksGuard(0.51, true, false, Defaults));
            Assert.True(CoopRules.CultPicksGuard(0.59, true, true, Defaults));
            Assert.False(CoopRules.CultPicksGuard(0.0, false, true, Defaults)); // not eligible: always the hacker
            // over many rolls the share is the weight
            var rng = new Random(3);
            int guard = 0;
            for (int i = 0; i < 20000; i++) if (CoopRules.CultPicksGuard(rng.NextDouble(), true, true, Defaults)) guard++;
            Assert.InRange(guard / 20000.0, 0.58, 0.62);
        }

        [Fact]
        public void The_run_end_text_follows_the_guards_place()
        {
            Assert.Equal("ARRESTED", CoopRules.RunEndText(CoopThreat.Police, GuardPlace.MainRoom, GuardStance.Roaming, "ARRESTED"));
            Assert.Equal("THE HACKER WAS ARRESTED", CoopRules.RunEndText(CoopThreat.Police, GuardPlace.Building, GuardStance.Roaming, "ARRESTED"));
            Assert.Equal("THE HACKER WAS ARRESTED", CoopRules.RunEndText(CoopThreat.Police, GuardPlace.MainRoom, GuardStance.Down, "ARRESTED"));
            Assert.Equal("TIMES UP!", CoopRules.RunEndText(CoopThreat.TimesUp, GuardPlace.MainRoom, GuardStance.Roaming, "TIMES UP!"));
            Assert.Equal("THE HACKER: ASSASSINATED", CoopRules.RunEndText(CoopThreat.HitmanHunt, GuardPlace.Building, GuardStance.Roaming, "ASSASSINATED"));
            Assert.Equal(CoopThreat.Police, CoopRules.ThreatOfReason("ARRESTED"));
            Assert.Equal(CoopThreat.TimesUp, CoopRules.ThreatOfReason("TIMES UP!"));
            Assert.Equal(CoopThreat.HitmanHunt, CoopRules.ThreatOfReason("ASSASSINATED"));
            Assert.Equal(CoopThreat.Cult, CoopRules.ThreatOfReason("KILLED"));
            Assert.Equal(CoopThreat.Breather, CoopRules.ThreatOfReason("YOU WERE KILLED"));
            Assert.Equal(CoopThreat.DollMaker, CoopRules.ThreatOfReason("YOU DISAPPOINTED THE DOLL MAKER"));
        }

        [Fact]
        public void Settings_are_clamped_and_survive_the_wire()
        {
            var s = new CoopSettings { DeathEndsRun = true, DownSeconds = 45f, HitmanAmbushesGuard = false, LockPickDelaySeconds = 7.5f, CultGuardWeight = 2f, CultGuardAloneWeight = 3f, BreatherHuntsGuard = false };
            var ms = new MemoryStream();
            s.Write(new BinaryWriter(ms));
            ms.Position = 0;
            CoopSettings b = CoopSettings.Read(new BinaryReader(ms));
            Assert.True(s.SameAs(b));
            CoopSettings bad = new CoopSettings { DownSeconds = float.NaN, LockPickDelaySeconds = 1e9f, CultGuardWeight = -3f, HuntGraceSeconds = float.PositiveInfinity }.Clamped();
            Assert.Equal(60f, bad.DownSeconds);
            Assert.Equal(CoopSettings.MaxDelay, bad.LockPickDelaySeconds);
            Assert.Equal(0f, bad.CultGuardWeight);
            Assert.Equal(2f, bad.HuntGraceSeconds);
            Assert.Equal(CoopSettings.MinDown, new CoopSettings { DownSeconds = 1f }.Clamped().DownSeconds);
            Assert.False(new CoopSettings().DeathEndsRun); // the owner's default: a guard death never ends the run
            Assert.Equal(60f, new CoopSettings().DownSeconds);
        }
    }

    /// <summary>The hitman's search watch and the once-per-visit limits.</summary>
    public class HuntWatchTests
    {
        static readonly CoopSettings S = new CoopSettings();
        /// <summary>The hacker hides in the main room: he searches it.</summary>
        const GuardPlace Main = GuardPlace.MainRoom;

        [Fact]
        public void An_exposed_guard_in_the_apartment_is_caught_after_the_grace()
        {
            var w = new HuntWatch();
            w.Start(100);
            Assert.False(w.Observe(101, GuardPlace.MainRoom, GuardStance.Roaming, Main, S, 3f, 3)); // 1 s: still in the grace
            Assert.True(w.Observe(102.1, GuardPlace.MainRoom, GuardStance.Roaming, Main, S, 3f, 3));
            Assert.False(w.Observe(103, GuardPlace.MainRoom, GuardStance.Roaming, Main, S, 3f, 3)); // one kill per search
        }

        [Fact]
        public void A_hidden_guard_or_one_elsewhere_is_safe()
        {
            var w = new HuntWatch();
            w.Start(0);
            for (double t = 0; t < 120; t += 0.5)
            {
                Assert.False(w.Observe(t, GuardPlace.Bathroom, GuardStance.Hiding, GuardPlace.Bathroom, S, 3f, 3));
                Assert.False(w.Observe(t, GuardPlace.Bathroom, GuardStance.RoamingLit, Main, S, 3f, 3)); // the other room
                Assert.False(w.Observe(t, GuardPlace.Hallway8, GuardStance.RoamingLit, Main, S, 3f, 3));
                Assert.False(w.Observe(t, GuardPlace.Balcony, GuardStance.Roaming, Main, S, 3f, 3));
            }
        }

        [Fact]
        public void Looking_out_counts_like_the_hackers_peeks()
        {
            var w = new HuntWatch();
            w.Start(0);
            Assert.False(w.Observe(3, GuardPlace.MainRoom, GuardStance.HidingPeeking, Main, S, 3f, 3)); // 1
            Assert.False(w.Observe(4, GuardPlace.MainRoom, GuardStance.HidingPeeking, Main, S, 3f, 3)); // not due
            Assert.False(w.Observe(6, GuardPlace.MainRoom, GuardStance.Hiding, Main, S, 3f, 3)); // due, not looking: no count
            Assert.False(w.Observe(9, GuardPlace.MainRoom, GuardStance.HidingPeeking, Main, S, 3f, 3)); // 2
            Assert.Equal(2, w.Peeks);
            Assert.True(w.Observe(12, GuardPlace.MainRoom, GuardStance.HidingPeeking, Main, S, 3f, 3)); // 3 = the game's maximum
        }

        [Fact]
        public void A_guard_in_the_room_he_does_not_search_survives_the_search()
        {
            // owner answers 12 Oct 2026: the hacker hides in the main room, the guard stands lit in the bathroom
            var w = new HuntWatch();
            w.Start(0);
            for (double t = 0; t < 60; t += 0.5) Assert.False(w.Observe(t, GuardPlace.Bathroom, GuardStance.RoamingLit, Main, S, 3f, 3));
            Assert.False(w.Fired);
            // the guard walks into the searched room: caught
            Assert.True(w.Observe(61, GuardPlace.MainRoom, GuardStance.RoamingLit, Main, S, 3f, 3));
            // the hacker in the bathroom: the main room is safe, the bathroom is not
            w.Start(100);
            Assert.False(w.Observe(105, GuardPlace.MainRoom, GuardStance.Roaming, GuardPlace.Bathroom, S, 3f, 3));
            Assert.True(w.Observe(106, GuardPlace.Bathroom, GuardStance.Roaming, GuardPlace.Bathroom, S, 3f, 3));
        }

        [Fact]
        public void The_light_in_a_hiding_spot_gives_the_guard_away()
        {
            var w = new HuntWatch();
            w.Start(0);
            Assert.True(w.Observe(5, GuardPlace.MainRoom, GuardStance.HidingLit, Main, S, 3f, 3));
        }

        [Fact]
        public void A_stopped_watch_sees_nothing()
        {
            var w = new HuntWatch();
            Assert.False(w.Observe(10, GuardPlace.MainRoom, GuardStance.Roaming, Main, S, 3f, 3));
            w.Start(0);
            w.Stop();
            Assert.False(w.Observe(10, GuardPlace.MainRoom, GuardStance.Roaming, Main, S, 3f, 3));
        }

        [Fact]
        public void The_delay_and_the_ambush_happen_once_per_visit()
        {
            var v = new VisitLimits();
            v.NewVisit();
            Assert.True(v.TryDelay());
            Assert.False(v.TryDelay());
            Assert.True(v.TryAmbush());
            Assert.False(v.TryAmbush());
            v.NewVisit();
            Assert.True(v.TryDelay());
            Assert.True(v.TryAmbush());
        }
    }

    /// <summary>The guard-down timer and the respawn (plan M6).</summary>
    public class GuardLifeTests
    {
        [Fact]
        public void A_death_gives_sixty_seconds_on_the_console_then_a_reload_then_the_lobby()
        {
            var g = new GuardLife();
            Assert.True(g.StartVictim(4, 10));
            Assert.Equal(GuardStatus.Dying, g.Status);
            Assert.True(g.InWorld);
            Assert.Equal(GuardLifeAction.EnterConsole, g.Died("KILLED", 20, 60));
            Assert.Equal(GuardStatus.Down, g.Status);
            Assert.False(g.InWorld);
            Assert.Equal("KILLED", g.KilledBy);
            Assert.Equal(60, g.SecondsLeft(20), 6);
            Assert.Equal(GuardLifeAction.None, g.Tick(50));
            Assert.Equal(30, g.SecondsLeft(50), 6);
            Assert.Equal(GuardLifeAction.None, g.Tick(79.9));
            Assert.Equal(GuardLifeAction.Reload, g.Tick(80));
            Assert.Equal(GuardStatus.Respawning, g.Status);
            Assert.Equal(GuardLifeAction.None, g.Tick(85)); // the world is still loading
            g.WorldEnded(); // the title in between
            Assert.Equal(GuardStatus.Respawning, g.Status);
            g.WorldReady();
            Assert.Equal(GuardLifeAction.PlaceInLobby, g.Tick(105));
            Assert.Equal(GuardLifeAction.None, g.Tick(106)); // once
            g.Placed();
            Assert.Equal(GuardStatus.Alive, g.Status);
            Assert.Equal(1, g.Deaths);
            Assert.Equal(1, g.Respawns);
            Assert.Equal(0, g.Victim);
        }

        [Fact]
        public void A_survived_sequence_goes_back_to_alive()
        {
            var g = new GuardLife();
            Assert.True(g.StartVictim(1, 0));
            Assert.False(g.StartVictim(2, 1)); // one sequence at a time
            Assert.Equal(GuardLifeAction.Survived, g.Survived());
            Assert.Equal(GuardStatus.Alive, g.Status);
            Assert.Equal(GuardLifeAction.None, g.Survived());
            Assert.True(g.StartVictim(2, 5));
        }

        [Fact]
        public void A_sequence_that_never_ends_is_given_up()
        {
            var g = new GuardLife();
            g.StartVictim(1, 0);
            Assert.Equal(GuardLifeAction.None, g.Tick(GuardLife.DyingTimeout - 1));
            Assert.Equal(GuardLifeAction.Survived, g.Tick(GuardLife.DyingTimeout));
            Assert.Equal(GuardStatus.Alive, g.Status);
        }

        [Fact]
        public void A_down_guard_cannot_die_again_or_start_a_sequence()
        {
            var g = new GuardLife();
            g.Died("ASSASSINATED", 0, 60);
            Assert.Equal(GuardLifeAction.None, g.Died("KILLED", 1, 60));
            Assert.Equal("ASSASSINATED", g.KilledBy);
            Assert.False(g.StartVictim(3, 2));
            Assert.Equal(1, g.Deaths);
            g.Tick(61);
            Assert.False(g.StartVictim(3, 62)); // respawning
            Assert.Equal(GuardLifeAction.None, g.Died("KILLED", 63, 60));
        }

        [Fact]
        public void A_world_ending_mid_sequence_ends_the_sequence()
        {
            var g = new GuardLife();
            g.StartVictim(9, 0);
            g.WorldEnded();
            Assert.Equal(GuardStatus.Alive, g.Status);
            Assert.Equal(0, g.Victim);
        }

        [Fact]
        public void A_respawn_that_never_gets_a_world_lets_the_guard_play_on()
        {
            var g = new GuardLife();
            g.Died("KILLED", 0, 10);
            Assert.Equal(GuardLifeAction.Reload, g.Tick(10));
            Assert.Equal(GuardLifeAction.None, g.Tick(10 + GuardLife.RespawnTimeout));
            Assert.Equal(GuardStatus.Alive, g.Status);
        }

        [Fact]
        public void The_countdown_reads_minutes_and_seconds()
        {
            Assert.Equal("1:00", GuardLife.Countdown(60));
            Assert.Equal("0:42", GuardLife.Countdown(41.2));
            Assert.Equal("0:01", GuardLife.Countdown(0.3));
            Assert.Equal("0:00", GuardLife.Countdown(0));
            Assert.Equal("0:00", GuardLife.Countdown(-5));
            Assert.Equal("10:00", GuardLife.Countdown(600));
        }

        [Fact]
        public void A_reset_ends_everything()
        {
            var g = new GuardLife();
            g.Died("KILLED", 0, 60);
            g.Reset();
            Assert.Equal(GuardStatus.Alive, g.Status);
            Assert.Equal(GuardLifeAction.None, g.Tick(100));
            Assert.Null(g.KilledBy);
        }
    }

    /// <summary>The co-op messages: round trips, bad values, both transports.</summary>
    public class CoopMessageTests
    {
        static T RoundTrip<T>(T msg) where T : class, IMessage
        {
            MsgType type;
            IMessage back = Codec.Decode(Codec.Encode(msg), out type);
            Assert.Equal(msg.Type, type);
            return Assert.IsType<T>(back);
        }

        [Fact]
        public void Every_coop_message_round_trips()
        {
            VictimStartMsg v = RoundTrip(new VictimStartMsg { Seq = 7, Threat = CoopThreat.HitmanVisit, Door = "Door8", Jump = "HitmanFloor8Jump" });
            Assert.Equal(7, v.Seq);
            Assert.Equal(CoopThreat.HitmanVisit, v.Threat);
            Assert.Equal("Door8", v.Door);
            Assert.Equal("HitmanFloor8Jump", v.Jump);
            Assert.Equal(-1, v.Index);
            VictimStartMsg c = RoundTrip(new VictimStartMsg { Seq = 8, Threat = CoopThreat.Cult, Dark = true, Index = 3 });
            Assert.True(c.Dark);
            Assert.Equal(3, c.Index);
            VictimOutcomeMsg o = RoundTrip(new VictimOutcomeMsg { Seq = 8, Result = VictimResult.Died, Reason = "KILLED" });
            Assert.Equal(VictimResult.Died, o.Result);
            Assert.Equal("KILLED", o.Reason);
            GuardStatusMsg g = RoundTrip(new GuardStatusMsg { Status = GuardStatus.Down, SecondsLeft = 42.5f, Peeking = true, Deaths = 2 });
            Assert.Equal(GuardStatus.Down, g.Status);
            Assert.Equal(42.5f, g.SecondsLeft);
            Assert.True(g.Peeking);
            Assert.Equal(2, g.Deaths);
            Assert.Equal(GuardEventKind.LeftDeadDrop, RoundTrip(new GuardEventMsg { Event = GuardEventKind.LeftDeadDrop }).Event);
            CoopStateMsg s = RoundTrip(new CoopStateMsg { Settings = new CoopSettings { DeathEndsRun = true, DownSeconds = 30f }, Hunt = true, HostSees = GuardStatus.Respawning });
            Assert.True(s.Settings.DeathEndsRun);
            Assert.Equal(30f, s.Settings.DownSeconds);
            Assert.True(s.Hunt);
            Assert.Equal(GuardStatus.Respawning, s.HostSees);
            Assert.Equal(GuardPlace.Unknown, s.HuntRoom);
            Assert.Equal(GuardPlace.Bathroom, RoundTrip(new CoopStateMsg { Hunt = true, HuntRoom = GuardPlace.Bathroom }).HuntRoom);
        }

        [Fact]
        public void A_coop_state_from_a_0_12_0_host_has_no_hunt_room()
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            new CoopSettings().Write(w);
            w.Write(true);
            w.Write((byte)GuardStatus.Alive);
            CoopStateMsg m = Assert.IsType<CoopStateMsg>(Decode(MsgType.CoopState, b => b.Write(ms.ToArray())));
            Assert.True(m.Hunt);
            Assert.Equal(GuardPlace.Unknown, m.HuntRoom);
            Assert.ThrowsAny<Exception>(() => Decode(MsgType.CoopState, b => { b.Write(ms.ToArray()); b.Write((byte)99); }));
        }

        [Fact]
        public void Long_texts_are_cut_and_bad_values_refused()
        {
            VictimStartMsg v = RoundTrip(new VictimStartMsg { Seq = 1, Threat = CoopThreat.HitmanVisit, Door = new string('d', 500), Jump = new string('j', 500) });
            Assert.Equal(VictimStartMsg.MaxText, v.Door.Length);
            Assert.Equal(VictimStartMsg.MaxText, v.Jump.Length);
            Assert.Equal(VictimOutcomeMsg.MaxReason, RoundTrip(new VictimOutcomeMsg { Seq = 1, Result = VictimResult.Failed, Reason = new string('r', 999) }).Reason.Length);
            Assert.Equal(0f, RoundTrip(new GuardStatusMsg { SecondsLeft = float.NaN }).SecondsLeft);
            Assert.Equal(CoopSettings.MaxDown, RoundTrip(new GuardStatusMsg { SecondsLeft = 1e9f }).SecondsLeft);
            Assert.ThrowsAny<Exception>(() => Decode(MsgType.VictimStart, w => { w.Write((ushort)1); w.Write((byte)99); }));
            Assert.ThrowsAny<Exception>(() => Decode(MsgType.VictimOutcome, w => { w.Write((ushort)1); w.Write((byte)0); w.Write(""); }));
            Assert.ThrowsAny<Exception>(() => Decode(MsgType.GuardStatus, w => { w.Write((byte)9); w.Write(0f); w.Write(false); w.Write((ushort)0); }));
            Assert.ThrowsAny<Exception>(() => Decode(MsgType.GuardEvent, w => w.Write((byte)0)));
        }

        static IMessage Decode(MsgType t, Action<BinaryWriter> body)
        {
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write((byte)t);
            body(w);
            MsgType got;
            return Codec.Decode(ms.ToArray(), out got);
        }

        [Fact]
        public void Mode_A_needs_a_guest_with_protocol_1_8()
        {
            var host = new HostHandshakeContext { GameBuildId = "b", PasswordHash = "", Mode = ModeId.Guard };
            HandshakeDecision d = Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Guard, ProtoMinor = 7 }, host);
            Assert.Equal(RejectReason.ProtocolMismatch, d.Reject);
            Assert.Contains("1.8", d.Detail);
            Assert.True(Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Guard, ProtoMinor = 8 }, host).Accepted);
            Assert.Equal(8, ProtocolInfo.RequiredGuestMinor(ModeId.Guard, false));
            // mode E and the ghost test keep their minimums: a 0.11.0 friend still plays them
            Assert.Equal(4, ProtocolInfo.RequiredGuestMinor(ModeId.Operator, false));
            Assert.Equal(5, ProtocolInfo.RequiredGuestMinor(ModeId.Operator, true));
            Assert.Equal(1, ProtocolInfo.RequiredGuestMinor(ModeId.GhostTest, false));
            Assert.True(Handshake.Evaluate(new HelloMsg { GameBuildId = "b", Mode = ModeId.Operator, ProtoMinor = 7 },
                new HostHandshakeContext { GameBuildId = "b", PasswordHash = "", Mode = ModeId.Operator }).Accepted);
        }

        [Fact]
        public void The_new_refusals_have_words()
        {
            Assert.NotEqual("refused", RequestValidator.Describe(RequestReason.HeldShut));
            Assert.NotEqual("refused", RequestValidator.Describe(RequestReason.GuardDown));
        }

        const ulong HostId = 76561198000000001;
        const ulong GuestId = 76561198000000002;

        static SessionConfig Cfg(string name)
        {
            return new SessionConfig { PlayerName = name, GameBuildId = "b1", Mode = ModeId.Guard };
        }

        static void Exchange(HostSession host, GuestSession guest, ManualClock clock)
        {
            var hostGot = new List<IMessage>();
            var guestGot = new List<IMessage>();
            host.MessageReceived += hostGot.Add;
            guest.MessageReceived += guestGot.Add;
            for (int i = 0; i < 8 && guest.State != GuestState.Connected; i++)
            {
                clock.Now += 0.05;
                guest.Tick();
                host.Tick();
            }
            Assert.Equal(GuestState.Connected, guest.State);
            Assert.Equal(ModeId.Guard, guest.Welcome.Mode);
            Assert.True(host.Send(new CoopStateMsg { Settings = new CoopSettings { DownSeconds = 60f } }));
            Assert.True(host.Send(new VictimStartMsg { Seq = 1, Threat = CoopThreat.Cult, Index = 2 }));
            Assert.True(guest.Send(new GuardEventMsg { Event = GuardEventKind.EnteredDeadDrop }));
            Assert.True(guest.Send(new VictimOutcomeMsg { Seq = 1, Result = VictimResult.Died, Reason = "KILLED" }));
            Assert.True(guest.Send(new GuardStatusMsg { Status = GuardStatus.Down, SecondsLeft = 59f }));
            for (int i = 0; i < 4; i++)
            {
                clock.Now += 0.05;
                host.Tick();
                guest.Tick();
            }
            Assert.Equal(2, guestGot.Count);
            Assert.IsType<CoopStateMsg>(guestGot[0]);
            Assert.Equal(2, Assert.IsType<VictimStartMsg>(guestGot[1]).Index);
            Assert.Equal(3, hostGot.Count);
            Assert.Equal(GuardEventKind.EnteredDeadDrop, Assert.IsType<GuardEventMsg>(hostGot[0]).Event);
            Assert.Equal(VictimResult.Died, Assert.IsType<VictimOutcomeMsg>(hostGot[1]).Result);
            Assert.Equal(GuardStatus.Down, Assert.IsType<GuardStatusMsg>(hostGot[2]).Status);
        }

        [Fact]
        public void Over_the_tcp_session_stack()
        {
            var net = new MemoryNetwork();
            var clock = new ManualClock { Now = 10 };
            var host = new HostSession(new MemoryTransport(net), Cfg("Host"), clock.Get);
            var guest = new GuestSession(new MemoryTransport(net), Cfg("Guard"), clock.Get);
            host.Start(26950);
            guest.Connect("127.0.0.1", 26950);
            Exchange(host, guest, clock);
        }

        [Fact]
        public void Over_steam_p2p()
        {
            var hub = new FakeP2PHub();
            var clock = new ManualClock { Now = 10 };
            var hostT = new P2PTransport(hub.Node(HostId), clock.Get);
            hostT.Allowlist.Allow(GuestId);
            var host = new HostSession(hostT, Cfg("Host"), clock.Get);
            var guest = new GuestSession(new P2PTransport(hub.Node(GuestId), clock.Get), Cfg("Guard"), clock.Get);
            host.Start(0);
            guest.Connect(HostId.ToString(), 0);
            Exchange(host, guest, clock);
        }
    }
}
