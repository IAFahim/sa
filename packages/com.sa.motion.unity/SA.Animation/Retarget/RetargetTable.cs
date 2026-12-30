using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SA.Motion.Numerics;

namespace SA.Animation
{
    public enum RetargetRowMode : byte { Static, ModelMapped, FastLocal }

    [StructLayout(LayoutKind.Sequential)]
    public readonly struct RetargetRow
    {
        public readonly int Parent;
        public readonly int Source;
        public readonly RetargetRowMode Mode;
        public readonly Pose Calibration;
        public readonly Quaternion Correction;
        public readonly Quaternion PreRotation;

        public RetargetRow(int parent, int source, RetargetRowMode mode, Pose calibration, Quaternion correction, Quaternion preRotation)
        { Parent = parent; Source = source; Mode = mode; Calibration = calibration; Correction = correction; PreRotation = preRotation; }
    }

    [StructLayout(LayoutKind.Sequential)]
    public readonly struct RetargetGeometry
    {
        public readonly AssetId Target;
        public readonly Float3 HipReference;
        public readonly float HeightRatio;

        public RetargetGeometry(AssetId target, Float3 hipReference, float heightRatio)
        { Target = target; HipReference = hipReference; HeightRatio = heightRatio; }
    }

    [StructLayout(LayoutKind.Sequential)]
    public readonly struct RetargetBinding
    {
        public readonly AssetId Family;
        public readonly AssetId Target;
        public readonly int SourceHips;
        public readonly int TargetHips;
        public readonly float HeightRatio;
        public readonly Float3 SourceHipReference;
        public readonly Float3 TargetHipReference;

        public RetargetBinding(AssetId family, AssetId target, int sourceHips, int targetHips, float heightRatio, Float3 sourceHipReference, Float3 targetHipReference)
        { Family = family; Target = target; SourceHips = sourceHips; TargetHips = targetHips; HeightRatio = heightRatio; SourceHipReference = sourceHipReference; TargetHipReference = targetHipReference; }
    }

    public static class RetargetTable
    {
        public static AnimationError Compile(AssetId family, AssetId target, ReadOnlySpan<int> canonicalParents, ReadOnlySpan<Pose> canonicalReference,
            ReadOnlySpan<int> targetParents, ReadOnlySpan<Pose> targetCalibration, ReadOnlySpan<int> sourceMap,
            int sourceHips, int targetHips, float heightRatio, Span<RigidPose> modelScratch, Span<RetargetRow> rows, out RetargetBinding binding)
        {
            binding = default;
            var sourceCount = canonicalParents.Length;
            var count = targetParents.Length;
            if (family.IsEmpty || target.IsEmpty || sourceCount == 0 || sourceCount > SampleLocator.MaxBones || count == 0 || count > SampleLocator.MaxBones
                || canonicalReference.Length != sourceCount || targetCalibration.Length != count || sourceMap.Length != count
                || rows.Length < count || modelScratch.Length < sourceCount + count || !Scalar.IsFinite(heightRatio) || heightRatio <= 0f
                || canonicalParents[0] != -1 || targetParents[0] != -1 || sourceMap[0] != 0
                || !Root(canonicalReference[0]) || !Root(targetCalibration[0])
                || (sourceHips == -1 ? targetHips != -1 : sourceHips <= 0 || sourceHips >= sourceCount || targetHips <= 0 || targetHips >= count))
                return AnimationError.InvalidTable;
            var sourceModels = modelScratch.Slice(0, sourceCount);
            var targetModels = modelScratch.Slice(sourceCount, count);
            if (RigidMath.Model(canonicalParents, canonicalReference, sourceModels) != AnimationError.None
                || RigidMath.Model(targetParents, targetCalibration, targetModels) != AnimationError.None)
                return AnimationError.InvalidTable;
            for (var i = 1; i < sourceCount; i++)
                if (canonicalParents[i] < 0)
                    return AnimationError.InvalidTable;
            Span<ulong> seen = stackalloc ulong[(sourceCount + 63) >> 6];
            seen.Clear();
            for (var i = 1; i < count; i++)
            {
                var source = sourceMap[i];
                if (targetParents[i] < 0 || source < -1 || source == 0 || source >= sourceCount)
                    return AnimationError.InvalidTable;
                if (source < 0)
                    continue;
                ref var word = ref seen[source >> 6];
                var bit = 1UL << (source & 63);
                if ((word & bit) != 0)
                    return AnimationError.InvalidTable;
                word |= bit;
                var ancestor = targetParents[i];
                while (ancestor > 0 && sourceMap[ancestor] < 0)
                    ancestor = targetParents[ancestor];
                var required = sourceMap[ancestor];
                var parent = canonicalParents[source];
                while (parent > 0 && parent != required)
                    parent = canonicalParents[parent];
                if (parent != required)
                    return AnimationError.InvalidTable;
            }
            if (sourceHips >= 0 && sourceMap[targetHips] != sourceHips)
                return AnimationError.InvalidTable;
            for (var i = 0; i < count; i++)
            {
                var source = sourceMap[i];
                var parent = targetParents[i];
                var correction = source < 0 ? Quaternion.Identity : Quaternion.Normalize(Quaternion.Multiply(
                    Quaternion.InverseUnit(sourceModels[source].Rotation), targetModels[i].Rotation));
                var mode = source < 0 ? RetargetRowMode.Static : RetargetRowMode.ModelMapped;
                var pre = Quaternion.Identity;
                if (i > 0 && source >= 0 && sourceMap[parent] == canonicalParents[source])
                {
                    mode = RetargetRowMode.FastLocal;
                    pre = Quaternion.Normalize(Quaternion.Multiply(Quaternion.InverseUnit(targetModels[parent].Rotation), sourceModels[canonicalParents[source]].Rotation));
                }
                rows[i] = new RetargetRow(parent, source, mode, targetCalibration[i], correction, pre);
            }
            binding = new RetargetBinding(family, target, sourceHips, targetHips, heightRatio,
                sourceHips < 0 ? Float3.Zero : sourceModels[sourceHips].Position,
                targetHips < 0 ? Float3.Zero : targetModels[targetHips].Position);
            return AnimationError.None;
        }

