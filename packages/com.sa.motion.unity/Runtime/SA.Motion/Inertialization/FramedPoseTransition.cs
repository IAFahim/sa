using SA.Motion.Mechanics;
using SA.Motion.Numerics;

namespace SA.Motion.Inertialization
{
    public static class FramedPoseTransition
    {
        public static Pose Apply(ref PoseTransition transition, in Pose destination, float elapsed,
            in Float3x3 parentAtSwitch, in Float3x3 parentNow)
        {
            var output = PoseTransition.Apply(ref transition, destination, elapsed);
            var rigOffset = ToRig(parentAtSwitch, output.Position - destination.Position);
            output.Position = destination.Position + ToParent(parentNow, rigOffset);
            return output;
        }

        public static Pose RigOffset(ref PoseTransition transition, float elapsed, in Float3x3 parentAtSwitch)
        {
            var added = PoseTransition.Apply(ref transition, Pose.Identity, elapsed);
            added.Position = ToRig(parentAtSwitch, added.Position);
            return added;
        }

        public static Float3 ToParent(in Float3x3 parent, Float3 rigOffset)
        {
            if (!(Scalar.Abs(parent.Determinant()) > 1e-12f))
                return rigOffset;
            var local = parent.MultiplyInverse(rigOffset);
            return local.IsFinite ? local : rigOffset;
        }

        static Float3 ToRig(in Float3x3 frame, Float3 localOffset) =>
            (Zero(frame.C0) && Zero(frame.C1) && Zero(frame.C2) ? Float3x3.Identity : frame).Multiply(localOffset);

        static bool Zero(Float3 value) => value.X == 0f && value.Y == 0f && value.Z == 0f;
    }
}
