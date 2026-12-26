using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using SA.Motion.Legs;
using SA.Motion.Numerics;

const int WarmupSeconds = 4;
const int SettleFrames = 120;
const int SampleFrames = 112;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var validateOnly = args.Length == 1 && args[0] == "--validate-only";
if (args.Length != 0 && !validateOnly)
    throw new ArgumentException("Usage: SA.Motion.MultiLegBenchmarks [--validate-only]");
(int Characters, int Legs)[] populations = [(6000, 2), (3000, 4), (2000, 6), (2000, 2), (2000, 4)];

Console.WriteLine($"runtime={RuntimeInformation.FrameworkDescription}; arch={RuntimeInformation.ProcessArchitecture}; stopwatch={Stopwatch.Frequency}; warmup_seconds={WarmupSeconds}; settle_frames={SettleFrames}; measured_frames={SampleFrames}; tiered={Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") ?? "default"}; pgo={Environment.GetEnvironmentVariable("DOTNET_TieredPGO") ?? "default"}");
Console.WriteLine(Population.ValidateFallbackRejection());
Console.WriteLine("mode,ground,characters,legs_per_character,total_legs,median_ns_leg,p90_ns_leg,median_ns_character,max_solver_managed_bytes,planted_pct,changes_pct,solved_leg_frames,expected_leg_frames,validation_solved_leg_frames,trace_sha256,validation_sha256");
var validations = new Dictionary<(int Legs, bool Tilt), (string Digest, int Solved)>();
foreach (var tilt in new[] { false, true })
foreach (var (characters, legs) in populations)
{
    if (validateOnly && characters != 12000 / legs)
        continue;
    if (!validations.TryGetValue((legs, tilt), out var validation))
    {
        validation = Population.Validate(legs, tilt);
        validations.Add((legs, tilt), validation);
    }
    if (validateOnly)
    {
        Console.WriteLine($"validated,tilted={tilt},legs={legs},solved_leg_frames={validation.Solved},sha256={validation.Digest}");
        continue;
    }
    var p = LegParams.Standard;
    var fixture = new Population(characters, legs, tilt);
    var warmDeadline = Stopwatch.GetTimestamp() + WarmupSeconds * Stopwatch.Frequency;
    var frame = 0;
    while (Stopwatch.GetTimestamp() < warmDeadline)
    {
        fixture.Drive(frame++);
        fixture.Solve(p);
    }
    fixture.Reset();
    var times = new long[SampleFrames];
    long maxBytes = 0, planted = 0, changes = 0, solved = 0;
    using var trace = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    for (frame = 0; frame < SettleFrames + SampleFrames; frame++)
    {
        fixture.Drive(frame);
        var b = GC.GetAllocatedBytesForCurrentThread();
        var t = fixture.Solve(p);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - b;
        if (frame < SettleFrames)
            continue;
        times[frame - SettleFrames] = t;
        maxBytes = Math.Max(maxBytes, allocated);
        var frameSolved = fixture.MeasureContacts(ref planted, ref changes);
        Population.RequireSolved(frameSolved, fixture.Count, $"measured {characters}x{legs}, tilted={tilt}, frame={frame}");
        solved += frameSolved;
        if (frame % 16 == 0 || frame == SettleFrames + SampleFrames - 1)
            fixture.Digest(trace);
    }
    if (maxBytes != 0)
        throw new InvalidDataException($"LegRig.Step allocated {maxBytes} managed bytes in a warmed frame ({characters}x{legs}, tilted={tilt}).");
    Array.Sort(times);
    var medianTicks = (times[SampleFrames / 2 - 1] + times[SampleFrames / 2]) / 2d;
    var median = medianTicks * 1e9 / Stopwatch.Frequency;
    var p90 = times[(int)Math.Ceiling(SampleFrames * .9) - 1] * 1e9 / Stopwatch.Frequency;
    var d = (double)SampleFrames * fixture.Count;
    Console.WriteLine($"{(characters == 2000 ? (legs == 6 ? "both" : "equal-characters") : "equal-legs")},{(tilt ? "tilted" : "flat")},{characters},{legs},{fixture.Count},{median / fixture.Count:F2},{p90 / fixture.Count:F2},{median / characters:F2},{maxBytes},{100 * planted / d:F2},{100 * changes / d:F2},{solved},{(long)SampleFrames * fixture.Count},{validation.Solved},{Convert.ToHexString(trace.GetHashAndReset())},{validation.Digest}");
}

