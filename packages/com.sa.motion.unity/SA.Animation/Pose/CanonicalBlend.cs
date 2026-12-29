using System;
using SA.Motion.Numerics;

namespace SA.Animation
{
    public static class CanonicalBlend
    {
        const int StackCapacity = 64;

        public static AnimationError Evaluate(ReadOnlySpan<ClipContribution> contributions, ReadOnlySpan<LayerInput> layers, ReadOnlySpan<Pose> decoded,
            ReadOnlySpan<Pose> additiveReferences, ReadOnlySpan<float> masks, ReadOnlySpan<Pose> familyReference, Span<Pose> output)
        {
            Span<int> order = stackalloc int[contributions.Length <= StackCapacity ? contributions.Length : 0];
            return Evaluate(contributions, layers, decoded, additiveReferences, masks, familyReference, output, order);
        }

        public static unsafe AnimationError Evaluate(ReadOnlySpan<ClipContribution> contributions, ReadOnlySpan<LayerInput> layers, ReadOnlySpan<Pose> decoded,
            ReadOnlySpan<Pose> additiveReferences, ReadOnlySpan<float> masks, ReadOnlySpan<Pose> familyReference, Span<Pose> output, Span<int> orderScratch)
        {
            var count = familyReference.Length;
            if (count <= 0 || count > SampleLocator.MaxBones || output.Length < count || decoded.Length != (long)count * contributions.Length)
                return AnimationError.InvalidFrame;
            if (decoded.Overlaps(output) || familyReference.Overlaps(output) || additiveReferences.Overlaps(output))
                return AnimationError.AliasedBuffers;
            fixed (int* order = orderScratch)
            {
                var start = (nuint)order;
                var bytes = (nuint)orderScratch.Length * sizeof(int);
                if (bytes != 0 && (Overlaps(start, bytes, contributions) || Overlaps(start, bytes, layers)
                    || Overlaps(start, bytes, decoded) || Overlaps(start, bytes, additiveReferences)
                    || Overlaps(start, bytes, masks) || Overlaps(start, bytes, familyReference)
                    || Overlaps<Pose>(start, bytes, output)))
                    return AnimationError.AliasedBuffers;
            }
            var error = TimelineInput.Validate(contributions, layers);
            if (error != AnimationError.None) return error;
            if (orderScratch.Length < contributions.Length) return AnimationError.CapacityExceeded;
            for (var i = 0; i < count; i++) if (!RigidMath.UnitPose(familyReference[i])) return AnimationError.InvalidFrame;
            for (var i = 0; i < decoded.Length; i++) if (!RigidMath.UnitPose(decoded[i])) return AnimationError.InvalidFrame;
            for (var i = 0; i < masks.Length; i++) if (!Scalar.IsFinite(masks[i]) || masks[i] < 0 || masks[i] > 1) return AnimationError.InvalidFrame;
            for (var i = 0; i < contributions.Length; i++)
                if (contributions[i].MaskIndex != ushort.MaxValue && ((long)contributions[i].MaskIndex + 1) * count > masks.Length)
                    return AnimationError.InvalidFrame;
            for (var i = 0; i < layers.Length; i++)
                if (layers[i].Mode == ClipMode.Additive)
                    for (var j = layers[i].First; j < layers[i].First + layers[i].Count; j++)
                    {
                        if ((long)(j + 1) * count > additiveReferences.Length) return AnimationError.InvalidFrame;
                        for (var b = 0; b < count; b++) if (!RigidMath.UnitPose(additiveReferences[j * count + b])) return AnimationError.InvalidFrame;
                    }
            foreach (var layer in layers)
                if (layer.Mode == ClipMode.Override)
                    Order(orderScratch.Slice(layer.First, layer.Count), layer.First, contributions, decoded, count);
            return Blend(contributions, layers, decoded, additiveReferences, masks, familyReference, output, orderScratch);
        }

        static unsafe bool Overlaps<T>(nuint scratchStart, nuint scratchBytes, ReadOnlySpan<T> buffer) where T : unmanaged
        {
            if (buffer.IsEmpty)
                return false;
            fixed (T* bufferPointer = buffer)
            {
                var bufferStart = (nuint)bufferPointer;
                return bufferStart >= scratchStart
                    ? bufferStart - scratchStart < scratchBytes
                    : scratchStart - bufferStart < (nuint)buffer.Length * (nuint)sizeof(T);
            }
        }

