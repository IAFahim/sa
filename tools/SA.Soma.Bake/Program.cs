using System.Buffers.Binary;
using System.Text.Json;
using SA.Animation;
using SA.Animation.Content;
using SA.Motion.Numerics;
using SA.Soma;

if (args.Length > 0 && args[0] == "pose")
{
    var rest = args.ToList();
    var keepRoot = false;
    var at = rest.IndexOf("--root");
    if (at >= 0)
    {
        if (at + 1 >= rest.Count || rest[at + 1] != "last") return Fail("--root takes 'last'");
        keepRoot = true;
        rest.RemoveRange(at, 2);
    }

    if (rest.Count == 5) return ExtractPose(rest[1], rest[2], rest[3], rest[4], "", keepRoot);
    if (rest.Count == 6) return ExtractPose(rest[1], rest[2], rest[3], rest[4], rest[5], keepRoot);
}

if (args.Length != 3)
{
    Console.Error.WriteLine("usage: sa-soma-bake <humanoid-v1.safamily> <in.saib> <out.saclip>");
    Console.Error.WriteLine("       sa-soma-bake pose <humanoid-v1.safamily> <in.saclip> <time[,time...]> <soma_rest.pose> <out.pose|out_{}.pose> [--root last]");
    return 2;
}

try
{
    var family = LoadFamily(args[0], out var familyId, out var parents, out var reference);
    if (!family) return 1;

    var bytes = File.ReadAllBytes(args[1]);
    if (!ReadMotion(bytes, out var frames, out var poses, out var contacts, out var fps)) return 1;

    var error = SomaRetarget.Create(familyId, out var retarget);
    if (error != AnimationError.None) return Fail("retarget " + error);

    var samples = new Pose[frames * CanonicalHumanoid.BoneCount];
    var root = new RigidPose[frames];
    error = SomaClip.Convert(retarget!, poses, frames, SomaRig.SkeletonJointCount, SomaSpace.ModelYUp, samples, root);
    if (error != AnimationError.None) return Fail("convert " + error);

    var saContacts = new float[frames * SomaContacts.SaChannels];
    for (var f = 0; f < frames; f++)
    {
        error = SomaContacts.Merge(contacts.AsSpan(f * SomaContacts.SomaChannels, SomaContacts.SomaChannels), saContacts.AsSpan(f * SomaContacts.SaChannels, SomaContacts.SaChannels));
        if (error != AnimationError.None) return Fail("contacts " + error);
    }

    error = SomaClip.Encode(retarget!, samples, root, saContacts, frames, fps, out var clip, out var report);
    if (error != AnimationError.None) return Fail("encode " + error);

    error = SharedClipReader.Load(clip, familyId, reference, out var loaded);
    if (error != AnimationError.None || loaded == null) return Fail("readback " + error);

    File.WriteAllBytes(args[2], clip);
    Console.WriteLine($"wrote {args[2]}: {frames} frames, {clip.Length} bytes, {report.Segments} segments");
    return 0;
}
catch (IOException exception)
{
    return Fail(exception.Message);
}
catch (UnauthorizedAccessException exception)
{
    return Fail(exception.Message);
}
catch (JsonException exception)
{
    return Fail("family file: " + exception.Message);
}

