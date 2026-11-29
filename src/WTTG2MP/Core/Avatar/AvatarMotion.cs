using System;
using WTTG2MP.Core.Interp;

namespace WTTG2MP.Core.Avatar
{
    /// <summary>The body's pose family: standing (idle, walking, running, ducking, leaning), seated, or not shown.</summary>
    public enum BodyPose : byte { Stand, Sit, Hidden }

    /// <summary>What the arms do on top of the clips.</summary>
    public enum ArmPose : byte { Natural, Typing, Desk, Brace }

    /// <summary>One interpolated network pose of the other player (the fields of AvatarState the body needs).</summary>
    public struct MotionInput
    {
        /// <summary>The roam controller's root (capsule centre).</summary>
        public Vec3 Body;
        /// <summary>The main camera (the eyes).</summary>
        public Vec3 Head;
        /// <summary>The camera's world yaw and pitch (degrees; pitch down positive, as Unity's Euler x).</summary>
        public float Yaw, Pitch;
        public byte PlayerState;
        public byte ControllerState;
    }

    /// <summary>The pose the model shows this frame (decisions R85).</summary>
    public struct MotionPose
    {
        public BodyPose Pose;
        /// <summary>Clip weights, summing to 1.</summary>
        public float Idle, Walk, Run;
        /// <summary>Horizontal speed in metres per second (the walk and run clips' playback rate follows it).</summary>
        public float Speed;
        /// <summary>Moving away from where the player looks: the walk plays in reverse with the body facing the look.</summary>
        public bool Backwards;
        /// <summary>World yaw of the body (degrees, 0..360).</summary>
        public float BodyYaw;
        /// <summary>The head's turn and tilt relative to the body (degrees; pitch down positive).</summary>
        public float HeadYaw, HeadPitch;
        /// <summary>0 standing .. 1 fully ducked.</summary>
        public float Crouch;
        /// <summary>The spine's bend (degrees): to the body's right, and forward.</summary>
        public float LeanSide, LeanForward;
        public ArmPose Arms;
    }

    /// <summary>
    /// Maps the mirrored player state and the interpolated movement to a body pose (decisions R85): idle, walk and run weights
    /// from the controller state and the measured speed, the body's facing (it follows the walking direction, the head
    /// follows the look within the neck's range), duck depth from the eye height, leaning from the eyes' offset over the feet,
    /// seated poses from the player state. Everything is smoothed, so 10-15 Hz network samples become a steady body. Pure
    /// logic: unit-tested without the game.
    /// </summary>
    public sealed class AvatarMotion
    {
        // the game's enums (PLAYER_STATE, GAME_CONTROLLER_STATE); the plugin's hook audit compares each with the installed
        // game at start-up (Game HookTargets.EnumValue), and a mismatch makes the other player the primitive ghost
        public const byte StateDesk = 2, StateComputer = 3, StatePeeping = 7, StateHiding = 8, StateBrace = 11;
        public const byte CtrlIdle = 1, CtrlWalking = 2, CtrlRunning = 3, CtrlDucking = 4;

        public const float MovingSpeed = 0.25f;
        public const float RunSpeed = 3.6f;
        public const float NeckYaw = 75f;
        public const float SeatedNeckYaw = 70f;
        public const float PitchUp = -50f, PitchDown = 60f;
        public const float DuckDrop = 0.6f;
        public const float MaxLeanSide = 30f, MaxLeanForward = 35f;
        /// <summary>Hips to eyes, the lever a head offset bends the spine with.</summary>
        public const float TorsoLever = 0.75f;
        /// <summary>A body this far from the last sample has teleported: no velocity from that step.</summary>
        public const float TeleportDistance = 3f;

        readonly float feetBelowRoot;
        readonly float standEye;
        bool started;
        Vec3 lastBody;
        float vx, vz;
        float bodyYaw;
        float idle = 1f, walk, run;
        float crouch;
        float leanSide, leanForward;
        float sitYaw = float.NaN;

