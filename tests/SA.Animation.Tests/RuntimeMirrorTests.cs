using System.Runtime.InteropServices;
using SA.Animation;
using SA.Motion.Inertialization;
using Xunit;

namespace SA.Animation.Tests;

public sealed class RuntimeMirrorTests
{
    static uint Mirror(in ClipState row)
    {
        var copy = row;
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref copy, 1));
        return bytes.Length >= 32 ? MemoryMarshal.Read<uint>(bytes.Slice(28, 4)) : 0u;
    }
    static ClipState Row(ushort clip, bool mirror, float phase = 0.25f)
    {
        var row = new ClipState { Clip = new ClipIndex(clip), Wrap = Wrap.Loop, Phase = phase,
            Speed = 1f, Weight = 1f, Fade = 1f };
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref row, 1));
        if (bytes.Length >= 32)
        {
            uint flag = mirror ? 1u : 0u;
            MemoryMarshal.Write(bytes.Slice(28, 4), in flag);
        }
        return row;
    }

    [Fact]
    public void ExplicitWordHasDefinedBytesAndAllOldOffsets()
    {
        Assert.Equal(32, Marshal.SizeOf<ClipState>());
        var fields = new[] { "Clip", "Layer", "Mode", "Mask", "Wrap", "Synced", "Phase",
            "Speed", "Weight", "Fade", "FadeRate", "MirrorFlag" };
        var offsets = new[] { 0, 2, 3, 4, 6, 7, 8, 12, 16, 20, 24, 28 };
        for (int i = 0; i < fields.Length; i++)
            Assert.Equal(offsets[i], Marshal.OffsetOf<ClipState>(fields[i]).ToInt32());
        var rows = new[] { Row(1, false), Row(1, true), Row(1, true) };
        var bytes = MemoryMarshal.AsBytes(rows.AsSpan());
        Assert.True(bytes.Slice(0, 28).SequenceEqual(bytes.Slice(32, 28)));
        Assert.Equal(0u, MemoryMarshal.Read<uint>(bytes.Slice(28, 4)));
        Assert.Equal(1u, MemoryMarshal.Read<uint>(bytes.Slice(60, 4)));
        Assert.True(bytes.Slice(32, 32).SequenceEqual(bytes.Slice(64, 32)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StepPreservesReflectionAndCompaction(bool mirrored)
    {
        var rows = new[] { Row(1, false), Row(0, mirrored) };
        rows[0].FadeRate = -4f;
        var count = 2;
        Playback.Step(rows, ref count, new[] { 2f, 1f }, 0.25f);
        Assert.Equal(1, count);
        Assert.Equal((ushort)0, rows[0].Clip.Value);
        Assert.Equal(mirrored ? 1u : 0u, Mirror(rows[0]));
        Assert.Equal(0.375f, rows[0].Phase);
        Assert.Equal(0u, Mirror(rows[1]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameClipDefaultCrossFadeSelectsOnlyAuthoredOrientation(bool mirrored)
    {
        var rows = new ClipState[4];
        rows[0] = Row(0, mirrored);
        var count = 1;
        Playback.CrossFade(rows, ref count, new ClipIndex(0), 0.5f, PlayOptions.Default);
        Assert.Equal(mirrored ? 2 : 1, count);
        if (mirrored)
        {
            Assert.Equal(1u, Mirror(rows[0]));
            Assert.Equal(-2f, rows[0].FadeRate);
            Assert.Equal(0u, Mirror(rows[1]));
            Assert.Equal(2f, rows[1].FadeRate);
        }
        else
        {
            Assert.Equal(0u, Mirror(rows[0]));
            Assert.Equal(0.25f, rows[0].Phase);
        }
        Playback.Step(rows, ref count, new[] { 2f }, 0.5f);
        Assert.Equal(1, count);
        Assert.Equal(0u, Mirror(rows[0]));
        Assert.Equal(1f, rows[0].Fade);
        Assert.Equal(mirrored ? 0.25f : 0.5f, rows[0].Phase);
    }

    [Fact]
    public void TwinSelectionAndSnapshotCopyRetainExactOrientation()
    {
        var rows = new ClipState[4];
        rows[0] = Row(0, true, 0.5f);
        rows[1] = Row(0, false, 0.25f);
        var count = 2;
        var snapshot = (ClipState[])rows.Clone();
        Playback.CrossFade(rows, ref count, new ClipIndex(0), 0.5f, PlayOptions.Default);
        Assert.Equal(2, count);
        Assert.Equal(-2f, rows[0].FadeRate);
        Assert.Equal(1u, Mirror(rows[0]));
        Assert.Equal(2f, rows[1].FadeRate);
        Assert.Equal(0u, Mirror(rows[1]));
        Assert.Equal(0.25f, rows[1].Phase);
        Playback.Step(rows, ref count, new[] { 2f }, 0.5f);
        Assert.Equal(1, count);
        Assert.Equal(0u, Mirror(rows[0]));
        snapshot.AsSpan().CopyTo(rows);
        Assert.Equal(1u, Mirror(rows[0]));
        Assert.Equal(0u, Mirror(rows[1]));
        Assert.True(MemoryMarshal.AsBytes(snapshot.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(rows.AsSpan())));
    }

    [Fact]
    public void PlaySyncedCarriesPhaseIntoTheUnmirroredTwinWithoutChangingMembership()
    {
        var rows = new ClipState[4];
        rows[0] = Row(0, true, 0.5f);
        rows[1] = Row(0, false, 0.25f);
        var count = 2;
        TransitionIntent intent = default;
        const uint expectedMembership = 1268118805u;
        var result = TransitionPlayback.PlaySynced(rows, ref count, ref intent, 7, new ClipIndex(0), 0.2f, PlayOptions.Default);
        Assert.Equal(RequestDecision.Start, result);
        Assert.Equal(1, count);
        Assert.Equal(0u, Mirror(rows[0]));
        Assert.Equal(0.5f, rows[0].Phase);
        Assert.Equal(expectedMembership, TransitionPlayback.Membership(new[] { new ClipIndex(0) }, PlayOptions.Default));
    }

    [Fact]
    public void NewDefaultPlaybackStillStartsUnmirrored()
    {
        var rows = new ClipState[4];
        int count = 0;
        Playback.Play(rows, ref count, new ClipIndex(2), PlayOptions.Default);
        Assert.Equal(1, count);
        Assert.Equal(0u, Mirror(rows[0]));
        Assert.Equal(0f, rows[0].Phase);
        Playback.Step(rows, ref count, new[] { 1f, 1f, 2f }, 0.5f);
        Assert.Equal(0.25f, rows[0].Phase);
    }
}
