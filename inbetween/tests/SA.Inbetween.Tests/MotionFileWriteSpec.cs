using System.Linq;
using CsCheck;
using SA.Inbetween.Contract;
using SA.Inbetween.Soma;
using Xunit;

namespace SA.Inbetween.Tests;

[Trait(Packets.Name, Packets.P04)]
public class MotionFileWriteTotalSpec
{
    [Fact]
    public void Roots_that_do_not_match_the_frames_are_a_fault_not_an_exception()
    {
        var file = Valid();
        var bad = file with { RootWorld = Blocks.Copy(file.RootWorld.Span.Slice(1)) };
        Assert.Equal(Faults.Of(FaultCode.MotionFileFieldOutOfRange, 10, bad.RootWorld.Length), Write(bad));
        var extra = file with { RootWorld = Blocks.Of(file.RootWorld.Span.ToArray().Append(file.RootWorld.Span[0]).ToArray()) };
        Assert.Equal(Faults.Of(FaultCode.MotionFileFieldOutOfRange, 10, extra.RootWorld.Length), Write(extra));
    }

    [Fact]
    public void Contacts_that_do_not_match_the_frames_are_a_fault_not_an_exception()
    {
        var file = Valid();
        var bad = file with { Contacts = Blocks.Of(file.Contacts.Span.ToArray().Append(default).ToArray()) };
        Assert.Equal(Faults.Of(FaultCode.ContactCountMismatch, 0, bad.Contacts.Length), Write(bad));
    }

    [Fact]
    public void A_frame_without_a_full_pose_is_a_fault_not_stale_bytes()
    {
        var file = Valid();
        var frames = file.Frames.Span.ToArray();
        frames[3] = default;
        Assert.Equal(Faults.Of(FaultCode.FramePoseLength, 3, 0), Write(file with { Frames = Blocks.Of(frames) }));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(65536)]
    public void A_frame_rate_the_header_cannot_hold_is_a_fault(int fps)
    {
        Assert.Equal(Faults.Of(FaultCode.MotionFileFieldOutOfRange, 8, fps), Write(Valid() with { FramesPerSecond = fps }));
    }

    [Fact]
    public void Axes_and_units_outside_the_enums_are_faults()
    {
        Assert.Equal(Faults.Of(FaultCode.MotionFileFieldOutOfRange, 6, 7), Write(Valid() with { Axes = (AxisConvention)7 }));
        Assert.Equal(Faults.Of(FaultCode.MotionFileFieldOutOfRange, 7, 9), Write(Valid() with { Units = (LengthUnit)9 }));
    }

    [Fact]
    public void A_stale_recipe_hash_is_a_fault_so_the_file_reads_back()
    {
        var file = Valid();
        var other = Recipes.Hash(file.Recipe with { Backend = Backend.Ported });
        Assert.Equal(Faults.Of(FaultCode.RecipeHashMismatch, 16, 0), Write(file with { RecipeHash = other }));
    }

    [Fact]
    public void Every_file_Write_accepts_reads_back_equal() =>
        Props.Check(Gen.Int[0, 5].Select(Gen.Int[0, 2], Gen.Int[0, 3]), t =>
        {
            var file = Valid();
            var frames = file.Frames.Span.ToArray();
            if (t.Item1 < frames.Length && t.Item2 == 1)
            {
                frames[t.Item1] = default;
            }

            var candidate = file with
            {
                Frames = Blocks.Of(frames),
                Contacts = t.Item3 == 1 ? Blocks.Copy(file.Contacts.Span.Slice(1)) : file.Contacts,
                RootWorld = t.Item3 == 2 ? Blocks.Copy(file.RootWorld.Span.Slice(1)) : file.RootWorld,
            };
            var buffer = new byte[MotionFiles.SizeOf(candidate)];
            var written = MotionFiles.Write(candidate, buffer);
            if (written.IsOk)
            {
                Assert.Equal(candidate, Ok.Value(MotionFiles.Read(buffer)));
            }
        });

    private static MotionFile Valid() => MotionFiles.From(Fixtures.Result(), Fixtures.Recipe());

    private static Fault Write(MotionFile file) => Ok.Fault(MotionFiles.Write(file, new byte[MotionFiles.SizeOf(file) + 4096]));
}
