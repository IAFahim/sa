using System.Linq;
using NUnit.Framework;
using SA.Inbetween.Clips;
using SA.Inbetween.Timeline.Editor;
using SA.Inbetween.Timeline.Gen;
using UnityEngine;
using UnityEngine.Timeline;

namespace SA.Inbetween.Timeline.Tests
{
    public sealed class GenModelPicksTests
    {
        [TestCase(.97, .67)]
        [TestCase(.67, .97)]
        [TestCase(.97, .97)]
        [TestCase(.80, .80)]
        public void A_generated_take_keeps_the_landing_frame_and_moves_the_next_take_with_it(double first, double second)
        {
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            try
            {
                var steps = timeline.CreateTrack<GenTrack>(null, "Steps");
                var output = GenOutputs.Track(timeline, true);
                var run = new GenBakeRun { Timeline = timeline };
                var landing = steps.CreateClip<SourceClip>();
                landing.start = 1.8;
                landing.duration = .1;
                landing.clipIn = 1.0 / 30;
                landing.timeScale = 2;
                var next = Add("Next", landing.end, second);
                var jump = Add("Jump", 1, first);
                for (var pass = 0; pass < 2; pass++)
                {
                    var schedule = GenPieces.Schedule(run, output);
                    var middle = GenPieces.SourceRanges(landing.start, landing.end, schedule).Single();
                    Assert.That(middle.From, Is.EqualTo(1.8).Within(1e-9));
                    Assert.That(middle.To, Is.EqualTo(1.9).Within(1e-9));
                    Assert.That(jump.start, Is.EqualTo(1));
                    Assert.That(middle.Start, Is.EqualTo(1 + first).Within(1e-9));
                    Assert.That(next.start, Is.EqualTo(middle.Start + .1).Within(1e-9));
                    var last = GenPieces.SourceRanges(2.7, 3.7, schedule).Single();
                    Assert.That(last.From, Is.EqualTo(2.7).Within(1e-9));
                    Assert.That(last.Start, Is.EqualTo(next.end).Within(1e-9));
                    Assert.That(landing.start, Is.EqualTo(1.8));
                    Assert.That(landing.duration, Is.EqualTo(.1));
                    Assert.That(landing.clipIn, Is.EqualTo(1.0 / 30));
                    Assert.That(landing.timeScale, Is.EqualTo(2));
                    Assert.That(run.Jobs[0].Job.StartSeconds, Is.EqualTo(1.9).Within(1e-9));
                }

                TimelineClip Add(string name, double start, double length)
                {
                    var request = steps.CreateClip<GenerateClip>();
                    request.start = start;
                    request.duration = .8;
                    var job = new GenJob { Name = name, Frame = new GenFrame(request, steps, 0, run.Jobs.Count) };
                    run.Jobs.Add(new GenBakeJob { Job = job });
                    var clip = output.CreateClip<AnimationPlayableAsset>();
                    clip.displayName = name;
                    clip.start = start;
                    clip.duration = length;
                    return clip;
                }
            }
            finally
            {
                Object.DestroyImmediate(timeline);
            }
        }

        [Test]
        public void A_source_crossing_a_generate_window_samples_both_authored_sides()
        {
            var ranges = GenPieces.SourceRanges(1, 4, new System.Collections.Generic.List<(double, double, double)> { (2, 2.8, .17) }).ToArray();
            Assert.That(ranges.Length, Is.EqualTo(2));
            Assert.That(ranges[0], Is.EqualTo((1.0, 2.0, 1.0)));
            Assert.That(ranges[1].From, Is.EqualTo(2.8));
            Assert.That(ranges[1].To, Is.EqualTo(4));
            Assert.That(ranges[1].Start, Is.EqualTo(2.97).Within(1e-9));
        }

        [Test]
        public void A_Model_Picks_take_writes_its_own_recipe_that_lets_the_model_pick_the_length()
        {
            Assert.That(GenRecipes.Variants(new GeneratePayload { Variations = 2, Keep = GenVariant.ModelPicks }), Is.EqualTo(new[] { GenVariant.ModelPicks, GenVariant.AsSet }));
            Assert.That(GenRecipes.Variants(new GeneratePayload { Variations = 4 }), Has.No.Member(GenVariant.ModelPicks), "four takes keep their old order");
            var job = new GenJob { Name = "Hop", MoveSeconds = 1.0, Payload = new GeneratePayload { LandExactly = true, Variations = 1, Keep = GenVariant.ModelPicks } };
            job.Goals.Add(new ClipFrame { Kind = SourceKind.SaClip, Where = FrameWhere.Start });
            Assert.That(GenRecipes.RecipeName(job, GenVariant.ModelPicks), Is.EqualTo("Hop_ModelPicks"));
            Assert.That(GenRecipes.Settings(job, GenVariant.ModelPicks, out var seconds, out var landExactly, out var problem), Is.True, problem);
            Assert.That(seconds, Is.EqualTo(1.0f).Within(1e-6));
            Assert.That(landExactly, Is.True);
            var picked = ScriptableObject.CreateInstance<InbetweenRecipe>();
            var asSet = ScriptableObject.CreateInstance<InbetweenRecipe>();
            try
            {
                GenRecipes.Configure(picked, job, GenVariant.ModelPicks);
                GenRecipes.Configure(asSet, job, GenVariant.AsSet);
                Assert.That(picked.ModelPicksLength, Is.True);
                Assert.That(asSet.ModelPicksLength, Is.False);
                Assert.That(picked.DurationSeconds, Is.EqualTo(asSet.DurationSeconds));
                Assert.That(GenRecipes.Configure(picked, job, GenVariant.ModelPicks), Is.False, "configuring it again changes nothing");
            }
            finally
            {
                Object.DestroyImmediate(picked);
                Object.DestroyImmediate(asSet);
            }
        }
    }
}
