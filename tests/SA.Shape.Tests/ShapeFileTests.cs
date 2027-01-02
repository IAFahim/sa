using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using SA.Animation;
using SA.Animation.Content;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Shape.Tests;

public class ShapeFileTests
{
    internal static readonly string[] BoneNames = ["Root", "Hips", "LeftThigh", "LeftShin", "LeftFoot", "RightThigh", "RightShin", "RightFoot"];
    internal static readonly string[] MeshNames = ["leftCalf", "rightCalf"];
    static readonly int[] Parents = [-1, 0, 1, 2, 3, 1, 5, 6];
    const string TargetHex = "0500000000000000060000000000000007000000000000000800000000000000";
    const string GoldenHash = "f215f7ec40534784735bfcce78d59eec317357c8f57610b2740aa54b1d8e70f7";
    const string FreeHash = "e92fdb243bb7197e8d648c78e5f53950df2f19ac9b74189da7719de0ae5d4041";
    const string DocHead = "{\"schemaVersion\": 1, \"targetRigId\": \"" + TargetHex + "\", \"units\": \"metres\", \"up\": \"+Y\", \"grounding\": \"KeepBase\", \"supports\": [{\"bone\": 4, \"offset\": [0, -0.1, 0.05]}, {\"bone\": 7, \"offset\": [0, -0.1, 0.05]}]";

