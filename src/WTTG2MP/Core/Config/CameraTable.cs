using System.Collections.Generic;

namespace WTTG2MP.Core.Config
{
    /// <summary>
    /// The operator's default cameras (our own data: spots picked with the <c>cameras</c> and <c>survey</c> smokes, see
    /// docs/building-survey.md). They are written to BepInEx/config/wttg2mp.cameras.cfg on first use; that file is the
    /// place to tweak them. Page "Main" is the nine cameras of 0.4-0.6 in their old order (keys 1-9 as before).
    /// </summary>
    public static class CameraTable
    {
        public const string PageMain = "Main";
        public const string PageFloors = "Floors";
        public const string PageGround = "Lobby & street";

        /// <summary>Written at the top of the camera file; marks the format with floors, power and pages.</summary>
        public const string FormatMark = "format 2";

        public static List<AnchorSpec> Defaults()
        {
            const CameraPower B = CameraPower.Breaker, O = CameraPower.Building;
            return new List<AnchorSpec>
            {
                // Main: the apartment and the hacker's usual ways (0.4.0 defaults, decisions R19).
                new AnchorSpec("Main room", -8.6f, 41.8f, 3.0f, 12f, 125f, 80f, 8, B, PageMain),
                new AnchorSpec("Desk", 4.0f, 41.9f, -4.8f, 18f, -55f, 80f, 8, B, PageMain),
                new AnchorSpec("Bathroom", 6.35f, 41.95f, 3.2f, 23f, -149f, 95f, 8, B, PageMain),
                new AnchorSpec("Main door (outside)", -2.5f, 42.0f, -7.1f, 20f, 0f, 90f, 8, B, PageMain),
                new AnchorSpec("Hallway", -6.0f, 42.1f, -6.4f, 12f, 80f, 80f, 8, B, PageMain),
                new AnchorSpec("Stairwell", 26.0f, 43.0f, -10.5f, 25f, 37f, 85f, 8, O, PageMain),
                new AnchorSpec("Lobby", -4.2f, 2.3f, -27.3f, 8f, 40f, 75f, 1, O, PageMain),
                new AnchorSpec("Dead drop room", 22.4f, 3.3f, 195.3f, 35f, 28f, 95f, 0, O, PageMain),
                new AnchorSpec("Dead drop alley", 16f, 4.0f, 200.5f, 18f, 106f, 75f, 0, O, PageMain),

                // Floors: every modelled corridor from its stairwell end (the elevator doors at the far end), the corridor
                // of floor 8 from the elevator end, and the stairwell at the top, the middle and the bottom.
                new AnchorSpec("Hall 10", 24.1f, 53.35f, -5.5f, 12f, -86f, 80f, 10, O, PageFloors),
                new AnchorSpec("Hall 8 (elevator end)", -25.9f, 42.05f, -5.5f, 12f, 94f, 80f, 8, B, PageFloors),
                new AnchorSpec("Hall 6", 24.1f, 30.7f, -5.5f, 12f, -86f, 80f, 6, O, PageFloors),
                new AnchorSpec("Hall 5", 24.1f, 25.05f, -5.5f, 12f, -86f, 80f, 5, O, PageFloors),
                new AnchorSpec("Hall 3", 24.1f, 13.75f, -5.5f, 12f, -86f, 80f, 3, O, PageFloors),
                new AnchorSpec("Hall 1", 24.1f, 2.45f, -5.5f, 12f, -86f, 80f, 1, O, PageFloors),
                new AnchorSpec("Stairs top", 26.0f, 54.3f, -10.5f, 25f, 37f, 85f, 10, O, PageFloors),
                new AnchorSpec("Stairs middle", 26.0f, 31.7f, -10.5f, 25f, 37f, 85f, 6, O, PageFloors),
                new AnchorSpec("Stairs bottom", 26.0f, 3.4f, -10.5f, 25f, 37f, 85f, 1, O, PageFloors),

                // Lobby & street: the lobby from the game's own ceiling domes, the balcony and the maintenance room on
                // floor 8, and the dead drop alley the lobby door leads to (camera fixes of 11 Oct 2026: the balcony and the
                // maintenance room moved into their space, the street camera dropped; docs/decisions.md R80).
                new AnchorSpec("Lobby wide", 6.1f, 2.95f, -26.5f, 15f, -45f, 85f, 1, O, PageGround),
                new AnchorSpec("Lobby entrance", 2.9f, 2.95f, -15.8f, 10f, -162f, 80f, 1, O, PageGround),
                new AnchorSpec("Balcony", 3.0f, 42.7f, 6.3f, 25f, -110f, 90f, 8, O, PageGround),
                new AnchorSpec("Maintenance room", 26.0f, 41.85f, -4.6f, 25f, 25f, 90f, 8, O, PageGround),
                new AnchorSpec("Alley (from the street)", 4.0f, 4.0f, 200.5f, 15f, 95f, 80f, 0, O, PageGround),
                new AnchorSpec("Alley east end", 37.1f, 5.2f, 200.0f, 15f, -90f, 80f, 0, O, PageGround),
            };
        }

        /// <summary>
        /// The default cameras of 0.7.0-0.9.3 that 0.9.4 moved or dropped, each with its replacement (null = dropped): the
        /// balcony sat outside the game's balcony LOD box (the fire escape was switched off), the maintenance room's camera in
        /// its ceiling, the street's behind one-sided walls (decisions R80).
        /// </summary>
        public static List<KeyValuePair<AnchorSpec, AnchorSpec>> Replaced()
        {
            const CameraPower O = CameraPower.Building;
            List<AnchorSpec> now = Defaults();
            return new List<KeyValuePair<AnchorSpec, AnchorSpec>>
            {
                new KeyValuePair<AnchorSpec, AnchorSpec>(new AnchorSpec("Balcony", 3.0f, 42.3f, 7.6f, 18f, -100f, 85f, 8, O, PageGround), now.Find(a => a.Name == "Balcony")),
                new KeyValuePair<AnchorSpec, AnchorSpec>(new AnchorSpec("Maintenance room", 25.67f, 42.26f, -1.85f, 20f, 135f, 85f, 8, O, PageGround), now.Find(a => a.Name == "Maintenance room")),
                new KeyValuePair<AnchorSpec, AnchorSpec>(new AnchorSpec("Street", -6.0f, 4.5f, 192.0f, 15f, 45f, 80f, 0, O, PageGround), null),
            };
        }

        /// <summary>
        /// Brings a camera file up to date: a line that still holds a replaced default exactly (name and view) becomes the
        /// new default or goes; every other line (moved by hand, picked with F10) stays. Returns how many lines changed.
        /// </summary>
        public static int Migrate(List<AnchorSpec> list)
        {
            int changed = 0;
            foreach (KeyValuePair<AnchorSpec, AnchorSpec> r in Replaced())
            {
                int i = list.FindIndex(a => a.SamePlace(r.Key));
                if (i < 0) continue;
                if (r.Value == null) list.RemoveAt(i);
                else list[i] = r.Value;
                changed++;
            }
            return changed;
        }

        /// <summary>The nine defaults of 0.4.0-0.6.0 (a camera file equal to these is replaced by the new defaults).</summary>
        public static List<AnchorSpec> OldDefaults()
        {
            var list = Defaults().GetRange(0, 9);
            foreach (AnchorSpec a in list)
            {
                a.Floor = -1;
                a.Power = null;
                a.Page = "";
            }
            return list;
        }
    }
}
