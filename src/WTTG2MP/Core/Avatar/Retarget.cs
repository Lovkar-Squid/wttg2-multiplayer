using System;
using WTTG2MP.Core.Interp;

namespace WTTG2MP.Core.Avatar
{
    /// <summary>
    /// The math that lets one rig's animation drive another rig whose bones have other local axes (decisions R85). All
    /// rotations are "global" in the model's own root frame (+Z forward, +Y up, +X right), so the result does not depend on
    /// where either model stands. A bone keeps its own rest position; only rotations are carried over.
    /// </summary>
    public static class Retarget
    {
        /// <summary>
        /// The target bone's posed rotation: the source bone's change from its rest rotation, applied to the target's rest
        /// rotation (Pt = Ps * Gs^-1 * Gt). Two rigs bound in the same rest shape then strike the same pose even when their
        /// bones' local axes differ.
        /// </summary>
        public static Quat MapGlobal(Quat sourcePosed, Quat sourceRest, Quat targetRest)
        {
            return (sourcePosed * sourceRest.Inverse() * targetRest).Normalized();
        }

        /// <summary>A child's local rotation from its own and its parent's global rotations.</summary>
        public static Quat ToLocal(Quat parentGlobal, Quat global)
        {
            return (parentGlobal.Inverse() * global).Normalized();
        }

        /// <summary>
        /// <paramref name="global"/> turned so that the bone's direction (<paramref name="localDir"/>, in the bone's own axes)
        /// points along <paramref name="desired"/> (root frame), by the shortest turn (the bone's twist stays).
        /// </summary>
        public static Quat Aim(Quat global, Vec3 localDir, Vec3 desired)
        {
            Vec3 now = global.Rotate(localDir);
            return (Quat.FromTo(now, desired) * global).Normalized();
        }

        /// <summary>
        /// Two-bone IK: the knee (or elbow) for a hip at <paramref name="hip"/> and a foot at <paramref name="foot"/>, with
        /// bone lengths <paramref name="upper"/> and <paramref name="lower"/>, bending towards <paramref name="bendDir"/>. A foot
        /// out of reach is pulled in along the line (the leg is straight).
        /// </summary>
        public static Vec3 Knee(Vec3 hip, Vec3 foot, float upper, float lower, Vec3 bendDir)
        {
            Vec3 d = foot - hip;
            float len = d.Length();
            if (len < 1e-4f) return hip + bendDir.Normalized() * upper;
            Vec3 axis = d * (1f / len);
            float reach = Math.Min(len, (upper + lower) * 0.9999f);
            reach = Math.Max(reach, Math.Abs(upper - lower) + 1e-4f);
            // distance from the hip along the axis to the knee's foot point, and the knee's height off the axis
            float a = (upper * upper - lower * lower + reach * reach) / (2f * reach);
            float h = (float)Math.Sqrt(Math.Max(0f, upper * upper - a * a));
            Vec3 side = bendDir - axis * Vec3.Dot(bendDir, axis);
            if (side.Length() < 1e-4f) side = new Vec3(0f, 0f, 1f) - axis * axis.Z;
            return hip + axis * a + side.Normalized() * h;
        }
    }
}
