using System.Collections.Generic;
using WTTG2MP.Core.Config;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class AnchorFileTests
    {
        [Fact]
        public void Format_and_parse_round_trip()
        {
            var list = new List<AnchorSpec>
            {
                new AnchorSpec("Main room", 1.25f, 41.9f, -3.5f, 30f, 135f, 75f),
                new AnchorSpec("Hall 10", -2.2f, 41f, -6.1f, 10f, 180f, 60f) { Roll = 0.5f },
            };
            string text = AnchorFile.Format(list, "operator cameras\nsecond header line");
            var errors = new List<string>();
            List<AnchorSpec> back = AnchorFile.Parse(text, errors);
            Assert.Empty(errors);
            Assert.Equal(2, back.Count);
            Assert.Equal("Main room", back[0].Name);
            Assert.Equal(41.9f, back[0].Y);
            Assert.Equal(135f, back[0].Yaw);
            Assert.Equal(75f, back[0].Fov);
            Assert.Equal(0.5f, back[1].Roll);
            Assert.Equal("Hall 10", back[1].Name);
        }

        [Fact]
        public void Comments_blank_lines_and_default_fov()
        {
            var errors = new List<string>();
            List<AnchorSpec> l = AnchorFile.Parse("# header\n\n  Bath = 1,2,3 | 4,5,6   # trailing comment\r\n", errors);
            Assert.Empty(errors);
            AnchorSpec a = Assert.Single(l);
            Assert.Equal("Bath", a.Name);
            Assert.Equal(3f, a.Z);
            Assert.Equal(6f, a.Roll);
            Assert.Equal(70f, a.Fov);
        }

        [Theory]
        [InlineData("no equals sign")]
        [InlineData(" = 1,2,3 | 4,5,6")]
        [InlineData("A = 1,2 | 4,5,6")]
        [InlineData("A = 1,2,3")]
        [InlineData("A = 1,2,x | 4,5,6")]
        [InlineData("A = 1,2,3 | 4,5,6 | 200")]
        [InlineData("A = 1,2,3 | 4,5,6 | 70 | 1 | breaker | Main | extra")]
        [InlineData("A = 1,2,3 | 4,5,6 | 70 | floor 12")]
        [InlineData("A = 1,2,3 | 4,5,6 | 70 | 8 | solar")]
        [InlineData("A = 1,2,NaN | 4,5,6")]
        [InlineData("A = 1,2,1e9 | 4,5,6")]
        public void Bad_lines_are_skipped_with_a_reason(string line)
        {
            var errors = new List<string>();
            List<AnchorSpec> l = AnchorFile.Parse("Good = 1,2,3 | 0,0,0\n" + line, errors);
            Assert.Single(l);
            Assert.Single(errors);
            Assert.StartsWith("line 2:", errors[0]);
        }

        [Fact]
        public void Numbers_use_a_dot_whatever_the_locale()
        {
            var old = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("sl-SI");
                string line = AnchorFile.FormatLine(new AnchorSpec("X", 1.5f, -2.25f, 3f, 0, 90.5f, 65f));
                Assert.Equal("X = 1.5, -2.25, 3 | 0, 90.5, 0 | 65", line);
                AnchorSpec a;
                string err;
                Assert.True(AnchorFile.TryParseLine(line, out a, out err));
                Assert.Equal(90.5f, a.Yaw);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = old;
            }
        }

        [Fact]
        public void At_most_max_anchors_cameras()
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < AnchorFile.MaxAnchors + 5; i++) sb.Append("C" + i + " = 0,0,0 | 0,0,0\n");
            var errors = new List<string>();
            Assert.Equal(AnchorFile.MaxAnchors, AnchorFile.Parse(sb.ToString(), errors).Count);
            Assert.Equal(5, errors.Count);
        }
    }
}