        public static AnimationError Apply(AssetId clipFamily, in RetargetBinding binding, ReadOnlySpan<int> canonicalParents, ReadOnlySpan<Pose> canonicalLocal,
            ReadOnlySpan<RetargetRow> rows, Span<RigidPose> canonicalModel, Span<RigidPose> targetModel, Span<Pose> targetLocal) =>
            Evaluate(clipFamily, binding, canonicalParents, canonicalLocal, rows, ReadOnlySpan<Float3>.Empty, canonicalModel, targetModel, targetLocal, false);

        public static AnimationError ApplyWithTranslations(AssetId clipFamily, in RetargetBinding binding, ReadOnlySpan<int> canonicalParents,
            ReadOnlySpan<Pose> canonicalLocal, ReadOnlySpan<Pose> canonicalReference, ReadOnlySpan<RetargetRow> rows,
            Span<RigidPose> canonicalModel, Span<RigidPose> targetModel, Span<Pose> targetLocal)
        {
            var result = Apply(clipFamily, binding, canonicalParents, canonicalLocal, rows, canonicalModel, targetModel, targetLocal);
            if (result == AnimationError.None)
                ApplyTranslations(rows, binding, canonicalParents, canonicalLocal, canonicalReference, canonicalModel, targetModel, targetLocal);
            return result;
        }

        public static Float3 ToCanonicalTranslation(in Quaternion targetParent, in Quaternion canonicalParent, in Float3 targetOffset, float heightRatio)
        {
            if (!Scalar.IsFinite(heightRatio) || heightRatio <= 0f || !targetOffset.IsFinite)
                return Float3.Zero;
            var world = Quaternion.Rotate(Quaternion.Normalize(targetParent), targetOffset);
            var local = Quaternion.Rotate(Quaternion.InverseUnit(Quaternion.Normalize(canonicalParent)), world) * (1f / heightRatio);
            return local.IsFinite ? local : Float3.Zero;
        }