sealed class Population
{
    const float Frame = 1f / 60f;
    static readonly Float3 Up = new(0f, 1f, 0f);
    static readonly Float3 Forward = new(0f, 0f, 1f);
    static readonly Float3 Side = new(1f, 0f, 0f);
    readonly int _characters;
    readonly int _legs;
    readonly bool _tilt;
    readonly LegRigState[] _rigs;
    readonly LegState[] _states;
    readonly LegInput[] _inputs;
    readonly FootShape[] _shapes;
    readonly LegPose[] _poses;

    public Population(int characters, int legs, bool tilt)
    {
        _characters = characters;
        _legs = legs;
        _tilt = tilt;
        _rigs = new LegRigState[characters];
        Count = characters * legs;
        _states = new LegState[Count];
        _inputs = new LegInput[Count];
        _shapes = new FootShape[Count];
        _poses = new LegPose[Count];
        for (var i = 0; i < Count; i++)
        {
            var length = i % legs;
            var heel = .043f + .003f * length;
            var ball = .122f + .004f * length;
            var height = .078f + .004f * length;
            _shapes[i] = new FootShape { Heel = new Float3(0f, -height, -heel), Ball = new Float3(0f, -height, ball) };
        }
    }

    public int Count { get; }

    public void Drive(int frame)
    {
        for (var character = 0; character < _characters; character++)
            for (var leg = 0; leg < _legs; leg++)
                _inputs[character * _legs + leg] = Gait(frame, character, leg, _legs, _tilt, _shapes[character * _legs + leg]);
    }

