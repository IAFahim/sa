using System;
using SA.Motion.Numerics;

namespace SA.Animation
{
    public static class GroundedRecoveryAnchor
    {
        public static bool TryFit(Float3 currentRootWorld, Float3 settledPelvisWorld, Float3 settledHeadingWorld,
            Float3 clipPelvisModel, Float3 clipHeadingModel, float supportY, float maxRootMove,
            float maxPelvisHeightError, out RigidPose root)
        {
            root = RigidPose.Identity;
            if (!currentRootWorld.IsFinite || !settledPelvisWorld.IsFinite || !clipPelvisModel.IsFinite
                || !UsableHeading(settledHeadingWorld) || !UsableHeading(clipHeadingModel) || !Scalar.IsFinite(supportY)
                || !Scalar.IsFinite(maxRootMove) || maxRootMove < 0f
                || !Scalar.IsFinite(maxPelvisHeightError) || maxPelvisHeightError < 0f)
                return false;

            double cross = (double)clipHeadingModel.Z * settledHeadingWorld.X - (double)clipHeadingModel.X * settledHeadingWorld.Z;
            double dot = (double)clipHeadingModel.X * settledHeadingWorld.X + (double)clipHeadingModel.Z * settledHeadingWorld.Z;
            double half = Math.Atan2(cross, dot) * 0.5;
            var yaw = cross == 0 && dot < 0 ? new Quaternion(0f, 1f, 0f, 0f)
                : new Quaternion(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half));
            var offset = Quaternion.Rotate(Quaternion.Normalize(yaw), clipPelvisModel);
            var position = new Float3(settledPelvisWorld.X - offset.X, supportY, settledPelvisWorld.Z - offset.Z);
            var pelvis = position + offset;
            if (!pelvis.IsFinite || !Matches(pelvis.X, settledPelvisWorld.X) || !Matches(pelvis.Z, settledPelvisWorld.Z)
                || Math.Abs((double)pelvis.Y - settledPelvisWorld.Y) > maxPelvisHeightError)
                return false;
            double dx = (double)position.X - currentRootWorld.X;
            double dy = (double)position.Y - currentRootWorld.Y;
            double dz = (double)position.Z - currentRootWorld.Z;
            if (dx * dx + dy * dy + dz * dz > (double)maxRootMove * maxRootMove)
                return false;
            root = new RigidPose(position, yaw);
            return true;
        }

        static bool UsableHeading(Float3 h)
        {
            double planar = (double)h.X * h.X + (double)h.Z * h.Z;
            return h.IsFinite && planar > 1e-12 * Math.Max(1.0, planar + (double)h.Y * h.Y);
        }

        static bool Matches(float fitted, float target) =>
            Math.Abs((double)fitted - target) <= Scalar.MagnitudeEpsilon * Math.Max(1.0, Math.Abs((double)target));
    }
}
