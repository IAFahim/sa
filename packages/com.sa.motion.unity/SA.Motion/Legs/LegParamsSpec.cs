using System.Runtime.CompilerServices;
using SA.Motion.Numerics;
using SA.Motion.Tuning;

namespace SA.Motion.Legs
{
    public enum LegParam : byte
    {
        Weight,
        WeightHalfLife,
        PlantHeight,
        ReleaseHeight,
        PlantRise,
        ReleaseRise,
        PlantSpeed,
        PinRadius,
        ReleaseDistance,
        BlendSeconds,
        TurnPivot,
        HeelRoll,
        BallRoll,
        RollBand,
        SlopeAlign,
        MaxSlopeAlign,
        MaxWalkableSlope,
        TerrainFollow,
        TerrainHalfLife,
        MaxStepHeight,
        Softness,
        MaxStretch,
        KneeFollow,
        PelvisWeight,
        PelvisDrop,
        PelvisRaise,
        PelvisHalfLife
    }

    public static class LegParamsSpec
    {
        public const int Count = (int)LegParam.PelvisHalfLife + 1;

        public static ParamBounds Bounds(LegParam field) => field switch
        {
            LegParam.Weight => new ParamBounds(ParamUnit.Ratio, 0f, 1f),
            LegParam.WeightHalfLife => new ParamBounds(ParamUnit.Seconds, 0f, 1f),
            LegParam.PlantHeight => new ParamBounds(ParamUnit.Meters, 0f, 0.3f),
            LegParam.ReleaseHeight => new ParamBounds(ParamUnit.Meters, 0f, 0.5f),
            LegParam.PlantRise => new ParamBounds(ParamUnit.MetersPerSecond, 0f, 5f),
            LegParam.ReleaseRise => new ParamBounds(ParamUnit.MetersPerSecond, 0f, 10f),
            LegParam.PlantSpeed => new ParamBounds(ParamUnit.MetersPerSecond, 0f, 20f),
            LegParam.PinRadius => new ParamBounds(ParamUnit.Meters, 0f, 1f),
            LegParam.ReleaseDistance => new ParamBounds(ParamUnit.Meters, 0f, 2f),
            LegParam.BlendSeconds => new ParamBounds(ParamUnit.Seconds, 0f, 1f),
            LegParam.TurnPivot => new ParamBounds(ParamUnit.Ratio, 0f, 1f),
            LegParam.HeelRoll => new ParamBounds(ParamUnit.Ratio, 0f, 1f),
            LegParam.BallRoll => new ParamBounds(ParamUnit.Ratio, 0f, 1f),
            LegParam.RollBand => new ParamBounds(ParamUnit.Radians, 0f, 0.5f),
            LegParam.SlopeAlign => new ParamBounds(ParamUnit.Ratio, 0f, 1f),
            LegParam.MaxSlopeAlign => new ParamBounds(ParamUnit.Radians, 0f, 1.2f),
            LegParam.MaxWalkableSlope => new ParamBounds(ParamUnit.Radians, 0f, 1.5f),
            LegParam.TerrainFollow => new ParamBounds(ParamUnit.Ratio, 0f, 1f),
            LegParam.TerrainHalfLife => new ParamBounds(ParamUnit.Seconds, 0f, 1f),
            LegParam.MaxStepHeight => new ParamBounds(ParamUnit.Meters, 0f, 1f),
            LegParam.Softness => new ParamBounds(ParamUnit.Ratio, 0f, 0.3f),
            LegParam.MaxStretch => new ParamBounds(ParamUnit.Ratio, 1f, 1.25f),
            LegParam.KneeFollow => new ParamBounds(ParamUnit.Ratio, 0f, 1f),
            LegParam.PelvisWeight => new ParamBounds(ParamUnit.Ratio, 0f, 1f),
            LegParam.PelvisDrop => new ParamBounds(ParamUnit.Meters, 0f, 1f),
            LegParam.PelvisRaise => new ParamBounds(ParamUnit.Meters, 0f, 0.5f),
            _ => new ParamBounds(ParamUnit.Seconds, 0f, 1f)
        };