static int ExtractPose(string familyPath, string clipPath, string time, string restPath, string outPath, bool keepRoot)
{
    try
    {
        if (outPath.Length == 0) return Fail("pose needs <out.pose>");
        if (!LoadFamily(familyPath, out var familyId, out _, out var reference)) return 1;
        var clipBytes = File.ReadAllBytes(clipPath);
        var error = SharedClipReader.Load(clipBytes, familyId, reference, out var clip);
        if (error != AnimationError.None || clip == null) return Fail("clip " + error);
        var tokens = time.Split(',');
        if (tokens.Length > 1 && !outPath.Contains("{}")) return Fail("several times need '{}' in <out.pose>");
        var times = new double[tokens.Length];
        var step = clip.SampleCount > 1 ? clip.Duration / (clip.SampleCount - 1) : 0.0;
        for (var i = 0; i < tokens.Length; i++)
            if (!ParseTime(tokens[i].Trim(), clip.Duration, step, out times[i])) return Fail("time must be seconds, s+Nf or e-Nf");

        var restBytes = File.ReadAllBytes(restPath);
        const int floats = SomaRig.SkeletonJointCount * SomaFrame.FloatsPerJoint;
        if (restBytes.Length != floats * sizeof(float)) return Fail("rest pose must be 539 float32 values");
        var rest = new float[floats];
        Buffer.BlockCopy(restBytes, 0, rest, 0, restBytes.Length);
        var skeletonReference = new Pose[SomaRig.SkeletonJointCount];
        for (var j = 0; j < skeletonReference.Length; j++)
        {
            var at = j * SomaFrame.FloatsPerJoint;
            skeletonReference[j] = new Pose
            {
                Position = new Float3(rest[at], rest[at + 1], rest[at + 2]),
                Rotation = Quaternion.Normalize(new Quaternion(rest[at + 3], rest[at + 4], rest[at + 5], rest[at + 6])),
                Scale = Float3.One
            };
        }

        error = SomaRetarget.Create(familyId, out var retarget);
        if (error != AnimationError.None) return Fail("retarget " + error);
        for (var i = 0; i < times.Length; i++)
        {
            var sa = new Pose[CanonicalHumanoid.BoneCount];
            error = clip.Sample(times[i], reference, sa);
            if (error != AnimationError.None) return Fail("sample " + error);
            var soma = new Pose[SomaRig.ModelJointCount];
            var saRoot = RigidPose.Identity;
            if (keepRoot && clip.Root.Length == clip.SampleCount && !RelativeRoot(clip, times[i], times[times.Length - 1], out saRoot)) return Fail("root track unusable");
            error = SomaUnretarget.ToSoma(retarget!, sa, saRoot, soma);
            if (error != AnimationError.None) return Fail("unretarget " + error);
            var skeleton = new Pose[SomaRig.SkeletonJointCount];
            error = SomaUnretarget.ToSkeleton(soma, skeletonReference, skeleton);
            if (error != AnimationError.None) return Fail("skeleton " + error);
            var output = new float[floats];
            error = SomaUnretarget.Write(skeleton, output);
            if (error != AnimationError.None) return Fail("write " + error);
            var bytes = new byte[output.Length * sizeof(float)];
            Buffer.BlockCopy(output, 0, bytes, 0, bytes.Length);
            var target = tokens.Length > 1 ? outPath.Replace("{}", i.ToString(System.Globalization.CultureInfo.InvariantCulture)) : outPath;
            File.WriteAllBytes(target, bytes);
            Console.WriteLine($"wrote {target}: t={times[i]:F3}s of {clip.Duration:F3}s");
        }

        return 0;
    }
    catch (IOException exception)
    {
        return Fail(exception.Message);
    }
    catch (UnauthorizedAccessException exception)
    {
        return Fail(exception.Message);
    }
    catch (JsonException exception)
    {
        return Fail("family file: " + exception.Message);
    }
}

static bool RelativeRoot(SharedClip clip, double seconds, double lastSeconds, out RigidPose relative) =>
    RootMotion.Delta(clip.Root, clip.Duration, lastSeconds, seconds, clip.Loop, 1f, out relative) == AnimationError.None;

static bool ParseTime(string token, double duration, double step, out double seconds)
{
    seconds = 0.0;
    var culture = System.Globalization.CultureInfo.InvariantCulture;
    if (token == "end" || token == "e") seconds = duration;
    else if (token == "start" || token == "s") seconds = 0.0;
    else if ((token.StartsWith("s+") || token.StartsWith("e-")) && token.EndsWith("f"))
    {
        if (!int.TryParse(token.AsSpan(2, token.Length - 3), System.Globalization.NumberStyles.None, culture, out var frames)) return false;
        seconds = token[0] == 's' ? frames * step : duration - frames * step;
    }
    else if (!double.TryParse(token, System.Globalization.NumberStyles.Float, culture, out seconds)) return false;
    if (!double.IsFinite(seconds)) return false;
    seconds = Math.Clamp(seconds, 0.0, duration);
    return true;
}

static int Fail(string message)
{
    Console.Error.WriteLine("error: " + message);
    return 1;
}

