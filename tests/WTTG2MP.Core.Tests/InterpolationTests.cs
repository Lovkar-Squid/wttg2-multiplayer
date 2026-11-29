using WTTG2MP.Core.Interp;
using Xunit;

namespace WTTG2MP.Core.Tests
{
    public class InterpolationTests
    {
        static PoseSample S(double t, float x, float yaw = 0, byte loc = 1)
        {
            return new PoseSample { Time = t, Body = new Vec3(x, 40, 0), Head = new Vec3(x, 41, 0), Yaw = yaw, Location = loc };
        }

        [Fact]
        public void Wrap180()
        {
            Assert.Equal(-10f, Angles.Wrap180(350f), 3);
            Assert.Equal(10f, Angles.Wrap180(-350f), 3);
            Assert.Equal(180f, Angles.Wrap180(180f), 3);
            Assert.Equal(180f, Angles.Wrap180(-180f), 3);
        }

        [Fact]
        public void Yaw_lerps_across_the_wrap()
        {
            Assert.Equal(0f, Angles.LerpDegrees(350f, 10f, 0.5f), 3);
            Assert.Equal(355f, Angles.LerpDegrees(350f, 10f, 0.25f), 3);
            Assert.Equal(355f, Angles.LerpDegrees(10f, 340f, 0.5f), 3);
        }

        [Fact]
        public void Renders_in_the_past_between_samples()
        {
            var b = new InterpolationBuffer { Delay = 0.1 };
            // sender clock = local clock - 50 (offset learnt from the first sample)
            b.Add(S(10.0, 0), 60.0);
            b.Add(S(10.1, 1), 60.1);
            b.Add(S(10.2, 2), 60.2);
            PoseSample p;
            Assert.True(b.TrySample(60.25, out p)); // render t = 10.15
            Assert.Equal(1.5f, p.Body.X, 3);
        }

        [Fact]
        public void Yaw_interpolates_through_north()
        {
            var b = new InterpolationBuffer { Delay = 0.0 };
            b.Add(S(0.0, 0, 350f), 0.0);
            b.Add(S(1.0, 0, 10f), 1.0);
            PoseSample p;
            b.TrySample(0.5, out p);
            Assert.Equal(0f, Angles.Wrap180(p.Yaw), 3);
        }

        [Fact]
        public void Teleport_snaps_instead_of_sliding()
        {
            var b = new InterpolationBuffer { Delay = 0.0 };
            b.Add(S(0.0, 0), 0.0);
            b.Add(S(1.0, 10), 1.0); // 10 m jump
            PoseSample p;
            b.TrySample(0.9, out p);
            Assert.Equal(0f, p.Body.X, 3);
            b.TrySample(1.0, out p);
            Assert.Equal(10f, p.Body.X, 3);
        }

        [Fact]
        public void Dead_drop_location_change_snaps_even_when_close()
        {
            var b = new InterpolationBuffer { Delay = 0.0 };
            b.Add(S(0.0, 0, 0, 11), 0.0); // LOBBY
            b.Add(S(1.0, 1, 0, InterpolationBuffer.LocationDeadDrop), 1.0);
            PoseSample p;
            b.TrySample(0.5, out p);
            Assert.Equal(0f, p.Body.X, 3);
            Assert.True(InterpolationBuffer.IsTeleport(S(0, 0, 0, 13), S(1, 0, 0, 15), 3f) == false);
        }

        [Fact]
        public void Holds_the_last_pose_when_data_stops_and_drops_old_samples()
        {
            var b = new InterpolationBuffer { Delay = 0.1 };
            b.Add(S(1.0, 1), 1.0);
            b.Add(S(2.0, 2), 2.0);
            b.Add(S(1.5, 9), 2.1); // out of order: dropped
            PoseSample p;
            b.TrySample(50.0, out p);
            Assert.Equal(2f, p.Body.X, 3);
            Assert.Equal(2, b.Count);
        }

        [Fact]
        public void Sender_restart_resets_the_timeline()
        {
            var b = new InterpolationBuffer { Delay = 0.1 };
            for (int i = 0; i < 8; i++) b.Add(S(600.0 + i * 0.1, 1.6f), 1000.0 + i * 0.1);
            // the sender's process restarts: its clock begins again near 0, the player is elsewhere
            for (int i = 0; i < 45; i++) b.Add(S(5.0 + i * 0.1, 10f + i * 0.1f), 1010.0 + i * 0.1);
            PoseSample p;
            Assert.True(b.TrySample(1014.5, out p));
            Assert.InRange(p.Body.X, 14.0f, 14.5f);
            Assert.True(p.Time < 100.0);
            Assert.Equal(8, b.Count);
        }

        [Fact]
        public void Empty_buffer_has_no_pose()
        {
            PoseSample p;
            Assert.False(new InterpolationBuffer().TrySample(1, out p));
        }

        [Fact]
        public void Capacity_is_bounded()
        {
            var b = new InterpolationBuffer { Capacity = 3 };
            for (int i = 0; i < 10; i++) b.Add(S(i, i), i);
            Assert.Equal(3, b.Count);
        }
    }
}
