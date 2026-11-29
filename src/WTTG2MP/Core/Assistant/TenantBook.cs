using System;
using System.Collections.Generic;
using System.Globalization;

namespace WTTG2MP.Core.Assistant
{
    /// <summary>One tenant of the building as the game's own tenant data says (name, age and notes are the ones the lobby computer shows).</summary>
    public sealed class TenantFact
    {
        public int Unit;
        public string Name = "";
        public int Age;
        public string Notes = "";
        /// <summary>The game's sex flag (female).</summary>
        public bool Female;
        /// <summary>The game marks this tenant as one the doll maker may take.</summary>
        public bool CanBeTagged;

        /// <summary>
        /// The game's own test for the doll maker's marker (TenantTrackManager.CheckIfFemaleTenant): a female tenant, or one the
        /// game tags, is accepted as his victim; with the marker on any other unit (or none) he comes for the hacker.
        /// </summary>
        public bool DollMakerTarget { get { return Female || CanBeTagged; } }

        public int Floor { get { return Unit / 100; } }
    }

    /// <summary>The Assistant's Tenants page: the building's tenants with a search, and which ones the doll maker can take.</summary>
    public static class TenantBook
    {
        /// <summary>The floors in the order of the lobby computer (top down).</summary>
        static readonly int[] FloorOrder = { 10, 8, 6, 5, 3, 1 };

        /// <summary>Every word of the query must appear in the tenant's unit, name, age, notes or floor; "doll" or "target" finds his targets.</summary>
        public static bool Matches(TenantFact t, string query)
        {
            if (t == null) return false;
            if (string.IsNullOrEmpty(query) || query.Trim().Length == 0) return true;
            string hay = (t.Unit.ToString(CultureInfo.InvariantCulture) + " " + t.Name + " " + t.Age.ToString(CultureInfo.InvariantCulture) + " " + t.Notes + " floor "
                + t.Floor.ToString(CultureInfo.InvariantCulture) + (t.DollMakerTarget ? " doll maker target" : " not takeable")).ToLowerInvariant();
            foreach (string word in query.ToLowerInvariant().Split(new[] { ' ', '\t', ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (hay.IndexOf(word, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        public static int Targets(IList<TenantFact> tenants)
        {
            int n = 0;
            if (tenants != null) foreach (TenantFact t in tenants) if (t != null && t.DollMakerTarget) n++;
            return n;
        }

        /// <summary>"36 tenants, 17 the doll maker can take" or, searching, "3 of 36 tenants match 'smith'".</summary>
        public static string Summary(IList<TenantFact> tenants, string query, int matching)
        {
            int total = tenants != null ? tenants.Count : 0;
            if (total == 0) return "The building's tenants are not loaded yet.";
            if (string.IsNullOrEmpty(query) || query.Trim().Length == 0)
                return total + " tenants, " + Targets(tenants) + " the doll maker can take";
            return matching + " of " + total + " tenants match '" + query.Trim() + "'";
        }

        /// <summary>The whole list under the search box: the rule, then the floors with their tenants.</summary>
        public static List<PanelLine> Build(IList<TenantFact> tenants, string query)
        {
            var o = new PanelLines();
            if (tenants == null || tenants.Count == 0)
            {
                o.Add(LineKind.Dim, "No tenant data yet. It is read from the game once the world is loaded.");
                return o.Lines;
            }
            o.Add(LineKind.Dim, "The doll maker only takes a tenant in your place if his marker sits on the door of a tenant marked \"can take\" below. "
                + "On any other unit he refuses and comes for you. Name, age and notes are what the lobby computer shows.");
            var sorted = new List<TenantFact>();
            foreach (TenantFact t in tenants) if (t != null && Matches(t, query)) sorted.Add(t);
            sorted.Sort((a, b) => a.Unit.CompareTo(b.Unit));
            if (sorted.Count == 0)
            {
                o.Add(LineKind.Dim, "Nobody matches. Search by name, unit, age, a word of the notes, or \"doll\" for the doll maker's targets.");
                return o.Lines;
            }
            var floors = new List<int>(FloorOrder);
            foreach (TenantFact t in sorted) if (!floors.Contains(t.Floor)) floors.Add(t.Floor);
            foreach (int floor in floors)
            {
                int count = 0;
                foreach (TenantFact t in sorted) if (t.Floor == floor) count++;
                if (count == 0) continue;
                o.Gap();
                o.Add(LineKind.Heading, "Floor " + floor + " (" + count + ")");
                foreach (TenantFact t in sorted)
                {
                    if (t.Floor != floor) continue;
                    o.Add(LineKind.Title, t.Unit + "  ·  " + (t.Name.Length > 0 ? t.Name : "(no name)") + "  ·  age " + t.Age);
                    if (t.DollMakerTarget) o.Add(LineKind.Good, "The doll maker can take this tenant.");
                    if (t.Notes.Length > 0) o.Add(LineKind.Body, t.Notes);
                }
            }
            return o.Lines;
        }
    }
}