static bool LoadFamily(string path, out AssetId id, out int[] parents, out Pose[] reference)
{
    id = default;
    parents = Array.Empty<int>();
    reference = Array.Empty<Pose>();
    using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
    var root = doc.RootElement;
    if (!Field(root, "family", JsonValueKind.String, out var family) || string.IsNullOrWhiteSpace(family.GetString()))
        return FamilyError("family must be a nonempty string");
    var name = family.GetString()!;
    if (!Field(root, "familyVersion", JsonValueKind.Number, out var versionField) || !versionField.TryGetUInt32(out var version))
        return FamilyError("familyVersion must be an unsigned integer");
    if (!Field(root, "bones", JsonValueKind.Array, out var bones) || bones.GetArrayLength() != CanonicalHumanoid.BoneCount)
        return FamilyError($"bones must contain {CanonicalHumanoid.BoneCount} entries");
    var count = bones.GetArrayLength();
    var names = new string[count];
    parents = new int[count];
    reference = new Pose[count];
    Span<float> values = stackalloc float[4];
    var index = 0;
    foreach (var bone in bones.EnumerateArray())
    {
        if (!Field(bone, "name", JsonValueKind.String, out var boneName) || string.IsNullOrWhiteSpace(boneName.GetString()))
            return FamilyError($"bones[{index}].name must be a nonempty string");
        names[index] = boneName.GetString()!;
        if (!Field(bone, "parent", JsonValueKind.Number, out var parent) || !parent.TryGetInt32(out parents[index]))
            return FamilyError($"bones[{index}].parent must be an integer");
        if (!Field(bone, "referenceLocal", JsonValueKind.Object, out var local))
            return FamilyError($"bones[{index}].referenceLocal must be an object");
        if (!VectorField(local, "position", values[..3]))
            return FamilyError($"bones[{index}].referenceLocal.position must contain 3 finite numbers");
        var position = new Float3(values[0], values[1], values[2]);
        if (!VectorField(local, "rotation", values))
            return FamilyError($"bones[{index}].referenceLocal.rotation must contain 4 finite numbers");
        var rotation = new Quaternion(values[0], values[1], values[2], values[3]);
        if (!VectorField(local, "scale", values[..3]))
            return FamilyError($"bones[{index}].referenceLocal.scale must contain 3 finite numbers");
        reference[index] = new Pose { Position = position, Rotation = rotation, Scale = new Float3(values[0], values[1], values[2]) };
        index++;
    }

    var error = ContentIdentity.Skeleton(name, version, names, parents, reference, out id);
    if (error != AnimationError.None)
        return FamilyError("family identity " + error);
    var published = Convert.FromHexString("90cb280f14f3f02fbfe0beaeda925711d6886c2aac8e814ac04516f4946cd099");
    var canonicalId = new AssetId(BinaryPrimitives.ReadUInt64LittleEndian(published), BinaryPrimitives.ReadUInt64LittleEndian(published.AsSpan(8)),
        BinaryPrimitives.ReadUInt64LittleEndian(published.AsSpan(16)), BinaryPrimitives.ReadUInt64LittleEndian(published.AsSpan(24)));
    if (id != canonicalId)
        return FamilyError("only the published canonical Humanoid v1 family is supported");

    var canonicalParents = new int[count];
    var canonical = new Pose[count];
    if (CanonicalHumanoid.WriteReference(canonicalParents, canonical) != AnimationError.None)
        return FamilyError("compiled canonical Humanoid v1 reference is invalid");
    for (var i = 0; i < count; i++)
        if (parents[i] != canonicalParents[i] || !reference[i].Position.Equals(canonical[i].Position)
            || !reference[i].Rotation.Equals(canonical[i].Rotation) || !reference[i].Scale.Equals(canonical[i].Scale))
            return FamilyError($"bones[{i}] does not match the compiled canonical Humanoid v1 reference");
    return true;
}

static bool Field(JsonElement parent, string name, JsonValueKind kind, out JsonElement value)
{
    value = default;
    return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out value) && value.ValueKind == kind;
}

static bool VectorField(JsonElement parent, string name, Span<float> values)
{
    if (!Field(parent, name, JsonValueKind.Array, out var array) || array.GetArrayLength() != values.Length)
        return false;
    for (var i = 0; i < values.Length; i++)
        if (array[i].ValueKind != JsonValueKind.Number || !array[i].TryGetSingle(out values[i]) || !float.IsFinite(values[i]))
            return false;
    return true;
}

static bool FamilyError(string details)
{
    Fail("family file: " + details);
    return false;
}

static bool ReadMotion(byte[] bytes, out int frames, out float[] poses, out float[] contacts, out float fps)
{
    frames = 0;
    poses = Array.Empty<float>();
    contacts = Array.Empty<float>();
    fps = 0f;
    if (bytes.Length < 52 || BinaryPrimitives.ReadUInt32LittleEndian(bytes) != 0x42494153u)
    {
        Console.Error.WriteLine("error: not a .saib file");
        return false;
    }

    var version = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4));
    var axes = bytes[6];
    var units = bytes[7];
    fps = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(8));
    frames = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(10));
    var joints = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(12));
    if (version != 1 || axes != 0 || units != 0 || joints != SomaRig.SkeletonJointCount || frames < 2)
    {
        Console.Error.WriteLine("error: unsupported .saib (need version 1, Y-up, metres, 77 joints, 2+ frames)");
        return false;
    }

    var recipeLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(48));
    var start = 52 + recipeLength;
    var poseFloats = frames * joints * 7;
    var expected = start + ((poseFloats + (frames * 7) + (frames * 4)) * sizeof(float));
    if (recipeLength < 0 || bytes.Length != expected)
    {
        Console.Error.WriteLine("error: .saib length does not match its header");
        return false;
    }

    poses = new float[poseFloats];
    Buffer.BlockCopy(bytes, start, poses, 0, poseFloats * sizeof(float));
    contacts = new float[frames * 4];
    Buffer.BlockCopy(bytes, start + ((poseFloats + (frames * 7)) * sizeof(float)), contacts, 0, contacts.Length * sizeof(float));
    return true;
}
