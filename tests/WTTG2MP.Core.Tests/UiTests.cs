using System;
using System.Collections.Generic;
using WTTG2MP.Core.Config;
using WTTG2MP.Core.State;
using WTTG2MP.Core.Ui;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class UiRasterTests
    {
        [Fact]
        public void Rounded_panel_has_clear_corners_and_a_solid_middle()
        {
            Raster r = ProcTex.RoundedPanel(32, 8f);
            Assert.Equal(0f, r[0, 0]);
            Assert.Equal(0f, r[31, 31]);
            Assert.Equal(0f, r[31, 0]);
            Assert.Equal(1f, r[16, 16]);
            Assert.Equal(1f, r[16, 0]); // the straight edge is solid
            Assert.Equal(1f, r[0, 16]);
        }

        [Fact]
        public void Rounded_panel_is_symmetric()
        {
            Raster r = ProcTex.RoundedPanel(24, 6f);
            for (int y = 0; y < 24; y++)
                for (int x = 0; x < 24; x++)
                {
                    Assert.Equal(r[x, y], r[23 - x, y], 3);
                    Assert.Equal(r[x, y], r[x, 23 - y], 3);
                }
        }

        [Fact]
        public void Slice_border_covers_the_corner()
        {
            const float radius = 8f;
            int b = ProcTex.SliceBorder(radius);
            Raster r = ProcTex.RoundedPanel(32, radius);
            // Every pixel of the stretched middle row and column is fully covered: the corner curve stays in the border.
            for (int i = b; i < 32 - b; i++)
            {
                Assert.Equal(1f, r[i, 0]);
                Assert.Equal(1f, r[0, i]);
            }
        }

        [Fact]
        public void Outline_is_empty_inside_and_solid_on_the_edge()
        {
            Raster r = ProcTex.RoundedOutline(32, 6f, 2f);
            Assert.Equal(0f, r[16, 16]);
            Assert.True(r[16, 0] > 0.9f);
            Assert.True(r[16, 1] > 0.9f);
            Assert.Equal(0f, r[16, 4]);
        }

        [Fact]
        public void Edges_are_anti_aliased()
        {
            var r = new Raster(20, 20);
            r.FillCircle(10f, 10f, 6.3f);
            bool partial = false;
            foreach (float a in r.A) if (a > 0.05f && a < 0.95f) partial = true;
            Assert.True(partial);
        }

        [Fact]
        public void Cut_removes_coverage()
        {
            var r = new Raster(20, 20);
            r.FillRoundRect(0, 0, 20, 20, 0f);
            r.FillCircle(10f, 10f, 4f, true);
            Assert.Equal(0f, r[10, 10]);
            Assert.Equal(1f, r[1, 1]);
        }

        [Fact]
        public void Polygon_winding_does_not_matter()
        {
            var a = new Raster(16, 16);
            var b = new Raster(16, 16);
            a.FillTriangle(2, 2, 14, 2, 8, 14);
            b.FillTriangle(8, 14, 14, 2, 2, 2);
            Assert.Equal(a.Total(), b.Total(), 2);
            Assert.True(a[8, 6] > 0.9f);
        }

        [Fact]
        public void Glow_is_full_inside_and_fades_to_the_edge()
        {
            Raster g = ProcTex.Glow(64, 16f, 6f);
            Assert.Equal(1f, g[32, 32], 3);
            Assert.True(g[0, 32] < 0.05f);
            Assert.True(g[8, 32] > g[2, 32]);
        }

        [Fact]
        public void Scanlines_have_a_dark_and_a_clear_part()
        {
            Raster s = ProcTex.Scanlines(4, 2f);
            Assert.Equal(1, s.Width);
            float min = 1f, max = 0f;
            foreach (float a in s.A)
            {
                min = Math.Min(min, a);
                max = Math.Max(max, a);
            }
            Assert.Equal(0f, min);
            Assert.True(max > 0.9f);
            Assert.Throws<ArgumentException>(() => ProcTex.Scanlines(1, 1f));
        }

        [Fact]
        public void Noise_is_deterministic_and_balanced()
        {
            Raster a = ProcTex.Noise(64, 7), b = ProcTex.Noise(64, 7), c = ProcTex.Noise(64, 8);
            Assert.Equal(a.A, b.A);
            Assert.NotEqual(a.A, c.A);
            float mean = a.Total() / a.A.Length;
            Assert.InRange(mean, 0.45f, 0.55f);
        }

        [Fact]
        public void Vignette_is_clear_in_the_middle_and_dark_in_the_corners()
        {
            Raster v = ProcTex.Vignette(64, 0.7f);
            Assert.Equal(0f, v[32, 32]);
            Assert.InRange(v[0, 0], 0.6f, 0.71f);
        }

        [Fact]
        public void Bracket_draws_two_edges()
        {
            Raster b = ProcTex.Bracket(16, 2f);
            Assert.True(b[8, 0] > 0.9f);
            Assert.True(b[0, 8] > 0.9f);
            Assert.Equal(0f, b[10, 10]);
        }

        [Fact]
        public void Bytes_round_trip_coverage()
        {
            var r = new Raster(2, 1);
            r.A[0] = 1f;
            r.A[1] = 0.5f;
            byte[] b = r.ToBytes();
            Assert.Equal(255, b[0]);
            Assert.InRange(b[1], 127, 128);
        }
    }

    public class UiIconTests
    {
        [Fact]
        public void Every_icon_draws_something_inside_its_box()
        {
            foreach (UiIcon icon in Enum.GetValues(typeof(UiIcon)))
            {
                Raster r = Icons.Draw(icon, 32);
                float total = r.Total();
                Assert.True(total > 20f, icon + " is (almost) empty: " + total);
                Assert.True(total < 32 * 32 * 0.8f, icon + " fills the whole box");
                // The outermost ring of pixels stays (almost) clear, so icons never touch their neighbours.
                float border = 0f;
                for (int i = 0; i < 32; i++) border += r[i, 0] + r[i, 31] + r[0, i] + r[31, i];
                Assert.True(border < 6f, icon + " bleeds over its border: " + border);
            }
        }

        [Fact]
        public void Icons_differ_from_each_other()
        {
            var seen = new List<Raster>();
            var names = new List<UiIcon>();
            foreach (UiIcon icon in Enum.GetValues(typeof(UiIcon)))
            {
                Raster r = Icons.Draw(icon, 24);
                for (int k = 0; k < seen.Count; k++)
                {
                    float diff = 0f;
                    for (int i = 0; i < r.A.Length; i++) diff += Math.Abs(r.A[i] - seen[k].A[i]);
                    Assert.True(diff > 8f, icon + " looks like " + names[k]);
                }
                seen.Add(r);
                names.Add(icon);
            }
            Assert.Equal(Icons.Count, seen.Count);
        }

        [Fact]
        public void Icons_scale_with_the_raster()
        {
            float small = Icons.Draw(UiIcon.Lock, 16).Total() / (16f * 16f);
            float large = Icons.Draw(UiIcon.Lock, 64).Total() / (64f * 64f);
            Assert.InRange(large, small * 0.75f, small * 1.25f);
        }
    }

    public class UiPaletteTests
    {
        static readonly UiColor White = new UiColor(1, 1, 1), Black = new UiColor(0, 0, 0);

        [Fact]
        public void Hex_parses_rgb_and_rgba()
        {
            UiColor c = UiColor.Hex("#36D6F5");
            Assert.Equal(0x36 / 255f, c.R, 4);
            Assert.Equal(1f, c.A);
            Assert.Equal(0x66 / 255f, UiColor.Hex("#36D6F566").A, 4);
            Assert.Throws<FormatException>(() => UiColor.Hex("#123"));
        }

        [Fact]
        public void Contrast_matches_the_wcag_extremes()
        {
            Assert.Equal(21f, UiColor.Contrast(White, Black), 1);
            Assert.Equal(1f, UiColor.Contrast(White, White), 3);
        }

        [Theory]
        [InlineData("Text")]
        [InlineData("TextDim")]
        [InlineData("Accent")]
        [InlineData("Danger")]
        [InlineData("Warn")]
        [InlineData("Ok")]
        [InlineData("Infrared")]
        [InlineData("Caution")]
        public void Text_colours_are_readable_on_glass_over_any_scene(string name)
        {
            var c = (UiColor)typeof(Palette).GetField(name).GetValue(null);
            foreach (UiColor scene in new[] { White, Black, new UiColor(0.5f, 0.5f, 0.5f) })
            {
                UiColor bg = Palette.Glass.Over(scene);
                Assert.True(UiColor.Contrast(c, bg) >= 4.5f, name + " on glass over " + scene + ": " + UiColor.Contrast(c, bg));
            }
        }

        [Fact]
        public void Faint_text_stays_readable_on_glass_over_black()
        {
            UiColor bg = Palette.Glass.Over(Black);
            Assert.True(UiColor.Contrast(Palette.TextFaint, bg) >= 4.5f);
        }

        [Fact]
        public void Text_on_an_accent_face_is_readable()
        {
            // the selected deck row: a solid Accent face, which the button's hover tint only brightens
            Assert.True(UiColor.Contrast(Palette.TextOnAccent, Palette.Accent) >= 7f, "" + UiColor.Contrast(Palette.TextOnAccent, Palette.Accent));
            Assert.True(UiColor.Contrast(Palette.TextOnAccent, Palette.Accent.Over(Black)) >= 7f);
        }

        [Fact]
        public void Osd_text_with_its_shadow_reads_over_a_bright_picture()
        {
            // The overlay text is drawn with a dark shadow: against a white picture the shadow is what it sits on.
            UiColor behind = Palette.Shadow.Over(White);
            Assert.True(UiColor.Contrast(Palette.Osd, behind) >= 3f);
        }

        [Fact]
        public void Every_marker_kind_has_its_own_colour_and_letter()
        {
            var colours = new HashSet<string>();
            var letters = new HashSet<string>();
            foreach (MarkerKind k in Enum.GetValues(typeof(MarkerKind)))
            {
                Assert.True(colours.Add(Palette.Marker(k).ToString()), "colour of " + k);
                Assert.True(letters.Add(Palette.MarkerLetter(k)), "letter of " + k);
            }
        }

        [Fact]
        public void Countdown_levels_get_hotter()
        {
            Assert.Equal(Palette.Ok.ToString(), Palette.Level(0).ToString());
            Assert.Equal(Palette.Danger.ToString(), Palette.Level(3).ToString());
            Assert.Equal(Palette.Danger.ToString(), Palette.Level(9).ToString());
            Assert.True(Palette.Level(1).B < Palette.Level(0).B + 0.5f);
        }

        [Fact]
        public void Lerp_and_over_behave()
        {
            UiColor mid = UiColor.Lerp(Black, White, 0.5f);
            Assert.Equal(0.5f, mid.G, 3);
            UiColor half = new UiColor(1, 0, 0, 0.5f).Over(Black);
            Assert.Equal(0.5f, half.R, 3);
            Assert.Equal(1f, half.A);
        }

        [Fact]
        public void Os_windows_are_opaque()
        {
            // The game blends in linear colour space: anything short of opaque lets a busy console read through the lobby.
            Assert.Equal(1f, Palette.Window.A);
            Assert.Equal(1f, Palette.WindowTitle.A);
            Assert.True(Palette.Backdrop.A >= 0.5f && Palette.Backdrop.A < 1f);
        }

        [Fact]
        public void Map_areas_are_distinct_by_lane()
        {
            var seen = new HashSet<string>();
            foreach (MapLane lane in Enum.GetValues(typeof(MapLane))) seen.Add(Palette.Area(lane, 5).ToString());
            seen.Add(Palette.Area(MapLane.Rooms, 0).ToString());
            Assert.Equal(Enum.GetValues(typeof(MapLane)).Length + 1, seen.Count);
        }
    }

    public class UiLayoutTests
    {
        public static IEnumerable<object[]> Screens()
        {
            yield return new object[] { 1280, 720 };
            yield return new object[] { 1920, 1080 };
            yield return new object[] { 3840, 2160 };
            yield return new object[] { 1920, 1200 }; // 16:10
            yield return new object[] { 2560, 1080 }; // 21:9
            yield return new object[] { 1024, 768 };  // 4:3
            yield return new object[] { 1366, 768 };
            yield return new object[] { 960, 540 };   // the smoke's starting window
        }

        [Theory]
        [MemberData(nameof(Screens))]
        public void Reference_always_fits_the_canvas(int sw, int sh)
        {
            float w, h, s;
            ConsoleLayout.CanvasSize(sw, sh, out w, out h, out s);
            Assert.True(w >= ConsoleLayout.RefWidth - 0.01f && h >= ConsoleLayout.RefHeight - 0.01f);
            Assert.True(Math.Abs(w - ConsoleLayout.RefWidth) < 0.01f || Math.Abs(h - ConsoleLayout.RefHeight) < 0.01f);
            Assert.Equal(sw, w * s, 1);
        }

        [Theory]
        [MemberData(nameof(Screens))]
        public void Regions_stay_inside_and_do_not_overlap(int sw, int sh)
        {
            float w, h, s;
            ConsoleLayout.CanvasSize(sw, sh, out w, out h, out s);
            ConsoleLayout l = ConsoleLayout.For(w, h);
            UiRect[] parts = { l.TopBar, l.Left, l.Right, l.View, l.PageTabs, l.Strip };
            string[] names = { "top", "left", "right", "view", "tabs", "strip" };
            for (int i = 0; i < parts.Length; i++)
            {
                Assert.True(parts[i].Inside(w, h), names[i] + " " + parts[i] + " outside " + w + "x" + h);
                for (int j = i + 1; j < parts.Length; j++)
                    Assert.False(parts[i].Overlaps(parts[j]), names[i] + " overlaps " + names[j]);
            }
            for (int k = 0; k < ConsoleLayout.MaxThumbs; k++)
            {
                Assert.True(l.Thumb(k).Inside(w, h), "thumb " + k);
                Assert.True(l.ThumbLabelRect(k).Inside(w, h), "thumb label " + k);
                if (k > 0) Assert.False(l.Thumb(k).Overlaps(l.Thumb(k - 1)));
            }
            Assert.True(l.Banner.X >= l.View.X && l.Banner.Right <= l.View.Right, "banner inside the view");
            Assert.True(l.KillBanner.Y > l.Banner.Bottom);
            // the anomaly report card and its button stay inside the view; the meter and the top REPORT button in the top bar,
            // clear of the title (ends at 590) and the link text (starts 452 from the right)
            foreach (UiRect r in new[] { l.ReportCard, l.ReportButton })
                Assert.True(r.X >= l.View.X && r.Right <= l.View.Right && r.Y >= l.View.Y && r.Bottom <= l.View.Bottom, "report part " + r + " inside the view " + l.View);
            Assert.False(l.ReportCard.Overlaps(l.ReportButton));
            Assert.True(l.ReportCard.H >= 200f, "card " + l.ReportCard);
            Assert.True(l.Meter.X >= 590f && l.TopReport.Right <= w - 452f, "meter " + l.Meter + " report " + l.TopReport + " in " + w);
            // the picture (the camera's whole frame): 16:9 inside the view, under the OSD lines, above the REPORT button
            UiRect p = l.Picture;
            Assert.True(p.X >= l.View.X - 0.01f && p.Right <= l.View.Right + 0.01f && p.Y >= l.View.Y + ConsoleLayout.OsdBand - 0.01f && p.Bottom <= l.ReportButton.Y, "picture " + p + " in the view " + l.View);
            Assert.Equal(16f / 9f, p.W / p.H, 3);
            Assert.True(p.W >= 0.45f * w, "picture " + p + " too small for " + w + "x" + h);
        }

        [Fact]
        public void The_picture_frustum_puts_the_camera_frame_into_the_picture()
        {
            double l, r, b, t;
            PictureFrustum.Extents(60, 16.0 / 9.0, 0, 0, 1, 1, out l, out r, out b, out t);
            double ty = System.Math.Tan(System.Math.PI / 6), tx = ty * 16 / 9;
            Assert.Equal(-tx, l, 6);
            Assert.Equal(tx, r, 6);
            Assert.Equal(-ty, b, 6);
            Assert.Equal(ty, t, 6);
            // a picture on the right half, lower part: the frame's right edge lands on the picture's right edge
            float w, h, s;
            ConsoleLayout.CanvasSize(1280, 720, out w, out h, out s);
            ConsoleLayout lay = ConsoleLayout.For(w, h);
            float px, py, pw, ph;
            lay.PictureViewport(out px, out py, out pw, out ph);
            Assert.Equal(lay.Picture.W / lay.Picture.H, pw * 1280 / (ph * 720), 3);
            PictureFrustum.Extents(60, 16.0 / 9.0, px, py, pw, ph, out l, out r, out b, out t);
            Assert.Equal(px + pw, (tx - l) / (r - l), 4); // a ray along the frame's right edge
            Assert.Equal(px, (-tx - l) / (r - l), 4);
            Assert.Equal(py + ph, (ty - b) / (t - b), 4);
            Assert.Equal(py, (-ty - b) / (t - b), 4);
        }

        [Fact]
        public void At_16_9_the_canvas_is_the_reference_and_the_map_fits_the_left_panel()
        {
            float w, h, s;
            ConsoleLayout.CanvasSize(1280, 720, out w, out h, out s);
            Assert.Equal(1600f, w, 2);
            Assert.Equal(900f, h, 2);
            Assert.Equal(0.8f, s, 3);
            ConsoleLayout l = ConsoleLayout.For(w, h);
            // The building map's own canvas is 334x520 (OperatorGuest.MapWidth/MapHeight) plus a tab bar and padding.
            Assert.True(l.Left.W >= 334f + 2 * 12f);
            Assert.True(l.Left.H >= 520f + 34f + 60f);
            Assert.Equal(160f, l.ThumbW);
            Assert.Equal(90f, l.ThumbH);
            Assert.True(l.View.W >= 600f);
        }

        [Theory]
        [InlineData(1280, 720)]
        [InlineData(1366, 768)]
        [InlineData(1920, 1080)]
        [InlineData(2560, 1080)]
        public void Text_floors_are_legible_on_every_supported_screen(int sw, int sh)
        {
            Assert.True(TextSize.Pixels(TextSize.Min, sw, sh) >= TextSize.MinPixels720, "body floor at " + sw + "x" + sh);
            Assert.True(TextSize.Pixels(TextSize.MinMono, sw, sh) >= TextSize.MinPixels720, "mono floor at " + sw + "x" + sh);
        }

        [Fact]
        public void Text_floor_raises_small_sizes_only()
        {
            for (int size = 1; size < 40; size++)
            {
                Assert.True(TextSize.Floor(size, false) >= TextSize.Min);
                Assert.True(TextSize.Floor(size, true) >= TextSize.MinMono);
                Assert.True(TextSize.Floor(size, false) >= size);
            }
            Assert.Equal(14, TextSize.Floor(14, false));
            Assert.Equal(TextSize.Min, TextSize.Floor(9, false));
            Assert.Equal(TextSize.MinMono, TextSize.Floor(9, true));
            Assert.Equal(9.6f, TextSize.Pixels(TextSize.Min, 1280, 720), 3);
        }

        [Fact]
        public void Thumbnails_keep_16_9()
        {
            ConsoleLayout l = ConsoleLayout.For(1600f, 1200f);
            Assert.Equal(l.ThumbW * 9f / 16f, l.ThumbH, 0);
        }

        [Fact]
        public void Too_small_canvas_is_refused()
        {
            Assert.Throws<ArgumentException>(() => ConsoleLayout.For(400f, 300f));
            float w, h, s;
            Assert.Throws<ArgumentException>(() => ConsoleLayout.CanvasSize(0, 10, out w, out h, out s));
        }
    }

    public class UiMotionTests
    {
        [Fact]
        public void Easing_starts_at_zero_and_ends_at_one()
        {
            Assert.Equal(0f, UiMotion.EaseOutCubic(0f), 4);
            Assert.Equal(1f, UiMotion.EaseOutCubic(1f), 4);
            Assert.Equal(1f, UiMotion.EaseOutCubic(5f), 4);
            Assert.True(UiMotion.EaseOutCubic(0.5f) > 0.5f);
            Assert.Equal(0.5f, UiMotion.EaseInOut(0.5f), 4);
        }

        [Fact]
        public void Envelope_fades_in_holds_and_fades_out()
        {
            Assert.Equal(0f, UiMotion.Envelope(-1, 0.2f, 4f, 0.5f));
            Assert.True(UiMotion.Envelope(0.05, 0.2f, 4f, 0.5f) < 1f);
            Assert.Equal(1f, UiMotion.Envelope(2, 0.2f, 4f, 0.5f));
            Assert.Equal(0.5f, UiMotion.Envelope(3.75, 0.2f, 4f, 0.5f), 3);
            Assert.Equal(0f, UiMotion.Envelope(4, 0.2f, 4f, 0.5f));
        }

        [Fact]
        public void Blink_is_half_on()
        {
            int on = 0;
            for (int i = 0; i < 1000; i++) if (UiMotion.Blink(i / 1000.0, 2f)) on++;
            Assert.InRange(on, 495, 505);
        }

        [Fact]
        public void Hash_is_spread_over_zero_to_one()
        {
            float min = 1f, max = 0f, sum = 0f;
            for (int i = 0; i < 5000; i++)
            {
                float h = UiMotion.Hash01(i);
                min = Math.Min(min, h);
                max = Math.Max(max, h);
                sum += h;
            }
            Assert.True(min < 0.01f && max > 0.99f);
            Assert.InRange(sum / 5000f, 0.47f, 0.53f);
        }

        [Fact]
        public void Glitch_pulse_decays_to_nothing()
        {
            var g = new GlitchModel(1);
            Assert.Equal(0f, g.Intensity(10.0));
            g.Trigger(10.0, 1f);
            Assert.Equal(1f, g.Intensity(10.0), 3);
            Assert.True(g.Intensity(10.5) < 1f);
            Assert.True(g.Intensity(10.5) > g.Intensity(11.0));
            Assert.Equal(0f, g.Intensity(10.0 + GlitchModel.PulseSeconds));
            Assert.Equal(1, g.Pulses);
        }

        [Fact]
        public void A_weaker_pulse_does_not_cut_a_strong_one_short()
        {
            var g = new GlitchModel(1);
            g.Trigger(0.0, 1f);
            g.Trigger(0.1, 0.2f);
            Assert.True(g.Intensity(0.2) > 0.7f);
        }

        [Fact]
        public void Sustained_threat_gives_weak_recurring_bursts()
        {
            var g = new GlitchModel(3);
            g.SetSustained(true, 0.0);
            int burstFrames = 0;
            float max = 0f;
            for (int f = 0; f < 60 * 30; f++)
            {
                float i = g.Intensity(f / 60.0);
                if (i > 0f) burstFrames++;
                max = Math.Max(max, i);
            }
            Assert.True(burstFrames > 0);
            Assert.True(max <= GlitchModel.BurstStrength + 1e-4f);
            // 30 s with a burst every 2.5-5 s of 0.3 s: between 6 and 12 bursts, so at most ~15 % of the frames.
            Assert.InRange(burstFrames, 6 * 10, 12 * 19);
            g.SetSustained(false, 30.0);
            float after = 0f;
            for (int f = 0; f < 600; f++) after = Math.Max(after, g.Intensity(31.0 + f / 60.0));
            Assert.Equal(0f, after);
        }

        [Fact]
        public void Glitch_slices_follow_the_intensity_and_are_stable_within_a_tick()
        {
            var g = new GlitchModel(5);
            var a = new List<GlitchSlice>();
            var b = new List<GlitchSlice>();
            g.Slices(1.0, 0f, 8, a);
            Assert.Empty(a);
            g.Slices(1.0, 1f, 8, a);
            Assert.Equal(8, a.Count);
            g.Slices(1.01, 1f, 8, b); // same 1/20 s bucket
            Assert.Equal(a[3].Y, b[3].Y);
            g.Slices(1.0, 0.3f, 8, b);
            Assert.InRange(b.Count, 1, 3);
            foreach (GlitchSlice s in a)
            {
                Assert.InRange(s.Y, 0f, 1f);
                Assert.InRange(s.Shift, -1f, 1f);
                Assert.InRange(s.Tint, 0, 2);
                Assert.True(s.H > 0f && s.H < 0.1f);
            }
        }
    }

    public class UiToastTests
    {
        [Fact]
        public void Toasts_slide_in_stay_and_expire()
        {
            var q = new ToastQueue();
            var v = new List<ToastView>();
            q.Add("Lights on", ToastKind.Ok, 0.0);
            q.Visible(0.0, v);
            Assert.Single(v);
            Assert.Equal(0f, v[0].Slide, 3);
            q.Visible(1.0, v);
            Assert.Equal(1f, v[0].Slide, 3);
            Assert.Equal(1f, v[0].Alpha, 3);
            q.Visible(ToastQueue.Life - 0.1, v);
            Assert.True(v[0].Alpha < 0.5f);
            q.Visible(ToastQueue.Life + 0.01, v);
            Assert.Empty(v);
            Assert.Equal(0, q.Count);
        }

        [Fact]
        public void At_most_four_toasts_newest_last()
        {
            var q = new ToastQueue();
            var v = new List<ToastView>();
            for (int i = 0; i < 7; i++) q.Add("t" + i, ToastKind.Info, i * 0.1);
            q.Visible(1.0, v);
            Assert.Equal(ToastQueue.MaxShown, v.Count);
            Assert.Equal("t6", v[v.Count - 1].Text);
            Assert.Equal("t3", v[0].Text);
        }

        [Fact]
        public void Vhs_clock_shows_seconds_from_the_game_minute()
        {
            Assert.Equal("PM 10:00:00", VhsClock.Text(true, 10, 0, 0, 30)); // the night starts at index 10 = 10 PM
            Assert.Equal("AM 01:42:00", VhsClock.Text(true, 13, 42, 0, 30));
            Assert.Equal("AM 01:42:30", VhsClock.Text(true, 13, 42, 15, 30));
            Assert.Equal("AM 01:42:59", VhsClock.Text(true, 13, 42, 30, 30)); // never 60
            Assert.Equal("AM 12:05:00", VhsClock.Text(true, 12, 5, 0, 30));
            Assert.Equal("PM 12:00:00", VhsClock.Text(true, 0, 0, 0, 30));
            Assert.Equal("AM 11:59:00", VhsClock.Text(true, 23, 59, 0, 0));
            Assert.Equal(WorldState.ClockText(13, 42).EndsWith("AM"), VhsClock.Text(true, 13, 42, 0, 30).StartsWith("AM"));
            Assert.Equal(WorldState.ClockText(10, 0).EndsWith("PM"), VhsClock.Text(true, 10, 0, 0, 30).StartsWith("PM"));
            Assert.Equal("-- --:--:--", VhsClock.Text(false, 1, 2, 3, 30));
        }

        [Fact]
        public void Cam_tag_and_ellipsis()
        {
            Assert.Equal("CAM 03", VhsClock.CamTag(2));
            Assert.Equal("CAM 25", VhsClock.CamTag(24));
            Assert.Equal("Main door", VhsClock.Ellipsis("Main door", 20));
            Assert.Equal("Main…", VhsClock.Ellipsis("Main door (outside)", 5));
            Assert.Equal("", VhsClock.Ellipsis(null, 5));
        }
    }
    public class UiFrameCostTests
    {
        [Fact]
        public void Frame_cost_is_the_difference_of_the_frame_times()
        {
            Assert.Equal(0.5, FrameCost.MsPerFrame(200.0, 1000.0 / 4.5), 6);
            Assert.True(FrameCost.MsPerFrame(210.0, 200.0) < 0); // the hidden window was the slower one
            Assert.Equal(double.PositiveInfinity, FrameCost.MsPerFrame(0, 200.0));
        }

        [Fact]
        public void The_budget_is_a_tenth_of_a_60_fps_frame()
        {
            Assert.Equal(1.6667, FrameCost.BudgetMs, 4);
            // the same cost is 10 % at 220 fps and 3 % at 60 fps: the share would fail what the budget passes
            double cost = FrameCost.MsPerFrame(198.0, 220.0);
            Assert.True(cost < FrameCost.BudgetMs);
        }

        [Fact]
        public void Median_drops_one_bad_pair()
        {
            Assert.Equal(0.45, FrameCost.Median(new List<double> { 0.4, 2.5, 0.45 }), 6);
            Assert.Equal(0.525, FrameCost.Median(new List<double> { 0.45, 2.5, 0.6, 0.4 }), 6);
            Assert.Throws<ArgumentException>(() => FrameCost.Median(new List<double>()));
        }
    }
}
