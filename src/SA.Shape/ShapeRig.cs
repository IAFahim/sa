using System;
using System.Runtime.CompilerServices;
using SA.Animation;
using SA.Motion.Numerics;

namespace SA.Shape
{
    public static class ShapeRig
    {
        public const int MaxEffects = 16384;
        const float OrdinaryLengthRounding = 1f / 1048576f;
        const float OrdinaryLengthRoundingFloor = OrdinaryLengthRounding * (1f - 1f / 512f);

        public static AnimationError Evaluate(in ShapeDefinition definition, in RetargetBinding binding, ReadOnlySpan<RetargetRow> rows,
            ReadOnlySpan<float> values, ulong revision, ShapeWorkspace workspace, out ShapeGeometry geometry)
        {
            geometry = default;
            var count = rows.Length;
            var profile = definition.Profile;
            var error = ShapeParameters.Validate(definition.Channels);
            if (error != AnimationError.None) return error;
            if (count <= 0 || count > SampleLocator.MaxBones || values.Length != definition.Channels.Length || profile.Definition.IsEmpty || profile.Target.IsEmpty
                || profile.Target != binding.Target || binding.Family.IsEmpty || definition.Offsets.Length > MaxEffects || definition.Skin.Length > MaxEffects
                || definition.SkinFrames.Length != 0 && definition.SkinFrames.Length != count || profile.Grounding > ShapeGrounding.KeepBase
                || !ScaleRange(profile.MinimumLength, profile.MaximumLength) || !ScaleRange(profile.MinimumSkinScale, profile.MaximumSkinScale)
                || !Scalar.IsFinite(binding.HeightRatio) || binding.HeightRatio <= 0f || binding.SourceHips < -1 || binding.SourceHips == 0
                || (binding.SourceHips == -1 ? binding.TargetHips != -1 || profile.Grounding != ShapeGrounding.Free : binding.TargetHips <= 0 || binding.TargetHips >= count))
                return AnimationError.InvalidTable;
            if (workspace.Offsets.Length < count || workspace.LengthScales.Length < count || workspace.MotionScales.Length < count
                || workspace.SkinScales.Length < count || workspace.Deformations.Length < count || workspace.Models.Length < count)
                return AnimationError.CapacityExceeded;
            if (workspace.Offsets.Overlaps(workspace.SkinScales) || workspace.LengthScales.Overlaps(workspace.MotionScales)
                || values.Overlaps(workspace.LengthScales) || values.Overlaps(workspace.MotionScales))
                return AnimationError.AliasedBuffers;
            var wideAmounts = false;
            for (var i = 0; i < values.Length; i++)
            {
                if (!Scalar.IsFinite(values[i])) return AnimationError.InvalidFrame;
                if (!Scalar.IsFinite(ShapeParameters.Delta(definition.Channels[i], values[i]))) wideAmounts = true;
            }
            if (wideAmounts && !WideLengthOnly(definition, values)) return AnimationError.InvalidFrame;
            for (var i = 0; i < definition.SkinFrames.Length; i++)
                if (!RigidMath.UnitRotation(definition.SkinFrames[i].Basis) || !definition.SkinFrames[i].Pivot.IsFinite)
                    return AnimationError.InvalidTable;
            for (var i = 0; i < definition.Offsets.Length; i++)
            {
                var effect = definition.Offsets[i];
                if (effect.Channel < 0 || effect.Channel >= values.Length || effect.Bone <= 0 || effect.Bone >= count || !effect.Delta.IsFinite || !Scalar.IsFinite(effect.LogLength))
                    return AnimationError.InvalidTable;
            }
            for (var i = 0; i < definition.Skin.Length; i++)
            {
                var effect = definition.Skin[i];
                if (effect.Channel < 0 || effect.Channel >= values.Length || effect.Bone <= 0 || effect.Bone >= count || !effect.LogScale.IsFinite)
                    return AnimationError.InvalidTable;
            }
            error = ShapeMath.Model(rows, ReadOnlySpan<Float3>.Empty, workspace.Models);
            if (error != AnimationError.None) return error;
            if (workspace.Models[0].Position.LengthSquared > 1e-12f || Math.Abs(workspace.Models[0].Rotation.W) < .999999f)
                return AnimationError.InvalidTable;
            var hips = binding.TargetHips;
            var baseGround = 0f;
            var baseHeight = 0f;
            if (hips >= 0)
            {
                if (rows[hips].Source != binding.SourceHips || !Marker(profile.SupportA, rows, hips) || !Marker(profile.SupportB, rows, hips)
                    || (workspace.Models[hips].Position - binding.TargetHipReference).Length > 1e-4f)
                    return AnimationError.InvalidTable;
                baseGround = Math.Min(Point(workspace.Models, ReadOnlySpan<Affine>.Empty, profile.SupportA).Y, Point(workspace.Models, ReadOnlySpan<Affine>.Empty, profile.SupportB).Y);
                baseHeight = workspace.Models[hips].Position.Y - baseGround;
                if (!Scalar.IsFinite(baseGround) || !Scalar.IsFinite(baseHeight) || baseHeight <= 1e-5f) return AnimationError.InvalidTable;
            }
            for (var i = 0; i < count; i++)
            {
                workspace.Offsets[i] = Float3.Zero;
                workspace.LengthScales[i] = 0f;
                workspace.SkinScales[i] = Float3.Zero;
            }
            var trackLoss = !wideAmounts && definition.Offsets.Length != 0
                && (definition.Offsets.Length != 1 || profile.MinimumLength < 1f / 65536f || profile.MaximumLength > 65536f);
            var ordered = false;
            if (wideAmounts) AccumulateWideOffsets(definition, values, workspace);
            else if (trackLoss) ordered = AccumulateOrdinaryOffsets(definition, values, workspace, count);
            else if (definition.Offsets.Length == 1)
            {
                var effect = definition.Offsets[0];
                var amount = ShapeParameters.Delta(definition.Channels[effect.Channel], values[effect.Channel]);
                workspace.Offsets[effect.Bone] += effect.Delta * amount;
                workspace.LengthScales[effect.Bone] += effect.LogLength * amount;
            }
            for (var i = 0; i < definition.Skin.Length; i++)
            {
                var effect = definition.Skin[i];
                workspace.SkinScales[effect.Bone] += effect.LogScale * ShapeParameters.Delta(definition.Channels[effect.Channel], values[effect.Channel]);
            }
            var isBase = true;
            var recoveryCursor = ordered ? 0 : Unordered;
            for (var i = 0; i < count; i++)
            {
                var offset = workspace.Offsets[i];
                var lengthLog = workspace.LengthScales[i];
                var skinLog = workspace.SkinScales[i];
                if (!offset.IsFinite || !skinLog.IsFinite) return AnimationError.InvalidFrame;
                var length = Scalar.IsFinite(lengthLog) ? (lengthLog == 0f ? 1f : (float)Math.Exp(lengthLog)) : lengthLog;
                var scale = skinLog.LengthSquared == 0f ? Float3.One : Float3.Exp(skinLog);
                var lengthNeutral = lengthLog == 0f;
                if (!InRange(length, profile.MinimumLength, profile.MaximumLength))
                {
                    if (!TryPreciseLength(definition, values, i, out var preciseLength, out var preciseNeutral))
                        return AnimationError.InvalidFrame;
                    length = preciseLength;
                    lengthNeutral = preciseNeutral;
                }
                else if (trackLoss && (!(workspace.MotionScales[i] <= OrdinaryLengthRoundingFloor)
                    || (workspace.MotionScales[i] > 0f && Math.Abs(lengthLog) <= 2f * workspace.MotionScales[i]))
                    && TryCertifiedOrdinaryLength(definition, values, i, ref recoveryCursor, out var certifiedLength, out var certifiedNeutral))
                {
                    length = certifiedLength;
                    lengthNeutral = certifiedNeutral;
                }
                if (!InRange(scale.X, profile.MinimumSkinScale, profile.MaximumSkinScale) || !InRange(scale.Y, profile.MinimumSkinScale, profile.MaximumSkinScale)
                    || !InRange(scale.Z, profile.MinimumSkinScale, profile.MaximumSkinScale))
                    return AnimationError.InvalidFrame;
                var neutral = lengthNeutral && offset.X == 0f && offset.Y == 0f && offset.Z == 0f;
                var position = neutral ? rows[i].Calibration.Position : rows[i].Calibration.Position * length + offset;
                if (!position.IsFinite) return AnimationError.InvalidFrame;
                Affine deformation;
                if (definition.SkinFrames.Length == 0)
                {
                    if (!ShapeMath.DeformIdentity(scale, out deformation)) return AnimationError.InvalidFrame;
                }
                else if (!ShapeMath.Deform(definition.SkinFrames[i], scale, out deformation)) return AnimationError.InvalidFrame;
                workspace.Offsets[i] = position;
                workspace.LengthScales[i] = length;
                workspace.MotionScales[i] = length;
                workspace.SkinScales[i] = scale;
                workspace.Deformations[i] = deformation;
                isBase &= neutral && scale.X == 1f && scale.Y == 1f && scale.Z == 1f;
            }
            error = ShapeMath.Model(rows, workspace.Offsets.Slice(0, count), workspace.Models);
            if (error != AnimationError.None) return error;
            var ground = baseGround;
            var height = baseHeight;
            var shift = 0f;
            var hipReference = binding.TargetHipReference;
            var ratio = binding.HeightRatio;
            if (hips >= 0 && !isBase)
            {
                ground = Math.Min(Point(workspace.Models, workspace.Deformations, profile.SupportA).Y, Point(workspace.Models, workspace.Deformations, profile.SupportB).Y);
                if (!Scalar.IsFinite(ground)) return AnimationError.InvalidFrame;
                if (profile.Grounding == ShapeGrounding.KeepBase)
                {
                    shift = baseGround - ground;
                    var parent = rows[hips].Parent;
                    workspace.Offsets[hips] += Quaternion.Rotate(Quaternion.InverseUnit(workspace.Models[parent].Rotation), new Float3(0f, shift, 0f));
                    error = ShapeMath.Model(rows, workspace.Offsets.Slice(0, count), workspace.Models);
                    if (error != AnimationError.None) return error;
                    ground = Math.Min(Point(workspace.Models, workspace.Deformations, profile.SupportA).Y, Point(workspace.Models, workspace.Deformations, profile.SupportB).Y);
                }
                hipReference = workspace.Models[hips].Position;
                height = hipReference.Y - ground;
                if (!Scalar.IsFinite(height) || height <= 1e-5f) return AnimationError.InvalidFrame;
                ratio = height == baseHeight ? binding.HeightRatio : (float)(binding.HeightRatio * ((double)height / baseHeight));
            }
            if (!Scalar.IsFinite(ratio) || ratio <= 0f || !Scalar.IsFinite(shift)) return AnimationError.InvalidFrame;
            if (hips >= 0) workspace.MotionScales[hips] = ratio;
            geometry = new ShapeGeometry(profile.Definition, revision, new RetargetGeometry(binding.Target, hipReference, ratio), baseHeight, height, ground, shift);
            return AnimationError.None;
        }