        public static ParamText Text(LegParam field) => field switch
        {
            LegParam.Weight => new ParamText("Weight", "Overall", "How much the leg solver changes the animated legs. 0 leaves the animation untouched."),
            LegParam.WeightHalfLife => new ParamText("WeightHalfLife", "Overall", "How quickly the leg solver fades in or out when a clip or timeline turns foot IK on or off."),
            LegParam.PlantHeight => new ParamText("PlantHeight", "Planting", "A foot can plant once the lowest point of its sole is closer to the ground than this."),
            LegParam.ReleaseHeight => new ParamText("ReleaseHeight", "Planting", "A planted foot lets go once the animation lifts the lowest point of its sole above this."),
            LegParam.PlantRise => new ParamText("PlantRise", "Planting", "A foot only plants while the animation raises its sole slower than this. Falling feet always may plant."),
            LegParam.ReleaseRise => new ParamText("ReleaseRise", "Planting", "A planted foot lets go as soon as the animation raises its sole faster than this."),
            LegParam.PlantSpeed => new ParamText("PlantSpeed", "Planting", "A foot only plants once it moves slower than this over the ground, so a foot still sliding forward at touchdown waits instead of planting and tearing loose. 0 turns the check off."),
            LegParam.PinRadius => new ParamText("PinRadius", "Planting", "A planted foot stays pinned until the animated foot drifts this far from the pin. Beyond it the pin is dragged along, so the foot slides instead of overstretching."),
            LegParam.ReleaseDistance => new ParamText("ReleaseDistance", "Planting", "A planted foot lets go once the animated foot drifts this far from the pin."),
            LegParam.BlendSeconds => new ParamText("BlendSeconds", "Planting", "Every plant and release is inertialized over this time, so neither pops."),
            LegParam.TurnPivot => new ParamText("TurnPivot", "Roll", "Where on the sole a planted foot pivots when the animation turns it. 0 is the heel, 1 is the ball."),
            LegParam.HeelRoll => new ParamText("HeelRoll", "Roll", "How much a toe-up foot rolls on its heel. 0 rotates it about the turn pivot instead."),
            LegParam.BallRoll => new ParamText("BallRoll", "Roll", "How much a heel-up foot rolls on its ball. 0 rotates it about the turn pivot instead."),
            LegParam.RollBand => new ParamText("RollBand", "Roll", "Foot pitch range around flat over which the contact moves smoothly between heel and ball. Smaller is crisper, larger is softer."),
            LegParam.SlopeAlign => new ParamText("SlopeAlign", "Ground", "How much a planted foot tilts with the ground. The animated heel and toe motion is kept on top."),
            LegParam.MaxSlopeAlign => new ParamText("MaxSlopeAlign", "Ground", "The largest tilt applied to a planted foot to follow the ground."),
            LegParam.MaxWalkableSlope => new ParamText("MaxWalkableSlope", "Ground", "Ground steeper than this is never planted on."),
            LegParam.TerrainFollow => new ParamText("TerrainFollow", "Ground", "How much a foot follows ground that is higher or lower than the floor the animation was made on."),
            LegParam.TerrainHalfLife => new ParamText("TerrainHalfLife", "Ground", "How quickly a foot adapts to a new ground height, for example at a stair edge."),
            LegParam.MaxStepHeight => new ParamText("MaxStepHeight", "Ground", "The largest ground height difference under a foot that the leg adapts to."),
            LegParam.Softness => new ParamText("Softness", "Reach", "Fraction of the leg length over which the knee eases into full extension, so it never snaps straight."),
            LegParam.MaxStretch => new ParamText("MaxStretch", "Reach", "How far the leg may stretch to reach a pin. 1 never stretches."),
            LegParam.KneeFollow => new ParamText("KneeFollow", "Reach", "1 keeps the knee bending the way the animation bends it. 0 points it along the character forward."),
            LegParam.PelvisWeight => new ParamText("PelvisWeight", "Pelvis", "How much the pelvis moves so that planted feet can reach the ground."),
            LegParam.PelvisDrop => new ParamText("PelvisDrop", "Pelvis", "The furthest the pelvis lowers."),
            LegParam.PelvisRaise => new ParamText("PelvisRaise", "Pelvis", "The furthest the pelvis rises."),
            _ => new ParamText("PelvisHalfLife", "Pelvis", "How quickly the pelvis settles. Smaller follows the ground faster.")
        };