        /// <param name="feetBelowRoot">Feet below the controller root (half the capsule).</param>
        /// <param name="standEye">The standing camera height above the feet.</param>
        public AvatarMotion(float feetBelowRoot, float standEye)
        {
            this.feetBelowRoot = feetBelowRoot;
            this.standEye = standEye;
        }

        public float StandEye { get { return standEye; } }
        public float FeetBelowRoot { get { return feetBelowRoot; } }

        public static BodyPose PoseFor(byte playerState)
        {
            if (playerState == StateHiding) return BodyPose.Hidden;
            if (playerState == StateDesk || playerState == StateComputer) return BodyPose.Sit;
            return BodyPose.Stand;
        }

        public static ArmPose ArmsFor(byte playerState)
        {
            if (playerState == StateComputer) return ArmPose.Typing;
            if (playerState == StateDesk) return ArmPose.Desk;
            if (playerState == StateBrace) return ArmPose.Brace;
            return ArmPose.Natural;
        }

        /// <summary>The gait a standing body moves in: idle below <see cref="MovingSpeed"/>, run when the game says so or fast.</summary>
        public static void GaitTarget(byte controllerState, float speed, out float idleW, out float walkW, out float runW)
        {
            idleW = walkW = runW = 0f;
            if (speed < MovingSpeed) idleW = 1f;
            else if (controllerState == CtrlRunning || speed >= RunSpeed) runW = 1f;
            else walkW = 1f;
        }

        /// <summary>
        /// The body yaw a walking body takes: the walking direction, or its opposite when walking backwards (more than
        /// 110 degrees away from the look), so the legs never walk sideways for long.
        /// </summary>
        public static float WalkingYaw(float lookYaw, float moveYaw, out bool backwards)
        {
            float d = Angles.Wrap180(moveYaw - lookYaw);
            backwards = Math.Abs(d) > 110f;
            return Wrap360(backwards ? moveYaw + 180f : moveYaw);
        }

        /// <summary>Duck depth from the eye height over the feet.</summary>
        public static float CrouchFrom(float eyeAboveFeet, float standEye)
        {
            return Clamp01((standEye - eyeAboveFeet) / DuckDrop);
        }

        /// <summary>The spine bend that brings the eyes <paramref name="offset"/> metres off the hips' vertical.</summary>
        public static float LeanAngle(float offset, float deadZone, float max)
        {
            float o = Math.Abs(offset) <= deadZone ? 0f : offset - Math.Sign(offset) * deadZone;
            float a = (float)(Math.Atan2(o, TorsoLever) * 180.0 / Math.PI);
            return Math.Max(-max, Math.Min(max, a));
        }

        public void Reset()
        {
            started = false;
            vx = vz = 0f;
            idle = 1f;
            walk = run = 0f;
            crouch = leanSide = leanForward = 0f;
            sitYaw = float.NaN;
        }