        public static Float3 ToTargetTranslation(in Quaternion targetParent, in Quaternion canonicalParent, in Float3 canonicalOffset, float heightRatio)
        {
            if (!Scalar.IsFinite(heightRatio) || heightRatio <= 0f || !canonicalOffset.IsFinite)
                return Float3.Zero;
            var world = Quaternion.Rotate(Quaternion.Normalize(canonicalParent), canonicalOffset) * heightRatio;
            var local = Quaternion.Rotate(Quaternion.InverseUnit(Quaternion.Normalize(targetParent)), world);
            return local.IsFinite ? local : Float3.Zero;
        }

        public static void ApplyTranslations(ReadOnlySpan<RetargetRow> rows, in RetargetBinding binding, ReadOnlySpan<int> canonicalParents,
            ReadOnlySpan<Pose> canonicalLocal, ReadOnlySpan<Pose> canonicalReference, ReadOnlySpan<RigidPose> canonicalModel,
            ReadOnlySpan<RigidPose> targetModel, Span<Pose> targetLocal)
        {
            var count = Math.Min(rows.Length, Math.Min(targetModel.Length, targetLocal.Length));
            var canonicalCount = Math.Min(canonicalParents.Length, Math.Min(canonicalLocal.Length, Math.Min(canonicalReference.Length, canonicalModel.Length)));
            var hips = binding.TargetHips;
            var hipParent = hips > 0 && hips < count ? rows[hips].Parent : -1;
            var correction = hipParent > 0 && hipParent < hips
                ? HipAncestorCorrection(hipParent, rows, binding, canonicalParents, canonicalLocal, canonicalReference,
                    canonicalModel, targetModel, targetLocal, count, canonicalCount)
                : Float3.Zero;
            for (var i = 1; i < count; i++)
                if (TryNonHipTranslation(i, rows[i], binding, canonicalParents, canonicalLocal, canonicalReference,
                    canonicalModel, targetModel, count, canonicalCount, out var translation))
                    targetLocal[i].Position = targetLocal[i].Position + translation;
            if (correction.X != 0f || correction.Y != 0f || correction.Z != 0f)
            {
                var position = targetLocal[hips].Position - correction;
                if (position.IsFinite) targetLocal[hips].Position = position;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool TryNonHipTranslation(int bone, in RetargetRow row, in RetargetBinding binding, ReadOnlySpan<int> canonicalParents,
            ReadOnlySpan<Pose> canonicalLocal, ReadOnlySpan<Pose> canonicalReference, ReadOnlySpan<RigidPose> canonicalModel,
            ReadOnlySpan<RigidPose> targetModel, int count, int canonicalCount, out Float3 translation)
        {
            translation = Float3.Zero;
            var source = row.Source;
            if (source <= 0 || source >= canonicalCount || bone == binding.TargetHips || source == binding.SourceHips)
                return false;
            var offset = canonicalLocal[source].Position - canonicalReference[source].Position;
            if (!offset.IsFinite || offset.LengthSquared <= 1e-14f)
                return false;
            var canonicalParentIndex = canonicalParents[source];
            if (canonicalParentIndex >= canonicalModel.Length)
                return false;
            var canonicalParent = canonicalParentIndex < 0 ? Quaternion.Identity : canonicalModel[canonicalParentIndex].Rotation;
            var targetParent = row.Parent < 0 || row.Parent >= count ? Quaternion.Identity : targetModel[row.Parent].Rotation;
            translation = ToTargetTranslation(targetParent, canonicalParent, offset, binding.HeightRatio);
            return true;
        }

        static Float3 HipAncestorCorrection(int hipParent, ReadOnlySpan<RetargetRow> rows, in RetargetBinding binding,
            ReadOnlySpan<int> canonicalParents, ReadOnlySpan<Pose> canonicalLocal, ReadOnlySpan<Pose> canonicalReference,
            ReadOnlySpan<RigidPose> canonicalModel, ReadOnlySpan<RigidPose> targetModel, ReadOnlySpan<Pose> targetLocal,
            int count, int canonicalCount)
        {
            var shift = Float3.Zero;
            for (var ancestor = hipParent; ancestor > 0; ancestor = rows[ancestor].Parent)
            {
                ref readonly var row = ref rows[ancestor];
                if (row.Parent < 0 || row.Parent >= ancestor)
                    return Float3.Zero;
                if (!TryNonHipTranslation(ancestor, row, binding, canonicalParents, canonicalLocal, canonicalReference,
                    canonicalModel, targetModel, count, canonicalCount, out var translation))
                    continue;
                var before = targetLocal[ancestor].Position;
                var delta = (before + translation) - before;
                shift += Quaternion.Rotate(Quaternion.Normalize(targetModel[row.Parent].Rotation), delta);
            }
            if (!shift.IsFinite || (shift.X == 0f && shift.Y == 0f && shift.Z == 0f))
                return Float3.Zero;
            var correction = Quaternion.Rotate(Quaternion.InverseUnit(Quaternion.Normalize(targetModel[hipParent].Rotation)), shift);
            return correction.IsFinite ? correction : Float3.Zero;
        }

        public static AnimationError ApplyReference(AssetId clipFamily, in RetargetBinding binding, ReadOnlySpan<int> canonicalParents, ReadOnlySpan<Pose> canonicalLocal,
            ReadOnlySpan<RetargetRow> rows, Span<RigidPose> canonicalModel, Span<RigidPose> targetModel, Span<Pose> targetLocal) =>
            Evaluate(clipFamily, binding, canonicalParents, canonicalLocal, rows, ReadOnlySpan<Float3>.Empty, canonicalModel, targetModel, targetLocal, true);

        public static AnimationError ApplyGeometry(AssetId clipFamily, in RetargetBinding binding, in RetargetGeometry geometry,
            ReadOnlySpan<int> canonicalParents, ReadOnlySpan<Pose> canonicalLocal, ReadOnlySpan<RetargetRow> rows, ReadOnlySpan<Float3> localOffsets,
            Span<RigidPose> canonicalModel, Span<RigidPose> targetModel, Span<Pose> targetLocal) =>
            WithGeometry(clipFamily, binding, geometry, canonicalParents, canonicalLocal, rows, localOffsets, canonicalModel, targetModel, targetLocal, false);

        public static AnimationError ApplyReferenceGeometry(AssetId clipFamily, in RetargetBinding binding, in RetargetGeometry geometry,
            ReadOnlySpan<int> canonicalParents, ReadOnlySpan<Pose> canonicalLocal, ReadOnlySpan<RetargetRow> rows, ReadOnlySpan<Float3> localOffsets,
            Span<RigidPose> canonicalModel, Span<RigidPose> targetModel, Span<Pose> targetLocal) =>
            WithGeometry(clipFamily, binding, geometry, canonicalParents, canonicalLocal, rows, localOffsets, canonicalModel, targetModel, targetLocal, true);

        static AnimationError WithGeometry(AssetId clipFamily, in RetargetBinding binding, in RetargetGeometry geometry,
            ReadOnlySpan<int> canonicalParents, ReadOnlySpan<Pose> canonicalLocal, ReadOnlySpan<RetargetRow> rows, ReadOnlySpan<Float3> localOffsets,
            Span<RigidPose> canonicalModel, Span<RigidPose> targetModel, Span<Pose> targetLocal, bool reference)
        {
            if (geometry.Target != binding.Target || geometry.Target.IsEmpty || localOffsets.Length == 0 || localOffsets.Length != rows.Length
                || !geometry.HipReference.IsFinite || !Scalar.IsFinite(geometry.HeightRatio) || geometry.HeightRatio <= 0f
                || !Scalar.IsFinite(binding.HeightRatio) || binding.HeightRatio <= 0f)
                return AnimationError.InvalidTable;
            for (var i = 0; i < localOffsets.Length; i++) if (!localOffsets[i].IsFinite) return AnimationError.InvalidTable;
            if (localOffsets[0].LengthSquared > 1e-12f) return AnimationError.InvalidTable;
            var shaped = new RetargetBinding(binding.Family, binding.Target, binding.SourceHips, binding.TargetHips, geometry.HeightRatio, binding.SourceHipReference, geometry.HipReference);
            return Evaluate(clipFamily, shaped, canonicalParents, canonicalLocal, rows, localOffsets, canonicalModel, targetModel, targetLocal, reference);
        }

        static AnimationError Evaluate(AssetId clipFamily, in RetargetBinding binding, ReadOnlySpan<int> canonicalParents, ReadOnlySpan<Pose> canonicalLocal,
            ReadOnlySpan<RetargetRow> rows, ReadOnlySpan<Float3> localOffsets, Span<RigidPose> canonicalModel, Span<RigidPose> targetModel, Span<Pose> targetLocal, bool reference)
        {
            if (clipFamily != binding.Family || clipFamily.IsEmpty)
                return AnimationError.FamilyMismatch;
            if (rows.Length == 0 || rows.Length > SampleLocator.MaxBones || targetLocal.Length < rows.Length || targetModel.Length < rows.Length
                || canonicalParents.Length == 0 || canonicalParents.Length > SampleLocator.MaxBones || canonicalParents.Length != canonicalLocal.Length
                || canonicalModel.Length < canonicalLocal.Length || !Scalar.IsFinite(binding.HeightRatio) || binding.HeightRatio <= 0f
                || !binding.SourceHipReference.IsFinite || !binding.TargetHipReference.IsFinite || binding.SourceHips < -1
                || (binding.SourceHips == -1 ? binding.TargetHips != -1 : binding.SourceHips >= canonicalLocal.Length || binding.TargetHips <= 0 || binding.TargetHips >= rows.Length))
                return AnimationError.InvalidTable;
            if (canonicalLocal.Overlaps(targetLocal) || canonicalModel.Overlaps(targetModel))
                return AnimationError.AliasedBuffers;
            for (var i = 0; i < rows.Length; i++)
            {
                ref readonly var row = ref rows[i];
                if (row.Parent >= i || row.Parent < (i == 0 ? -1 : 0) || row.Source < -1 || row.Source >= canonicalLocal.Length
                    || !RigidMath.UnitPose(row.Calibration) || !RigidMath.UnitRotation(row.Correction) || !RigidMath.UnitRotation(row.PreRotation)
                    || row.Mode > RetargetRowMode.FastLocal || (row.Mode == RetargetRowMode.Static) != (row.Source == -1)
                    || (i == 0 && (row.Parent != -1 || row.Source != 0 || !Root(row.Calibration)))
                    || (row.Mode == RetargetRowMode.FastLocal && (row.Parent < 0 || canonicalParents[row.Source] != rows[row.Parent].Source)))
                    return AnimationError.InvalidTable;
            }
            if (binding.TargetHips >= 0 && rows[binding.TargetHips].Source != binding.SourceHips)
                return AnimationError.InvalidTable;
            var error = RigidMath.Model(canonicalParents, canonicalLocal, canonicalModel);
            if (error != AnimationError.None || canonicalParents[0] != -1 || !Root(canonicalLocal[0]))
                return AnimationError.InvalidTable;
            for (var i = 0; i < rows.Length; i++)
            {
                ref readonly var row = ref rows[i];
                var parent = row.Parent < 0 ? RigidPose.Identity : targetModel[row.Parent];
                var local = row.Calibration;
                if (localOffsets.Length != 0) local.Position = localOffsets[i];
                if (row.Source >= 0)
                {
                    local.Rotation = !reference && row.Mode == RetargetRowMode.FastLocal
                        ? Quaternion.Normalize(Quaternion.Multiply(Quaternion.Multiply(row.PreRotation, canonicalLocal[row.Source].Rotation), row.Correction))
                        : Quaternion.Normalize(Quaternion.Multiply(Quaternion.InverseUnit(parent.Rotation), Quaternion.Multiply(canonicalModel[row.Source].Rotation, row.Correction)));
                }
                if (i == binding.TargetHips)
                {
                    var desired = binding.TargetHipReference + (canonicalModel[binding.SourceHips].Position - binding.SourceHipReference) * binding.HeightRatio;
                    local.Position = Quaternion.Rotate(Quaternion.InverseUnit(parent.Rotation), desired - parent.Position);
                }
                if (!RigidMath.UnitPose(local) || !RigidMath.TryCompose(parent, new RigidPose(local.Position, local.Rotation), out var model))
                    return AnimationError.InvalidTable;
                targetLocal[i] = local;
                targetModel[i] = model;
            }
            return AnimationError.None;
        }

        static bool Root(in Pose pose) => RigidMath.UnitPose(pose) && pose.Position.LengthSquared <= 1e-12f && Math.Abs(pose.Rotation.W) >= 0.999999f;
    }
}