        public static float Get(in LegParams p, LegParam field) => field switch
        {
            LegParam.Weight => p.Weight,
            LegParam.WeightHalfLife => p.WeightHalfLife,
            LegParam.PlantHeight => p.PlantHeight,
            LegParam.ReleaseHeight => p.ReleaseHeight,
            LegParam.PlantRise => p.PlantRise,
            LegParam.ReleaseRise => p.ReleaseRise,
            LegParam.PlantSpeed => p.PlantSpeed,
            LegParam.PinRadius => p.PinRadius,
            LegParam.ReleaseDistance => p.ReleaseDistance,
            LegParam.BlendSeconds => p.BlendSeconds,
            LegParam.TurnPivot => p.TurnPivot,
            LegParam.HeelRoll => p.HeelRoll,
            LegParam.BallRoll => p.BallRoll,
            LegParam.RollBand => p.RollBand,
            LegParam.SlopeAlign => p.SlopeAlign,
            LegParam.MaxSlopeAlign => p.MaxSlopeAlign,
            LegParam.MaxWalkableSlope => p.MaxWalkableSlope,
            LegParam.TerrainFollow => p.TerrainFollow,
            LegParam.TerrainHalfLife => p.TerrainHalfLife,
            LegParam.MaxStepHeight => p.MaxStepHeight,
            LegParam.Softness => p.Softness,
            LegParam.MaxStretch => p.MaxStretch,
            LegParam.KneeFollow => p.KneeFollow,
            LegParam.PelvisWeight => p.PelvisWeight,
            LegParam.PelvisDrop => p.PelvisDrop,
            LegParam.PelvisRaise => p.PelvisRaise,
            _ => p.PelvisHalfLife
        };

        public static LegParams With(in LegParams p, LegParam field, float value)
        {
            var q = p;
            switch (field)
            {
                case LegParam.Weight: q.Weight = value; break;
                case LegParam.WeightHalfLife: q.WeightHalfLife = value; break;
                case LegParam.PlantHeight: q.PlantHeight = value; break;
                case LegParam.ReleaseHeight: q.ReleaseHeight = value; break;
                case LegParam.PlantRise: q.PlantRise = value; break;
                case LegParam.ReleaseRise: q.ReleaseRise = value; break;
                case LegParam.PlantSpeed: q.PlantSpeed = value; break;
                case LegParam.PinRadius: q.PinRadius = value; break;
                case LegParam.ReleaseDistance: q.ReleaseDistance = value; break;
                case LegParam.BlendSeconds: q.BlendSeconds = value; break;
                case LegParam.TurnPivot: q.TurnPivot = value; break;
                case LegParam.HeelRoll: q.HeelRoll = value; break;
                case LegParam.BallRoll: q.BallRoll = value; break;
                case LegParam.RollBand: q.RollBand = value; break;
                case LegParam.SlopeAlign: q.SlopeAlign = value; break;
                case LegParam.MaxSlopeAlign: q.MaxSlopeAlign = value; break;
                case LegParam.MaxWalkableSlope: q.MaxWalkableSlope = value; break;
                case LegParam.TerrainFollow: q.TerrainFollow = value; break;
                case LegParam.TerrainHalfLife: q.TerrainHalfLife = value; break;
                case LegParam.MaxStepHeight: q.MaxStepHeight = value; break;
                case LegParam.Softness: q.Softness = value; break;
                case LegParam.MaxStretch: q.MaxStretch = value; break;
                case LegParam.KneeFollow: q.KneeFollow = value; break;
                case LegParam.PelvisWeight: q.PelvisWeight = value; break;
                case LegParam.PelvisDrop: q.PelvisDrop = value; break;
                case LegParam.PelvisRaise: q.PelvisRaise = value; break;
                case LegParam.PelvisHalfLife: q.PelvisHalfLife = value; break;
            }
            return q;
        }

