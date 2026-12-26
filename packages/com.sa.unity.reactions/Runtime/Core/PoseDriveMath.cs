using SA.Motion.Mechanics;
using SA.Motion.Unity;
using Unity.Mathematics;

namespace SA.Reactions
{
    public struct DriveBody
    {
        public quaternion Orientation;
        public quaternion InertiaOrientation;
        public float3 InverseInertia;
        public float3 AngularVelocity;

        public static DriveBody Static(quaternion orientation) => new DriveBody
        {
            Orientation = orientation,
            InertiaOrientation = quaternion.identity
        };
    }

    public static class PoseDriveMath
    {
        public static float3x3 InverseInertiaWorld(in DriveBody body)
        {
            var inverse = PoseDriveImpulse.InverseInertiaWorld(Snapshot(body));
            return new float3x3(Conversions.ToUnity(inverse.C0), Conversions.ToUnity(inverse.C1), Conversions.ToUnity(inverse.C2));
        }

        public static float3 Error(in DriveBody parent, in DriveBody child, in PoseDrive drive)
        {
            var jointParent = math.mul(parent.Orientation, drive.ParentJoint);
            var jointChild = math.mul(child.Orientation, drive.ChildJoint);
            var relative = math.mul(math.inverse(jointParent), jointChild);
            var local = Conversions.ToUnity(RotationError.Between(Conversions.ToMotion(relative), Conversions.ToMotion(drive.Target)));
            return math.rotate(jointParent, local);
        }

        public static float3 Impulse(in DriveBody parent, in DriveBody child, in PoseDrive drive, float timestep, out float3 error, out bool singular)
        {
            error = Error(parent, child, drive);
            return Conversions.ToUnity(PoseDriveImpulse.Compute(Snapshot(parent), Snapshot(child), Conversions.ToMotion(error),
                drive.Frequency, drive.DampingRatio, math.saturate(drive.Strength), math.max(0f, drive.MaxTorque), timestep, out singular));
        }

        static AngularBodySnapshot Snapshot(in DriveBody body)
        {
            var rotation = new float3x3(body.InertiaOrientation);
            var basis = new Float3x3(Conversions.ToMotion(rotation.c0), Conversions.ToMotion(rotation.c1), Conversions.ToMotion(rotation.c2));
            return new AngularBodySnapshot(basis, Conversions.ToMotion(body.InverseInertia), Conversions.ToMotion(body.AngularVelocity));
        }
    }
}