    public void Reset()
    {
        Array.Clear(_rigs);
        Array.Clear(_states);
        Array.Clear(_poses);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public long Solve(in LegParams parameters)
    {
        var start = Stopwatch.GetTimestamp();
        for (var character = 0; character < _characters; character++)
        {
            var first = character * _legs;
            LegRig.Step(parameters, 1f, 1f, ref _rigs[character], _states.AsSpan(first, _legs), _inputs.AsSpan(first, _legs), _shapes.AsSpan(first, _legs), Float3.Zero, Up, Forward, Frame, _poses.AsSpan(first, _legs));
        }
        return Stopwatch.GetTimestamp() - start;
    }

    public int MeasureContacts(ref long planted, ref long changes)
    {
        var solved = 0;
        for (var i = 0; i < Count; i++)
        {
            planted += _states[i].Planted;
            changes += _states[i].Changed;
            solved += _poses[i].Solved == 1 ? 1 : 0;
        }
        return solved;
    }

    public static void RequireSolved(int solved, int expected, string scope)
    {
        if (solved != expected)
            throw new InvalidDataException($"{scope}: only {solved}/{expected} legs solved.");
    }

    public static string ValidateFallbackRejection()
    {
        var fixture = new Population(1, 4, false);
        var p = LegParams.Standard;
        fixture.Drive(0);
        fixture._inputs[1].Knee = fixture._inputs[1].Hip;
        fixture.Solve(p);
        long planted = 0, changes = 0;
        var solved = fixture.MeasureContacts(ref planted, ref changes);
        const string scope = "fallback probe (zero-length upper bone)";
        if (!PoseIsUsable(fixture._states[1], fixture._poses[1], p) || fixture._poses[1].Solved != 0 || solved != 3)
            throw new InvalidDataException($"{scope}: did not reproduce the valid-looking fallback.");
        try
        {
            RequireSolved(solved, fixture.Count, scope);
        }
        catch (InvalidDataException)
        {
            return $"{scope}: rejected {solved}/{fixture.Count} solved";
        }
        throw new InvalidDataException($"{scope}: acceptance check did not reject the fallback.");
    }

    public void Digest(IncrementalHash hash)
    {
        Span<float> values = stackalloc float[19];
        foreach (ref readonly var pose in _poses.AsSpan())
        {
            values[0] = pose.Ankle.X; values[1] = pose.Ankle.Y; values[2] = pose.Ankle.Z;
            values[3] = pose.Contact.X; values[4] = pose.Contact.Y; values[5] = pose.Contact.Z;
            values[6] = pose.Upper.X; values[7] = pose.Upper.Y; values[8] = pose.Upper.Z; values[9] = pose.Upper.W;
            values[10] = pose.Lower.X; values[11] = pose.Lower.Y; values[12] = pose.Lower.Z; values[13] = pose.Lower.W;
            values[14] = pose.Foot.X; values[15] = pose.Foot.Y; values[16] = pose.Foot.Z; values[17] = pose.Foot.W;
            values[18] = pose.Stretch;
            hash.AppendData(MemoryMarshal.AsBytes(values));
            hash.AppendData([pose.Planted, pose.Solved]);
        }
    }

    public static (string Digest, int Solved) Validate(int legs, bool tilt)
    {
        const int characters = 12;
        const int frames = 144;
        var solved = 0;
        var original = new Population(characters, legs, tilt);
        var reversed = new Population(characters, legs, tilt);
        var uncoupled = new Population(characters, legs, tilt);
        var singles = new Population(characters * legs, 1, tilt);
        var p = LegParams.Standard;
        var noPelvis = p;
        noPelvis.PelvisWeight = 0f;
        var moved = false;
        var nonFlat = false;
        var plants = new bool[legs];
        var frees = new bool[legs];
        var last = new bool[legs];
        var changes = new int[legs];
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var frame = 0; frame < frames; frame++)
        {
            original.Drive(frame);
            original._inputs.CopyTo(uncoupled._inputs, 0);
            original._inputs.CopyTo(singles._inputs, 0);
            original._shapes.CopyTo(singles._shapes, 0);
            for (var c = 0; c < characters; c++)
                for (var l = 0; l < legs; l++)
                {
                    var a = c * legs + l;
                    var b = c * legs + legs - l - 1;
                    reversed._inputs[b] = original._inputs[a];
                    reversed._shapes[b] = original._shapes[a];
                }
            original.Solve(p);
            reversed.Solve(p);
            uncoupled.Solve(noPelvis);
            singles.Solve(noPelvis);
            for (var c = 0; c < characters; c++)
            {
                Same(original._rigs[c], reversed._rigs[c]);
                moved |= MathF.Abs(original._rigs[c].Pelvis.Value) > 1e-5f;
                for (var l = 0; l < legs; l++)
                {
                    var a = c * legs + l;
                    var b = c * legs + legs - l - 1;
                    ref readonly var x = ref original._inputs[a];
                    ref readonly var y = ref original._poses[a];
                    Same(x, reversed._inputs[b]);
                    Same(original._shapes[a], reversed._shapes[b]);
                    Same(original._states[a], reversed._states[b]);
                    Same(y, reversed._poses[b]);
                    Same(uncoupled._states[a], singles._states[a]);
                    Same(uncoupled._poses[a], singles._poses[a]);
                    if (!PoseIsUsable(original._states[a], y, p))
                        throw new InvalidDataException($"Nonphysical output: legs={legs} tilt={tilt} frame={frame} character={c} leg={l} stretch={y.Stretch}.");
                    solved += y.Solved == 1 ? 1 : 0;
                    if (uncoupled._poses[a].Solved != 1)
                        throw new InvalidDataException($"Uncoupled validation fallback: legs={legs} tilt={tilt} frame={frame} character={c} leg={l}.");
                    if (c != 0)
                        continue;
                    for (var other = 0; other < l; other++)
                    {
                        var delta = x.Hip - original._inputs[other].Hip;
                        if (delta.Length < .1f)
                            throw new InvalidDataException($"Legs overlap: {legs}/{l}/{other}.");
                    }
                    var planted = y.Planted != 0;
                    if (planted && tilt && (x.Ground.Normal - Up).Length > .01f) nonFlat = true;
                    plants[l] |= planted;
                    frees[l] |= !planted;
                    if (frame != 0 && planted != last[l]) changes[l]++;
                    last[l] = planted;
                }
            }
            original.Digest(hash);
        }
        RequireSolved(solved, characters * legs * frames, $"validation {legs} legs, tilted={tilt}");
        if (!moved || (tilt && !nonFlat))
            throw new InvalidDataException($"Insufficient shared-pelvis or tilted-ground exercise for {legs} legs.");
        for (var leg = 0; leg < legs; leg++)
            if (!plants[leg] || !frees[leg] || changes[leg] < 2)
                throw new InvalidDataException($"Leg {leg} of {legs} did not complete plant/release cycles.");
        return (Convert.ToHexString(hash.GetHashAndReset()), solved);
    }

