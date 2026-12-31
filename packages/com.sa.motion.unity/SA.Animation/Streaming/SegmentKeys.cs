using System;
using System.Runtime.CompilerServices;
#if NET
using System.Runtime.Intrinsics;
#endif
using SA.Motion.Numerics;

namespace SA.Animation
{
    public static class SegmentKeys
    {
        const int Planes = 7;

        public static int Length(int samples, int bones) =>
            samples >= 1 && samples <= SampleLocator.SegmentIntervals + 1 && bones >= 1 && bones <= SampleLocator.MaxBones ? samples * bones : 0;

        public static unsafe AnimationError ExpandCompact(ReadOnlySpan<TrackDescription> tracks, ReadOnlySpan<TrackBlock> blocks, ReadOnlySpan<byte> segment,
            int samples, ReadOnlySpan<Pose> familyReference, Span<Pose> keys)
        {
            var boneCount = familyReference.Length;
            var length = Length(samples, boneCount);
            if (length == 0 || tracks.Length != 2 * boneCount || keys.Length < length)
                return AnimationError.InvalidFrame;
            if (Overlaps(tracks, keys) || Overlaps(blocks, keys) || Overlaps(segment, keys) || Overlaps(familyReference, keys))
                return AnimationError.AliasedBuffers;
            var blockCount = blocks.Length;
            var segLength = segment.Length;
            var nextBlock = 0;
            fixed (TrackDescription* tp = tracks)
            fixed (TrackBlock* bp = blocks)
            fixed (byte* sp = segment)
            fixed (Pose* rp = familyReference)
            fixed (Pose* kp = keys)
            {
                var planes = (float*)kp;
                for (var bone = 0; bone < boneCount; bone++)
                {
                    ref readonly var refPose = ref rp[bone];
                    if (!RigidMath.UnitPose(in refPose)
                        || !Fill(tp, bp, blockCount, ref nextBlock, sp, segLength, bone * 2, samples, in refPose, planes + bone, boneCount)
                        || !Fill(tp, bp, blockCount, ref nextBlock, sp, segLength, bone * 2 + 1, samples, in refPose, planes + bone, boneCount))
                        return AnimationError.CorruptData;
                }
            }
            return nextBlock == blockCount ? AnimationError.None : AnimationError.CorruptData;
        }