    internal static string FixturePath(string name)
    {
        string dir = AppContext.BaseDirectory;
        for (int i = 0; i < 12; i++)
        {
            string candidate = Path.Combine(dir, "tests", "SA.Shape.Tests", "Fixtures", name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
            string? parent = Path.GetDirectoryName(dir);
            if (parent == null || parent == dir)
            {
                break;
            }
            dir = parent;
        }
        return Path.Combine(AppContext.BaseDirectory, name);
    }

    internal static byte[] Utf8(string text)
    {
        return Encoding.UTF8.GetBytes(text);
    }

    internal static string HexOf(AssetId id)
    {
        byte[] bytes = new byte[32];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(0), id.A);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(8), id.B);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(16), id.C);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(24), id.D);
        char[] chars = new char[64];
        const string digits = "0123456789abcdef";
        for (int i = 0; i < 32; i++)
        {
            chars[i * 2] = digits[bytes[i] >> 4];
            chars[i * 2 + 1] = digits[bytes[i] & 15];
        }
        return new string(chars);
    }

    internal static Float3[] BaseOffsets()
    {
        return [new Float3(0, 0, 0), new Float3(0, 1, 0), new Float3(-0.11f, -0.02f, 0), new Float3(0, -0.45f, 0),
            new Float3(0, -0.45f, 0), new Float3(0.11f, -0.02f, 0), new Float3(0, -0.45f, 0), new Float3(0, -0.45f, 0)];
    }

    static Pose[] Calibration()
    {
        Float3[] rest = BaseOffsets();
        Pose[] poses = new Pose[rest.Length];
        for (int i = 0; i < rest.Length; i++)
        {
            poses[i] = new Pose { Position = rest[i], Rotation = Quaternion.Identity, Scale = Float3.One };
        }
        return poses;
    }

    static void Compile(Pose[] calibration, int sourceHips, int targetHips, out RetargetBinding binding, out RetargetRow[] rows)
    {
        int[] map = new int[Parents.Length];
        for (int i = 0; i < map.Length; i++)
        {
            map[i] = i;
        }
        rows = new RetargetRow[Parents.Length];
        Assert.Equal(AnimationError.None, RetargetTable.Compile(ShapeFixture.FamilyId, ShapeFixture.TargetId, Parents, calibration,
            Parents, calibration, map, sourceHips, targetHips, 1f, new RigidPose[Parents.Length * 2], rows, out binding));
    }

    static string Doc(string inner)
    {
        return DocHead + ", " + inner + "}";
    }

    [Fact]
    public void GoldenFileParsesAndHashMatchesCommittedValue()
    {
        byte[] json = File.ReadAllBytes(FixturePath("shape-golden.sashape"));
        Assert.Equal(AnimationError.None, ShapeFile.Load(json, BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out ShapeAsset? asset));
        ShapeAsset a = Assert.IsType<ShapeAsset>(asset);
        Assert.Equal(ShapeFixture.TargetId, a.Target);
        Assert.Equal(ShapeGrounding.KeepBase, a.Grounding);
        Assert.Equal(4, a.SupportA.Bone);
        Assert.Equal(new Float3(0, -0.1f, 0.05f), a.SupportA.Offset);
        Assert.Equal(7, a.SupportB.Bone);
        Assert.Equal(0.25f, a.MinimumLength);
        Assert.Equal(4f, a.MaximumLength);
        Assert.Equal(0.125f, a.MinimumSkinScale);
        Assert.Equal(8f, a.MaximumSkinScale);
        Assert.Equal(3, a.Channels.Length);
        Assert.Equal(1u, a.Channels[0].Id);
        Assert.Equal(2u, a.Channels[1].Id);
        Assert.Equal(3u, a.Channels[2].Id);
        Assert.Equal(6, a.Offsets.Length);
        Assert.Equal(6, a.Skin.Length);
        Assert.Equal(8, a.Frames.Length);
        Assert.Equal(2, a.Morphs.Length);
        Assert.Equal("leftCalf", a.MorphNames[0]);
        Assert.Equal(2, a.MorphEffects.Length);
        Assert.Equal(GoldenHash, HexOf(a.Definition));
        Assert.True(ShapeFile.CanonicalBytes(a, out byte[] first) == AnimationError.None);
        Assert.True(ShapeFile.CanonicalBytes(a, out byte[] second) == AnimationError.None);
        Assert.Equal(first, second);
        Assert.Equal(GoldenHash, HexOf(ShapeFile.DefinitionId(first)));
    }

    [Fact]
    public void GoldenNeutralRestoresBaseAndExtremaStayBounded()
    {
        byte[] json = File.ReadAllBytes(FixturePath("shape-golden.sashape"));
        Assert.Equal(AnimationError.None, ShapeFile.Load(json, BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out ShapeAsset? asset));
        ShapeAsset a = Assert.IsType<ShapeAsset>(asset);
        Compile(Calibration(), 1, 1, out RetargetBinding binding, out RetargetRow[] rows);
        Float3[] offsets = new Float3[8];
        float[] lengths = new float[8];
        float[] scales = new float[8];
        Float3[] skinScales = new Float3[8];
        Affine[] deformations = new Affine[8];
        RigidPose[] models = new RigidPose[8];
        ShapeWorkspace workspace = new ShapeWorkspace(offsets, lengths, scales, skinScales, deformations, models);
        float[] values = new float[3];
        Assert.Equal(AnimationError.None, ShapeRig.Evaluate(a.View(), binding, rows, values, 1, workspace, out ShapeGeometry geometry));
        Float3[] rest = BaseOffsets();
        for (int i = 0; i < rest.Length; i++)
        {
            Assert.Equal(rest[i], offsets[i]);
        }
        Assert.Equal(1f, geometry.Retarget.HeightRatio);
        float[][] corners = [[1, 1, 1], [-1, -1, -1], [0, 1, -1], [0.5f, -0.3f, 0.7f]];
        foreach (float[] corner in corners)
        {
            Assert.Equal(AnimationError.None, ShapeRig.Evaluate(a.View(), binding, rows, corner, 2, workspace, out _));
            for (int i = 0; i < rest.Length; i++)
            {
                Assert.InRange(lengths[i], 0.25f, 4f);
            }
        }
        float[] weights = new float[2];
        Assert.Equal(AnimationError.None, ShapeMorphs.Evaluate(a.Channels, values, a.Morphs, a.MorphEffects, weights));
        Assert.Equal(new float[] { 0f, 0f }, weights);
        Assert.Equal(AnimationError.None, ShapeMorphs.Evaluate(a.Channels, [0f, 1f, 0f], a.Morphs, a.MorphEffects, weights));
        Assert.Equal(new float[] { 0.5f, 0f }, weights);
        Assert.Equal(AnimationError.None, ShapeRig.Evaluate(a.View(), binding, rows, [1f, 0f, 0f], 3, workspace, out _));
        Assert.InRange(lengths[3], 1.249f, 1.251f);
    }

    [Fact]
    public void FreeGroundingFixtureLoadsWithoutFramesOrMorphs()
    {
        byte[] json = File.ReadAllBytes(FixturePath("shape-free.sashape"));
        Assert.Equal(AnimationError.None, ShapeFile.Load(json, BoneNames, [], ShapeFixture.TargetId, BaseOffsets(), out ShapeAsset? asset));
        ShapeAsset a = Assert.IsType<ShapeAsset>(asset);
        Assert.Equal(ShapeGrounding.Free, a.Grounding);
        Assert.Empty(a.Frames);
        Assert.Empty(a.Morphs);
        Assert.Empty(a.MorphEffects);
        Assert.Equal(FreeHash, HexOf(a.Definition));
        Compile(Calibration(), -1, -1, out RetargetBinding binding, out RetargetRow[] rows);
        Float3[] offsets = new Float3[8];
        float[] lengths = new float[8];
        float[] scales = new float[8];
        Float3[] skinScales = new Float3[8];
        Affine[] deformations = new Affine[8];
        RigidPose[] models = new RigidPose[8];
        ShapeWorkspace workspace = new ShapeWorkspace(offsets, lengths, scales, skinScales, deformations, models);
        Assert.Equal(AnimationError.None, ShapeRig.Evaluate(a.View(), binding, rows, [0f], 1, workspace, out _));
        Float3[] rest = BaseOffsets();
        for (int i = 0; i < rest.Length; i++)
        {
            Assert.Equal(rest[i], offsets[i]);
        }
        Assert.Equal(AnimationError.None, ShapeRig.Evaluate(a.View(), binding, rows, [1f], 2, workspace, out _));
        Assert.InRange(lengths[2], 1.499f, 1.501f);
    }

    [Fact]
    public void WhitespaceAndUnknownFieldsDoNotChangeCanonicalBytes()
    {
        string golden = File.ReadAllText(FixturePath("shape-golden.sashape"));
        Assert.Equal(AnimationError.None, ShapeFile.Parse(Utf8(golden), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out ShapeAsset? first));
        string variant = "\n  " + golden.Replace("\"morphEffects\"", "\"provenance\": {\"author\": \"shape\", \"tags\": [\"a\", \"b\"]}, \"morphEffects\"") + "\n";
        Assert.Equal(AnimationError.None, ShapeFile.Parse(Utf8(variant), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out ShapeAsset? second));
        ShapeAsset a = Assert.IsType<ShapeAsset>(first);
        ShapeAsset b = Assert.IsType<ShapeAsset>(second);
        Assert.True(ShapeFile.CanonicalBytes(a, out byte[] aBytes) == AnimationError.None);
        Assert.True(ShapeFile.CanonicalBytes(b, out byte[] bBytes) == AnimationError.None);
        Assert.Equal(aBytes, bBytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"a\":}")]
    [InlineData("{\"schemaVersion\": 2}")]
    [InlineData("{\"schemaVersion\": 1, \"schemaVersion\": 1}")]
    [InlineData("{\"schemaVersion\": 1, \"targetRigId\": \"abc\"}")]
    [InlineData("{\"schemaVersion\": 1, \"targetRigId\": \"" + TargetHex + "\", \"units\": \"meters\"}")]
    [InlineData("{\"schemaVersion\": 1, \"targetRigId\": \"" + TargetHex + "\", \"units\": \"metres\", \"up\": \"-Y\"}")]
    [InlineData("{\"schemaVersion\": 1, \"targetRigId\": \"" + TargetHex + "\", \"units\": \"metres\", \"up\": \"+Y\", \"grounding\": \"Nope\"}")]
    [InlineData(DocHead + ", \"lengthRange\": [1]}")]
    [InlineData(DocHead + "} trailing")]
    [InlineData(DocHead + ", \"units\": \"metres\"}")]
    public void MalformedJsonReturnsInvalidFormat(string body)
    {
        Assert.Equal(AnimationError.InvalidFormat, ShapeFile.Parse(Utf8(body), BoneNames, [], default, BaseOffsets(), out _));
    }

    [Fact]
    public void InvalidUtf8AndDeepNestingReturnInvalidFormat()
    {
        Assert.Equal(AnimationError.InvalidFormat, ShapeFile.Parse(new byte[] { 255, 254, 0, 128 }, BoneNames, [], default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidFormat, ShapeFile.Parse(Utf8("{\"k\": " + new string('[', 40)), BoneNames, [], default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidFormat, ShapeFile.Parse(Utf8("{\"k\": \"\\ud800\"}"), BoneNames, [], default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidFormat, ShapeFile.Parse(Utf8("{\"k\": \"a\u0001b\"}"), BoneNames, [], default, BaseOffsets(), out _));
    }

    [Fact]
    public void CorruptDefinitionIdReturnsCorruptData()
    {
        string golden = File.ReadAllText(FixturePath("shape-golden.sashape"));
        string flipped = golden.Replace(GoldenHash, GoldenHash.Substring(0, 63) + (GoldenHash[63] == '0' ? "1" : "0"));
        Assert.Equal(AnimationError.CorruptData, ShapeFile.Load(Utf8(flipped), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out _));
        string stripped = golden.Replace("  \"definitionId\": \"" + GoldenHash + "\",\n", "");
        Assert.Equal(AnimationError.InvalidFormat, ShapeFile.Load(Utf8(stripped), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out _));
    }

    [Fact]
    public void BadReferencesReturnInvalidTable()
    {
        string golden = File.ReadAllText(FixturePath("shape-golden.sashape"));
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Parse(Utf8(golden.Replace("\"LeftFoot\"", "\"NoSuchBone\"")), BoneNames, MeshNames, default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Parse(Utf8(golden.Replace("\"bone\": 2", "\"bone\": 0")), BoneNames, MeshNames, default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Parse(Utf8(golden.Replace("\"channel\": 0", "\"channel\": 9")), BoneNames, MeshNames, default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Parse(Utf8(golden.Replace("\"morph\": \"leftCalf\"", "\"morph\": \"nope\"")), BoneNames, MeshNames, default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Parse(Utf8(golden.Replace("\"lengthRange\": [0.25, 4]", "\"lengthRange\": [2, 1]")), BoneNames, MeshNames, default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Parse(Utf8(golden.Replace("    { \"basis\": [0, 0, 0, -1], \"pivot\": [0, 0, 0] },\n", "")), BoneNames, MeshNames, default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Parse(Utf8(golden), BoneNames, MeshNames, new AssetId(1, 2, 3, 4), BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Parse(Utf8(golden), BoneNames, [], default, BaseOffsets(), out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CanonicalBoneAliasesAreRejectedBeforeNameResolution(bool reverse)
    {
        string[] bones = (string[])BoneNames.Clone();
        bones[2] = reverse ? "e\u0301" : "\u00e9";
        bones[5] = reverse ? "\u00e9" : "e\u0301";
        byte[] document = Utf8(Doc("\"channels\": [{\"id\": 1, \"min\": -1, \"max\": 1}], \"offsetEffects\": [{\"channel\": 0, \"bone\": \"\\u00e9\", \"logLength\": 0.1}]"));
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Parse(document, bones, [], default, BaseOffsets(), out ShapeAsset? asset));
        Assert.Null(asset);
    }

    [Theory]
    [InlineData("\u00e9", "e\u0301")]
    [InlineData("e\u0301", "\u00e9")]
    [InlineData("\u00e9", "\u00e9")]
    [InlineData("e\u0301", "e\u0301")]
    public void UniqueCanonicalBoneNamesMatchNumericReferences(string tableName, string referenceName)
    {
        string[] bones = (string[])BoneNames.Clone();
        bones[2] = tableName;
        string prefix = "\"channels\": [{\"id\": 1, \"min\": -1, \"max\": 1}], \"offsetEffects\": [{\"channel\": 0, \"bone\": ";
        string suffix = ", \"logLength\": 0.1}]";
        Assert.Equal(AnimationError.None, ShapeFile.Parse(Utf8(Doc(prefix + "\"" + referenceName + "\"" + suffix)), bones, [], default, BaseOffsets(), out ShapeAsset? named));
        Assert.Equal(AnimationError.None, ShapeFile.Parse(Utf8(Doc(prefix + "2" + suffix)), bones, [], default, BaseOffsets(), out ShapeAsset? numeric));
        Assert.NotNull(named);
        Assert.NotNull(numeric);
        Assert.Equal(2, named.Offsets[0].Bone);
        Assert.Equal(numeric.Definition, named.Definition);
        Assert.Equal(AnimationError.None, ShapeFile.CanonicalBytes(named, out byte[] a));
        Assert.Equal(AnimationError.None, ShapeFile.CanonicalBytes(numeric, out byte[] b));
        Assert.Equal(a, b);
    }

    [Theory]
    [InlineData("\uac01", "\u1100\u1161\u11a8", AnimationError.InvalidTable)]
    [InlineData("q\u0301\u0327", "q\u0327\u0301", AnimationError.InvalidTable)]
    [InlineData("Arm", "Arm", AnimationError.InvalidTable)]
    [InlineData("Arm", "arm", AnimationError.None)]
    [InlineData("fi", "\ufb01", AnimationError.None)]
    public void NumericFileChecksUnusedBoneNamesByOrdinalNfc(string first, string second, AnimationError expected)
    {
        byte[] json = File.ReadAllBytes(FixturePath("shape-free.sashape"));
        string[] bones = (string[])BoneNames.Clone();
        bones[1] = first;
        bones[6] = second;
        Assert.Equal(expected, ShapeFile.Load(json, bones, [], ShapeFixture.TargetId, BaseOffsets(), out ShapeAsset? asset));
        Assert.Equal(expected == AnimationError.None, asset != null);
    }

    [Fact]
    public void MalformedUtf16BoneNameReturnsInvalidTable()
    {
        byte[] json = File.ReadAllBytes(FixturePath("shape-free.sashape"));
        string[] bones = (string[])BoneNames.Clone();
        bones[1] = "\ud800";
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Load(json, bones, [], ShapeFixture.TargetId, BaseOffsets(), out ShapeAsset? asset));
        Assert.Null(asset);
    }

    [Theory]
    [InlineData(0xd800)]
    [InlineData(0xdc00)]
    [InlineData(0xfffe)]
    public void NamesThatCannotBeNormalizedReturnAnErrorOnEveryHost(int unit)
    {
        string broken = "a" + (char)unit + "b";
        byte[] plain = Utf8(Doc("\"channels\": [{\"id\": 1, \"min\": -1, \"max\": 1}]"));
        string[] bones = (string[])BoneNames.Clone();
        bones[1] = broken;
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Parse(plain, bones, [], default, BaseOffsets(), out ShapeAsset? asset));
        Assert.Null(asset);
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Parse(plain, BoneNames, ["leftCalf", broken], default, BaseOffsets(), out asset));
        Assert.Null(asset);
        string named = "\"channels\": [{\"id\": 1, \"min\": -1, \"max\": 1}], \"skinEffects\": [{\"channel\": 0, \"bone\": \"a\\u" + unit.ToString("x4") + "b\", \"logScale\": [0, 0, 0]}]";
        Assert.Equal(AnimationError.InvalidFormat, ShapeFile.Parse(Utf8(Doc(named)), BoneNames, [], default, BaseOffsets(), out asset));
        Assert.Null(asset);
        string golden = File.ReadAllText(FixturePath("shape-golden.sashape"));
        Assert.Equal(AnimationError.None, ShapeFile.Load(Utf8(golden), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out asset));
        Assert.NotNull(asset);
        asset.MorphNames[0] = broken;
        Assert.Equal(AnimationError.InvalidFormat, ShapeFile.CanonicalBytes(asset, out _));
    }

    [Fact]
    public void BadChannelsReturnInvalidFrame()
    {
        Assert.Equal(AnimationError.InvalidFrame, ShapeFile.Parse(Utf8(Doc("\"channels\": [{\"id\": 1, \"min\": -1, \"max\": 1}, {\"id\": 1, \"min\": -1, \"max\": 1}]")), BoneNames, [], default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidFrame, ShapeFile.Parse(Utf8(Doc("\"channels\": [{\"id\": 1, \"min\": 1, \"max\": -1}]")), BoneNames, [], default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidFrame, ShapeFile.Parse(Utf8(Doc("\"channels\": [{\"id\": 1, \"min\": -1, \"max\": 1, \"default\": 5}]")), BoneNames, [], default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidFrame, ShapeFile.Parse(Utf8(Doc("\"channels\": [{\"id\": 1, \"min\": -1, \"max\": 1, \"halfLifeSeconds\": -2}]")), BoneNames, [], default, BaseOffsets(), out _));
    }

    [Fact]
    public void IntervalOverflowAndReversalAreRejected()
    {
        Assert.Equal(AnimationError.InvalidFrame, ShapeFile.Parse(Utf8(Doc("\"channels\": [{\"id\": 1, \"min\": -1, \"max\": 1}], \"offsetEffects\": [{\"channel\": 0, \"bone\": 2, \"logLength\": 100}]")), BoneNames, [], default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidFrame, ShapeFile.Parse(Utf8(Doc("\"channels\": [{\"id\": 1, \"min\": -1, \"max\": 1}], \"skinEffects\": [{\"channel\": 0, \"bone\": 2, \"logScale\": [0, 100, 0]}]")), BoneNames, [], default, BaseOffsets(), out _));
        Assert.Equal(AnimationError.InvalidTable, ShapeFile.Parse(Utf8(Doc("\"channels\": [{\"id\": 1, \"min\": -1, \"max\": 1}], \"offsetEffects\": [{\"channel\": 0, \"bone\": 2, \"delta\": [50, 0, 0]}]")), BoneNames, [], default, BaseOffsets(), out _));
        StringBuilder many = new StringBuilder("[");
        for (int i = 0; i < 129; i++)
        {
            if (i != 0)
            {
                many.Append(", ");
            }
            many.Append("{\"id\": ").Append(i).Append(", \"min\": -1, \"max\": 1}");
        }
        many.Append("]");
        Assert.Equal(AnimationError.CapacityExceeded, ShapeFile.Parse(Utf8(Doc("\"channels\": " + many.ToString())), BoneNames, [], default, BaseOffsets(), out _));
    }

    [Fact]
    public void HostileInputNeverThrows()
    {
        Assert.NotEqual(AnimationError.None, ShapeFile.Parse(Array.Empty<byte>(), BoneNames, [], default, BaseOffsets(), out _));
        Assert.NotEqual(AnimationError.None, ShapeFile.Parse(new byte[] { 0, 1, 2, 255 }, BoneNames, [], default, BaseOffsets(), out _));
        Assert.NotEqual(AnimationError.None, ShapeFile.Parse(Utf8("{"), BoneNames, [], default, BaseOffsets(), out _));
        Assert.NotEqual(AnimationError.None, ShapeFile.Parse(Utf8("[1, 2, 3]"), BoneNames, [], default, BaseOffsets(), out _));
        Assert.NotEqual(AnimationError.None, ShapeFile.Parse(Utf8(Doc("\"channels\": [{\"id\": 1, \"min\": -1e999, \"max\": 1}]")), BoneNames, [], default, BaseOffsets(), out _));
        Assert.NotEqual(AnimationError.None, ShapeFile.Parse(Utf8(Doc("\"channels\": [{\"id\": 1, \"min\": -1, \"max\": 1}]")), new string[0], [], default, BaseOffsets(), out _));
    }

    static float[] IntervalBoundaryLogs()
    {
        var q = BitConverter.Int32BitsToSingle(0x3f097214);
        var b = BitConverter.Int32BitsToSingle(0x3d00000a);
        return [q, b, b, b, b, b];
    }

    static ShapeAsset IntervalBoundaryAsset(float[] logs, string upper, string lower = "0.5")
    {
        var effects = new StringBuilder();
        foreach (var log in logs)
        {
            if (effects.Length != 0) effects.Append(',');
            effects.Append("{\"channel\":0,\"bone\":3,\"logLength\":")
                .Append(log.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('}');
        }
        var json = Doc("\"lengthRange\":[" + lower + "," + upper + "],\"channels\":[{\"id\":1,\"min\":0,\"max\":1,\"default\":0}],\"offsetEffects\":[" + effects + "]");
        Assert.Equal(AnimationError.None, ShapeFile.Parse(Utf8(json), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var parsed));
        var asset = Assert.IsType<ShapeAsset>(parsed);
        Assert.Equal(logs.Length, asset.Offsets.Length);
        for (var i = 0; i < logs.Length; i++)
            Assert.Equal(BitConverter.SingleToInt32Bits(logs[i]), BitConverter.SingleToInt32Bits(asset.Offsets[i].LogLength));
        var authored = json.Insert(json.Length - 1, ",\"definitionId\":\"" + HexOf(asset.Definition) + "\"");
        Assert.Equal(AnimationError.None, ShapeFile.Load(Utf8(authored), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var loaded));
        var read = Assert.IsType<ShapeAsset>(loaded);
        Assert.Equal(asset.Definition, read.Definition);
        return read;
    }

    static AnimationError IntervalBoundaryEvaluate(ShapeAsset asset, float amount, out float length)
        => IntervalBoundaryEvaluate(asset.View(), amount, out length, out _, out _);

    static AnimationError IntervalBoundaryEvaluate(in ShapeDefinition definition, float amount, out float length, out Float3[] offsets, out ShapeGeometry geometry)
    {
        Compile(Calibration(), 1, 1, out var binding, out var rows);
        offsets = new Float3[Parents.Length];
        var lengths = new float[Parents.Length];
        var scales = new float[Parents.Length];
        var skinScales = new Float3[Parents.Length];
        var deformations = new Affine[Parents.Length];
        var models = new RigidPose[Parents.Length];
        var workspace = new ShapeWorkspace(offsets, lengths, scales, skinScales, deformations, models);
        var status = ShapeRig.Evaluate(definition, binding, rows, [amount], 1, workspace, out geometry);
        length = lengths[3];
        return status;
    }

    static string WideEndpointJson(float[] logs, int sign, float minimum, float maximum)
    {
        var effects = new StringBuilder();
        foreach (var log in logs)
        {
            if (effects.Length != 0) effects.Append(',');
            effects.Append("{\"channel\":0,\"bone\":3,\"logLength\":")
                .Append(log.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('}');
        }
        var low = minimum.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        var high = maximum.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        var initial = sign > 0 ? "-1.7014118e38" : "1.7014118e38";
        return Doc("\"lengthRange\":[" + low + "," + high + "],\"channels\":[{\"id\":1,\"min\":-1.7014118e38,\"max\":1.7014118e38,\"halfLifeSeconds\":0,\"default\":" + initial + "}],\"offsetEffects\":[" + effects + "]");
    }

    static ShapeAsset WideEndpointAsset(float[] logs, int sign, float minimum = .5f, float maximum = 2f)
    {
        var json = WideEndpointJson(logs, sign, minimum, maximum);
        Assert.Equal(AnimationError.None, ShapeFile.Parse(Utf8(json), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var parsed));
        var asset = Assert.IsType<ShapeAsset>(parsed);
        Assert.Equal(logs.Length, asset.Offsets.Length);
        for (var i = 0; i < logs.Length; i++)
            Assert.Equal(BitConverter.SingleToInt32Bits(logs[i]), BitConverter.SingleToInt32Bits(asset.Offsets[i].LogLength));
        var authored = json.Insert(json.Length - 1, ",\"definitionId\":\"" + HexOf(asset.Definition) + "\"");
        Assert.Equal(AnimationError.None, ShapeFile.Load(Utf8(authored), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var loaded));
        var read = Assert.IsType<ShapeAsset>(loaded);
        Assert.Equal(asset.Definition, read.Definition);
        Assert.Equal(sign > 0 ? unchecked((int)0xff000000) : 0x7f000000, BitConverter.SingleToInt32Bits(read.Channels[0].Default));
        Assert.Equal(unchecked((int)0xff000000), BitConverter.SingleToInt32Bits(read.Channels[0].Minimum));
        Assert.Equal(0x7f000000, BitConverter.SingleToInt32Bits(read.Channels[0].Maximum));
        return read;
    }

    static float[] WideEndpointLogs() => [BitConverter.Int32BitsToSingle(0x00900000), -BitConverter.Int32BitsToSingle(0x00800000)];

    [Theory]
    [InlineData(1, 0x3fd30949, 0x3fd3094c)]
    [InlineData(-1, 0x3f1b459a, 0x3f1b4598)]
    public void WideLengthOnlyFirstOverflowAndEndpointKeepStrictSignedBounds(int sign, int finiteBits, int expectedBits)
    {
        var asset = WideEndpointAsset(WideEndpointLogs(), sign);
        Assert.Equal(sign > 0 ? "7b9a4ddaba931e516ee4ec7f26e6f9f138f9273788c74a7b615d13d959ed41a7"
            : "a08100d97795dc8caa1252bdb48594cb62584dfc9d81a09d1762ad0cc103111a", HexOf(asset.Definition));
        var start = asset.Channels[0].Default;
        var end = -start;
        var prior = sign * BitConverter.Int32BitsToSingle(0x7efffffe);
        var first = sign * BitConverter.Int32BitsToSingle(0x7effffff);
        Assert.Equal(sign > 0 ? 0x7f7fffff : unchecked((int)0xff7fffff), BitConverter.SingleToInt32Bits(prior - start));
        Assert.True(float.IsInfinity(first - start));
        Assert.True(float.IsInfinity(end - start));
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, start, out var neutral));
        Assert.Equal(0x3f800000, BitConverter.SingleToInt32Bits(neutral));
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, prior, out var finite));
        Assert.Equal(finiteBits, BitConverter.SingleToInt32Bits(finite));
        var status = IntervalBoundaryEvaluate(asset, first, out var length);
        Assert.True(status == AnimationError.None, $"SA94_WIDE_ENDPOINT sign={sign} status={status}");
        Assert.Equal(expectedBits, BitConverter.SingleToInt32Bits(length));
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, end, out length));
        Assert.Equal(expectedBits, BitConverter.SingleToInt32Bits(length));
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, sign * float.MaxValue, out length));
        Assert.Equal(expectedBits, BitConverter.SingleToInt32Bits(length));
        WarmWideEndpoint(asset, end, expectedBits);
    }

    static void WarmWideEndpoint(ShapeAsset asset, float end, int expectedBits)
    {
        Compile(Calibration(), 1, 1, out var binding, out var rows);
        var lengths = new float[Parents.Length];
        var workspace = new ShapeWorkspace(new Float3[Parents.Length], lengths, new float[Parents.Length],
            new Float3[Parents.Length], new Affine[Parents.Length], new RigidPose[Parents.Length]);
        var definition = asset.View();
        float[] values = [end];
        for (var i = 0; i < 1024; i++)
            Assert.Equal(AnimationError.None, ShapeRig.Evaluate(definition, binding, rows, values, 1, workspace, out _));
        var valid = true;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10000; i++)
        {
            lengths[3] = 0f;
            valid &= ShapeRig.Evaluate(definition, binding, rows, values, 1, workspace, out _) == AnimationError.None;
            valid &= expectedBits == BitConverter.SingleToInt32Bits(lengths[3]);
        }
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(valid);
        Assert.Equal(0, bytes);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void WideLengthOnlyExactCancellationKeepsNeutralGeometry(int sign)
    {
        var asset = WideEndpointAsset([1f, -1f], sign, 1f, 1f);
        var start = asset.Channels[0].Default;
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset.View(), start, out var initial, out var baseline, out var baseGeometry));
        Assert.Equal(0x3f800000, BitConverter.SingleToInt32Bits(initial));
        var status = IntervalBoundaryEvaluate(asset.View(), -start, out var length, out var offsets, out var geometry);
        Assert.True(status == AnimationError.None, $"SA94_WIDE_CANCEL sign={sign} status={status}");
        Assert.Equal(0x3f800000, BitConverter.SingleToInt32Bits(length));
        Assert.Equal(BaseOffsets(), offsets);
        Assert.Equal(baseline, offsets);
        Assert.Equal(geometry.BaseHipHeight, geometry.HipHeight);
        Assert.Equal(baseGeometry.Retarget.HeightRatio, geometry.Retarget.HeightRatio);
        Assert.Equal(baseGeometry.Retarget.HipReference, geometry.Retarget.HipReference);
        Assert.Equal(0f, geometry.GroundShift);
    }

    [Theory]
    [InlineData(1, 0x3fd3094c)]
    [InlineData(-1, 0x3f1b4598)]
    public void WideLengthOnlyStillRejectsRoundedTightMixedSkinUnusedAndNonfinite(int sign, int roundedBits)
    {
        var logs = WideEndpointLogs();
        var asset = WideEndpointAsset(logs, sign);
        var end = -asset.Channels[0].Default;
        var rounded = BitConverter.Int32BitsToSingle(roundedBits);
        var lower = Math.Min(rounded, 1f);
        var upper = Math.Max(rounded, 1f);
        var strictJson = WideEndpointJson(logs, sign, lower, upper);
        Assert.Equal(AnimationError.InvalidFrame, ShapeFile.Parse(Utf8(strictJson), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out _));
        var tight = new ShapeProfile(asset.Definition, asset.Target, asset.SupportA, asset.SupportB, asset.Grounding,
            lower, upper, asset.MinimumSkinScale, asset.MaximumSkinScale);
        var direct = new ShapeDefinition(tight, asset.Channels, asset.Offsets, asset.Skin, asset.Frames);
        Assert.Equal(AnimationError.InvalidFrame, IntervalBoundaryEvaluate(direct, end, out _, out _, out _));
        var mixed = new ShapeDefinition(asset.Profile, asset.Channels,
            [asset.Offsets[0], asset.Offsets[1], new OffsetEffect(0, 3, Float3.One)], asset.Skin, asset.Frames);
        Assert.Equal(AnimationError.InvalidFrame, IntervalBoundaryEvaluate(mixed, end, out _, out _, out _));
        var skin = new ShapeDefinition(asset.Profile, asset.Channels, asset.Offsets, [new SkinEffect(0, 3, Float3.One)], asset.Frames);
        Assert.Equal(AnimationError.InvalidFrame, IntervalBoundaryEvaluate(skin, end, out _, out _, out _));
        var zeroSkin = new ShapeDefinition(asset.Profile, asset.Channels, asset.Offsets, [new SkinEffect(0, 3, Float3.Zero)], asset.Frames);
        Assert.Equal(AnimationError.InvalidFrame, IntervalBoundaryEvaluate(zeroSkin, end, out _, out _, out _));
        var unused = new ShapeDefinition(asset.Profile, asset.Channels, [], [], asset.Frames);
        Assert.Equal(AnimationError.InvalidFrame, IntervalBoundaryEvaluate(unused, end, out _, out _, out _));
        Assert.Equal(AnimationError.InvalidFrame, IntervalBoundaryEvaluate(asset, float.NaN, out _));
        Assert.Equal(AnimationError.InvalidFrame, IntervalBoundaryEvaluate(asset, float.PositiveInfinity, out _));
        Assert.Equal(AnimationError.InvalidFrame, IntervalBoundaryEvaluate(asset, float.NegativeInfinity, out _));
    }

    static AnimationError EvaluateWideMixed(in ShapeDefinition definition, float first, out float[] lengths, out Float3[] offsets, out Float3[] skin)
    {
        Compile(Calibration(), 1, 1, out var binding, out var rows);
        lengths = new float[Parents.Length];
        offsets = new Float3[Parents.Length];
        skin = new Float3[Parents.Length];
        var workspace = new ShapeWorkspace(offsets, lengths, new float[Parents.Length], skin, new Affine[Parents.Length], new RigidPose[Parents.Length]);
        return ShapeRig.Evaluate(definition, binding, rows, [first, .5f], 1, workspace, out _);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void WideLengthOnlyLeavesOtherFiniteChannelEffectsInTheirOriginalOrder(int sign)
    {
        var asset = WideEndpointAsset(WideEndpointLogs(), sign);
        var start = asset.Channels[0].Default;
        var definition = new ShapeDefinition(asset.Profile,
            [asset.Channels[0], new ShapeChannel(2u, 0f, 1f, 0f, 0f)],
            [asset.Offsets[0], new OffsetEffect(1, 4, new Float3(.02f, 0f, 0f), .125f),
             asset.Offsets[1], new OffsetEffect(1, 3, Float3.Zero, .125f)],
            [new SkinEffect(1, 5, new Float3(.125f, 0f, 0f))], asset.Frames);
        Assert.Equal(AnimationError.None, EvaluateWideMixed(definition, start, out var baseline, out var baseOffsets, out var baseSkin));
        Assert.Equal(BitConverter.SingleToInt32Bits((float)Math.Exp(.0625d)), BitConverter.SingleToInt32Bits(baseline[4]));
        Assert.Equal(BitConverter.SingleToInt32Bits(.01f), BitConverter.SingleToInt32Bits(baseOffsets[4].X));
        var status = EvaluateWideMixed(definition, -start, out var lengths, out var offsets, out var skin);
        Assert.True(status == AnimationError.None, $"SA94_WIDE_MIXED sign={sign} status={status}");
        Assert.Equal(BitConverter.SingleToInt32Bits((float)Math.Exp(sign * .5d + .0625d)), BitConverter.SingleToInt32Bits(lengths[3]));
        Assert.Equal(BitConverter.SingleToInt32Bits(baseline[4]), BitConverter.SingleToInt32Bits(lengths[4]));
        Assert.Equal(baseOffsets[4], offsets[4]);
        Assert.Equal(baseSkin[5], skin[5]);
        Assert.Equal(BitConverter.SingleToInt32Bits((float)Math.Exp(.0625d)), BitConverter.SingleToInt32Bits(skin[5].X));
    }

    [Theory]
    [InlineData(1, 0x3fd3094c)]
    [InlineData(-1, 0x3f1b4598)]
    public void WideLengthOnlyPermitsActualSignedZeroFields(int sign, int expectedBits)
    {
        var asset = WideEndpointAsset(WideEndpointLogs(), sign);
        var negativeZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
        var effects = new[] {
            new OffsetEffect(0, 3, new Float3(negativeZero, 0f, negativeZero), asset.Offsets[0].LogLength),
            asset.Offsets[1], new OffsetEffect(0, 3, Float3.Zero, negativeZero),
            new OffsetEffect(0, 3, new Float3(0f, negativeZero, 0f), 0f)
        };
        Assert.Equal(unchecked((int)0x80000000), BitConverter.SingleToInt32Bits(effects[0].Delta.X));
        Assert.Equal(0, BitConverter.SingleToInt32Bits(effects[0].Delta.Y));
        Assert.Equal(unchecked((int)0x80000000), BitConverter.SingleToInt32Bits(effects[0].Delta.Z));
        Assert.Equal(unchecked((int)0x80000000), BitConverter.SingleToInt32Bits(effects[2].LogLength));
        Assert.Equal(unchecked((int)0x80000000), BitConverter.SingleToInt32Bits(effects[3].Delta.Y));
        Assert.Equal(0, BitConverter.SingleToInt32Bits(effects[3].LogLength));
        var definition = new ShapeDefinition(asset.Profile, asset.Channels, effects, asset.Skin, asset.Frames);
        var status = IntervalBoundaryEvaluate(definition, -asset.Channels[0].Default, out var length, out _, out _);
        Assert.True(status == AnimationError.None, $"SA94_WIDE_SIGNED_ZERO sign={sign} status={status}");
        Assert.Equal(expectedBits, BitConverter.SingleToInt32Bits(length));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void WideLengthOnlyConservativelyRejectsActualSubnormalFields(int sign)
    {
        var asset = WideEndpointAsset(WideEndpointLogs(), sign);
        var bits = sign > 0 ? 1 : unchecked((int)0x80000001);
        var tiny = BitConverter.Int32BitsToSingle(bits);
        var end = -asset.Channels[0].Default;
        var largestBits = sign > 0 ? 0x007fffff : unchecked((int)0x807fffff);
        foreach (var rawBits in new[] { bits, largestBits })
        {
            var add = BitConverter.Int32BitsToSingle(rawBits);
            for (var axis = 0; axis < 3; axis++)
            {
                var delta = axis == 0 ? new Float3(add, 0f, 0f) : axis == 1 ? new Float3(0f, add, 0f) : new Float3(0f, 0f, add);
                var effect = new OffsetEffect(0, 3, delta, asset.Offsets[0].LogLength);
                Assert.Equal(rawBits, BitConverter.SingleToInt32Bits(axis == 0 ? effect.Delta.X : axis == 1 ? effect.Delta.Y : effect.Delta.Z));
                var additive = new ShapeDefinition(asset.Profile, asset.Channels, [effect, asset.Offsets[1]], asset.Skin, asset.Frames);
                Assert.Equal(AnimationError.InvalidFrame, IntervalBoundaryEvaluate(additive, end, out _, out _, out _));
            }
        }
        var subnormalLog = new OffsetEffect(0, 3, Float3.Zero, tiny);
        Assert.Equal(bits, BitConverter.SingleToInt32Bits(subnormalLog.LogLength));
        var length = new ShapeDefinition(asset.Profile, asset.Channels, [asset.Offsets[0], asset.Offsets[1], subnormalLog], asset.Skin, asset.Frames);
        var status = IntervalBoundaryEvaluate(length, end, out _, out _, out _);
        Assert.True(status == AnimationError.InvalidFrame, $"SA94_WIDE_SUBNORMAL_POLICY sign={sign} status={status}");
        var largest = new OffsetEffect(0, 3, Float3.Zero, BitConverter.Int32BitsToSingle(largestBits));
        var oppositeBits = largestBits ^ unchecked((int)0x80000000);
        var opposite = new OffsetEffect(0, 3, Float3.Zero, BitConverter.Int32BitsToSingle(oppositeBits));
        Assert.Equal(largestBits, BitConverter.SingleToInt32Bits(largest.LogLength));
        Assert.Equal(oppositeBits, BitConverter.SingleToInt32Bits(opposite.LogLength));
        var cancelling = new ShapeDefinition(asset.Profile, asset.Channels, [asset.Offsets[0], asset.Offsets[1], largest, opposite], asset.Skin, asset.Frames);
        status = IntervalBoundaryEvaluate(cancelling, end, out _, out _, out _);
        Assert.True(status == AnimationError.InvalidFrame, $"SA94_WIDE_SUBNORMAL_CANCELLATION_POLICY sign={sign} status={status}");
    }

    [Fact]
    public void AcceptedPositiveRepeatedLengthEffectsHaveValidMaximum()
    {
        var logs = IntervalBoundaryLogs();
        var sum64 = 0d;
        var sum32 = 0f;
        foreach (var log in logs)
        {
            sum64 += log;
            sum32 += log;
        }
        Assert.True(Math.Exp(sum64) < 2d);
        var asset = IntervalBoundaryAsset(logs, "2");
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, 0f, out var neutral));
        Assert.Equal(1f, neutral);
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, .5f, out var middle));
        Assert.InRange(middle, 1.4f, 1.5f);
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, .999f, out var nearMaximum));
        Assert.InRange(nearMaximum, 1.99f, 2f);
        var status = IntervalBoundaryEvaluate(asset, 1f, out var actual);
        Assert.True(status == AnimationError.None, $"Loaded exact valid profile {HexOf(asset.Definition)}; exp(doubleSum={sum64:R})={Math.Exp(sum64):R}; floatSum bits={BitConverter.SingleToInt32Bits(sum32):X8}, exp(floatSum) cast={(float)Math.Exp(sum32):R}; neutral={neutral:R}; middle={middle:R}; nearMax={nearMaximum:R}; atMaximum={status}");
        Assert.Equal((float)Math.Exp(sum64), actual);
    }

    [Fact]
    public void ReversedSameEffectsStayWithinExactProfileBound()
    {
        var logs = IntervalBoundaryLogs();
        Array.Reverse(logs);
        var asset = IntervalBoundaryAsset(logs, "2");
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, 0, out var neutral));
        Assert.Equal(1f, neutral);
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, 1, out var length));
        Assert.InRange(length, 1.9999f, 2f);
    }

    [Fact]
    public void SameOrderedEffectsWithSeparatelyAuthoredLargerLimitProduceExpectedFloatScale()
    {
        var logs = IntervalBoundaryLogs();
        var asset = IntervalBoundaryAsset(logs, "2.5");
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, 0, out var neutral));
        Assert.Equal(1f, neutral);
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, 1, out var length));
        Assert.Equal(BitConverter.Int32BitsToSingle(0x40000001), length);
    }

    [Fact]
    public void SingleOrdinaryPositiveEffectKeepsExpectedScale()
    {
        var asset = IntervalBoundaryAsset([MathF.Log(1.25f)], "2");
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, 1, out var length));
        Assert.Equal(1.25f, length);
    }

    [Fact]
    public void AcceptedNegativeRepeatedLengthEffectsHaveValidMinimum()
    {
        var logs = IntervalBoundaryLogs();
        var sum64 = 0d;
        var sum32 = 0f;
        for (var i = 0; i < logs.Length; i++)
        {
            logs[i] = -logs[i];
            sum64 += logs[i];
            sum32 += logs[i];
        }
        Assert.True(Math.Exp(sum64) > .5d);
        var asset = IntervalBoundaryAsset(logs, "2");
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, 0f, out var neutral));
        Assert.Equal(1f, neutral);
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, .5f, out var middle));
        Assert.InRange(middle, .7f, .71f);
        var status = IntervalBoundaryEvaluate(asset, 1f, out var actual);
        Assert.True(status == AnimationError.None, $"Loaded exact lower-bound profile {HexOf(asset.Definition)}, precise={Math.Exp(sum64):R}, fast={(float)Math.Exp(sum32):R}, atMaximum={status}");
        Assert.Equal((float)Math.Exp(sum64), actual);
    }

    [Fact]
    public void ExactlyCancellingRepeatedLengthEffectsKeepBaseGeometry()
    {
        var b = BitConverter.Int32BitsToSingle(0x3d000018);
        float[] logs = [1, b, b, b, b, -1, -4 * b];
        var sum64 = 0d;
        var sum32 = 0f;
        foreach (var log in logs) { sum64 += log; sum32 += log; }
        Assert.Equal(0d, sum64);
        var asset = IntervalBoundaryAsset(logs, "1", "1");
        var status = IntervalBoundaryEvaluate(asset.View(), 1, out var length, out var offsets, out var geometry);
        Assert.True(status == AnimationError.None, $"Loaded exact cancelling profile {HexOf(asset.Definition)}, precise={Math.Exp(sum64):R}, fast={(float)Math.Exp(sum32):R}, status={status}");
        Assert.Equal(1f, length);
        Assert.Equal(BaseOffsets(), offsets);
        Assert.Equal(1f, geometry.Retarget.HeightRatio);
        Assert.Equal(geometry.BaseHipHeight, geometry.HipHeight);
        Assert.Equal(0f, geometry.GroundShift);
    }

    [Theory]
    [InlineData(.8f)]
    [InlineData(-.8f)]
    public void DirectLengthOutsideStrictProfileStillRejects(float log)
    {
        var asset = IntervalBoundaryAsset([log], "2.5", "0.4");
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, 1, out _));
        var profile = new ShapeProfile(asset.Definition, asset.Target, asset.SupportA, asset.SupportB, asset.Grounding,
            .5f, 2f, asset.MinimumSkinScale, asset.MaximumSkinScale);
        var definition = new ShapeDefinition(profile, asset.Channels, asset.Offsets, asset.Skin, asset.Frames);
        Assert.Equal(AnimationError.InvalidFrame, IntervalBoundaryEvaluate(definition, 1, out _, out _, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LengthEffectOrderReproducesOriginalAndSmallCases(bool many)
    {
        const float big = 100000000f;
        const float small = 1f / 1048576f;
        const float medium = 1f / 256f;
        float[] Sequence(bool grouped)
        {
            var a = new float[16383];
            Array.Fill(a, medium, 0, 4096);
            Array.Fill(a, -medium, grouped ? 4096 : 12287, 4096);
            Array.Fill(a, small, grouped ? 8192 : 4096, 8191);
            return a;
        }
        float[][] arrangements = many
            ? [Sequence(false), Sequence(true), [8191 * small]]
            : [[big, .5f, -big], [big, -big, .5f], [-big, big, .5f], [-big, .5f, big], [.5f, big, -big], [.5f, -big, big], [.5f]];
        var exact = many ? 8191 * small : .5f;
        int failures = 0;
        foreach (var logs in arrangements)
        {
            var asset = IntervalBoundaryAsset(logs, "2", "1");
            foreach (var amount in new float[] { 0, .25f, .5f, 1 })
            {
                Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, amount, out var length));
                if (length != (float)Math.Exp(exact * amount)) failures++;
            }
        }
        Assert.True(failures == 0, $"SA98_ORIGINAL many={many} mismatches={failures}/{arrangements.Length * 4}");
    }

    [Theory]
    [InlineData(1, 0x357f7fff)]
    [InlineData(1, 0x357f8000)]
    [InlineData(1, 0x357f8001)]
    [InlineData(-1, 0x357f7fff)]
    [InlineData(-1, 0x357f8000)]
    [InlineData(-1, 0x357f8001)]
    public void BroadProfileCancellationRestoresIdentityOnBothSidesOfOrdinaryThreshold(int sign, int bits)
    {
        var e = sign * BitConverter.Int32BitsToSingle(bits);
        float h = sign * 32f;
        var exact = IntervalBoundaryAsset([h, -h, e, -e], "2");
        var lost = IntervalBoundaryAsset([e, h, -h, -e], "2");
        foreach (var amount in new float[] { 0, 1, .5f, .25f })
        {
            Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(exact, amount, out var reference));
            Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(lost, amount, out var length));
            SameCrossChannelFloat(1, reference);
            SameCrossChannelFloat(reference, length);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ReorderedScaleCannotBypassSupportHeight(bool highMarker, bool cancel)
    {
        string Legs(int bone)
        {
            var target = bone.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string Term(int channel, string value) => "{\"channel\":" + channel + ",\"bone\":" + target + "," + value + "}";
            return Term(0, "\"logLength\":-0.5") + "," +
                (cancel ? Term(1, "\"logLength\":1073741824") + "," + Term(1, "\"logLength\":-1073741824") + "," : "") +
                Term(2, "\"delta\":[0,0.0078125,0]");
        }
        var json = Doc("\"lengthRange\":[0.5,2],\"channels\":[{\"id\":1,\"min\":0,\"max\":1,\"default\":0},{\"id\":2,\"min\":0,\"max\":1,\"default\":0},{\"id\":3,\"min\":0,\"max\":1,\"default\":0}],\"offsetEffects\":[" + Legs(3) + "," + Legs(6) + "]");
        if (highMarker) json = json.Replace("[0, -0.1, 0.05]", "[0, 0.9, 0.05]");
        Assert.Equal(AnimationError.None, ShapeFile.Parse(Utf8(json), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var parsed));
        var asset = Assert.IsType<ShapeAsset>(parsed);
        var authored = json.Insert(json.Length - 1, ",\"definitionId\":\"" + HexOf(asset.Definition) + "\"");
        Assert.Equal(AnimationError.None, ShapeFile.Load(Utf8(authored), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var loaded));
        var read = Assert.IsType<ShapeAsset>(loaded);
        Compile(Calibration(), 1, 1, out var binding, out var rows);
        int n = rows.Length;
        var work = new ShapeWorkspace(new Float3[n], new float[n], new float[n], new Float3[n], new Affine[n], new RigidPose[n]);
        float[] neutral = [0,0,0], active = [1,1,1];
        Assert.Equal(AnimationError.None, ShapeRig.Evaluate(read.View(), binding, rows, neutral, 1, work, out _));
        var state = ShapeRig.Evaluate(read.View(), binding, rows, active, 2, work, out var result);
        Assert.True(state == (highMarker ? AnimationError.InvalidFrame : AnimationError.None),
            $"status={state}, high={highMarker}, pair={cancel}, height={result.HipHeight:R}");
        Assert.Equal(AnimationError.None, ShapeRig.Evaluate(read.View(), binding, rows, neutral, 3, work, out _));
    }

    [Fact]
    public void OneWideProfileTermStillNeedsProductRecovery()
    {
        var log = BitConverter.Int32BitsToSingle(0x42000001);
        var asset = IntervalBoundaryAsset([log], "100000000000000");
        const float amount = .75f;
        var exact = (float)Math.Exp((double)log * amount);
        Assert.NotEqual((float)Math.Exp(log * amount), exact);
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, amount, out var length));
        SameCrossChannelFloat(exact, length);
    }

    static void SameCrossChannelFloat(float expected, float actual)
        => Assert.Equal(BitConverter.SingleToInt32Bits(expected), BitConverter.SingleToInt32Bits(actual));

    static void SameCrossChannelVector(Float3 expected, Float3 actual)
    {
        SameCrossChannelFloat(expected.X, actual.X);
        SameCrossChannelFloat(expected.Y, actual.Y);
        SameCrossChannelFloat(expected.Z, actual.Z);
    }

    static ShapeAsset CrossChannelResidualAsset(float[] coefficients, int[] channels, string upper = "2")
    {
        Assert.Equal(coefficients.Length, channels.Length);
        var effects = new StringBuilder();
        for (var i = 0; i < coefficients.Length; i++)
        {
            if (effects.Length != 0) effects.Append(',');
            effects.Append("{\"channel\":").Append(channels[i]).Append(",\"bone\":3,\"logLength\":")
                .Append(coefficients[i].ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('}');
        }
        var json = Doc("\"lengthRange\":[0.5," + upper + "],\"channels\":[{\"id\":1,\"min\":0,\"max\":1,\"default\":0},{\"id\":2,\"min\":0,\"max\":1,\"default\":0}],\"offsetEffects\":[" + effects + "]");
        Assert.Equal(AnimationError.None, ShapeFile.Parse(Utf8(json), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var parsed));
        var asset = Assert.IsType<ShapeAsset>(parsed);
        var authored = json.Insert(json.Length - 1, ",\"definitionId\":\"" + HexOf(asset.Definition) + "\"");
        Assert.Equal(AnimationError.None, ShapeFile.Load(Utf8(authored), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var loaded));
        var read = Assert.IsType<ShapeAsset>(loaded);
        Assert.Equal(asset.Definition, read.Definition);
        Assert.Equal(coefficients.Length, read.Offsets.Length);
        Assert.Equal(2, read.Channels.Length);
        Assert.Equal(1u, read.Channels[0].Id);
        Assert.Equal(2u, read.Channels[1].Id);
        for (var i = 0; i < coefficients.Length; i++)
        {
            Assert.Equal(channels[i], read.Offsets[i].Channel);
            Assert.Equal(3, read.Offsets[i].Bone);
            SameCrossChannelFloat(coefficients[i], read.Offsets[i].LogLength);
            Assert.Equal(Float3.Zero, read.Offsets[i].Delta);
        }
        return read;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void OrderedLengthCancellationStaysNeutralWhenGroupedDoubleLosesACoefficient(int sign)
    {
        var huge = BitConverter.Int32BitsToSingle(0x71800000);
        float[] coefficients = [sign * .5f, sign * huge, -sign * huge, sign * huge, -sign * .5f, -sign * huge];
        int[] channels = [0, 0, 1, 1, 1, 0];
        var asset = CrossChannelResidualAsset(coefficients, channels);
        var reference = CrossChannelResidualAsset([0f], [0]);
        Assert.NotEqual(reference.Definition, asset.Definition);
        Assert.Equal(sign * .5d, (double)coefficients[1] + coefficients[5] + coefficients[0]);
        Assert.Equal(-sign * .5d, (double)coefficients[2] + coefficients[3] + coefficients[4]);
        double[] loaderSums = new double[2];
        for (var i = 0; i < coefficients.Length; i++) loaderSums[channels[i]] += coefficients[i];
        Assert.Equal(0d, loaderSums[0]);
        Assert.Equal(-sign * .5d, loaderSums[1]);
        Assert.InRange(Math.Exp(-.5d), .5d, 2d);
        Assert.InRange(Math.Exp(.5d), .5d, 2d);

        var calibration = Calibration();
        var negativeZero = BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
        calibration[3].Position = new Float3(negativeZero, calibration[3].Position.Y, negativeZero);
        Compile(calibration, 1, 1, out var binding, out var rows);
        SameCrossChannelFloat(negativeZero, rows[3].Calibration.Position.X);
        SameCrossChannelFloat(negativeZero, rows[3].Calibration.Position.Z);

        var offsets = new Float3[Parents.Length];
        var lengths = new float[Parents.Length];
        var scales = new float[Parents.Length];
        var workspace = new ShapeWorkspace(offsets, lengths, scales, new Float3[Parents.Length], new Affine[Parents.Length], new RigidPose[Parents.Length]);
        var refOffsets = new Float3[Parents.Length];
        var refLengths = new float[Parents.Length];
        var refScales = new float[Parents.Length];
        var refWorkspace = new ShapeWorkspace(refOffsets, refLengths, refScales, new Float3[Parents.Length], new Affine[Parents.Length], new RigidPose[Parents.Length]);
        Array.Fill(scales, float.NaN);
        var amounts = new[] { 0f, 1f, 0f, .5f, 1f };
        for (var i = 0; i < amounts.Length; i++)
        {
            var amount = amounts[i];
            float[] values = [amount, amount];
            var revision = (ulong)(i + 1);
            var ordered = 0f;
            foreach (var coefficient in coefficients) ordered += coefficient * amount;
            Assert.Equal(0f, ordered);
            Assert.Equal(AnimationError.None, ShapeRig.Evaluate(reference.View(), binding, rows, values, revision, refWorkspace, out var expected));
            Assert.Equal(AnimationError.None, ShapeRig.Evaluate(asset.View(), binding, rows, values, revision, workspace, out var actual));
            Assert.Equal(0x3f800000, BitConverter.SingleToInt32Bits(refLengths[3]));
            SameCrossChannelFloat(negativeZero, refOffsets[3].X);
            SameCrossChannelFloat(negativeZero, refOffsets[3].Z);
            Assert.True(BitConverter.SingleToInt32Bits(lengths[3]) == 0x3f800000 &&
                BitConverter.SingleToInt32Bits(offsets[3].X) == unchecked((int)0x80000000) &&
                BitConverter.SingleToInt32Bits(offsets[3].Z) == unchecked((int)0x80000000),
                $"SA98_GROUPED_RECOVERY_REGRESSION sign={sign} sample={i} amount={amount:R} expected=3f800000 actual={BitConverter.SingleToInt32Bits(lengths[3]):x8} x={BitConverter.SingleToInt32Bits(offsets[3].X):x8} z={BitConverter.SingleToInt32Bits(offsets[3].Z):x8}");
            for (var bone = 0; bone < Parents.Length; bone++)
            {
                SameCrossChannelFloat(refLengths[bone], lengths[bone]);
                SameCrossChannelFloat(refScales[bone], scales[bone]);
                SameCrossChannelVector(refOffsets[bone], offsets[bone]);
            }
            Assert.Equal(revision, actual.Revision);
            SameCrossChannelVector(expected.Retarget.HipReference, actual.Retarget.HipReference);
            SameCrossChannelFloat(expected.Retarget.HeightRatio, actual.Retarget.HeightRatio);
            SameCrossChannelFloat(expected.BaseHipHeight, actual.BaseHipHeight);
            SameCrossChannelFloat(expected.HipHeight, actual.HipHeight);
            SameCrossChannelFloat(expected.GroundY, actual.GroundY);
            SameCrossChannelFloat(expected.GroundShift, actual.GroundShift);
        }
    }

    static ShapeAsset IndependentChannelBlocksAsset(int sign, int order)
    {
        const int many = ShapeRig.MaxEffects - 3;
        var small = BitConverter.Int32BitsToSingle(0x33800000) * sign;
        var tiny = BitConverter.Int32BitsToSingle(0x21800000) * sign;
        var terms = new (int Channel, float Log)[order == 2 ? 4 : many + 3];
        var cursor = 0;
        terms[cursor++] = (0, sign);
        if (order != 0) terms[cursor++] = (2, -sign * .125f);
        if (order == 2) terms[cursor++] = (3, small * many);
        else for (var i = 0; i < many; i++) terms[cursor++] = (3, small);
        if (order == 0) terms[cursor++] = (2, -sign * .125f);
        terms[cursor++] = (1, tiny);
        Assert.Equal(terms.Length, cursor);
        var effects = new StringBuilder();
        foreach (var term in terms)
        {
            if (effects.Length != 0) effects.Append(',');
            effects.Append("{\"channel\":").Append(term.Channel).Append(",\"bone\":3,\"logLength\":")
                .Append(term.Log.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('}');
        }
        var channels = new StringBuilder();
        for (var i = 0; i < 4; i++)
        {
            if (i != 0) channels.Append(',');
            channels.Append("{\"id\":").Append(i + 1).Append(",\"min\":0,\"max\":1,\"default\":0}");
        }
        var json = Doc("\"lengthRange\":[0.25,4],\"channels\":[" + channels + "],\"offsetEffects\":[" + effects + "]");
        Assert.Equal(AnimationError.None, ShapeFile.Parse(Utf8(json), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var parsed));
        var asset = Assert.IsType<ShapeAsset>(parsed);
        var authored = json.Insert(json.Length - 1, ",\"definitionId\":\"" + HexOf(asset.Definition) + "\"");
        Assert.Equal(AnimationError.None, ShapeFile.Load(Utf8(authored), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var loaded));
        var read = Assert.IsType<ShapeAsset>(loaded);
        Assert.Equal(asset.Definition, read.Definition);
        Assert.Equal(terms.Length, read.Offsets.Length);
        Assert.Equal(4, read.Channels.Length);
        Assert.Equal(.25f, read.MinimumLength);
        Assert.Equal(4f, read.MaximumLength);
        Assert.Empty(read.Skin);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal((uint)(i + 1), read.Channels[i].Id);
            Assert.Equal(0f, read.Channels[i].Minimum);
            Assert.Equal(1f, read.Channels[i].Maximum);
            Assert.Equal(0f, read.Channels[i].Default);
        }
        double[] grouped = new double[4];
        for (var i = 0; i < terms.Length; i++)
        {
            var effect = read.Offsets[i];
            Assert.Equal(terms[i].Channel, effect.Channel);
            Assert.Equal(3, effect.Bone);
            Assert.Equal(Float3.Zero, effect.Delta);
            Assert.Equal(BitConverter.SingleToInt32Bits(terms[i].Log), BitConverter.SingleToInt32Bits(effect.LogLength));
            grouped[effect.Channel] += effect.LogLength;
        }
        Assert.Equal(new double[] { sign, tiny, -sign * .125, (double)small * many }, grouped);
        return read;
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(-1, false)]
    [InlineData(-1, true)]
    public void IndependentChannelBlockOrderKeepsLengthWithAnActiveTinyChannel(int sign, bool active)
    {
        var early = IndependentChannelBlocksAsset(sign, 0);
        var late = IndependentChannelBlocksAsset(sign, 1);
        var grouped = IndependentChannelBlocksAsset(sign, 2);
        Assert.NotEqual(early.Definition, late.Definition);
        Assert.NotEqual(late.Definition, grouped.Definition);
        Compile(Calibration(), 1, 1, out var binding, out var rows);
        var offsets = new Float3[Parents.Length];
        var lengths = new float[Parents.Length];
        var motion = new float[Parents.Length];
        var workspace = new ShapeWorkspace(offsets, lengths, motion, new Float3[Parents.Length],
            new Affine[Parents.Length], new RigidPose[Parents.Length]);
        var expectedLength = sign > 0 ? 0x4019ad91 : 0x3ed5399e;
        var expectedY = sign > 0 ? unchecked((int)0xbf8a4f69) : unchecked((int)0xbe3fe70e);
        float[] values = [1f, active ? 1f : 0f, 1f, 1f];
        (Float3[] Offsets, float Hip, float Ratio, float Shift) reference = (Array.Empty<Float3>(), 0f, 0f, 0f);
        foreach (var asset in new[] { grouped, late, early })
        {
            Assert.Equal(AnimationError.None, ShapeRig.Evaluate(asset.View(), binding, rows, [0f, 0f, 0f, 0f], 1, workspace, out var neutral));
            Assert.Equal(BaseOffsets(), offsets);
            Assert.Equal(1f, lengths[3]);
            Assert.Equal(1f, neutral.Retarget.HeightRatio);
            var status = ShapeRig.Evaluate(asset.View(), binding, rows, values, 2, workspace, out var geometry);
            Assert.Equal(AnimationError.None, status);
            Assert.Equal(asset.Definition, geometry.Definition);
            Assert.True(BitConverter.SingleToInt32Bits(lengths[3]) == expectedLength,
                $"SA98_CHANNEL_BLOCKS sign={sign} active={active} definition={HexOf(asset.Definition)} expected={expectedLength:X8} actual={BitConverter.SingleToInt32Bits(lengths[3]):X8}");
            Assert.Equal(expectedLength, BitConverter.SingleToInt32Bits(motion[3]));
            Assert.Equal(expectedY, BitConverter.SingleToInt32Bits(offsets[3].Y));
            if (asset == grouped)
                reference = ((Float3[])offsets.Clone(), geometry.HipHeight, geometry.Retarget.HeightRatio, geometry.GroundShift);
            else
            {
                Assert.Equal(reference.Offsets, offsets);
                Assert.Equal((reference.Hip, reference.Ratio, reference.Shift), (geometry.HipHeight, geometry.Retarget.HeightRatio, geometry.GroundShift));
            }
        }
    }

    static ShapeAsset NestedCancellation((int Channel, float Log)[] terms, int channelCount)
    {
        var effects = new StringBuilder();
        foreach (var term in terms)
        {
            if (effects.Length != 0) effects.Append(',');
            effects.Append("{\"channel\":").Append(term.Channel).Append(",\"bone\":3,\"logLength\":")
                .Append(term.Log.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('}');
        }
        var channels = new StringBuilder();
        for (var i = 0; i < channelCount; i++)
        {
            if (i != 0) channels.Append(',');
            channels.Append("{\"id\":").Append(i + 1).Append(",\"min\":0,\"max\":1,\"default\":0}");
        }
        var json = Doc("\"lengthRange\":[0.25,4],\"channels\":[" + channels + "],\"offsetEffects\":[" + effects + "]");
        Assert.Equal(AnimationError.None, ShapeFile.Parse(Utf8(json), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var parsed));
        var asset = Assert.IsType<ShapeAsset>(parsed);
        var authored = json.Insert(json.Length - 1, ",\"definitionId\":\"" + HexOf(asset.Definition) + "\"");
        Assert.Equal(AnimationError.None, ShapeFile.Load(Utf8(authored), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var loaded));
        var read = Assert.IsType<ShapeAsset>(loaded);
        Assert.Equal(asset.Definition, read.Definition);
        Assert.Equal(terms.Length, read.Offsets.Length);
        Assert.Equal(channelCount, read.Channels.Length);
        Assert.Equal(.25f, read.MinimumLength);
        Assert.Equal(4f, read.MaximumLength);
        Assert.Empty(read.Skin);
        for (var i = 0; i < channelCount; i++)
        {
            Assert.Equal((uint)(i + 1), read.Channels[i].Id);
            Assert.Equal(0f, read.Channels[i].Minimum);
            Assert.Equal(1f, read.Channels[i].Maximum);
            Assert.Equal(0f, read.Channels[i].Default);
        }

        for (var i = 0; i < terms.Length; i++)
        {
            var effect = read.Offsets[i];
            Assert.Equal(terms[i].Channel, effect.Channel);
            Assert.Equal(3, effect.Bone);
            Assert.Equal(Float3.Zero, effect.Delta);
            Assert.Equal(BitConverter.SingleToInt32Bits(terms[i].Log), BitConverter.SingleToInt32Bits(effect.LogLength));

        }
        return read;
    }

    [Theory]
    [InlineData(1, 0x405f61c7)]
    [InlineData(-1, 0x3e92b0c2)]
    public void NonexactMaterialLengthRecoveryPreservesBothAuthoredOrders(int sign, int expectedBits)
    {
        float h = 1073741824f, log = sign * 1.25f;
        float tiny = sign * BitConverter.Int32BitsToSingle(0x17800000);
        var first = NestedCancellation([(0, h), (0, -h), (0, log), (0, tiny)], 1);
        var last = NestedCancellation([(0, log), (0, tiny), (0, h), (0, -h)], 1);
        Assert.NotEqual(first.Definition, last.Definition);
        Compile(Calibration(), 1, 1, out var binding, out var rows);
        var offsets = new Float3[rows.Length];
        var lengths = new float[rows.Length];
        var scales = new float[rows.Length];
        var skin = new Float3[rows.Length];
        var deformations = new Affine[rows.Length];
        var models = new RigidPose[rows.Length];
        var workspace = new ShapeWorkspace(offsets, lengths, scales, skin, deformations, models);
        Float3[] reference = [];
        (float Hip, float Ratio, float Shift) metrics = default;
        foreach (var data in new[] { first, last })
        {
            Assert.Equal(AnimationError.None, ShapeRig.Evaluate(data.View(), binding, rows, [0f], 1, workspace, out var neutral));
            Assert.Equal(BaseOffsets(), offsets);
            Assert.Equal(1f, lengths[3]);
            Assert.Equal(1f, neutral.Retarget.HeightRatio);
            Assert.Equal(AnimationError.None, ShapeRig.Evaluate(data.View(), binding, rows, [1f], 2, workspace, out var geometry));
            Assert.Equal(data.Definition, geometry.Definition);
            Assert.Equal(2UL, geometry.Revision);
            Assert.Equal(expectedBits, BitConverter.SingleToInt32Bits(lengths[3]));
            Assert.Equal(expectedBits, BitConverter.SingleToInt32Bits(scales[3]));
            Assert.Equal(rows[3].Calibration.Position * BitConverter.Int32BitsToSingle(expectedBits), offsets[3]);
            if (data == first)
            {
                reference = (Float3[])offsets.Clone();
                metrics = (geometry.HipHeight, geometry.Retarget.HeightRatio, geometry.GroundShift);
            }
            else
            {
                Assert.Equal(reference, offsets);
                Assert.Equal(metrics, (geometry.HipHeight, geometry.Retarget.HeightRatio, geometry.GroundShift));
            }
        }
    }

    [Theory]
    [InlineData(0xbf7fffffu, 0x3ebc5ab2, 0x3f1b4598)]
    [InlineData(0x3f7fffffu, 0x402df854, 0x3fd3094c)]
    [InlineData(0xbf800000u, 0x3ebc5ab2, 0x3f1b4598)]
    [InlineData(0x3f800000u, 0x402df854, 0x3fd3094c)]
    [InlineData(0xbf800001u, 0x3ebc5ab0, 0x3f1b4597)]
    [InlineData(0x3f800001u, 0x402df856, 0x3fd3094d)]
    [InlineData(0xbfa00000u, 0x3e92b0c2, 0x3f0906e5)]
    [InlineData(0x3fa00000u, 0x405f61c7, 0x3fef22af)]
    [InlineData(0xbfb00000u, 0x3e817431, 0x3f00b992)]
    [InlineData(0x3fb00000u, 0x407d1ffa, 0x3ffe8ef3)]
    [InlineData(0xbfffffffu, 0x3e0a9556, 0x3ebc5ab2)]
    [InlineData(0x3fffffffu, 0x40ec7324, 0x402df854)]
    [InlineData(0xc0000000u, 0x3e0a9555, 0x3ebc5ab2)]
    [InlineData(0x40000000u, 0x40ec7326, 0x402df854)]
    [InlineData(0xc0000001u, 0x3e0a9553, 0x3ebc5ab0)]
    [InlineData(0x40000001u, 0x40ec7329, 0x402df856)]
    [InlineData(0xc0600000u, 0x3cf76081, 0x3e31f1cc)]
    [InlineData(0x40600000u, 0x42047639, 0x40b825b5)]
    [InlineData(0xc0800000u, 0x3c960aae, 0x3e0a9555)]
    [InlineData(0x40800000u, 0x425a6481, 0x40ec7326)]
    [InlineData(0xc0800001u, 0x3c960aa9, 0x3e0a9553)]
    [InlineData(0x40800001u, 0x425a6488, 0x40ec7329)]
    [InlineData(0xc0f80000u, 0x39e1d549, 0x3caa0500)]
    [InlineData(0x40f80000u, 0x45111929, 0x4240bb15)]
    [InlineData(0xc1000000u, 0x39afe108, 0x3c960aae)]
    [InlineData(0x41000000u, 0x453a4f54, 0x425a6481)]
    [InlineData(0xc1780000u, 0x3447389c, 0x39e1d549)]
    [InlineData(0x41780000u, 0x4aa47b05, 0x45111929)]
    [InlineData(0xc1800000u, 0x33f1aade, 0x39afe108)]
    [InlineData(0x41800000u, 0x4b07975f, 0x453a4f54)]
    [InlineData(0xc1fc0000u, 0x28bc1143, 0x341b2751)]
    [InlineData(0x41fc0000u, 0x562e3c42, 0x4ad3327c)]
    [InlineData(0xc2000000u, 0x28642328, 0x33f1aade)]
    [InlineData(0x42000000u, 0x568fa1fe, 0x4b07975f)]
    public void NonexactRangeReductionPreservesPermutationProperty(uint logBits, int fullBits, int halfBits)
    {
        float log = BitConverter.Int32BitsToSingle(unchecked((int)logBits));
        float tiny = (log < 0f ? -1f : 1f) * BitConverter.Int32BitsToSingle(0x17800000);
        float h = 1099511627776f;
        float[] terms = [log, tiny, h, -h];
        int checkedCount = 0;
        for (var a = 0; a < 4; a++)
        for (var b = 0; b < 4; b++)
        for (var c = 0; c < 4; c++)
        {
            if (a == b || a == c || b == c) continue;
            var d = 6 - a - b - c;
            var asset = IntervalBoundaryAsset([terms[a], terms[b], terms[c], terms[d]], "1000000000000000", "0.000000000000001");
            foreach (var (amount, expected) in new[] { (0f, 0x3f800000), (.5f, halfBits), (1f, fullBits) })
            {
                Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, amount, out var length));
                Assert.True(BitConverter.SingleToInt32Bits(length) == expected,
                    $"SA98_SCALED_CERT log={logBits:X8} order={a}{b}{c}{d} amount={amount} expected={expected:X8} actual={BitConverter.SingleToInt32Bits(length):X8}");
                checkedCount++;
            }
        }
        Assert.Equal(72, checkedCount);
    }

    [Theory]
    [InlineData(0x25d9ee05)]
    [InlineData(0x25d9ee06)]
    public void NonexactRangeReductionRemainsConservativeNearFloatMidpoint(int lastBits)
    {
        float h = 1073741824f;
        var asset = IntervalBoundaryAsset([BitConverter.Int32BitsToSingle(0x3f8c9f54), BitConverter.Int32BitsToSingle(0x32aaf5b6),
            BitConverter.Int32BitsToSingle(lastBits), h, -h], "4", "0.25");
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset, 1f, out var length));
        Assert.Equal(0x3f800000, BitConverter.SingleToInt32Bits(length));
    }

    [Theory]
    [InlineData(1, 0xa54a86c3u)]
    [InlineData(1, 0xa54a86c4u)]
    [InlineData(-1, 0xa54a86c3u)]
    [InlineData(-1, 0xa54a86c4u)]
    public void NonexactRangeReductionRemainsConservativeNearProfileBoundary(int sign, uint lastBits)
    {
        float h = 1073741824f;
        var asset = IntervalBoundaryAsset([sign * BitConverter.Int32BitsToSingle(0x3fb17218), sign * BitConverter.Int32BitsToSingle(unchecked((int)0xb182e308)),
            sign * BitConverter.Int32BitsToSingle(unchecked((int)lastBits)), h, -h], "8", "0.125");
        var profile = new ShapeProfile(asset.Definition, asset.Target, asset.SupportA, asset.SupportB, asset.Grounding,
            .25f, 4f, asset.MinimumSkinScale, asset.MaximumSkinScale);
        var definition = new ShapeDefinition(profile, asset.Channels, asset.Offsets, asset.Skin, asset.Frames);
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(definition, 1f, out var length, out _, out _));
        Assert.Equal(0x3f800000, BitConverter.SingleToInt32Bits(length));
    }

    [Theory]
    [InlineData(64f, 0x6da12cc1)]
    [InlineData(88f, 0x7ef882b7)]
    [InlineData(88.5f, 0x7f4cdcc4)]
    [InlineData(-64f, 0x114b4ea4)]
    [InlineData(-96f, 0x000005a9)]
    [InlineData(-102f, 0x00000004)]
    [InlineData(-103.25f, 0x00000001)]
    [InlineData(-103f, 0x00000001)]
    public void NonexactRangeReductionPreservesWideFiniteFreeGeometry(float log, int expectedBits)
    {
        Compile(Calibration(), -1, -1, out var binding, out var rows);
        var profile = new ShapeProfile(ShapeFixture.DefinitionId, ShapeFixture.TargetId, default, default,
            ShapeGrounding.Free, float.Epsilon, float.MaxValue);
        ShapeChannel[] channels = [new(1u, 0f, 1f, 0f, 0f)];
        float tiny = (log < 0f ? -1f : 1f) * BitConverter.Int32BitsToSingle(0x17800000), h = 1099511627776f;
        OffsetEffect L(float x) => new(0, 3, Float3.Zero, x);
        float[] lengths = new float[rows.Length], scales = new float[rows.Length];
        var workspace = new ShapeWorkspace(new Float3[rows.Length], lengths, scales, new Float3[rows.Length],
            new Affine[rows.Length], new RigidPose[rows.Length]);
        foreach (var effects in new OffsetEffect[][] { [L(log), L(tiny), L(h), L(-h)], [L(h), L(-h), L(log), L(tiny)] })
        {
            var definition = new ShapeDefinition(profile, channels, effects, [], []);
            Assert.Equal(AnimationError.None, ShapeRig.Evaluate(definition, binding, rows, [1f], 1, workspace, out _));
            Assert.Equal(expectedBits, BitConverter.SingleToInt32Bits(lengths[3]));
            Assert.Equal(expectedBits, BitConverter.SingleToInt32Bits(scales[3]));
        }
    }


    [Theory]
    [InlineData(1, true)]
    [InlineData(-1, true)]
    [InlineData(1, false)]
    [InlineData(-1, false)]
    public void NestedLengthRoundingPreservesSmallTermsAcrossCancellingPairs(int sign, bool product)
    {
        float h = sign * 1073741824f;
        (int Channel, float Log)[] small = product
            ? [(0, sign * .5f), (0, sign * BitConverter.Int32BitsToSingle(0x33000000))]
            : [(0, sign * .5f), (1, sign * BitConverter.Int32BitsToSingle(0x03800000)), (2, sign * BitConverter.Int32BitsToSingle(0x24000000))];
        int n = product ? 2 : 4;
        var first = NestedCancellation([(n-1, h), (n-1, -h), ..small], n);
        var last = NestedCancellation([..small, (n-1, h), (n-1, -h)], n);
        Compile(Calibration(), 1, 1, out var binding, out var rows);
        foreach (var data in new[] {first, last})
        {
            var lengths = new float[Parents.Length];
            var work = new ShapeWorkspace(new Float3[Parents.Length], lengths, new float[Parents.Length],
                new Float3[Parents.Length], new Affine[Parents.Length], new RigidPose[Parents.Length]);
            var amounts = new float[n];
            amounts[n-1] = 1;
            Assert.Equal(AnimationError.None, ShapeRig.Evaluate(data.View(), binding, rows, amounts, 1, work, out _));
            Assert.Equal(1f, lengths[3]);
            float[][] samples = product ? [[.75f, 1f]] : [[1f, 0f, 1f, 1f], [1f, 1f, 0f, 1f], [1f, 1f, 1f, 1f]];
            var expected = product ? (sign > 0 ? 0x3fba3d29 : 0x3f2ff230) : (sign > 0 ? 0x3fd3094c : 0x3f1b4598);
            ulong revision = 2;
            foreach (var values in samples)
            {
                Assert.Equal(AnimationError.None, ShapeRig.Evaluate(data.View(), binding, rows, values, revision++, work, out _));
                var observed = BitConverter.SingleToInt32Bits(lengths[3]);
                Assert.True(observed == expected, $"SA98_NESTED product={product} sign={sign} pairLast={data==last} revision={revision-1} expected={expected:x8} observed={observed:x8}");
            }
        }
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(-1, 3)]
    [InlineData(1, 6)]
    [InlineData(-1, 6)]
    public void OrdinaryLengthCancellationIsIndependentOfAdditiveOffsets(int sign, int additiveBone)
    {
        ShapeAsset Read(bool cancel)
        {
            var terms = "{\"channel\":0,\"bone\":3,\"logLength\":" + (sign > 0 ? "0.5" : "-0.5") + "},";
            if (cancel)
                terms += "{\"channel\":1,\"bone\":3,\"logLength\":1073741824},{\"channel\":1,\"bone\":3,\"logLength\":-1073741824},";
            terms += "{\"channel\":2,\"bone\":" + additiveBone + ",\"delta\":[0.03125,0.015625,0]}";
            var json = Doc("\"lengthRange\":[0.5,2],\"channels\":[{\"id\":1,\"min\":0,\"max\":1,\"default\":0},{\"id\":2,\"min\":0,\"max\":1,\"default\":0},{\"id\":3,\"min\":0,\"max\":1,\"default\":0}],\"offsetEffects\":[" + terms + "]");
            Assert.Equal(AnimationError.None, ShapeFile.Parse(Utf8(json), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var parsed));
            var asset = Assert.IsType<ShapeAsset>(parsed);
            var authored = json.Insert(json.Length - 1, ",\"definitionId\":\"" + HexOf(asset.Definition) + "\"");
            Assert.Equal(AnimationError.None, ShapeFile.Load(Utf8(authored), BoneNames, MeshNames, ShapeFixture.TargetId, BaseOffsets(), out var loaded));
            var read = Assert.IsType<ShapeAsset>(loaded);
            Assert.Equal(asset.Definition, read.Definition);
            Assert.Equal(cancel ? 4 : 2, read.Offsets.Length);
            Assert.Equal(3, read.Channels.Length);
            Assert.Equal(additiveBone, read.Offsets[^1].Bone);
            Assert.Equal(2, read.Offsets[^1].Channel);
            Assert.Equal(new Float3(.03125f, .015625f, 0f), read.Offsets[^1].Delta);
            Assert.Equal(0f, read.Offsets[^1].LogLength);
            return read;
        }

        Compile(Calibration(), 1, 1, out var binding, out var rows);
        var length = (float)Math.Exp(sign * .5d);
        var delta = new Float3(.03125f, .015625f, 0f);
        foreach (var asset in new[] { Read(false), Read(true) })
        {
            var offsets = new Float3[Parents.Length];
            var lengths = new float[Parents.Length];
            var scales = new float[Parents.Length];
            var work = new ShapeWorkspace(offsets, lengths, scales, new Float3[Parents.Length],
                new Affine[Parents.Length], new RigidPose[Parents.Length]);
            ulong revision = 1;
            foreach (var input in new[] { 0f, 1f, -2f, 2f, .5f, 0f })
            {
                float[] values = [1f, 1f, input];
                Assert.Equal(AnimationError.None, ShapeRig.Evaluate(asset.View(), binding, rows, values, revision++, work, out _));
                var amount = Math.Max(0f, Math.Min(1f, input));
                foreach (var bone in new[] { 3, 6 })
                {
                    var expectedLength = bone == 3 ? length : 1f;
                    var expectedOffset = rows[bone].Calibration.Position * expectedLength + (bone == additiveBone ? delta * amount : Float3.Zero);
                    SameCrossChannelFloat(expectedLength, lengths[bone]);
                    SameCrossChannelFloat(expectedLength, scales[bone]);
                    SameCrossChannelVector(expectedOffset, offsets[bone]);
                }
            }
        }
    }

    [Fact]
    public void LengthRecoverySkipsUnaffectedBonesAndAcceptsInterleavedEffects()
    {
        var asset = IntervalBoundaryAsset([0f], "2");
        Compile(Calibration(), 1, 1, out var binding, out var rows);
        var lengths = new float[Parents.Length];
        var workspace = new ShapeWorkspace(new Float3[Parents.Length], lengths, new float[Parents.Length],
            new Float3[Parents.Length], new Affine[Parents.Length], new RigidPose[Parents.Length]);
        for (var mask = 0; mask < 64; mask++)
        {
            var effects = new List<OffsetEffect>();
            for (var bone = 2; bone < Parents.Length; bone++)
            {
                var recover = (mask & (1 << (bone - 2))) != 0;
                if (recover) effects.Add(new(0, bone, Float3.Zero, 134217728f));
                effects.Add(new(0, bone, Float3.Zero, (bone - 4) * .125f));
                if (recover) effects.Add(new(0, bone, Float3.Zero, -134217728f));
            }
            foreach (var order in new[] { effects.ToArray(), effects.OrderByDescending(e => e.LogLength).ToArray(),
                         effects.Skip(1).Append(effects[0]).ToArray() })
            {
                var definition = new ShapeDefinition(asset.Profile, asset.Channels, order, asset.Skin, asset.Frames);
                Assert.Equal(AnimationError.None, ShapeRig.Evaluate(definition, binding, rows, [1f], 1, workspace, out _));
                for (var bone = 2; bone < Parents.Length; bone++)
                    Assert.Equal((float)Math.Exp((bone - 4) * .125), lengths[bone]);
            }
        }
    }

    [Fact]
    public void BalancingRoundingResidualsKeepsTheFinalExactSum()
    {
        var asset = IntervalBoundaryAsset([0f], "2");
        Compile(Calibration(), 1, 1, out var binding, out var rows);
        var lengths = new float[Parents.Length];
        var workspace = new ShapeWorkspace(new Float3[Parents.Length], lengths, new float[Parents.Length],
            new Float3[Parents.Length], new Affine[Parents.Length], new RigidPose[Parents.Length]);
        const float h=1073741824f;
        foreach(var sign in new[]{-1f,1f})
        foreach(var amount in new[]{.125f,.25f,.5f,.75f,1f})
        foreach(var unpaired in new[]{false,true})
        foreach(var ordered in new[]{false,true})
        {
            var effects=new List<OffsetEffect>();
            for(int bone=2;bone<Parents.Length;bone++)
            {
                var a=sign*(bone-4)*.0625f;
                foreach(var log in new[]{a,h,-h,-a, -h,h, a*(unpaired?2f:1f),unpaired?h:0f,unpaired?-h:0f})
                    effects.Add(new(0,bone,Float3.Zero,log));
            }
            if(!ordered)
            {
                var moved=effects.GetRange(effects.Count-9,9);
                effects.RemoveRange(effects.Count-9,9);
                effects.InsertRange(0,moved);
            }
            var def=new ShapeDefinition(asset.Profile,asset.Channels,effects.ToArray(),asset.Skin,asset.Frames);
            Assert.Equal(AnimationError.None,ShapeRig.Evaluate(def,binding,rows,[amount],1,workspace,out _));
            for(int bone=2;bone<Parents.Length;bone++)
            {
                float expected=(float)Math.Exp(sign*(bone-4)*.0625d*amount*(unpaired?2d:1d));
                Assert.Equal(expected,lengths[bone]);
            }
        }
    }

    [Fact]
    public void OrdinaryRepeatedLengthEffectsKeepOriginalFloatScaleBits()
    {
        var logs = IntervalBoundaryLogs();
        var asset = IntervalBoundaryAsset(logs, "2.5");
        Compile(Calibration(), 1, 1, out var binding, out var rows);
        var offsets = new Float3[Parents.Length];
        var lengths = new float[Parents.Length];
        var scales = new float[Parents.Length];
        var skinScales = new Float3[Parents.Length];
        var deformations = new Affine[Parents.Length];
        var models = new RigidPose[Parents.Length];
        var workspace = new ShapeWorkspace(offsets, lengths, scales, skinScales, deformations, models);
        var amounts = new float[1];
        for (var sample = 0; sample <= 256; sample++)
        {
            var amount = sample / 256f;
            amounts[0] = amount;
            var ordered = 0f;
            foreach (var log in logs) ordered += log * amount;
            Assert.Equal(AnimationError.None, ShapeRig.Evaluate(asset.View(), binding, rows, amounts, (ulong)(sample + 1), workspace, out _));
            Assert.Equal(BitConverter.SingleToInt32Bits((float)Math.Exp(ordered)), BitConverter.SingleToInt32Bits(lengths[3]));
        }
    }

    [Fact]
    public void WarmLengthBoundaryFallbackDoesNotAllocate()
    {
        var asset = IntervalBoundaryAsset(IntervalBoundaryLogs(), "2");
        Compile(Calibration(), 1, 1, out var binding, out var rows);
        var offsets = new Float3[Parents.Length];
        var lengths = new float[Parents.Length];
        var scales = new float[Parents.Length];
        var skinScales = new Float3[Parents.Length];
        var deformations = new Affine[Parents.Length];
        var models = new RigidPose[Parents.Length];
        var workspace = new ShapeWorkspace(offsets, lengths, scales, skinScales, deformations, models);
        var definition = asset.View();
        float[] values = [1f];
        for (var i = 0; i < 1024; i++)
            Assert.Equal(AnimationError.None, ShapeRig.Evaluate(definition, binding, rows, values, 1, workspace, out _));
        var valid = true;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10000; i++)
            valid &= ShapeRig.Evaluate(definition, binding, rows, values, 1, workspace, out _) == AnimationError.None;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(valid);
        Assert.Equal(0, bytes);
        Assert.Equal(BitConverter.Int32BitsToSingle(0x3fffffff), lengths[3]);
    }

    static float[] OverflowingCancellationLogs(bool exponentOverflow)
    {
        var m = float.MaxValue;
        return exponentOverflow ? [1e10f, -256f, -1e10f, 256f] : [m, m, -m, -m];
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AuthoredLengthCancellationSurvivesOverflowingFloatIntermediate(bool exponentOverflow)
    {
        var logs = OverflowingCancellationLogs(exponentOverflow);
        var sum32 = 0f;
        var sum64 = 0d;
        foreach (var log in logs) { sum32 += log; sum64 += log; }
        Assert.Equal(0d, sum64);
        if (exponentOverflow) Assert.Equal(256f, sum32);
        else Assert.True(float.IsPositiveInfinity(sum32));
        Assert.True(float.IsPositiveInfinity((float)Math.Exp(sum32)));

        var asset = IntervalBoundaryAsset(logs, "1", "1");
        Assert.Equal(exponentOverflow ? "65bf3a3474767f883ee8b21ca36b32ae0154d04f6c0194550f396e87fe54f724"
            : "e8dcd6318ccbd47e9e8f3c612dcd5e06ffa866e2e3d0028a14600eab0bfae483", HexOf(asset.Definition));
        foreach (var amount in new[] { 0f, .25f, .5f, 1f })
        {
            Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(asset.View(), amount, out var length, out var offsets, out var geometry));
            Assert.Equal(0x3f800000, BitConverter.SingleToInt32Bits(length));
            Assert.Equal(BaseOffsets(), offsets);
            Assert.Equal(1UL, geometry.Revision);
            Assert.Equal(1f, geometry.Retarget.HeightRatio);
            Assert.Equal(geometry.BaseHipHeight, geometry.HipHeight);
            Assert.Equal(0f, geometry.GroundShift);
        }

        var m = float.MaxValue;
        float[] interleaved = exponentOverflow ? [1e10f, -1e10f, -256f, 256f] : [m, -m, m, -m];
        var control = IntervalBoundaryAsset(interleaved, "1", "1");
        Assert.Equal(AnimationError.None, IntervalBoundaryEvaluate(control, 1f, out var original));
        Assert.Equal(0x3f800000, BitConverter.SingleToInt32Bits(original));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WarmOverflowingLengthCancellationDoesNotAllocate(bool exponentOverflow)
    {
        var asset = IntervalBoundaryAsset(OverflowingCancellationLogs(exponentOverflow), "1", "1");
        Compile(Calibration(), 1, 1, out var binding, out var rows);
        var offsets = new Float3[Parents.Length];
        var lengths = new float[Parents.Length];
        var scales = new float[Parents.Length];
        var skinScales = new Float3[Parents.Length];
        var deformations = new Affine[Parents.Length];
        var models = new RigidPose[Parents.Length];
        var workspace = new ShapeWorkspace(offsets, lengths, scales, skinScales, deformations, models);
        var definition = asset.View();
        float[] values = [1f];
        for (var i = 0; i < 1024; i++)
            Assert.Equal(AnimationError.None, ShapeRig.Evaluate(definition, binding, rows, values, 1, workspace, out _));
        var valid = true;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10000; i++)
            valid &= ShapeRig.Evaluate(definition, binding, rows, values, 1, workspace, out _) == AnimationError.None;
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(valid);
        Assert.Equal(0, bytes);
        Assert.Equal(0x3f800000, BitConverter.SingleToInt32Bits(lengths[3]));
        Assert.Equal(BaseOffsets(), offsets);
    }

    [Theory]
    [InlineData(float.MaxValue, AnimationError.InvalidFrame)]
    [InlineData(-float.MaxValue, AnimationError.InvalidFrame)]
    [InlineData(float.NaN, AnimationError.InvalidTable)]
    [InlineData(float.PositiveInfinity, AnimationError.InvalidTable)]
    [InlineData(float.NegativeInfinity, AnimationError.InvalidTable)]
    public void UnrecoverableDirectLengthStillRejects(float log, AnimationError expected)
    {
        var asset = IntervalBoundaryAsset([0f], "1", "1");
        var effects = new[] { new OffsetEffect(0, 3, Float3.Zero, log) };
        var definition = new ShapeDefinition(asset.Profile, asset.Channels, effects, asset.Skin, asset.Frames);
        Assert.Equal(expected, IntervalBoundaryEvaluate(definition, 1f, out _, out _, out _));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    [InlineData(float.NegativeInfinity)]
    public void NonfiniteLengthParameterStillRejects(float amount)
    {
        var asset = IntervalBoundaryAsset(OverflowingCancellationLogs(false), "1", "1");
        Assert.Equal(AnimationError.InvalidFrame, IntervalBoundaryEvaluate(asset, amount, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OverflowingNonLengthIntermediateStillRejects(bool skin)
    {
        var asset = IntervalBoundaryAsset([0f], "1", "1");
        var v = new Float3(float.MaxValue, 0f, 0f);
        var negative = new Float3(-float.MaxValue, 0f, 0f);
        var offsets = skin ? asset.Offsets : new[]
        {
            new OffsetEffect(0, 3, v), new OffsetEffect(0, 3, v),
            new OffsetEffect(0, 3, negative), new OffsetEffect(0, 3, negative)
        };
        var skinEffects = skin ? new[]
        {
            new SkinEffect(0, 3, v), new SkinEffect(0, 3, v),
            new SkinEffect(0, 3, negative), new SkinEffect(0, 3, negative)
        } : asset.Skin;
        var definition = new ShapeDefinition(asset.Profile, asset.Channels, offsets, skinEffects, asset.Frames);
        Assert.Equal(AnimationError.InvalidFrame, IntervalBoundaryEvaluate(definition, 1f, out _, out _, out _));
    }
}
