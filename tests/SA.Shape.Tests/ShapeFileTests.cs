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