    static bool PoseIsUsable(in LegState state, in LegPose y, in LegParams p) =>
        state.HasPrevious == 1 && y.Ankle.IsFinite && y.Contact.IsFinite && y.Upper.IsValidRotation && y.Lower.IsValidRotation
        && y.Foot.IsValidRotation && float.IsFinite(y.Stretch) && y.Stretch >= .99f && y.Stretch <= p.MaxStretch + .001f
        && state.Planted == y.Planted;

    static void Same<T>(in T value, in T other) where T : struct
    {
        if (!EqualityComparer<T>.Default.Equals(value, other))
            throw new InvalidDataException($"Replayed {typeof(T).Name} differed.");
    }

    static LegInput Gait(int frame, int character, int leg, int legCount, bool tilt, in FootShape shape)
    {
        var pair = leg / 2;
        var side = (leg & 1) == 0 ? -1f : 1f;
        var groupZ = legCount switch { 4 => (pair == 0 ? .47f : -.43f), 6 => .52f - pair * .52f, _ => 0f };
        var phaseOffset = ((pair + (leg & 1)) & 1) * .5 + .018 * leg;
        var cycle = frame * (1.08 + .06 * (character % 5)) / 60.0 + character * .6180339887 + phaseOffset;
        var phase = (float)((cycle - Math.Floor(cycle)) * (2.0 * Math.PI));
        var sin = MathF.Sin(phase);
        var cos = MathF.Cos(phase);
        var lift = MathF.Max(0f, cos);
        var hipX = side * (legCount == 2 ? .115f : .168f + .014f * pair);
        var hip = new Float3(hipX, .91f + .009f * pair + .008f * sin, groupZ);
        var ankle = new Float3(hipX + side * (.016f + .004f * sin), -shape.Heel.Y + (.119f + .009f * pair) * lift, groupZ + (.165f + .008f * leg) * sin);
        var delta = ankle - hip;
        var distance = delta.Length;
        var direction = delta / distance;
        var bend = Forward - direction * Float3.Dot(Forward, direction);
        var along = distance * .5f;
        var bone = .445f + pair * .007f + (leg & 1) * .003f;
        var knee = hip + direction * along + bend / bend.Length * MathF.Sqrt(bone * bone - along * along);
        var sx = tilt ? (character % 2 == 0 ? .084f : -.108f) : 0f;
        var sz = tilt ? .088f + .019f * (character % 7) : 0f;
        var normal = new Float3(-sx, 1f, -sz);
        return new LegInput
        {
            Hip = hip,
            Knee = knee,
            Ankle = ankle,
            Upper = Quaternion.AxisAngle(Side, .28f * sin - .022f * pair),
            Lower = Quaternion.AxisAngle(Side, -.43f * cos + .011f * leg),
            Foot = Quaternion.Multiply(Quaternion.AxisAngle(Up, .09f * sin + side * .04f), Quaternion.AxisAngle(Side, -.25f * sin)),
            Ground = new GroundHit { Hit = 1, Point = new Float3(ankle.X, sx * ankle.X + sz * ankle.Z, ankle.Z), Normal = normal / normal.Length },
            ContactAuthored = (byte)(character % 4 == 3 ? 1 : 0),
            Contact = cos < -.05f ? 1f : 0f
        };
    }
}

