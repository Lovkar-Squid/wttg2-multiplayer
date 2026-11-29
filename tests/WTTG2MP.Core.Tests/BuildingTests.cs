using System.Collections.Generic;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.State;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class CameraTableTests
    {
        [Fact]
        public void Migrate_moves_untouched_old_defaults_and_keeps_edited_and_picked_lines()
        {
            List<AnchorSpec> file = CameraTable.Defaults();
            foreach (KeyValuePair<AnchorSpec, AnchorSpec> r in CameraTable.Replaced())
            {
                int i = file.FindIndex(a => a.Name == r.Key.Name);
                if (i >= 0) file[i] = r.Key;
                else file.Add(r.Key);
            }
            file[file.FindIndex(a => a.Name == "Balcony")].Yaw = -90f; // moved by hand: kept
            file.Add(new AnchorSpec("Picked 120000", 1f, 2f, 3f, 0f, 0f, 70f));
            Assert.Equal(2, CameraTable.Migrate(file));
            Assert.Equal(-90f, file.Find(a => a.Name == "Balcony").Yaw);
            Assert.True(file.Find(a => a.Name == "Maintenance room").SamePlace(CameraTable.Defaults().Find(a => a.Name == "Maintenance room")));
            Assert.Null(file.Find(a => a.Name == "Street"));
            Assert.NotNull(file.Find(a => a.Name == "Picked 120000"));
            Assert.Equal(0, CameraTable.Migrate(file));
            Assert.Equal(0, CameraTable.Migrate(CameraTable.Defaults()));
        }

        [Fact]
        public void Camera_fit_fails_inside_geometry_behind_walls_and_at_the_near_clip()
        {
            Assert.True(new CameraFit { Rays = 576, BackFirst = 5, Near = 5, Escaped = 300, Outdoor = true }.Fits);
            Assert.Contains("inside geometry", new CameraFit { Rays = 576, Inside = true, InsideOf = "wall" }.Problem);
            Assert.Contains("from behind", new CameraFit { Rays = 576, BackFirst = 65 }.Problem);
            Assert.Contains("closer than", new CameraFit { Rays = 576, Near = 30 }.Problem);
            Assert.False(new CameraFit().Fits);
            List<float[]> grid = CameraFit.GridDirections(90f, 16f / 9f, 32, 18);
            Assert.Equal(576, grid.Count);
            foreach (float[] d in grid)
            {
                Assert.InRange(d[0] * d[0] + d[1] * d[1] + d[2] * d[2], 0.999f, 1.001f);
                Assert.True(d[2] > 0f);
            }
            Assert.True(grid[0][0] < 0f && grid[0][1] < 0f && grid[575][0] > 0f && grid[575][1] > 0f);
        }

        [Fact]
        public void Camera_fit_fails_an_open_indoor_view_and_a_spot_just_outside_a_culled_area()
        {
            // indoors 0-3 % of the rays hit nothing (the audit); a third open is a missing wall, outdoors it is the sky
            Assert.True(new CameraFit { Rays = 576, Escaped = 19 }.Fits);
            Assert.Contains("hits nothing", new CameraFit { Rays = 576, Escaped = 190 }.Problem);
            Assert.True(new CameraFit { Rays = 576, Escaped = 190, Outdoor = true }.Fits);
            // the balcony of 0.9.3: 0.2 m outside the box of a group with a 0.1 m cull distance, not switched on
            Assert.True(CameraFit.NearlyShown(0.2f, 0.1f, false));
            Assert.False(CameraFit.NearlyShown(0.2f, 0.1f, true));
            Assert.False(CameraFit.NearlyShown(0.05f, 0.1f, false)); // within the cull distance: the game shows it
            Assert.False(CameraFit.NearlyShown(CameraFit.LodMargin + 0.1f, 0.1f, false)); // far away: not this camera's area
            var fit = new CameraFit { Rays = 576, Outdoor = true };
            fit.LodGaps.Add("Outside 0.20 m");
            Assert.Contains("culls by distance", fit.Problem);
            fit.Outdoor = false; // indoors the game culls for the hacker in the same room
            Assert.True(fit.Fits);
            // where a camera hangs outdoors: the balcony and the alley, not the dead drop room or the apartment
            Assert.True(CameraFit.OutdoorAt(3.0f, 42.7f, 6.3f));
            Assert.True(CameraFit.OutdoorAt(16f, 4.0f, 200.5f));
            Assert.False(CameraFit.OutdoorAt(22.4f, 3.3f, 195.3f));
            Assert.False(CameraFit.OutdoorAt(26.0f, 41.85f, -4.6f));
        }

        [Fact]
        public void Defaults_keep_the_old_nine_first_and_add_the_building()
        {
            List<AnchorSpec> d = CameraTable.Defaults();
            Assert.Equal(24, d.Count);
            string[] old = { "Main room", "Desk", "Bathroom", "Main door (outside)", "Hallway", "Stairwell", "Lobby", "Dead drop room", "Dead drop alley" };
            for (int i = 0; i < old.Length; i++)
            {
                Assert.Equal(old[i], d[i].Name);
                Assert.Equal(CameraTable.PageMain, d[i].Page);
            }
            var names = new HashSet<string>();
            foreach (AnchorSpec a in d) Assert.True(names.Add(a.Name), "duplicate camera name " + a.Name);
        }

        [Fact]
        public void Every_default_sits_in_a_surveyed_area_with_matching_floor_and_power()
        {
            foreach (AnchorSpec a in CameraTable.Defaults())
            {
                Assert.True(a.Name.Length <= 32);
                Assert.InRange(a.Fov, 10f, 120f);
                Assert.Equal(BuildingModel.FloorAt(a.X, a.Y, a.Z), a.Floor);
                Assert.True(a.Floor == 0 || BuildingModel.IsBuilt(a.Floor), a.Name + " on an unbuilt floor");
                BuildingArea area = BuildingModel.AreaAt(a.X, a.Y, a.Z);
                // The camera over the main door hangs just outside the corridor box's ceiling; it is still on floor 8's breaker.
                if (area != null) Assert.Equal(area.Power, a.Power.Value);
            }
        }

        [Fact]
        public void Defaults_fill_three_pages_of_at_most_nine()
        {
            var board = new CameraBoard(CameraTable.Defaults());
            Assert.Equal(3, board.PageCount);
            Assert.Equal(CameraTable.PageMain, board.PageName(0));
            Assert.Equal(CameraTable.PageFloors, board.PageName(1));
            Assert.Equal(CameraTable.PageGround, board.PageName(2));
            Assert.Equal(9, board.PageCameras(0).Count);
            Assert.Equal(9, board.PageCameras(1).Count);
            Assert.Equal(6, board.PageCameras(2).Count);
        }

        [Fact]
        public void Camera_file_round_trip_keeps_floor_power_and_page()
        {
            List<AnchorSpec> d = CameraTable.Defaults();
            var errors = new List<string>();
            List<AnchorSpec> back = AnchorFile.Parse(AnchorFile.Format(d, CameraTable.FormatMark), errors);
            Assert.Empty(errors);
            Assert.Equal(d.Count, back.Count);
            for (int i = 0; i < d.Count; i++)
            {
                Assert.True(d[i].SamePlace(back[i]), d[i].Name);
                Assert.Equal(d[i].Floor, back[i].Floor);
                Assert.Equal(d[i].Power, back[i].Power);
                Assert.Equal(d[i].Page, back[i].Page);
            }
        }

        [Fact]
        public void Optional_parts_parse_and_missing_ones_come_from_the_position()
        {
            var errors = new List<string>();
            List<AnchorSpec> l = AnchorFile.Parse(
                "A = 0, 42, 0 | 0,0,0 | 80\n" +
                "B = 10, 1, 199 | 0,0,0 | 80 | street | building | Outside\n" +
                "C = 0, 11.5, -6 | 0,0,0 | 80 | floor 3 | | \n" +
                "D = 0, 41, -6 | 0,0,0 | 80 | 8 | breaker\n", errors);
            Assert.Empty(errors);
            Assert.Equal(4, l.Count);
            Assert.Equal(-1, l[0].Floor);
            Assert.Null(l[0].Power);
            Assert.Equal(0, l[1].Floor);
            Assert.Equal(CameraPower.Building, l[1].Power);
            Assert.Equal("Outside", l[1].Page);
            Assert.Equal(3, l[2].Floor);
            Assert.Null(l[2].Power);
            Assert.Equal(CameraPower.Breaker, l[3].Power);
            AnchorFile.Complete(l);
            Assert.Equal(8, l[0].Floor);
            Assert.Equal(CameraPower.Breaker, l[0].Power); // inside the apartment
            Assert.Equal(AnchorFile.DefaultPage, l[0].Page);
            Assert.Equal(CameraPower.Building, l[2].Power); // corridor 3: not on the breaker
        }

        [Fact]
        public void The_old_nine_defaults_are_recognised_and_an_edited_file_is_not()
        {
            var old = new List<AnchorSpec>
            {
                new AnchorSpec("Main room", -8.6f, 41.8f, 3.0f, 12f, 125f, 80f),
                new AnchorSpec("Desk", 4.0f, 41.9f, -4.8f, 18f, -55f, 80f),
                new AnchorSpec("Bathroom", 6.35f, 41.95f, 3.2f, 23f, -149f, 95f),
                new AnchorSpec("Main door (outside)", -2.5f, 42.0f, -7.1f, 20f, 0f, 90f),
                new AnchorSpec("Hallway", -6.0f, 42.1f, -6.4f, 12f, 80f, 80f),
                new AnchorSpec("Stairwell", 26.0f, 43.0f, -10.5f, 25f, 37f, 85f),
                new AnchorSpec("Lobby", -4.2f, 2.3f, -27.3f, 8f, 40f, 75f),
                new AnchorSpec("Dead drop room", 22.4f, 3.3f, 195.3f, 35f, 28f, 95f),
                new AnchorSpec("Dead drop alley", 16f, 4.0f, 200.5f, 18f, 106f, 75f),
            };
            Assert.True(AnchorFile.SameList(old, CameraTable.OldDefaults()));
            old[4].Yaw = 90f;
            Assert.False(AnchorFile.SameList(old, CameraTable.OldDefaults()));
        }
    }

    public class BuildingModelTests
    {
        [Fact]
        public void Built_floors_and_heights()
        {
            Assert.Equal(new[] { 1, 3, 5, 6, 8, 10 }, BuildingModel.BuiltFloors);
            Assert.False(BuildingModel.IsBuilt(2));
            Assert.False(BuildingModel.IsBuilt(9));
            Assert.Equal(1, BuildingModel.FloorOf(0f));
            Assert.Equal(8, BuildingModel.FloorOf(39.58f));
            Assert.Equal(8, BuildingModel.FloorOf(39.3f)); // a little under the floor still counts to it
            Assert.Equal(10, BuildingModel.FloorOf(58f));
            Assert.Equal(0, BuildingModel.FloorAt(10f, 1f, 199f));
        }

        [Fact]
        public void Smallest_area_wins()
        {
            Assert.Equal("bathroom", BuildingModel.AreaAt(5.5f, 41f, 1f).Id);
            Assert.Equal("apartment", BuildingModel.AreaAt(0f, 41f, 0f).Id);
            Assert.Equal("hall8", BuildingModel.AreaAt(0f, 41f, -6f).Id);
            Assert.Equal("hall3", BuildingModel.AreaAt(0f, 12f, -6f).Id);
            Assert.Equal("stairwell", BuildingModel.AreaAt(30f, 20f, -8f).Id);
            Assert.Equal("lobby", BuildingModel.AreaAt(0f, 1f, -20f).Id);
            Assert.Equal("deaddroproom", BuildingModel.AreaAt(23.5f, 1.5f, 196.5f).Id);
            Assert.Null(BuildingModel.AreaAt(0f, 20f, 100f));
        }

        [Fact]
        public void Power_follows_the_games_breaker()
        {
            Assert.Equal(CameraPower.Breaker, BuildingModel.PowerAt(0f, 41f, 0f));
            Assert.Equal(CameraPower.Breaker, BuildingModel.PowerAt(0f, 41f, -6f)); // corridor 8 is on the apartment's breaker
            Assert.Equal(CameraPower.Building, BuildingModel.PowerAt(0f, 29f, -6f));
            Assert.Equal(CameraPower.Building, BuildingModel.PowerAt(30f, 41f, -8f));
            Assert.Equal(CameraPower.Building, BuildingModel.PowerAt(0f, 20f, 100f)); // nowhere: building
        }

        [Fact]
        public void Locations_map_to_areas()
        {
            Assert.Equal("lobby", BuildingModel.AreaOfLocation(BuildingModel.LocLobbyComputer, 1f).Id);
            Assert.Equal("alley", BuildingModel.AreaOfLocation(BuildingModel.LocDeadDrop, 1f).Id);
            Assert.Equal("hall5", BuildingModel.AreaOfLocation(BuildingModel.LocHall5, 23f).Id);
            Assert.Null(BuildingModel.AreaOfLocation(BuildingModel.LocUnknown, 0f));
        }
    }

    public class BuildingMapTests
    {
        static readonly BuildingMapLayout Map = new BuildingMapLayout(334f, 520f);

        [Fact]
        public void Rows_run_from_floor_ten_down_to_the_street()
        {
            Assert.Equal(11, Map.Rows.Count);
            for (int i = 0; i < 10; i++) Assert.Equal(10 - i, Map.Rows[i].Floor);
            Assert.Equal(0, Map.Rows[10].Floor);
            for (int i = 1; i < Map.Rows.Count; i++) Assert.True(Map.Rows[i].Rect.Y >= Map.Rows[i - 1].Rect.Bottom - 0.01f);
            Assert.True(Map.RowOf(9).Rect.H < Map.RowOf(8).Rect.H * 0.5f, "an unbuilt floor is a thin row");
            Assert.Empty(Map.RowOf(9).Lanes);
            Assert.InRange(Map.Street.Rect.Bottom, 519.9f, 520.1f);
        }

        [Fact]
        public void Floor_eight_has_balcony_rooms_and_hall_from_the_top()
        {
            MapRow r = Map.RowOf(8);
            Assert.Equal(3, r.Lanes.Count);
            Assert.Equal(MapLane.Outside, r.Lanes[0].Key);
            Assert.Equal(MapLane.Rooms, r.Lanes[1].Key);
            Assert.Equal(MapLane.Hall, r.Lanes[2].Key);
            Assert.Single(Map.RowOf(3).Lanes); // a corridor only
        }

        [Fact]
        public void Every_box_is_inside_the_canvas()
        {
            Assert.Equal(BuildingModel.Areas.Count, Map.Boxes.Count);
            foreach (MapAreaBox b in Map.Boxes)
            {
                Assert.True(b.Rect.X >= BuildingMapLayout.LabelWidth - 0.01f && b.Rect.Right <= 334.01f, b.Area.Id);
                Assert.True(b.Rect.Y >= -0.01f && b.Rect.Bottom <= 520.01f, b.Area.Id);
                Assert.True(b.Rect.W > 0 && b.Rect.H > 0, b.Area.Id);
            }
            Assert.Equal(MapLane.Full, Map.Boxes[Map.Boxes.Count - 1].Area.Lane); // the stairwell is drawn last
        }

        [Fact]
        public void Points_land_in_their_floor_and_lane()
        {
            float u, v;
            MapRect band;
            Assert.True(Map.Project(0f, 41f, 0f, BuildingModel.LocNone, out u, out v));
            Map.RowOf(8).TryLane(MapLane.Rooms, out band);
            Assert.True(band.Contains(u, v));
            Assert.True(Map.Project(-20f, 29f, -6f, BuildingModel.LocNone, out u, out v));
            Map.RowOf(6).TryLane(MapLane.Hall, out band);
            Assert.True(band.Contains(u, v));
            Assert.True(Map.Project(16f, 1f, 200f, BuildingModel.LocNone, out u, out v));
            Assert.True(Map.Street.Rect.Contains(u, v));
            // Off every box: the location decides (a sensor on the lobby's wall).
            Assert.True(Map.Project(9.5f, 1f, -20f, BuildingModel.LocLobby, out u, out v));
            Map.RowOf(1).TryLane(MapLane.Rooms, out band);
            Assert.True(band.Contains(u, v));
        }

        [Fact]
        public void The_stairwell_is_continuous_and_west_is_left()
        {
            float u1, v1, u2, v2;
            Map.Project(30f, 5f, -8f, BuildingModel.LocNone, out u1, out v1);
            Map.Project(30f, 50f, -8f, BuildingModel.LocNone, out u2, out v2);
            Assert.True(v2 < v1, "higher is further up the map");
            Assert.True(Map.Stairwell.Contains(u1, v1) && Map.Stairwell.Contains(u2, v2));
            float uw, ue, v;
            Map.Project(-20f, 41f, -6f, BuildingModel.LocNone, out uw, out v);
            Map.Project(20f, 41f, -6f, BuildingModel.LocNone, out ue, out v);
            Assert.True(uw < ue);
        }

        [Fact]
        public void Every_default_camera_has_an_icon_and_clicks_find_it()
        {
            List<AnchorSpec> cams = CameraTable.Defaults();
            List<MapCameraIcon> icons = Map.CameraIcons(cams);
            Assert.Equal(cams.Count, icons.Count);
            foreach (MapCameraIcon ic in icons)
            {
                Assert.InRange(ic.U, 0f, 334f);
                Assert.InRange(ic.V, 0f, 520f);
            }
            MapCameraIcon hall6 = icons[cams.FindIndex(a => a.Name == "Hall 6")];
            Assert.True(hall6.FacesLeft, "Hall 6 looks west, towards the elevator");
            Assert.Equal(hall6.Camera, BuildingMapLayout.CameraAt(icons, hall6.U + 2f, hall6.V - 1f, 8f));
            Assert.Equal(-1, BuildingMapLayout.CameraAt(icons, -50f, -50f, 8f));
        }
    }

    public class MapMarkerTests
    {
        [Theory]
        [InlineData("Hitman:EnemyPool/Hitman", MarkerKind.Hitman)]
        [InlineData("HitmanProxy:EnemyPool/HitmanProxy", MarkerKind.Hitman)]
        [InlineData("Swat:EnemyPool/Swat#3", MarkerKind.Police)]
        [InlineData("CultMale:EnemyPool/Cult/Male", MarkerKind.Cult)]
        [InlineData("CultFemale:x", MarkerKind.Cult)]
        [InlineData("Cult:Spawns/Balcony", MarkerKind.Cult)]
        [InlineData("DollMaker:EnemyPool/DollMaker", MarkerKind.DollMaker)]
        [InlineData("DollMakerMarker:x", MarkerKind.DollMaker)]
        [InlineData("Breather:x", MarkerKind.Breather)]
        [InlineData("BreatherPatrol:x", MarkerKind.Breather)]
        public void Actor_ids_map_to_threats(string id, MarkerKind kind)
        {
            MarkerKind k;
            Assert.True(MapMarkers.KindOfActor(id, out k));
            Assert.Equal(kind, k);
        }

        [Theory]
        [InlineData("DeadDropDoor")]
        [InlineData("DollMakerDoorLight")]
        [InlineData("")]
        [InlineData(null)]
        public void Doors_and_lights_are_no_threat(string id)
        {
            MarkerKind k;
            Assert.False(MapMarkers.KindOfActor(id, out k));
        }

        [Fact]
        public void Idle_threat_actors_stay_off_the_map()
        {
            // The pooled hitman has his renderers on while idle: only a running threat or its mutex shows him.
            Assert.False(MapMarkers.ThreatLive(MarkerKind.Hitman, ThreatBoard.EnemyIdle, false));
            Assert.True(MapMarkers.ThreatLive(MarkerKind.Hitman, ThreatBoard.EnemyHitman, false));
            Assert.True(MapMarkers.ThreatLive(MarkerKind.DollMaker, ThreatBoard.EnemyIdle, true));
            Assert.False(MapMarkers.ThreatLive(MarkerKind.Cult, ThreatBoard.EnemyDollMaker, false));
            Assert.True(MapMarkers.ThreatLive(MarkerKind.Police, ThreatBoard.EnemyPolice, false));
            Assert.True(MapMarkers.ThreatLive(MarkerKind.Hacker, ThreatBoard.EnemyIdle, false));
            Assert.True(MapMarkers.ThreatLive(MarkerKind.Sensor, ThreatBoard.EnemyLocked, false));
            Assert.Equal(ThreatKind.Breather, MapMarkers.ThreatOf(MarkerKind.Breather));
        }

        [Fact]
        public void A_swat_team_becomes_one_marker_and_kinds_stay_apart()
        {
            var map = new BuildingMapLayout(334f, 520f);
            var raw = new List<MapMarker>();
            MapMarkers.Add(raw, map, MarkerKind.Hacker, "Hacker", 0f, 41f, -6f, BuildingModel.LocHall8);
            for (int i = 0; i < 4; i++) MapMarkers.Add(raw, map, MarkerKind.Police, null, -2f + i * 0.5f, 41f, -6f, BuildingModel.LocNone);
            MapMarkers.Add(raw, map, MarkerKind.Cult, null, 0f, 41f, -6f, BuildingModel.LocNone);
            MapMarkers.Add(raw, map, MarkerKind.Sensor, "S1", 0f, 41f, -6f, BuildingModel.LocHall8);
            MapMarkers.Add(raw, map, MarkerKind.Sensor, "S2", 0.2f, 41f, -6f, BuildingModel.LocHall8);
            MapMarkers.Add(raw, map, MarkerKind.Police, null, -20f, 1f, -6f, BuildingModel.LocNone); // far away: its own marker
            List<MapMarker> m = MapMarkers.Merge(raw);
            Assert.Equal(6, m.Count);
            MapMarker team = m.Find(x => x.Kind == MarkerKind.Police && x.Count > 1);
            Assert.Equal(4, team.Count);
            Assert.Equal("Police x4", team.Label);
            Assert.Equal(2, m.FindAll(x => x.Kind == MarkerKind.Sensor).Count); // sensors are never merged
            Assert.Equal("Hitman", MapMarkers.KindName(MarkerKind.Hitman));
            Assert.True(team.IsThreat);
            Assert.False(m[0].IsThreat);
        }
    }

    public class CameraBoardTests
    {
        [Fact]
        public void Keys_pick_on_the_visible_page_and_select_follows_the_page()
        {
            var b = new CameraBoard(CameraTable.Defaults());
            b.Select(0);
            Assert.Equal(4, b.CameraForKey(4));
            b.ShowPage(1);
            Assert.Equal(0, b.Selected); // the big view stays
            Assert.Equal(9, b.CameraForKey(0));
            Assert.Equal(-1, b.CameraForKey(9));
            b.ShowPage(-1); // wraps
            Assert.Equal(2, b.Page);
            Assert.Equal(-1, b.CameraForKey(7)); // that page has seven
            b.Select(12);
            Assert.Equal(1, b.Page);
            Assert.Equal(3, b.SlotOf(12));
            Assert.False(b.Select(99));
        }

        [Fact]
        public void A_full_page_continues_on_a_numbered_one()
        {
            var cams = new List<AnchorSpec>();
            for (int i = 0; i < 11; i++) cams.Add(new AnchorSpec("C" + i, 0, 0, 0, 0, 0, 70) { Page = "Picked" });
            var b = new CameraBoard(cams);
            Assert.Equal(2, b.PageCount);
            Assert.Equal("Picked 2", b.PageName(1));
            Assert.Equal(2, b.PageCameras(1).Count);
        }

        [Fact]
        public void Thumbnails_round_robin_over_the_visible_page_without_the_big_view()
        {
            var b = new CameraBoard(CameraTable.Defaults());
            b.Select(2);
            var seen = new HashSet<int>();
            for (int k = 0; k < 16; k++)
            {
                int c = b.NextThumbnail(true);
                Assert.InRange(c, 0, 8);
                Assert.NotEqual(2, c);
                seen.Add(c);
            }
            Assert.Equal(8, seen.Count);
        }

        [Fact]
        public void A_blackout_cuts_the_breaker_cameras_only()
        {
            var b = new CameraBoard(CameraTable.Defaults());
            b.Select(0);
            Assert.Equal(FeedSignal.NoSignal, b.SignalOf(0, false));
            Assert.Equal(FeedSignal.Live, b.SignalOf(0, true));
            Assert.Equal(FeedSignal.Live, b.SignalOf(5, false)); // the stairwell is on the building's power
            for (int k = 0; k < 20; k++)
            {
                int c = b.NextThumbnail(false);
                Assert.True(c == -1 || b.Cameras[c].Power == CameraPower.Building);
                int p = b.NextProbe(false);
                Assert.True(p == -1 || b.Cameras[p].Power == CameraPower.Building);
            }
        }

        [Fact]
        public void Probes_alternate_the_big_view_and_the_page()
        {
            var b = new CameraBoard(CameraTable.Defaults());
            b.Select(6);
            int selected = 0, others = 0;
            for (int k = 0; k < 20; k++)
            {
                int c = b.NextProbe(true);
                if (c == 6) selected++;
                else others++;
                Assert.InRange(c, 0, 8);
            }
            Assert.True(selected >= 10, selected + " probes of the big view");
            Assert.True(others >= 8);
        }

        [Fact]
        public void Night_vision_switches_with_hysteresis_and_a_hold()
        {
            var s = new CameraSignal();
            Assert.False(s.Measure(0.30f, 0.0)); // lit room: baseline 0.3
            Assert.Equal(FeedSignal.Live, s.Evaluate(true));
            Assert.True(s.Measure(0.035f, 2.0)); // lights off
            Assert.Equal(FeedSignal.Infrared, s.Evaluate(true));
            Assert.Equal(FeedSignal.NoSignal, s.Evaluate(false));
            Assert.False(s.Measure(0.30f, 2.5)); // too soon after the change
            Assert.True(s.Dark);
            Assert.False(s.Measure(0.14f, 5.0)); // above the absolute mark, but under 55 % of the baseline: still dark
            Assert.True(s.Measure(0.25f, 6.0));
            Assert.False(s.Dark);
            // A room that was never lit: 0.09 (window light) keeps it light, 0.05 is dark.
            var t = new CameraSignal();
            Assert.False(t.Measure(0.09f, 0));
            Assert.True(t.Measure(0.05f, 10));
            Assert.True(CameraSignal.LooksDark(0.088f, 0.38f)); // the bathroom with its own switch off
            Assert.False(CameraSignal.LooksDark(0.11f, 0.11f)); // the street under its lamps
        }

        [Fact]
        public void Rate_gate_keeps_its_rate_and_does_not_burst()
        {
            var g = new RateGate(8f);
            int n = 0;
            for (double t = 0; t < 1.0; t += 0.001) if (g.Due(t)) n++;
            Assert.InRange(n, 7, 9);
            n = 0;
            for (double t = 10.0; t < 10.1; t += 0.001) if (g.Due(t)) n++; // after a 9 s pause: one, not 72
            Assert.InRange(n, 1, 2);
            g.PerSecond = 0f;
            Assert.False(g.Due(20.0));
        }

        [Fact]
        public void Feed_memory_fits_the_cap()
        {
            int w, h;
            FeedBudget.Fit(8L * 1024 * 1024, 9, 256, 144, out w, out h);
            Assert.Equal(256, w);
            Assert.Equal(144, h);
            FeedBudget.Fit(1024L * 1024, 9, 256, 144, out w, out h);
            Assert.True(FeedBudget.Bytes(9, w, h) <= 1024L * 1024);
            Assert.Equal(0, w % 16);
            Assert.InRange(w / (float)h, 1.7f, 1.85f);
            FeedBudget.Fit(1, 9, 256, 144, out w, out h);
            Assert.Equal(FeedBudget.MinWidth, w);
            Assert.Equal(FeedBudget.MinHeight, h);
        }
    }
}