        static unsafe bool Fill(TrackDescription* tracks, TrackBlock* blocks, int blockCount, ref int nextBlock, byte* bytes, int segLength, int trackIndex,
            int samples, in Pose reference, float* keys, int bones)
        {
            ref readonly var track = ref tracks[trackIndex];
            if (!SegmentDecoder.ValidDescription(in track, trackIndex))
                return false;
            var position = track.Channel == TrackChannel.Position;
            if (track.Storage != TrackStorage.Dynamic)
            {
                var value = track.Storage == TrackStorage.Constant ? track.Constant
                    : position ? new Quaternion(reference.Position.X, reference.Position.Y, reference.Position.Z, 0f) : reference.Rotation;
                for (var sample = 0; sample < samples; sample++)
                    Store(keys + sample * Planes * bones, bones, position, value);
                return true;
            }
            if (nextBlock >= blockCount)
                return false;
            ref readonly var block = ref blocks[nextBlock++];
            var size = Size(block.Encoding);
            if (size == 0 || position != (block.Encoding == TrackEncoding.Position16 || block.Encoding == TrackEncoding.Position32)
                || block.Offset < 0 || (long)block.Offset + (long)size * samples > segLength)
                return false;
            var data = bytes + block.Offset;
            for (var sample = 0; sample < samples; sample++, data += size)
            {
                if (!Read(data, in block, out var value))
                    return false;
                Store(keys + sample * Planes * bones, bones, position, value);
            }
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe void Store(float* key, int bones, bool position, Quaternion value)
        {
            if (position)
            {
                key[0] = value.X;
                key[bones] = value.Y;
                key[2 * bones] = value.Z;
                return;
            }
            key[3 * bones] = value.X;
            key[4 * bones] = value.Y;
            key[5 * bones] = value.Z;
            key[6 * bones] = value.W;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe bool Read(byte* data, in TrackBlock block, out Quaternion value)
        {
            if (block.Encoding == TrackEncoding.Quaternion8)
                return PackedRotation.Decode(data, out value);
            if (block.Encoding == TrackEncoding.Quaternion32)
            {
                value = Wire.Rotation(data);
                return RigidMath.UnitRotation(value);
            }
            Float3 position;
            if (block.Encoding == TrackEncoding.Position16)
            {
                if (!PackedPosition.Decode(data, block.Min, block.Max, out position))
                {
                    value = default;
                    return false;
                }
            }
            else
                position = Wire.Vector(data);
            value = new Quaternion(position.X, position.Y, position.Z, 0f);
            return position.IsFinite;
        }

        static int Size(TrackEncoding encoding) => encoding == TrackEncoding.Position16 ? 6 : encoding == TrackEncoding.Quaternion8 ? 8
            : encoding == TrackEncoding.Position32 ? 12 : encoding == TrackEncoding.Quaternion32 ? 16 : 0;

        public static unsafe AnimationError Interpolate(ReadOnlySpan<Pose> keys, int bones, int samples, int first, int second, float alpha, Span<Pose> output)
        {
            var length = Length(samples, bones);
            if (length == 0 || keys.Length < length || output.Length < bones || first < 0 || first >= samples || second < 0 || second >= samples
                || !Scalar.IsFinite(alpha) || alpha < 0f || alpha > 1f)
                return AnimationError.InvalidFrame;
            if (Overlaps(keys, output))
                return AnimationError.AliasedBuffers;
            fixed (Pose* kp = keys)
            fixed (Pose* op = output)
            {
                var a = (float*)kp + first * Planes * bones;
                var b = (float*)kp + second * Planes * bones;
                var bone = 0;
#if NET
                if (Vector256.IsHardwareAccelerated)
                {
                    var t = Vector256.Create(alpha);
                    var columns = stackalloc float[Planes * 8];
                    for (; bone <= bones - 8; bone += 8)
                    {
                        if (!Lanes(a + bone, b + bone, bones, t, columns))
                            break;
                        for (var lane = 0; lane < 8; lane++)
                            op[bone + lane] = new Pose
                            {
                                Position = new Float3(columns[lane], columns[8 + lane], columns[16 + lane]),
                                Rotation = new Quaternion(columns[24 + lane], columns[32 + lane], columns[40 + lane], columns[48 + lane]),
                                Scale = Float3.One
                            };
                    }
                }
#endif
                for (; bone < bones; bone++)
                {
                    var ka = a + bone;
                    var kb = b + bone;
                    var p0 = new Float3(ka[0], ka[bones], ka[2 * bones]);
                    var position = p0 + (new Float3(kb[0], kb[bones], kb[2 * bones]) - p0) * alpha;
                    if (!position.IsFinite)
                        return AnimationError.CorruptData;
                    var q0 = new Quaternion(ka[3 * bones], ka[4 * bones], ka[5 * bones], ka[6 * bones]);
                    var q1 = new Quaternion(kb[3 * bones], kb[4 * bones], kb[5 * bones], kb[6 * bones]);
                    op[bone] = new Pose { Position = position, Rotation = PoseMath.Nlerp(q0, q1, alpha), Scale = Float3.One };
                }
            }
            return AnimationError.None;
        }

#if NET
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static unsafe bool Lanes(float* a, float* b, int bones, Vector256<float> t, float* columns)
        {
            var zero = Vector256<float>.Zero;
            var ax = Vector256.Load(a);
            var ay = Vector256.Load(a + bones);
            var az = Vector256.Load(a + 2 * bones);
            var px = ax + (Vector256.Load(b) - ax) * t;
            var py = ay + (Vector256.Load(b + bones) - ay) * t;
            var pz = az + (Vector256.Load(b + 2 * bones) - az) * t;
            var finite = Vector256.Equals(px - px, zero) & Vector256.Equals(py - py, zero) & Vector256.Equals(pz - pz, zero);
            if (!Vector256.EqualsAll(finite.AsInt32(), Vector256<int>.AllBitsSet))
                return false;
            var qx = Vector256.Load(a + 3 * bones);
            var qy = Vector256.Load(a + 4 * bones);
            var qz = Vector256.Load(a + 5 * bones);
            var qw = Vector256.Load(a + 6 * bones);
            var rx = Vector256.Load(b + 3 * bones);
            var ry = Vector256.Load(b + 4 * bones);
            var rz = Vector256.Load(b + 5 * bones);
            var rw = Vector256.Load(b + 6 * bones);
            var dot = rx * qx + ry * qy + rz * qz + rw * qw;
            var flip = Vector256.LessThan(dot, zero);
            if (Vector256.EqualsAny(dot, zero))
                flip |= Vector256.Equals(dot, zero) & (NegativeCanonicalSign(rx, ry, rz, rw, zero) ^ NegativeCanonicalSign(qx, qy, qz, qw, zero));
            flip &= Vector256.Create(-0f);
            rx ^= flip;
            ry ^= flip;
            rz ^= flip;
            rw ^= flip;
            var targetLength = rx * rx + ry * ry + rz * rz + rw * rw;
            var targetFinite = Vector256.Equals(targetLength - targetLength, zero);
            var one = Vector256.Create(1f);
            rx = Vector256.ConditionalSelect(targetFinite, rx, zero);
            ry = Vector256.ConditionalSelect(targetFinite, ry, zero);
            rz = Vector256.ConditionalSelect(targetFinite, rz, zero);
            rw = Vector256.ConditionalSelect(targetFinite, rw, one);
            var x = qx + (rx - qx) * t;
            var y = qy + (ry - qy) * t;
            var z = qz + (rz - qz) * t;
            var w = qw + (rw - qw) * t;
            var length = x * x + y * y + z * z + w * w;
            var valid = Vector256.Equals(length - length, zero) & Vector256.GreaterThan(length, Vector256.Create(Scalar.MagnitudeEpsilon * Scalar.MagnitudeEpsilon));
            var inverse = one / Vector256.Sqrt(length);
            px.Store(columns);
            py.Store(columns + 8);
            pz.Store(columns + 16);
            Vector256.ConditionalSelect(valid, x * inverse, zero).Store(columns + 24);
            Vector256.ConditionalSelect(valid, y * inverse, zero).Store(columns + 32);
            Vector256.ConditionalSelect(valid, z * inverse, zero).Store(columns + 40);
            Vector256.ConditionalSelect(valid, w * inverse, one).Store(columns + 48);
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<float> NegativeCanonicalSign(Vector256<float> x, Vector256<float> y, Vector256<float> z, Vector256<float> w, Vector256<float> zero) =>
            Vector256.LessThan(w, zero) | (Vector256.Equals(w, zero) & (Vector256.LessThan(x, zero) |
                (Vector256.Equals(x, zero) & (Vector256.LessThan(y, zero) | (Vector256.Equals(y, zero) & Vector256.LessThan(z, zero))))));
#endif

        static unsafe bool Overlaps<T>(ReadOnlySpan<T> input, Span<Pose> output) where T : unmanaged
        {
            if (input.IsEmpty || output.IsEmpty)
                return false;
            fixed (T* a = input)
            fixed (Pose* b = output)
                return (byte*)a < (byte*)(b + output.Length) && (byte*)b < (byte*)(a + input.Length);
        }
    }
}