        public static LegParams Sanitize(in LegParams p) => Prepared(p, 1f);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static LegParams Prepared(in LegParams parameters, float bodyScale)
        {
            var standard = LegParams.Standard;
            var factor = Scalar.IsFinite(bodyScale) && bodyScale > 0f ? bodyScale : 1f;
            var p = parameters;
            p.Weight = ClampField(parameters.Weight, 0f, 1f, standard.Weight);
            p.WeightHalfLife = ClampField(parameters.WeightHalfLife, 0f, 1f, standard.WeightHalfLife);
            p.PlantHeight = ClampField(parameters.PlantHeight, 0f, 0.3f, standard.PlantHeight) * factor;
            p.ReleaseHeight = ClampField(parameters.ReleaseHeight, 0f, 0.5f, standard.ReleaseHeight) * factor;
            p.PlantRise = ClampField(parameters.PlantRise, 0f, 5f, standard.PlantRise) * factor;
            p.ReleaseRise = ClampField(parameters.ReleaseRise, 0f, 10f, standard.ReleaseRise) * factor;
            p.PlantSpeed = ClampField(parameters.PlantSpeed, 0f, 20f, standard.PlantSpeed) * factor;
            p.PinRadius = ClampField(parameters.PinRadius, 0f, 1f, standard.PinRadius) * factor;
            p.ReleaseDistance = ClampField(parameters.ReleaseDistance, 0f, 2f, standard.ReleaseDistance) * factor;
            p.BlendSeconds = ClampField(parameters.BlendSeconds, 0f, 1f, standard.BlendSeconds);
            p.TurnPivot = ClampField(parameters.TurnPivot, 0f, 1f, standard.TurnPivot);
            p.HeelRoll = ClampField(parameters.HeelRoll, 0f, 1f, standard.HeelRoll);
            p.BallRoll = ClampField(parameters.BallRoll, 0f, 1f, standard.BallRoll);
            p.RollBand = ClampField(parameters.RollBand, 0f, 0.5f, standard.RollBand);
            p.SlopeAlign = ClampField(parameters.SlopeAlign, 0f, 1f, standard.SlopeAlign);
            p.MaxSlopeAlign = ClampField(parameters.MaxSlopeAlign, 0f, 1.2f, standard.MaxSlopeAlign);
            p.MaxWalkableSlope = ClampField(parameters.MaxWalkableSlope, 0f, 1.5f, standard.MaxWalkableSlope);
            p.TerrainFollow = ClampField(parameters.TerrainFollow, 0f, 1f, standard.TerrainFollow);
            p.TerrainHalfLife = ClampField(parameters.TerrainHalfLife, 0f, 1f, standard.TerrainHalfLife);
            p.MaxStepHeight = ClampField(parameters.MaxStepHeight, 0f, 1f, standard.MaxStepHeight) * factor;
            p.Softness = ClampField(parameters.Softness, 0f, 0.3f, standard.Softness);
            p.MaxStretch = ClampField(parameters.MaxStretch, 1f, 1.25f, standard.MaxStretch);
            p.KneeFollow = ClampField(parameters.KneeFollow, 0f, 1f, standard.KneeFollow);
            p.PelvisWeight = ClampField(parameters.PelvisWeight, 0f, 1f, standard.PelvisWeight);
            p.PelvisDrop = ClampField(parameters.PelvisDrop, 0f, 1f, standard.PelvisDrop) * factor;
            p.PelvisRaise = ClampField(parameters.PelvisRaise, 0f, 0.5f, standard.PelvisRaise) * factor;
            p.PelvisHalfLife = ClampField(parameters.PelvisHalfLife, 0f, 1f, standard.PelvisHalfLife);
            p.ReleaseHeight = Scalar.Max(p.ReleaseHeight, p.PlantHeight);
            p.ReleaseRise = Scalar.Max(p.ReleaseRise, p.PlantRise);
            p.ReleaseDistance = Scalar.Max(p.ReleaseDistance, p.PinRadius);
            return p;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float ClampField(float value, float minimum, float maximum, float fallback)
        {
            if (!Scalar.IsFinite(value))
                return fallback;
            if (value < minimum)
                return minimum;
            if (value > maximum)
                return maximum;
            return value;
        }

        public static LegParams Scaled(in LegParams p, float factor)
        {
            if (!Scalar.IsFinite(factor) || factor <= 0f)
                return p;
            var q = p;
            for (var i = 0; i < Count; i++)
            {
                var field = (LegParam)i;
                if (Bounds(field).ScalesWithBody)
                    q = With(q, field, Get(q, field) * factor);
            }
            return q;
        }
    }
}
