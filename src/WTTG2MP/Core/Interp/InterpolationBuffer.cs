using System.Collections.Generic;

namespace WTTG2MP.Core.Interp
{
    public struct PoseSample
    {
        /// <summary>Sender time in seconds.</summary>
        public double Time;
        public Vec3 Body;
        public Vec3 Head;
        public float Yaw;
        public float Pitch;
        public byte Location;
        public byte PlayerState;
        public byte ControllerState;
        public bool FlashlightOn;
    }

    /// <summary>
    /// Renders a remote pose about <see cref="Delay"/> seconds in the past, linearly interpolated between the two
    /// samples around the render time (yaw along the shortest arc). Teleports (a jump of more than
    /// <see cref="SnapDistance"/> or a move into/out of the dead drop) are not interpolated: the pose switches at the
    /// later sample's time. Sender clocks are mapped to the local clock with a slowly adapting offset.
    /// </summary>
    public sealed class InterpolationBuffer
    {
        public const byte LocationDeadDrop = 13;     // PLAYER_LOCATION.DEAD_DROP
        public const byte LocationDeadDropRoom = 15; // PLAYER_LOCATION.DEAD_DROP_ROOM

        public double Delay = 0.1;
        public float SnapDistance = 3f;
        public int Capacity = 8;

        readonly List<PoseSample> samples = new List<PoseSample>();
        bool haveOffset;
        double offset; // local = sender + offset

        public int Count { get { return samples.Count; } }

        public void Clear()
        {
            samples.Clear();
            haveOffset = false;
        }

        /// <summary>A sample this much older than the newest one means the sender's clock started again.</summary>
        public double RestartThreshold = 1.0;

        /// <summary>
        /// Adds a sample received at local time <paramref name="localNow"/>. Out-of-order samples are dropped; a
        /// sample more than <see cref="RestartThreshold"/> seconds older than the newest one is a restarted sender
        /// and starts a new timeline.
        /// </summary>
        public void Add(PoseSample s, double localNow)
        {
            if (samples.Count > 0 && s.Time < samples[samples.Count - 1].Time - RestartThreshold) Clear();

            double o = localNow - s.Time;
            if (!haveOffset)
            {
                offset = o;
                haveOffset = true;
            }
            else if (o < offset)
            {
                offset = o; // a faster packet: less queueing delay than assumed
            }
            else
            {
                offset += (o - offset) * 0.02; // drift slowly towards later arrivals (clock drift, route change)
            }

            if (samples.Count > 0 && s.Time <= samples[samples.Count - 1].Time) return;
            samples.Add(s);
            while (samples.Count > Capacity) samples.RemoveAt(0);
        }

        public static bool IsTeleport(PoseSample a, PoseSample b, float snapDistance)
        {
            if (Vec3.Distance(a.Body, b.Body) > snapDistance) return true;
            bool aDrop = a.Location == LocationDeadDrop || a.Location == LocationDeadDropRoom;
            bool bDrop = b.Location == LocationDeadDrop || b.Location == LocationDeadDropRoom;
            return aDrop != bDrop;
        }

        /// <summary>Pose to show at local time <paramref name="localNow"/>; false while no sample has arrived.</summary>
        public bool TrySample(double localNow, out PoseSample pose)
        {
            pose = default(PoseSample);
            if (samples.Count == 0) return false;
            double t = localNow - offset - Delay; // render time on the sender's clock

            if (t <= samples[0].Time)
            {
                pose = samples[0];
                return true;
            }
            for (int i = 0; i < samples.Count - 1; i++)
            {
                PoseSample a = samples[i];
                PoseSample b = samples[i + 1];
                if (t > b.Time) continue;
                if (IsTeleport(a, b, SnapDistance))
                {
                    pose = t >= b.Time ? b : a; // switch when the render time reaches b
                    return true;
                }
                float f = (float)((t - a.Time) / (b.Time - a.Time));
                pose = Blend(a, b, f);
                return true;
            }
            pose = samples[samples.Count - 1]; // no newer data: hold the last pose
            return true;
        }

        static PoseSample Blend(PoseSample a, PoseSample b, float f)
        {
            PoseSample p = f < 0.5f ? a : b; // discrete fields from the nearer sample
            p.Time = a.Time + (b.Time - a.Time) * f;
            p.Body = Vec3.Lerp(a.Body, b.Body, f);
            p.Head = Vec3.Lerp(a.Head, b.Head, f);
            p.Yaw = Angles.LerpDegrees(a.Yaw, b.Yaw, f);
            p.Pitch = Angles.Wrap180(a.Pitch) + (Angles.Wrap180(b.Pitch) - Angles.Wrap180(a.Pitch)) * f;
            return p;
        }
    }
}