        static int MagnitudeBits(float value) => BitConverter.SingleToInt32Bits(value) & 0x7fffffff;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool WideLengthOnly(in ShapeDefinition definition, ReadOnlySpan<float> values)
        {
            Span<byte> wide = stackalloc byte[values.Length];
            wide.Clear();
            for (var i = 0; i < values.Length; i++)
                if (!Scalar.IsFinite(ShapeParameters.Delta(definition.Channels[i], values[i]))) wide[i] = 1;
            for (var i = 0; i < definition.Offsets.Length; i++)
            {
                var effect = definition.Offsets[i];
                var channel = effect.Channel;
                if (channel < 0 || channel >= wide.Length || wide[channel] == 0) continue;
                if ((MagnitudeBits(effect.Delta.X) | MagnitudeBits(effect.Delta.Y) | MagnitudeBits(effect.Delta.Z)) != 0) return false;
                var logBits = MagnitudeBits(effect.LogLength);
                if (logBits != 0)
                {
                    if (logBits < 0x00800000) return false;
                    wide[channel] = 2;
                }
            }
            for (var i = 0; i < definition.Skin.Length; i++)
            {
                var channel = definition.Skin[i].Channel;
                if (channel >= 0 && channel < wide.Length && wide[channel] != 0) return false;
            }
            for (var i = 0; i < wide.Length; i++)
                if (wide[i] == 1) return false;
            return true;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void AccumulateWideOffsets(in ShapeDefinition definition, ReadOnlySpan<float> values, ShapeWorkspace workspace)
        {
            for (var i = 0; i < definition.Offsets.Length; i++)
            {
                var effect = definition.Offsets[i];
                var amount = ShapeParameters.Delta(definition.Channels[effect.Channel], values[effect.Channel]);
                if (!Scalar.IsFinite(amount))
                {
                    if (MagnitudeBits(effect.LogLength) != 0) workspace.LengthScales[effect.Bone] = amount;
                    continue;
                }
                workspace.Offsets[effect.Bone] += effect.Delta * amount;
                workspace.LengthScales[effect.Bone] += effect.LogLength * amount;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool TryPreciseLength(in ShapeDefinition definition, ReadOnlySpan<float> values, int bone, out float length, out bool neutral)
        {
            length = 0f;
            neutral = false;
            Span<double> sums = stackalloc double[definition.Channels.Length];
            sums.Clear();
            for (var i = 0; i < definition.Offsets.Length; i++)
            {
                var effect = definition.Offsets[i];
                if (effect.Bone == bone) sums[effect.Channel] += (double)effect.LogLength;
            }
            var logLength = 0d;
            for (var i = 0; i < sums.Length; i++)
            {
                if (sums[i] == 0d) continue;
                var channel = definition.Channels[i];
                var amount = (double)ShapeParameters.Clamp(values[i], channel.Minimum, channel.Maximum) - (double)channel.Default;
                logLength += sums[i] * amount;
            }
            var precise = Math.Exp(logLength);
            var profile = definition.Profile;
            if (!(precise >= (double)profile.MinimumLength && precise <= (double)profile.MaximumLength)) return false;
            length = (float)precise;
            neutral = logLength == 0d;
            return InRange(length, profile.MinimumLength, profile.MaximumLength);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool AccumulateOrdinaryOffsets(in ShapeDefinition definition, ReadOnlySpan<float> values, ShapeWorkspace workspace, int count)
        {
            workspace.MotionScales.Slice(0, count).Clear();
            var effects = definition.Offsets;
            var ordered = true;
            for (var i = 1; i < effects.Length; i++)
            {
                if (effects[i - 1].Bone <= effects[i].Bone) continue;
                ordered = false;
                break;
            }
            var index = 0;
            while (index < effects.Length)
            {
                var bone = effects[index].Bone;
                var delta = workspace.Offsets[bone];
                var log = workspace.LengthScales[bone];
                var loss = workspace.MotionScales[bone];
                var paired = ordered;
                var pending = 0d;
                do
                {
                    var effect = effects[index++];
                    var amount = ShapeParameters.Delta(definition.Channels[effect.Channel], values[effect.Channel]);
                    delta += effect.Delta * amount;
                    var previous = log;
                    var term = effect.LogLength * amount;
                    log = previous + term;
                    if (amount == 0f || effect.LogLength == 0f) continue;
                    var sumError = Math.Abs(previous) >= Math.Abs(term)
                        ? (double)term - ((double)log - previous)
                        : (double)previous - ((double)log - term);
                    var productError = (double)effect.LogLength * amount - term;
                    if (sumError == 0d && productError == 0d) continue;
                    loss += (float)Math.Abs(sumError + productError);
                    if (productError != 0d || (log != previous && log != term) || (pending != 0d && sumError != -pending)) paired = false;
                    else pending = pending == 0d ? sumError : 0d;
                }
                while (index < effects.Length && effects[index].Bone == bone);
                workspace.Offsets[bone] = delta;
                workspace.LengthScales[bone] = log;
                workspace.MotionScales[bone] = paired && pending == 0d ? 0f : loss;
            }
            return ordered;
        }

        const int Unordered = -1;

        static ReadOnlySpan<OffsetEffect> RecoveryRange(ReadOnlySpan<OffsetEffect> effects, int bone, ref int cursor)
        {
            if (cursor == Unordered) return effects;
            while (cursor < effects.Length && effects[cursor].Bone < bone) cursor++;
            var start = cursor;
            while (cursor < effects.Length && effects[cursor].Bone == bone) cursor++;
            return effects.Slice(start, cursor - start);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static bool TryCertifiedOrdinaryLength(in ShapeDefinition definition, ReadOnlySpan<float> values, int bone, ref int cursor, out float length, out bool neutral)
        {
            length = 0f;
            neutral = false;
            Span<ulong> words = stackalloc ulong[ExactLengthDot.WordCount];
            words.Clear();
            var effects = RecoveryRange(definition.Offsets, bone, ref cursor);
            for (var i = 0; i < effects.Length; i++)
            {
                var effect = effects[i];
                if (effect.Bone != bone) continue;
                var amount = ShapeParameters.Delta(definition.Channels[effect.Channel], values[effect.Channel]);
                var amt = MagnitudeBits(amount);
                if (amt == 0) continue;
                if (amt < 0x00800000 || amt >= 0x7f800000) return false;
                var bits = MagnitudeBits(effect.LogLength);
                if (bits != 0 && bits < 0x00800000) return false;
                if (!ExactLengthDot.TryAdd(words, effect.LogLength, amount)) return false;
            }
            if (!ExactLengthDot.TryRoundFinal(words, out var logLength, out var exact)) return false;
            var precise = Math.Exp(logLength);
            var profile = definition.Profile;
            if (!(precise >= (double)profile.MinimumLength && precise <= (double)profile.MaximumLength)) return false;
            if (!exact)
            {
                if (!(logLength > -104d && logLength < 89d)) return false;
                var reduced = logLength;
                var squares = 0;
                while (Math.Abs(reduced) >= 1d)
                {
                    reduced *= .5d;
                    squares++;
                }
                var estimate = 1d;
                for (var order = 16; order > 0; order--) estimate = 1d + reduced * estimate / order;
                const double radius = 1d / 1099511627776d;
                var low = estimate - radius;
                var high = estimate + radius;
                while (squares-- > 0)
                {
                    low = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(low * low) - 1);
                    high = BitConverter.Int64BitsToDouble(BitConverter.DoubleToInt64Bits(high * high) + 1);
                }
                if (low < profile.MinimumLength || high > profile.MaximumLength ||
                    (float)low != (float)precise || (float)high != (float)precise) return false;
            }
            length = (float)precise;
            neutral = logLength == 0d;
            return InRange(length, profile.MinimumLength, profile.MaximumLength);
        }

        static bool ScaleRange(float minimum, float maximum) => Scalar.IsFinite(minimum) && Scalar.IsFinite(maximum) && minimum > 0f && minimum <= 1f && maximum >= 1f;
        static bool InRange(float value, float minimum, float maximum) => Scalar.IsFinite(value) && value >= minimum && value <= maximum;
        static bool Marker(in ShapeMarker marker, ReadOnlySpan<RetargetRow> rows, int hips) => marker.Offset.IsFinite && ShapeMath.Descendant(rows, marker.Bone, hips);
        static Float3 Point(ReadOnlySpan<RigidPose> models, ReadOnlySpan<Affine> deformations, in ShapeMarker marker)
        {
            var offset = deformations.Length == 0 ? marker.Offset : ShapeMath.Point(deformations[marker.Bone], marker.Offset);
            var model = models[marker.Bone];
            return model.Position + Quaternion.Rotate(model.Rotation, offset);
        }
    }

    internal static class ExactLengthDot
    {
        internal const int WordCount = 9;

        static bool Decode(float value, out ulong m, out int shift, out bool negative)
        {
            uint bits = unchecked((uint)BitConverter.SingleToInt32Bits(value));
            int e = (int)((bits >> 23) & 255u);
            m = (bits & 0x7fffffu) | (e == 0 ? 0u : 0x800000u);
            shift = e == 0 ? 0 : e - 1;
            negative = (bits & 0x80000000u) != 0;
            return e != 255;
        }

        internal static bool TryAdd(Span<ulong> words, float coefficient, float amount)
        {
            if (words.Length != WordCount ||
                !Decode(coefficient, out var c, out var es, out var cn) ||
                !Decode(amount, out var a, out var ea, out var an)) return false;
            Deposit(words, c * a, es + ea, cn ^ an);
            return true;
        }

        static void Deposit(Span<ulong> words, ulong value, int shift, bool negative)
        {
            if (value == 0) return;
            int i = shift >> 6, bit = shift & 63;
            AddWord(words, i, value << bit, negative);
            if (bit != 0) AddWord(words, i + 1, value >> (64 - bit), negative);
        }

        static void AddWord(Span<ulong> words, int i, ulong value, bool negative)
        {
            while (value != 0 && i < WordCount)
            {
                ulong prior = words[i];
                ulong next = negative ? unchecked(prior - value) : unchecked(prior + value);
                words[i++] = next;
                value = negative ? (prior < value ? 1UL : 0UL) : (next < prior ? 1UL : 0UL);
            }
        }

        internal static bool TryRoundFinal(Span<ulong> words, out double result, out bool exact)
        {
            result = 0d;
            exact = false;
            if (words.Length != WordCount) return false;
            bool negative = (words[WordCount - 1] & (1UL << 63)) != 0;
            if (negative)
            {
                for (int i = 0; i < WordCount; i++) words[i] = ~words[i];
                AddWord(words, 0, 1, false);
            }
            int high = WordCount - 1;
            while (high >= 0 && words[high] == 0) high--;
            exact = true;
            if (high < 0) return true;
            int p = high << 6;
            ulong top = words[high];
            while ((top >>= 1) != 0) p++;
            ulong sig;
            if (p <= 52) sig = words[0] << (52 - p);
            else
            {
                int shift = p - 52, i = shift >> 6, bit = shift & 63;
                sig = words[i] >> bit;
                if (bit != 0 && i + 1 < WordCount) sig |= words[i + 1] << (64 - bit);
                int guard = shift - 1;
                i = guard >> 6;
                ulong mask = 1UL << (guard & 63);
                bool sticky = (words[i] & (mask - 1)) != 0;
                for (int j = 0; j < i && !sticky; j++) sticky = words[j] != 0;
                exact = !sticky && (words[i] & mask) == 0;
                if ((words[i] & mask) != 0)
                {
                    if (sticky || (sig & 1UL) != 0) sig++;
                    if (sig == (1UL << 53)) { sig >>= 1; p++; }
                }
            }
            ulong bits = (negative ? 1UL << 63 : 0UL) |
                ((ulong)(p + 725) << 52) | (sig & ((1UL << 52) - 1));
            result = BitConverter.Int64BitsToDouble(unchecked((long)bits));
            return true;
        }
    }
}