        /// <summary>Advances the smoothing by <paramref name="dt"/> seconds with the newest interpolated sample.</summary>
        public MotionPose Step(MotionInput m, float dt)
        {
            var p = new MotionPose { Pose = PoseFor(m.PlayerState), Arms = ArmsFor(m.PlayerState) };
            dt = Math.Max(1e-4f, Math.Min(dt, 0.25f));
            if (!started)
            {
                started = true;
                lastBody = m.Body;
                bodyYaw = Wrap360(m.Yaw);
            }

            // velocity, smoothed (a teleport or a seated body has none)
            float dx = m.Body.X - lastBody.X, dz = m.Body.Z - lastBody.Z;
            bool jump = Vec3.Distance(m.Body, lastBody) > TeleportDistance;
            lastBody = m.Body;
            float k = 1f - (float)Math.Exp(-dt / 0.12f);
            if (jump || p.Pose != BodyPose.Stand)
            {
                vx = vz = 0f;
            }
            else
            {
                vx += (dx / dt - vx) * k;
                vz += (dz / dt - vz) * k;
            }
            float speed = (float)Math.Sqrt(vx * vx + vz * vz);
            p.Speed = speed;

            if (p.Pose == BodyPose.Hidden) return Fill(p);

            // gait weights
            float ti, tw, tr;
            if (p.Pose == BodyPose.Sit) { ti = 1f; tw = tr = 0f; }
            else GaitTarget(m.ControllerState, speed, out ti, out tw, out tr);
            float kg = 1f - (float)Math.Exp(-dt / 0.18f);
            idle += (ti - idle) * kg;
            walk += (tw - walk) * kg;
            run += (tr - run) * kg;
            float sum = idle + walk + run;
            if (sum > 1e-4f) { idle /= sum; walk /= sum; run /= sum; }

            // facing
            float desired = bodyYaw;
            float turnRate = 360f;
            if (p.Pose == BodyPose.Sit)
            {
                if (float.IsNaN(sitYaw)) sitYaw = Wrap360(m.Yaw); // the desk view looks at the desk when the player sits down
                desired = sitYaw;
                turnRate = 720f;
            }
            else
            {
                sitYaw = float.NaN;
                if (speed >= MovingSpeed)
                {
                    float moveYaw = (float)(Math.Atan2(vx, vz) * 180.0 / Math.PI);
                    bool back;
                    desired = WalkingYaw(m.Yaw, moveYaw, out back);
                    p.Backwards = back;
                    turnRate = 540f;
                }
                else if (Math.Abs(Angles.Wrap180(m.Yaw - bodyYaw)) > 50f)
                {
                    desired = Wrap360(m.Yaw);
                }
            }
            float turn = Angles.Wrap180(desired - bodyYaw);
            float maxTurn = turnRate * dt;
            bodyYaw = Wrap360(bodyYaw + Math.Max(-maxTurn, Math.Min(maxTurn, turn)));
            p.BodyYaw = bodyYaw;
            float neck = p.Pose == BodyPose.Sit ? SeatedNeckYaw : NeckYaw;
            p.HeadYaw = Math.Max(-neck, Math.Min(neck, Angles.Wrap180(m.Yaw - bodyYaw)));
            p.HeadPitch = Math.Max(PitchUp, Math.Min(PitchDown, Angles.Wrap180(m.Pitch)));

            // ducking and leaning (standing only; walking shakes the head over the feet, so it fades the lean out)
            float tc = 0f, tls = 0f, tlf = 0f;
            if (p.Pose == BodyPose.Stand)
            {
                float eye = m.Head.Y - (m.Body.Y - feetBelowRoot);
                tc = CrouchFrom(eye, standEye);
                double yr = bodyYaw * Math.PI / 180.0;
                float ox = m.Head.X - m.Body.X, oz = m.Head.Z - m.Body.Z;
                float side = (float)(ox * Math.Cos(yr) - oz * Math.Sin(yr));
                float fwd = (float)(ox * Math.Sin(yr) + oz * Math.Cos(yr));
                float still = 1f - Clamp01(walk + run);
                tls = LeanAngle(side, 0.05f, MaxLeanSide) * still;
                tlf = Math.Max(-15f, LeanAngle(fwd, 0.12f, MaxLeanForward)) * still;
            }
            float kc = 1f - (float)Math.Exp(-dt / 0.1f);
            crouch += (tc - crouch) * kc;
            leanSide += (tls - leanSide) * kc;
            leanForward += (tlf - leanForward) * kc;
            p.Crouch = crouch;
            p.LeanSide = leanSide;
            p.LeanForward = leanForward;
            return Fill(p);
        }

        MotionPose Fill(MotionPose p)
        {
            p.Idle = idle;
            p.Walk = walk;
            p.Run = run;
            p.BodyYaw = bodyYaw;
            p.Crouch = crouch;
            return p;
        }

        static float Clamp01(float v) { return v < 0f ? 0f : v > 1f ? 1f : v; }

        static float Wrap360(float d)
        {
            d %= 360f;
            return d < 0f ? d + 360f : d;
        }
    }
}