        static AnimationError Blend(ReadOnlySpan<ClipContribution> contributions, ReadOnlySpan<LayerInput> layers, ReadOnlySpan<Pose> decoded,
            ReadOnlySpan<Pose> additiveReferences, ReadOnlySpan<float> masks, ReadOnlySpan<Pose> familyReference, Span<Pose> output, ReadOnlySpan<int> order)
        {
            var count = familyReference.Length;
            for (var bone = 0; bone < count; bone++)
            {
                var pose = familyReference[bone];
                for (var l = 0; l < layers.Length; l++)
                {
                    var layer = layers[l];
                    if (layer.Mode == ClipMode.Override)
                    {
                        var anchor = -1;
                        var largest = 0f;
                        var ordered = order.Slice(layer.First, layer.Count);
                        foreach (var i in ordered)
                        {
                            var weight = Weight(contributions[i], masks, count, bone);
                            if (weight > largest)
                            {
                                largest = weight;
                                anchor = i;
                            }
                        }
                        var sum = default(PoseSum);
                        if (anchor >= 0)
                        {
                            var reference = decoded[anchor * count + bone].Rotation;
                            foreach (var i in ordered)
                            {
                                var weight = Weight(contributions[i], masks, count, bone);
                                if (weight <= 0f)
                                    continue;
                                var sample = decoded[i * count + bone];
                                sum.Position += sample.Position * weight;
                                sum.Rotation = PoseMath.AddRotation(sum.Rotation, sample.Rotation, weight, reference);
                                sum.Weight += weight;
                            }
                        }
                        if (sum.Weight > 0)
                        {
                            if (!sum.Position.IsFinite || !Scalar.IsFinite(sum.Weight)) return AnimationError.InvalidFrame;
                            var mean = new Pose { Position = sum.Position / sum.Weight, Rotation = Quaternion.Normalize(sum.Rotation), Scale = Float3.One };
                            if (!RigidMath.UnitPose(mean) || !(mean.Position - pose.Position).IsFinite) return AnimationError.InvalidFrame;
                            pose = PoseMath.Lerp(pose, mean, Math.Min(1f, sum.Weight) * layer.Weight);
                        }
                    }
                    else
                        for (var i = layer.First; i < layer.First + layer.Count; i++)
                        {
                            var weight = Weight(contributions[i], masks, count, bone) * layer.Weight;
                            var sample = decoded[i * count + bone];
                            var reference = additiveReferences[i * count + bone];
                            pose.Position += (sample.Position - reference.Position) * weight;
                            var delta = Quaternion.Multiply(Quaternion.InverseUnit(reference.Rotation), sample.Rotation);
                            pose.Rotation = Quaternion.Normalize(Quaternion.Multiply(pose.Rotation, RotationVector.Exp(RotationVector.Log(delta) * weight)));
                        }
                    if (!RigidMath.UnitPose(pose)) return AnimationError.InvalidFrame;
                }
                if (!RigidMath.UnitPose(pose)) return AnimationError.InvalidFrame;
                output[bone] = pose;
            }
            return AnimationError.None;
        }

        static void Order(Span<int> order, int first, ReadOnlySpan<ClipContribution> contributions, ReadOnlySpan<Pose> decoded, int bones)
        {
            for (var i = 0; i < order.Length; i++)
                order[i] = first + i;
            for (var i = order.Length / 2 - 1; i >= 0; i--)
                SiftDown(order, i, contributions, decoded, bones);
            for (var end = order.Length - 1; end > 0; end--)
            {
                (order[0], order[end]) = (order[end], order[0]);
                SiftDown(order.Slice(0, end), 0, contributions, decoded, bones);
            }
        }

        static void SiftDown(Span<int> order, int root, ReadOnlySpan<ClipContribution> contributions, ReadOnlySpan<Pose> decoded, int bones)
        {
            while (root < order.Length / 2)
            {
                var child = 2 * root + 1;
                if (child + 1 < order.Length && Earlier(order[child], order[child + 1], contributions, decoded, bones))
                    child++;
                if (!Earlier(order[root], order[child], contributions, decoded, bones))
                    break;
                (order[root], order[child]) = (order[child], order[root]);
                root = child;
            }
        }

        static bool Earlier(int a, int b, ReadOnlySpan<ClipContribution> contributions, ReadOnlySpan<Pose> decoded, int bones)
        {
            if (Before(contributions[a], contributions[b]))
                return true;
            if (Before(contributions[b], contributions[a]))
                return false;
            for (var bone = 0; bone < bones; bone++)
            {
                var left = decoded[a * bones + bone];
                var right = decoded[b * bones + bone];
                var comparison = Compare(left, right);
                if (comparison != 0)
                    return comparison < 0;
            }
            return false;
        }

        static int Compare(in Pose a, in Pose b)
        {
            var comparison = CompareBits(a.Position.X, b.Position.X);
            if (comparison == 0) comparison = CompareBits(a.Position.Y, b.Position.Y);
            if (comparison == 0) comparison = CompareBits(a.Position.Z, b.Position.Z);
            if (comparison == 0) comparison = CompareBits(a.Rotation.X, b.Rotation.X);
            if (comparison == 0) comparison = CompareBits(a.Rotation.Y, b.Rotation.Y);
            if (comparison == 0) comparison = CompareBits(a.Rotation.Z, b.Rotation.Z);
            if (comparison == 0) comparison = CompareBits(a.Rotation.W, b.Rotation.W);
            return comparison;
        }

        static int CompareBits(float a, float b) => BitConverter.SingleToInt32Bits(a).CompareTo(BitConverter.SingleToInt32Bits(b));

        static bool Before(in ClipContribution a, in ClipContribution b)
        {
            if (a.Clip.Slot != b.Clip.Slot)
                return a.Clip.Slot < b.Clip.Slot;
            if (a.Clip.Generation != b.Clip.Generation)
                return a.Clip.Generation < b.Clip.Generation;
            if (a.MaskIndex != b.MaskIndex)
                return a.MaskIndex < b.MaskIndex;
            if (a.SampleSeconds != b.SampleSeconds)
                return a.SampleSeconds < b.SampleSeconds;
            return a.Weight < b.Weight;
        }

        static float Weight(in ClipContribution contribution, ReadOnlySpan<float> masks, int bones, int bone) =>
            contribution.Weight * (contribution.MaskIndex == ushort.MaxValue ? 1f : masks[contribution.MaskIndex * bones + bone]);
    }
}
