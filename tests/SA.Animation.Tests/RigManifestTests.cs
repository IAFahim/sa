using System.Text.Json;
using SA.Animation.Content;
using SA.Motion.Numerics;
using Xunit;

namespace SA.Animation.Tests;

public sealed class RigManifestTests
{
    static JsonElement Manifest()
    {
        using var file = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ThreeBoneRig.json")));
        var rig = file.RootElement;
        Assert.Equal(1, rig.GetProperty("version").GetInt32());
        return rig.Clone();
    }

    static SharedClip Resolve(JsonElement rig, string key, Pose[] reference)
    {
        var row = Assert.Single(rig.GetProperty("clips").EnumerateArray(), entry => entry.GetProperty("key").GetString() == key);
        if (key != "Rise")
            throw new InvalidDataException("Bind the exported clip key to an available .saclip.");
        var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures", "three-bone-raw.saclip"));
        var error = SharedClipReader.Load(bytes, SharedCodecTests.Family, reference, out var clip);
        if (error != AnimationError.None)
            throw new InvalidDataException($"Cannot load '{key}' with this family and reference pose. SA returned {error}.");
        if (clip!.Duration != row.GetProperty("seconds").GetDouble() || clip.BoneCount != rig.GetProperty("bones").GetArrayLength() + 1)
            throw new InvalidDataException("The bound motion must match the authored duration and skeleton.");
        return clip;
    }

    [Fact]
    public void AuthoredMotionDrivesNativeSamplingAndStopsAtTheLastFrame()
    {
        var rig = Manifest();
        var motion = rig.GetProperty("controls")[0];
        Assert.Equal("SA.SingleMotionAuthoring", motion.GetProperty("type").GetString());
        var settings = motion.GetProperty("settings");
        Assert.True(settings.GetProperty("StartEnabled").GetBoolean());
        var key = settings.GetProperty("Clip").GetString()!;
        Assert.Equal(rig.GetProperty("autoplay").GetString(), key);
        var reference = new[] { Pose.Identity, SharedCodecTests.At(new Float3(0, 1, 0)), SharedCodecTests.At(new Float3(1, 0, 0)) };
        var clip = Resolve(rig, key, reference);
        var options = PlayOptions.Default.WithWrap((Wrap)settings.GetProperty("Wrap").GetByte())
            .WithSpeed(settings.GetProperty("Playback").GetProperty("Speed").GetSingle());
        var states = new ClipState[1];
        var count = 0;
        Playback.Play(states, ref count, ClipIndex.At(0, rig.GetProperty("rigClipCount").GetInt32()), options);
        var scale = rig.GetProperty("timeScale").GetSingle();
        float[] durations = [(float)clip.Duration];
        Playback.Step(states, ref count, durations, .25f * scale);
        Assert.Equal(.5f, states[0].Phase);
        var pose = new Pose[clip.BoneCount];
        Assert.Equal(AnimationError.None, clip.Sample(states[0].Phase * clip.Duration, reference, pose));
        Assert.InRange(pose[1].Position.Y, 1.04999f, 1.05001f);
        Assert.False(Playback.HasFinished(states, count, 0, states[0].Clip));
        Playback.Step(states, ref count, durations, 1f * scale);
        Assert.True(Playback.HasFinished(states, count, 0, states[0].Clip));
        Assert.Equal(1f, states[0].Phase);
    }

    [Fact]
    public void AnIncompleteReferenceSkeletonCannotSupplyPlayback()
    {
        var rig = Manifest();
        var key = rig.GetProperty("autoplay").GetString()!;
        var error = Assert.Throws<InvalidDataException>(() => Resolve(rig, key, new[] { Pose.Identity, Pose.Identity }));
        Assert.Contains(nameof(AnimationError.InvalidFormat), error.Message, StringComparison.Ordinal);
    }
}
