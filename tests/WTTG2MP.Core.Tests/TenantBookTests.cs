using System.Collections.Generic;
using System.Linq;
using WTTG2MP.Core.Assistant;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    /// <summary>The Assistant's Tenants page (0.14.1): the list, the search and the doll maker's targets.</summary>
    public class TenantBookTests
    {
        static TenantFact T(int unit, string name, int age, string notes, bool female = false, bool tagged = false)
        {
            return new TenantFact { Unit = unit, Name = name, Age = age, Notes = notes, Female = female, CanBeTagged = tagged };
        }

        static List<TenantFact> Building()
        {
            return new List<TenantFact>
            {
                T(101, "Anna Moss", 29, "Night shift nurse, never home", female: true),
                T(102, "Bob Stone", 51, "Collects stamps"),
                T(801, "Carl Grey", 40, "Tagged by the game", tagged: true),
                T(1001, "Dora Vale", 63, "Feeds the pigeons", female: true),
                T(602, "Eli Park", 33, "Plays loud music")
            };
        }

        static string Text(IEnumerable<PanelLine> lines) { return string.Join("\n", lines.Select(l => l.Text).ToArray()); }

        [Fact]
        public void A_target_is_a_woman_or_a_tenant_the_game_tags()
        {
            Assert.True(T(1, "a", 1, "", female: true).DollMakerTarget);
            Assert.True(T(1, "a", 1, "", tagged: true).DollMakerTarget);
            Assert.False(T(1, "a", 1, "").DollMakerTarget);
        }

        [Fact]
        public void The_floor_comes_from_the_unit_number()
        {
            Assert.Equal(10, T(1001, "a", 1, "").Floor);
            Assert.Equal(8, T(801, "a", 1, "").Floor);
            Assert.Equal(1, T(102, "a", 1, "").Floor);
        }

        [Fact]
        public void The_list_is_grouped_by_floor_from_the_top_with_units_in_order()
        {
            List<string> headings = TenantBook.Build(Building(), "").Where(l => l.Kind == LineKind.Heading).Select(l => l.Text).ToList();
            Assert.Equal(new[] { "Floor 10 (1)", "Floor 8 (1)", "Floor 6 (1)", "Floor 1 (2)" }, headings);
            List<string> titles = TenantBook.Build(Building(), "").Where(l => l.Kind == LineKind.Title).Select(l => l.Text.Split(' ')[0]).ToList();
            Assert.Equal(new[] { "1001", "801", "602", "101", "102" }, titles);
        }

        [Fact]
        public void Each_tenant_shows_name_age_and_notes_and_only_targets_are_marked()
        {
            List<PanelLine> lines = TenantBook.Build(Building(), "");
            Assert.Contains("101  ·  Anna Moss  ·  age 29", Text(lines));
            Assert.Contains("Night shift nurse, never home", Text(lines));
            Assert.Equal(3, lines.Count(l => l.Kind == LineKind.Good)); // Anna, Carl (tagged), Dora
            Assert.Equal(1, TenantBook.Build(new List<TenantFact> { T(5, "x", 1, "n") }, "").Count(l => l.Kind == LineKind.Dim));
        }

        [Theory]
        [InlineData("anna", 1)]
        [InlineData("ANNA moss", 1)]
        [InlineData("stone", 1)]
        [InlineData("801", 1)]
        [InlineData("pigeons", 1)]
        [InlineData("29", 1)]
        [InlineData("floor 8", 1)]
        [InlineData("doll", 3)]
        [InlineData("target", 3)]
        [InlineData("not takeable", 2)]
        [InlineData("  ", 5)]
        [InlineData("", 5)]
        [InlineData("zzz", 0)]
        [InlineData("anna stone", 0)] // every word has to match
        public void The_search_matches_every_word_in_any_field(string query, int expected)
        {
            Assert.Equal(expected, Building().Count(t => TenantBook.Matches(t, query)));
        }

        [Fact]
        public void A_search_without_a_match_says_so_and_keeps_the_rule()
        {
            List<PanelLine> lines = TenantBook.Build(Building(), "zzz");
            Assert.Contains("Nobody matches", Text(lines));
            Assert.DoesNotContain(lines, l => l.Kind == LineKind.Title);
        }

        [Fact]
        public void The_summary_counts_targets_and_matches()
        {
            List<TenantFact> b = Building();
            Assert.Equal("5 tenants, 3 the doll maker can take", TenantBook.Summary(b, "", 5));
            Assert.Equal("2 of 5 tenants match 'a'", TenantBook.Summary(b, " a ", 2));
            Assert.Contains("not loaded", TenantBook.Summary(null, "", 0));
        }

        [Fact]
        public void No_data_gives_a_waiting_line_and_a_null_tenant_is_skipped()
        {
            Assert.Single(TenantBook.Build(null, ""));
            Assert.Single(TenantBook.Build(new List<TenantFact>(), "x"));
            var withNull = new List<TenantFact> { null, T(101, "A", 1, "") };
            Assert.Contains("101", Text(TenantBook.Build(withNull, "")));
        }

        [Fact]
        public void An_unknown_floor_is_listed_after_the_known_ones()
        {
            var odd = new List<TenantFact> { T(901, "Nine", 1, ""), T(101, "One", 1, "") };
            List<string> headings = TenantBook.Build(odd, "").Where(l => l.Kind == LineKind.Heading).Select(l => l.Text).ToList();
            Assert.Equal(new[] { "Floor 1 (1)", "Floor 9 (1)" }, headings);
        }
    }
}
