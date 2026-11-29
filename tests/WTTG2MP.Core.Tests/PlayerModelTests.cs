using System;
using System.Collections.Generic;
using WTTG2MP.Core.Avatar;
using WTTG2MP.Core.Interp;
using WTTG2MP.Core.Ui;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class QuatMathTests
    {
        static void Near(Vec3 a, Vec3 b, float eps = 1e-3f)
        {
            Assert.True(Vec3.Distance(a, b) < eps, a + " != " + b);
        }

        [Fact]
        public void Rotate_matches_axis_angle()
        {
            Near(new Vec3(1f, 0f, 0f), Quat.FromYaw(90f).Rotate(new Vec3(0f, 0f, 1f))); // yaw 90 turns +Z to +X (Unity)
            Near(new Vec3(0f, -1f, 0f), Quat.AngleAxis(90f, new Vec3(1f, 0f, 0f)).Rotate(new Vec3(0f, 0f, 1f))); // pitch down
        }

        [Fact]
        public void Inverse_undoes_and_product_composes()
        {
            Quat a = Quat.Euler(20f, 70f, -10f), b = Quat.AngleAxis(33f, new Vec3(1f, 2f, 3f));
            Assert.True(Quat.Angle(a * a.Inverse(), Quat.Identity) < 0.01f);
            var v = new Vec3(0.3f, -0.7f, 0.2f);
            Near((a * b).Rotate(v), a.Rotate(b.Rotate(v)));
        }

        [Fact]
        public void Euler_is_yaw_after_pitch()
        {
            Vec3 f = Quat.Euler(30f, 90f, 0f).Rotate(new Vec3(0f, 0f, 1f));
            Near(new Vec3((float)Math.Cos(Math.PI / 6), -0.5f, 0f), f);
        }

        [Fact]
        public void FromTo_maps_directions_including_opposites()
        {
            var a = new Vec3(0.2f, 0.9f, -0.1f);
            var b = new Vec3(-1f, 0.1f, 0.4f);
            Near(b.Normalized(), Quat.FromTo(a, b).Rotate(a.Normalized()));
            Near(new Vec3(0f, -1f, 0f), Quat.FromTo(new Vec3(0f, 1f, 0f), new Vec3(0f, -1f, 0f)).Rotate(new Vec3(0f, 1f, 0f)));
            Assert.True(Quat.Angle(Quat.FromTo(a, a), Quat.Identity) < 0.01f);
        }
    }

    public class RetargetTests
    {
        static void Near(Vec3 a, Vec3 b, float eps = 1e-3f)
        {
            Assert.True(Vec3.Distance(a, b) < eps, a + " != " + b);
        }

        [Fact]
        public void Same_rest_gives_the_source_pose()
        {
            Quat rest = Quat.Euler(10f, 20f, 30f);
            Quat posed = Quat.AngleAxis(40f, new Vec3(1f, 0f, 0f)) * rest;
            Assert.True(Quat.Angle(posed, Retarget.MapGlobal(posed, rest, rest)) < 0.01f);
        }

        [Fact]
        public void Bones_with_other_local_axes_point_the_same_way()
        {
            // source bone: points along its local +Y; target bone: same rest direction, but along its local -X
            Quat sourceRest = Quat.FromTo(new Vec3(0f, 1f, 0f), new Vec3(-0.7f, -0.7f, 0f)); // an A-pose arm
            Quat axes = Quat.FromTo(new Vec3(0f, 1f, 0f), new Vec3(-1f, 0f, 0f));
            Quat targetRest = sourceRest * axes; // target local -X ... points where source local +Y does
            var srcDir = new Vec3(0f, 1f, 0f);
            Vec3 dstDir = axes.Inverse().Rotate(srcDir);
            Near(sourceRest.Rotate(srcDir), targetRest.Rotate(dstDir));

            Quat posed = Quat.AngleAxis(-60f, new Vec3(0f, 0f, 1f)) * sourceRest; // the arm swings
            Quat mapped = Retarget.MapGlobal(posed, sourceRest, targetRest);
            Near(posed.Rotate(srcDir), mapped.Rotate(dstDir));
        }

        [Fact]
        public void Local_from_globals_round_trips()
        {
            Quat parent = Quat.Euler(5f, 40f, 0f), child = Quat.Euler(-30f, 10f, 15f);
            Quat local = Retarget.ToLocal(parent, child);
            Assert.True(Quat.Angle(parent * local, child) < 0.01f);
        }

        [Fact]
        public void Aim_points_the_bone_and_keeps_it_unit()
        {
            Quat g = Quat.Euler(12f, -50f, 7f);
            var local = new Vec3(0f, 1f, 0f);
            var want = new Vec3(0f, -0.2f, 1f);
            Quat a = Retarget.Aim(g, local, want);
            Near(want.Normalized(), a.Rotate(local));
            Assert.InRange(Quat.Dot(a, a), 0.999f, 1.001f);
        }

        [Fact]
        public void Knee_keeps_bone_lengths_and_bends_forward()
        {
            var hip = new Vec3(0.1f, 0.6f, 0f);
            var foot = new Vec3(0.1f, 0.08f, 0.15f);
            Vec3 knee = Retarget.Knee(hip, foot, 0.45f, 0.45f, new Vec3(0f, 0f, 1f));
            Assert.InRange(Vec3.Distance(hip, knee), 0.449f, 0.451f);
            Assert.InRange(Vec3.Distance(knee, foot), 0.449f, 0.451f);
            Assert.True(knee.Z > 0.2f, "the knee comes forward: " + knee);
        }

        [Fact]
        public void Knee_out_of_reach_gives_a_straight_leg()
        {
            var hip = new Vec3(0f, 1f, 0f);
            Vec3 knee = Retarget.Knee(hip, new Vec3(0f, -1f, 0f), 0.45f, 0.45f, new Vec3(0f, 0f, 1f));
            Near(new Vec3(0f, 0.55f, 0f), knee, 0.01f);
        }
    }

    public class AvatarMotionTests
    {
        const byte Roaming = 1, Busy = 0;

        static MotionInput At(float x, float z, float yaw = 0f, byte state = Roaming, byte ctrl = AvatarMotion.CtrlIdle, float eye = 1.62f, float pitch = 0f)
        {
            return new MotionInput
            {
                Body = new Vec3(x, 40f, z),
                Head = new Vec3(x, 40f - 0.915f + eye, z),
                Yaw = yaw,
                Pitch = pitch,
                PlayerState = state,
                ControllerState = ctrl,
            };
        }

        static MotionPose Run(AvatarMotion m, Func<int, MotionInput> input, int frames, float dt = 1f / 60f)
        {
            MotionPose p = default(MotionPose);
            for (int i = 0; i < frames; i++) p = m.Step(input(i), dt);
            return p;
        }

        [Theory]
        [InlineData(1, BodyPose.Stand)]
        [InlineData(0, BodyPose.Stand)]
        [InlineData(AvatarMotion.StateDesk, BodyPose.Sit)]
        [InlineData(AvatarMotion.StateComputer, BodyPose.Sit)]
        [InlineData(AvatarMotion.StateHiding, BodyPose.Hidden)]
        [InlineData(AvatarMotion.StatePeeping, BodyPose.Stand)]
        [InlineData(AvatarMotion.StateBrace, BodyPose.Stand)]
        public void Player_state_picks_the_pose(byte state, BodyPose pose)
        {
            Assert.Equal(pose, AvatarMotion.PoseFor(state));
        }

        [Fact]
        public void Arms_follow_the_player_state()
        {
            Assert.Equal(ArmPose.Typing, AvatarMotion.ArmsFor(AvatarMotion.StateComputer));
            Assert.Equal(ArmPose.Desk, AvatarMotion.ArmsFor(AvatarMotion.StateDesk));
            Assert.Equal(ArmPose.Brace, AvatarMotion.ArmsFor(AvatarMotion.StateBrace));
            Assert.Equal(ArmPose.Natural, AvatarMotion.ArmsFor(Roaming));
        }

        [Theory]
        [InlineData(AvatarMotion.CtrlIdle, 0f, 1f, 0f, 0f)]
        [InlineData(AvatarMotion.CtrlWalking, 0.1f, 1f, 0f, 0f)]
        [InlineData(AvatarMotion.CtrlWalking, 1.5f, 0f, 1f, 0f)]
        [InlineData(AvatarMotion.CtrlRunning, 1.5f, 0f, 0f, 1f)]
        [InlineData(AvatarMotion.CtrlIdle, 5f, 0f, 0f, 1f)]
        [InlineData(AvatarMotion.CtrlDucking, 1f, 0f, 1f, 0f)]
        public void Gait_from_state_and_speed(byte ctrl, float speed, float i, float w, float r)
        {
            float a, b, c;
            AvatarMotion.GaitTarget(ctrl, speed, out a, out b, out c);
            Assert.Equal(i, a);
            Assert.Equal(w, b);
            Assert.Equal(r, c);
        }

        [Fact]
        public void Walking_yaw_faces_the_way_or_turns_round_when_backing_up()
        {
            bool back;
            Assert.Equal(90f, AvatarMotion.WalkingYaw(0f, 90f, out back), 3);
            Assert.False(back); // strafing right: the body turns that way, the head keeps the look
            Assert.Equal(0f, AvatarMotion.WalkingYaw(0f, 180f, out back), 3);
            Assert.True(back);
        }

        [Fact]
        public void Crouch_and_lean_helpers()
        {
            Assert.Equal(0f, AvatarMotion.CrouchFrom(1.62f, 1.62f), 3);
            Assert.Equal(0.5f, AvatarMotion.CrouchFrom(1.32f, 1.62f), 3);
            Assert.Equal(1f, AvatarMotion.CrouchFrom(0.5f, 1.62f), 3);
            Assert.Equal(0f, AvatarMotion.CrouchFrom(1.9f, 1.62f), 3);
            Assert.Equal(0f, AvatarMotion.LeanAngle(0.04f, 0.05f, 30f), 3);
            Assert.True(AvatarMotion.LeanAngle(0.3f, 0.05f, 30f) > 15f);
            Assert.Equal(-30f, AvatarMotion.LeanAngle(-2f, 0.05f, 30f), 3);
        }

        [Fact]
        public void Standing_still_is_idle_and_faces_the_look()
        {
            var m = new AvatarMotion(0.915f, 1.62f);
            MotionPose p = Run(m, i => At(0f, 0f, 20f), 120);
            Assert.Equal(BodyPose.Stand, p.Pose);
            Assert.True(p.Idle > 0.99f);
            Assert.Equal(20f, p.HeadYaw + p.BodyYaw, 1); // within the neck's range the head turns, the body stays
            Assert.True(p.Crouch < 0.01f);
        }

        [Fact]
        public void Walking_east_blends_to_walk_and_turns_the_body()
        {
            var m = new AvatarMotion(0.915f, 1.62f);
            m.Step(At(0f, 0f), 1f / 60f);
            MotionPose p = Run(m, i => At(1.5f * (i + 1) / 60f, 0f, 0f, Roaming, AvatarMotion.CtrlWalking), 90);
            Assert.True(p.Walk > 0.95f, "walk " + p.Walk);
            Assert.InRange(p.Speed, 1.4f, 1.6f);
            Assert.Equal(90f, p.BodyYaw, 0);
            Assert.Equal(-75f, p.HeadYaw, 1); // looking north while walking east: the head turns as far as the neck allows
            Assert.False(p.Backwards);
        }

        [Fact]
        public void Running_and_backing_up()
        {
            var m = new AvatarMotion(0.915f, 1.62f);
            MotionPose p = Run(m, i => At(0f, 4.5f * i / 60f, 0f, Roaming, AvatarMotion.CtrlRunning), 90);
            Assert.True(p.Run > 0.95f);
            m.Reset();
            p = Run(m, i => At(0f, -1.2f * i / 60f, 0f, Roaming, AvatarMotion.CtrlWalking), 90);
            Assert.True(p.Backwards);
            Assert.Equal(0f, Angles.Wrap180(p.BodyYaw), 0);
        }

        [Fact]
        public void A_teleport_is_not_a_sprint()
        {
            var m = new AvatarMotion(0.915f, 1.62f);
            Run(m, i => At(0f, 0f), 30);
            MotionPose p = m.Step(At(50f, 0f), 1f / 60f);
            Assert.True(p.Speed < 0.01f);
            Assert.True(p.Idle > 0.99f);
        }

        [Fact]
        public void Seated_keeps_the_desk_yaw_and_clamps_the_head()
        {
            var m = new AvatarMotion(0.915f, 1.62f);
            m.Step(At(0f, 0f, 180f, AvatarMotion.StateDesk), 1f / 60f);
            MotionPose p = Run(m, i => At(0f, 0f, 180f + 120f, AvatarMotion.StateDesk), 60);
            Assert.Equal(BodyPose.Sit, p.Pose);
            Assert.Equal(180f, p.BodyYaw, 0);
            Assert.Equal(AvatarMotion.SeatedNeckYaw, p.HeadYaw, 1);
            Assert.True(p.Idle > 0.99f);
            p = Run(m, i => At(0f, 0f, 180f, AvatarMotion.StateComputer), 10);
            Assert.Equal(ArmPose.Typing, p.Arms);
            Assert.Equal(180f, p.BodyYaw, 0);
        }

        [Fact]
        public void Ducking_lowers_and_leaning_bends()
        {
            var m = new AvatarMotion(0.915f, 1.62f);
            MotionPose p = Run(m, i => At(0f, 0f, 0f, Roaming, AvatarMotion.CtrlDucking, 1.02f), 60);
            Assert.True(p.Crouch > 0.95f, "crouch " + p.Crouch);
            m.Reset();
            p = Run(m, i =>
            {
                MotionInput mi = At(0f, 0f);
                mi.Head = new Vec3(0.3f, mi.Head.Y, 0f); // eyes 0.3 m to the right (head tilt)
                return mi;
            }, 60);
            Assert.True(p.LeanSide > 12f, "lean " + p.LeanSide);
            Assert.InRange(Math.Abs(p.LeanForward), 0f, 1f);
        }

        [Fact]
        public void Pitch_is_clamped_and_hidden_hides()
        {
            var m = new AvatarMotion(0.915f, 1.62f);
            MotionPose p = Run(m, i => At(0f, 0f, 0f, Roaming, AvatarMotion.CtrlIdle, 1.62f, 89f), 5);
            Assert.Equal(AvatarMotion.PitchDown, p.HeadPitch, 3);
            p = Run(m, i => At(0f, 0f, 0f, Roaming, AvatarMotion.CtrlIdle, 1.62f, -89f), 5);
            Assert.Equal(AvatarMotion.PitchUp, p.HeadPitch, 3);
            p = m.Step(At(0f, 0f, 0f, AvatarMotion.StateHiding), 1f / 60f);
            Assert.Equal(BodyPose.Hidden, p.Pose);
        }
    }

    public class FaceBlurTests
    {
        static Pinhole Cam(float fov = 60f, float aspect = 16f / 9f)
        {
            return new Pinhole { Position = new Vec3(0f, 1.6f, 0f), Rotation = Quat.Identity, FovY = fov, Aspect = aspect };
        }

        static List<Vec3> Head(Pinhole cam, Vec3 at, float half = 0.12f, Quat? rot = null)
        {
            var corners = new Vec3[8];
            FaceBlur.BoxCorners(at, rot ?? Quat.Identity, new Vec3(half, half * 1.2f, half), corners);
            var list = new List<Vec3>();
            foreach (Vec3 c in corners) list.Add(cam.ToViewport(c));
            return list;
        }

        [Fact]
        public void Pinhole_centre_and_edges()
        {
            Pinhole c = Cam(90f, 1f);
            Vec3 v = c.ToViewport(new Vec3(0f, 1.6f, 2f));
            Assert.Equal(0.5f, v.X, 3);
            Assert.Equal(0.5f, v.Y, 3);
            Assert.Equal(2f, v.Z, 3);
            Assert.Equal(1f, c.ToViewport(new Vec3(2f, 1.6f, 2f)).X, 3); // 45 degrees right = the edge at fov 90
            c.ShiftX = 0.25f;
            Assert.Equal(0.75f, c.ToViewport(new Vec3(0f, 1.6f, 2f)).X, 3);
        }

        [Fact]
        public void A_head_ahead_gives_a_centred_rect_with_margin()
        {
            Pinhole c = Cam();
            PixelRect r;
            Assert.True(FaceBlur.RectFromViewport(Head(c, new Vec3(0f, 1.6f, 3f)), 256, 144, out r));
            Assert.InRange(r.X + r.W / 2, 124, 132);
            Assert.InRange(r.Y + r.H / 2, 68, 76);
            // a 0.24 m head 3 m away at fov 60: ~0.09 of the frame height before the margin
            Assert.InRange(r.H, 13, 26);
        }

        [Fact]
        public void The_rect_shrinks_with_distance_but_not_below_the_floor()
        {
            Pinhole c = Cam();
            PixelRect near, far, tiny;
            FaceBlur.RectFromViewport(Head(c, new Vec3(0f, 1.6f, 1.5f)), 256, 144, out near);
            FaceBlur.RectFromViewport(Head(c, new Vec3(0f, 1.6f, 6f)), 256, 144, out far);
            FaceBlur.RectFromViewport(Head(c, new Vec3(0f, 1.6f, 80f)), 256, 144, out tiny);
            Assert.True(near.H > far.H * 3);
            Assert.True(tiny.W >= FaceBlur.MinPixels && tiny.H >= FaceBlur.MinPixels, tiny.ToString());
        }

        [Fact]
        public void The_rect_is_clamped_at_the_edges()
        {
            Pinhole c = Cam();
            PixelRect r;
            // head half out of the right edge: the tangent of 30 * 16/9 ~ 1.03 at 1 m
            Assert.True(FaceBlur.RectFromViewport(Head(c, new Vec3(1.03f, 1.6f, 1f)), 256, 144, out r));
            Assert.Equal(256, r.X + r.W);
            Assert.True(r.X > 200);
            Assert.True(r.Y >= 0 && r.Y + r.H <= 144);
        }

        [Fact]
        public void Off_picture_or_behind_gives_nothing()
        {
            Pinhole c = Cam();
            PixelRect r;
            Assert.False(FaceBlur.RectFromViewport(Head(c, new Vec3(5f, 1.6f, 1f)), 256, 144, out r));
            Assert.False(FaceBlur.RectFromViewport(Head(c, new Vec3(0f, 1.6f, -2f)), 256, 144, out r));
            Assert.False(FaceBlur.RectFromViewport(new List<Vec3>(), 256, 144, out r));
        }

        [Fact]
        public void A_head_at_the_lens_blurs_the_whole_picture()
        {
            Pinhole c = Cam();
            PixelRect r;
            Assert.True(FaceBlur.RectFromViewport(Head(c, new Vec3(0f, 1.6f, 0.08f)), 256, 144, out r));
            Assert.Equal(new PixelRect(0, 0, 256, 144).ToString(), r.ToString());
        }

        [Fact]
        public void A_turned_head_still_covers_its_box()
        {
            Pinhole c = Cam();
            PixelRect straight, turned;
            FaceBlur.RectFromViewport(Head(c, new Vec3(0f, 1.6f, 2f)), 256, 144, out straight);
            FaceBlur.RectFromViewport(Head(c, new Vec3(0f, 1.6f, 2f), 0.12f, Quat.FromYaw(45f)), 256, 144, out turned);
            Assert.True(turned.W >= straight.W, turned + " vs " + straight); // the diagonal of the box is wider
        }

        [Fact]
        public void The_lens_shift_of_the_big_view_moves_the_rect()
        {
            Pinhole c = Cam();
            PixelRect a, b;
            FaceBlur.RectFromViewport(Head(c, new Vec3(0f, 1.6f, 3f)), 1600, 900, out a);
            c.ShiftX = 0.1f;
            FaceBlur.RectFromViewport(Head(c, new Vec3(0f, 1.6f, 3f)), 1600, 900, out b);
            Assert.InRange(b.X - a.X, 158, 162);
        }

        [Theory]
        [InlineData(4, 4, 2, 2)]
        [InlineData(6, 6, 3, 3)]
        [InlineData(20, 24, 6, 7)]
        [InlineData(140, 160, 6, 7)]
        [InlineData(256, 144, 7, 4)]
        public void Mosaic_grid(int w, int h, int cols, int rows)
        {
            int c, r;
            FaceBlur.Grid(new PixelRect(0, 0, w, h), out c, out r);
            Assert.Equal(cols, c);
            Assert.Equal(rows, r);
        }
    }

    public class PlayerLookTests
    {
        [Fact]
        public void Looks_differ_from_each_other_and_from_lucas()
        {
            PlayerLook h = PlayerLooks.Hacker(), g = PlayerLooks.Guard();
            var black = new UiColor(0.04f, 0.04f, 0.04f);
            var white = new UiColor(0.92f, 0.92f, 0.9f);
            foreach (PlayerLook l in new[] { h, g })
            {
                Assert.True(Recolor.Saturation(l.Suit.R, l.Suit.G, l.Suit.B) > 0.4f, l.Id + " suit is a colour, not black");
                Assert.True(Distance(l.Suit, black) > 0.2f);
                Assert.True(Distance(l.Shirt, white) > 0.15f, l.Id + " shirt is not white");
            }
            Assert.True(Distance(h.Suit, g.Suit) > 0.3f);
            Assert.True(Math.Abs(Recolor.Luma(h.Shirt.R, h.Shirt.G, h.Shirt.B) - Recolor.Luma(g.Shirt.R, g.Shirt.G, g.Shirt.B)) > 0.4f, "the shirts tell them apart in IR too");
            Assert.Equal(LookId.Hacker, PlayerLooks.ForPlayer(true));
            Assert.Equal(LookId.Guard, PlayerLooks.ForPlayer(false));
        }

        [Fact]
        public void The_guard_has_dark_brown_hair()
        {
            UiColor hair = PlayerLooks.Guard().Hair.Value;
            Assert.True(hair.R > hair.G && hair.G > hair.B, "brown: red > green > blue");
            Assert.InRange(Recolor.Luma(hair.R, hair.G, hair.B), 0.08f, 0.25f);
            Assert.Null(PlayerLooks.Hacker().Hair);
        }

        [Fact]
        public void Overrides_from_the_config()
        {
            string err;
            PlayerLook l = PlayerLooks.With(PlayerLooks.Guard(), "#112233", "", "keep", out err);
            Assert.Null(err);
            Assert.Equal(0x11 / 255f, l.Suit.R, 3);
            Assert.Equal(PlayerLooks.Guard().Shirt.ToString(), l.Shirt.ToString());
            Assert.Null(l.Hair);
            l = PlayerLooks.With(PlayerLooks.Hacker(), "red", "#ZZ0000", "#4A3020", out err);
            Assert.NotNull(err);
            Assert.Contains("suit", err);
            Assert.Equal(PlayerLooks.Hacker().Suit.ToString(), l.Suit.ToString());
            Assert.Equal(0x4A / 255f, l.Hair.Value.R, 3);
            Assert.NotEqual(PlayerLooks.Hacker().Key(), PlayerLooks.Guard().Key());
        }

        [Fact]
        public void Body_pixels_are_classified()
        {
            Assert.Equal(Recolor.Region.Suit, Recolor.ClassifyBody(0.06f, 0.06f, 0.065f, 0.3f, 0.3f));
            Assert.Equal(Recolor.Region.Shirt, Recolor.ClassifyBody(0.86f, 0.85f, 0.82f, 0.2f, 0.6f));
            Assert.Equal(Recolor.Region.Keep, Recolor.ClassifyBody(0.93f, 0.62f, 0.48f, 0.1f, 0.9f)); // skin
            Assert.Equal(Recolor.Region.Keep, Recolor.ClassifyBody(0.06f, 0.06f, 0.065f, 0.8f, 0.5f)); // the shoes
        }

        [Fact]
        public void Recolouring_keeps_the_shading()
        {
            PlayerLook g = PlayerLooks.Guard();
            float r = 0.035f, gg = 0.035f, b = 0.035f, r2 = 0.07f, g2 = 0.07f, b2 = 0.07f;
            Recolor.Apply(Recolor.Region.Suit, g, ref r, ref gg, ref b);
            Recolor.Apply(Recolor.Region.Suit, g, ref r2, ref g2, ref b2);
            Assert.Equal(g.Suit.B, b2, 2); // a typical suit pixel becomes the look's colour
            Assert.Equal(b2 * 0.5f, b, 2); // a shadow stays half as bright
            float k = 0.4f, l = 0.4f, m = 0.4f;
            Recolor.Apply(Recolor.Region.Keep, g, ref k, ref l, ref m);
            Assert.Equal(0.4f, k);
        }

        [Fact]
        public void Head_pixels_hair_only_when_the_look_has_hair()
        {
            Assert.Equal(Recolor.Region.Hair, Recolor.ClassifyHead(0.1f, 0.08f, 0.07f));
            Assert.Equal(Recolor.Region.Keep, Recolor.ClassifyHead(0.85f, 0.62f, 0.52f)); // skin
            Assert.Equal(Recolor.Region.Keep, Recolor.ClassifyHead(0.45f, 0.08f, 0.08f)); // lips, eyes' red
            float r = 0.09f, g = 0.08f, b = 0.07f;
            Recolor.Apply(Recolor.Region.Hair, PlayerLooks.Hacker(), ref r, ref g, ref b);
            Assert.Equal(0.09f, r);
            Recolor.Apply(Recolor.Region.Hair, PlayerLooks.Guard(), ref r, ref g, ref b);
            Assert.True(r > b * 1.5f, "brown");
        }

        [Fact]
        public void Guard_hair_highlights_stay_dark_brown()
        {
            // the brightest hair pixel the head texture can hold (luma just under the hair threshold)
            float r = 0.21f, g = 0.19f, b = 0.17f;
            Assert.Equal(Recolor.Region.Hair, Recolor.ClassifyHead(r, g, b));
            Recolor.Apply(Recolor.Region.Hair, PlayerLooks.Guard(), ref r, ref g, ref b);
            Assert.True(Recolor.Luma(r, g, b) < 0.2f, "luma " + Recolor.Luma(r, g, b)); // the old #3E2716 x 2.2 was about 0.37 (chestnut)
            Assert.True(r > b * 1.5f, "still brown");
        }

        static float Distance(UiColor a, UiColor b)
        {
            float dr = a.R - b.R, dg = a.G - b.G, db = a.B - b.B;
            return (float)Math.Sqrt(dr * dr + dg * dg + db * db);
        }
    }
}
