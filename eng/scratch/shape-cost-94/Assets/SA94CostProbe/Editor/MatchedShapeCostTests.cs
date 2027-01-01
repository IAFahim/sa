using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using SA.Animation;
using SA.Motion.Numerics;
using SA.Shape;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEditor.PackageManager;
using UnityEngine;
using Quaternion = SA.Motion.Numerics.Quaternion;
using Pose = SA.Motion.Numerics.Pose;

namespace SA94.CostProbe
{
    [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.High)]
    public struct ShapeCostJob : IJob
    {
        [ReadOnly] public NativeArray<RetargetRow> Rows;
        [ReadOnly] public NativeArray<ShapeChannel> Channels;
        [ReadOnly] public NativeArray<OffsetEffect> Effects;
        [ReadOnly] public NativeArray<SkinEffect> Skin;
        [ReadOnly] public NativeArray<float> Inputs;
        public RetargetBinding Binding;
        public ShapeProfile Profile;
        public int Count;
        public ulong RevisionBase;
        public NativeArray<Float3> Offsets, SkinScales;
        public NativeArray<float> Lengths, Motion;
        public NativeArray<Affine> Deforms;
        public NativeArray<RigidPose> Models;
        public NativeArray<ShapeGeometry> Geometry;
        public NativeArray<AnimationError> Status;
        public NativeArray<int> Marker;

        [BurstDiscard]
        static void MarkManaged(ref int native) => native = 0;

        public void Execute()
        {
            int native = 1;
            MarkManaged(ref native);
            var def = new ShapeDefinition(Profile, Channels.AsReadOnlySpan(), Effects.AsReadOnlySpan(),
                Skin.AsReadOnlySpan(), ReadOnlySpan<SkinFrame>.Empty);
            int n = Rows.Length, c = Channels.Length;
            for (int i = 0; i < Count; i++)
            {
                int at = i * n;
                var work = new ShapeWorkspace(Offsets.AsSpan().Slice(at, n), Lengths.AsSpan().Slice(at, n),
                    Motion.AsSpan().Slice(at, n), SkinScales.AsSpan().Slice(at, n), Deforms.AsSpan().Slice(at, n),
                    Models.AsSpan().Slice(at, n));
                Status[i] = ShapeRig.Evaluate(def, Binding, Rows.AsReadOnlySpan(),
                    Inputs.AsReadOnlySpan().Slice((i % 9) * c, c), RevisionBase + (ulong)(i + 1), work, out var geometry);
                Geometry[i] = geometry;
            }
            Marker[0] = native;
            Marker[1] = Count;
        }
    }

    public sealed class MatchedShapeCostTests
    {
        const int Warm = 64, Calls = 4096, Samples = 5, ClockThreadCpu = 3;
        static readonly AssetId Family = new AssetId(1, 2, 3, 4);
        static readonly AssetId Target = new AssetId(5, 6, 7, 8);
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly string[] Names = { "ordinary8", "mixed17", "upper", "lower", "neutral", "sum-overflow", "exp-overflow" };

        // Linux glibc x64 timespec, verified before use; no alternate clock or subtraction.
        [StructLayout(LayoutKind.Sequential)]
        struct Timespec { public long Sec, Nsec; }
        [DllImport("libc.so.6", EntryPoint = "clock_gettime", SetLastError = true)]
        static extern int ClockTime(int kind, out Timespec ts);
        [DllImport("libc.so.6", EntryPoint = "clock_getres", SetLastError = true)]
        static extern int ClockResolution(int kind, out Timespec ts);
        [DllImport("libc.so.6", EntryPoint = "gettid", SetLastError = true)]
        static extern int ThreadId();

        static long Nanos(Timespec t)
        {
            if (t.Sec < 0 || t.Nsec < 0 || t.Nsec >= 1000000000L)
                throw new InvalidOperationException("invalid Linux clock value");
            return checked(t.Sec * 1000000000L + t.Nsec);
        }

        static long Cpu()
        {
            if (ClockTime(ClockThreadCpu, out var t) != 0)
                throw new InvalidOperationException("CLOCK_THREAD_CPUTIME_ID unavailable");
            return Nanos(t);
        }

        static string Sha(string path)
        {
            using var stream = File.OpenRead(path);
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        static string PathSha(string path)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(path)))).Replace("-", "").ToLowerInvariant();
        }

        static string LoadedSha(Type type, string project, out string relative)
        {
            var assembly = type.Assembly;
            var loaded = assembly.GetLoadedAssemblyPath();
            Assert.IsFalse(string.IsNullOrEmpty(loaded), "Unity did not report loaded assembly path");
            string path = Path.GetFullPath(loaded);
            relative = Path.GetRelativePath(project, path);
            Assert.IsTrue(relative.StartsWith("Library" + Path.DirectorySeparatorChar, StringComparison.Ordinal),
                "loaded assembly is outside the owned project Library");
            Assert.AreEqual(assembly.GetName().Name + ".dll", Path.GetFileName(path));
            Assert.IsTrue(File.Exists(path));
            return Sha(path);
        }

        static string VerifyPackage(Type type, string name, string armRoot)
        {
            var p = PackageInfo.FindForAssembly(type.Assembly);
            Assert.IsNotNull(p);
            Assert.AreEqual(name, p.name);
            Assert.AreEqual(PackageSource.Local, p.source);
            string expected = Path.GetFullPath(Path.Combine(armRoot, "source", "packages", name));
            Assert.AreEqual(expected, Path.GetFullPath(p.resolvedPath));
            return expected;
        }

        [Test]
        public void MeasureExactShapeKernel()
        {
            Assert.AreEqual(RuntimePlatform.LinuxEditor, Application.platform);
            Assert.AreEqual("7000.0.0b2", Application.unityVersion);
            Assert.AreEqual(Architecture.X64, RuntimeInformation.ProcessArchitecture);
            Assert.AreEqual(8, IntPtr.Size);
            Assert.GreaterOrEqual(GC.MaxGeneration,2);
            Assert.AreEqual(16, Marshal.SizeOf<Timespec>());
            Assert.IsTrue(BurstCompiler.Options.EnableBurstCompilation);
            string project = Directory.GetParent(Application.dataPath).FullName;
            Assert.AreEqual("project", Path.GetFileName(project));
            string root = Directory.GetParent(project).FullName;
            Assert.AreEqual("active", Path.GetFileName(root));
            string slot = File.ReadAllText(Path.Combine(root, "slot.txt"), Encoding.UTF8);
            bool stock = slot == "A1-stock" || slot == "A2-stock";
            Assert.IsTrue(stock || slot == "B1-candidate" || slot == "B2-candidate");
            string motion = VerifyPackage(typeof(ShapeRig), "com.sa.motion.unity", root);
            VerifyPackage(typeof(global::SA.Shape.Unity.ShapeTimelineSystem), "com.sa.unity", root);
            string expectedSha = stock
                ? "900f942295a9b4ad7df53fa0303c3816cf7c0c1e1be33d47cb26e347a30c42a3"
                : "56fbcaa3e1ce44efa6b40f962aaf1f960a1ba084af1825e5ce6eb172d72d0038";
            string expectedMathSha = stock
                ? "4329526fecabde6f401a4ca848aaaa94c8175281bdce20c8027decc9981877b7"
                : "72855e694bfcc5eec06e5f388211dcd62ee9a05338b04de7ac24d14462cc846a";
            string expectedArtifactSha = stock
                ? "0a044ea35047173dfa0d684cca6840660230eabdb1e2d4ba0ceb271f25d3288b"
                : "edee89be7912c8c3b7ceb9613c33e1dbae4cd86f368042ca4bb5329df489db98";
            Assert.AreEqual(expectedSha, Sha(Path.Combine(motion, "SA.Shape", "ShapeRig.cs")));
            Assert.AreEqual(expectedSha, Sha(Path.Combine(root, "source", "src", "SA.Shape", "ShapeRig.cs")));
            Assert.AreEqual(expectedMathSha, Sha(Path.Combine(motion, "SA.Shape", "ShapeMath.cs")));
            Assert.AreEqual(expectedMathSha, Sha(Path.Combine(root, "source", "src", "SA.Shape", "ShapeMath.cs")));
            Assert.AreEqual(expectedArtifactSha, Sha(Path.Combine(motion, "artifact.json")));
            string permanent = Path.Combine(root, "source", "tests", "SA.Shape.Tests", "ShapeIdentityDeformationTests.cs");
            if (stock) Assert.IsFalse(File.Exists(permanent));
            else Assert.AreEqual("5ae2756699538499a0d8a6aaf8746b318649bdb7089d89e8d76684882dd5d6b6", Sha(permanent));

            Assert.AreEqual(0, ClockResolution(ClockThreadCpu, out var res));
            long resolution = Nanos(res);
            Assert.Greater(resolution, 0L);
            Assert.Greater(Stopwatch.Frequency, 0L);
            int tid = ThreadId(), managedThread = Environment.CurrentManagedThreadId;
            Assert.Greater(tid, 0);
            long clockA = Cpu(), clockB = Cpu();
            Assert.GreaterOrEqual(clockB, clockA);
            long allocA = GC.GetAllocatedBytesForCurrentThread();
            byte[] calibration = new byte[4096];
            calibration[0] = 1;
            GC.KeepAlive(calibration);
            long allocB = GC.GetAllocatedBytesForCurrentThread();
            long cal = checked(allocB - allocA);
            Assert.That(cal, Is.InRange(4096L, 8192L), "allocated-byte counter positive control");

            using var file = new FileStream(Path.Combine(root, "shape-cost.txt"), FileMode.CreateNew, FileAccess.Write, FileShare.Read);
            using var log = new StreamWriter(file, new UTF8Encoding(false)) { AutoFlush = true };
            log.WriteLine("HEADER slot=" + slot + " source=" + expectedSha + " unity=" + Application.unityVersion +
                " runtime=" + RuntimeInformation.FrameworkDescription + " arch=" + RuntimeInformation.ProcessArchitecture);
            log.WriteLine("PATH root=" + PathSha(root) + " project=" + PathSha(project) + " source=" + PathSha(Path.Combine(root, "source")));
            log.WriteLine("MACHINE cpu=" + SystemInfo.processorType + " processors=" + SystemInfo.processorCount +
                " workers=" + Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount);
            log.WriteLine("CLOCK resolutionNs=" + resolution + " stopwatchHz=" + Stopwatch.Frequency +
                " tid=" + tid + " managedThread=" + managedThread + " gcCalibration=" + cal);
            foreach (var p in PackageInfo.GetAllRegisteredPackages().OrderBy(x => x.name, StringComparer.Ordinal))
                log.WriteLine("PACKAGE " + p.name + "|" + p.version + "|" + p.source);
            string shape = LoadedSha(typeof(ShapeRig), project, out var shapePath);
            string probe = LoadedSha(typeof(MatchedShapeCostTests), project, out var probePath);
            log.WriteLine("ASSEMBLY Shape=" + shape + " Probe=" + probe);
            log.WriteLine("LOADED_PATHS Shape=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(shapePath)) +
                " Probe=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(probePath)));
            for (int cohort = 0; cohort < Names.Length; cohort++)
                RunCohort(log, stock, cohort, resolution, tid, managedThread);
            log.WriteLine("COMPLETE slot=" + slot + " samples=" + (stock ? 10 : 35));
            TestContext.WriteLine("SA94_COST_COMPLETE " + slot);
        }

        static void MakeRig(int n, out Pose[] poses, out RetargetRow[] rows, out RetargetBinding binding)
        {
            int[] parents = new int[n], map = new int[n];
            int[] first = { -1, 0, 1, 2, 3, 1, 5, 6 };
            Float3[] rest = { new Float3(0,0,0), new Float3(0,1,0), new Float3(-.11f,-.02f,0),
                new Float3(0,-.45f,0), new Float3(0,-.45f,0), new Float3(.11f,-.02f,0),
                new Float3(0,-.45f,0), new Float3(0,-.45f,0) };
            poses = new Pose[n]; rows = new RetargetRow[n];
            for (int i = 0; i < n; i++)
            {
                parents[i] = i < 8 ? first[i] : 1;
                map[i] = i;
                var pos = i < 8 ? rest[i] : new Float3((i-12)*.04f, .25f+(i-8)*.03f, .02f*(i%3));
                poses[i] = new Pose { Position = pos, Rotation = Quaternion.Identity, Scale = Float3.One };
            }
            Assert.AreEqual(AnimationError.None, RetargetTable.Compile(Family, Target, parents, poses, parents, poses,
                map, 1, 1, 1f, new RigidPose[n*2], rows, out binding));
        }

        static void MakeCase(int cohort, out ShapeChannel[] channels, out OffsetEffect[] effects, out SkinEffect[] skin,
            out float[] input, out ShapeProfile profile)
        {
            bool mixed = cohort == 1, boundary = cohort >= 2;
            int c = mixed ? 2 : 1;
            channels = new ShapeChannel[c];
            for (int j = 0; j < c; j++) channels[j] = new ShapeChannel((uint)(j+1), boundary ? 0f : -1f, 1f, 0f, 0f);
            input = new float[9*c];
            for (int j = 0; j < 9; j++)
            {
                float a = boundary ? 1f : (j-4)*.25f;
                input[j*c] = a;
                if (mixed) input[j*c+1] = -a;
            }
            skin = Array.Empty<SkinEffect>();
            float lo = .25f, hi = 4f;
            if (mixed)
            {
                effects = new OffsetEffect[16]; skin = new SkinEffect[16];
                for (int i = 1; i < 17; i++)
                {
                    float sign = i%2 == 0 ? 1f : -1f;
                    effects[i-1] = new OffsetEffect(i%2, i,
                        new Float3(.002f*(i%3-1), .001f*((i+1)%3-1), .0015f*(i%2)),
                        i%2 == 0 ? .02f : -.025f);
                    skin[i-1] = new SkinEffect(i%2, i, new Float3(.01f*sign, -.015f*sign, .005f*sign));
                }
            }
            else
            {
                float m = float.MaxValue, q = BitConverter.Int32BitsToSingle(0x3f097214),
                    b = BitConverter.Int32BitsToSingle(0x3d00000a), x = BitConverter.Int32BitsToSingle(0x3d000018);
                float[] logs;
                switch (cohort)
                {
                    case 0: logs = new[] { .05f, .05f, .05f, .05f, .05f, .05f }; break;
                    case 2: logs = new[] { q,b,b,b,b,b }; lo = .5f; hi = 2f; break;
                    case 3: logs = new[] { -q,-b,-b,-b,-b,-b }; lo = .5f; hi = 2f; break;
                    case 4: logs = new[] { 1f,x,x,x,x,-1f,-4f*x }; lo = hi = 1f; break;
                    case 5: logs = new[] { m,m,-m,-m }; lo = hi = 1f; break;
                    case 6: logs = new[] { 1e10f,-256f,-1e10f,256f }; lo = hi = 1f; break;
                    default: throw new InvalidOperationException("unknown cohort");
                }
                effects = new OffsetEffect[logs.Length];
                for (int j = 0; j < logs.Length; j++) effects[j] = new OffsetEffect(0, 3, Float3.Zero, logs[j]);
            }
            profile = new ShapeProfile(new AssetId((ulong)(100+cohort),1,2,3), Target,
                new ShapeMarker(4,new Float3(0,-.1f,.05f)), new ShapeMarker(7,new Float3(0,-.1f,.05f)),
                ShapeGrounding.KeepBase, lo, hi);
        }

        static uint Bits(float x)
        {
            if (float.IsNaN(x) || float.IsInfinity(x)) throw new InvalidOperationException("nonfinite output");
            return unchecked((uint)BitConverter.SingleToInt32Bits(x));
        }

        static void Put(uint[] a, ref int at, float f) => a[at++] = Bits(f);
        static void Put(uint[] a, ref int at, Float3 v)
        { Put(a, ref at, v.X); Put(a, ref at, v.Y); Put(a, ref at, v.Z); }

        static void Pack(ShapeCostJob j, int i, uint[] data)
        {
            int at = 0, n = j.Rows.Length;
            var geo = j.Geometry[i];
            Put(data, ref at, geo.Retarget.HipReference); Put(data, ref at, geo.Retarget.HeightRatio);
            Put(data, ref at, geo.BaseHipHeight); Put(data, ref at, geo.HipHeight);
            Put(data, ref at, geo.GroundY); Put(data, ref at, geo.GroundShift);
            for (int k = i*n; k < (i+1)*n; k++)
            {
                Put(data, ref at, j.Offsets[k]); Put(data, ref at, j.Lengths[k]); Put(data, ref at, j.Motion[k]);
                Put(data, ref at, j.SkinScales[k]); var a = j.Deforms[k];
                Put(data, ref at, a.C0); Put(data, ref at, a.C1); Put(data, ref at, a.C2); Put(data, ref at, a.C3);
                var p = j.Models[k]; Put(data, ref at, p.Position);
                Put(data, ref at, p.Rotation.X); Put(data, ref at, p.Rotation.Y);
                Put(data, ref at, p.Rotation.Z); Put(data, ref at, p.Rotation.W);
            }
            if (at != data.Length) throw new InvalidOperationException("field count mismatch");
        }

        static void Validate(ShapeCostJob job, int cohort, int count, bool expectedRed, bool seed,
            uint[] firstNine, uint[] scratch, Pose[] poses)
        {
            if (job.Marker[0] != 1 || job.Marker[1] != count) throw new InvalidOperationException("native/count mismatch");
            for (int i = 0; i < count; i++)
            {
                if (job.Status[i] != (expectedRed ? AnimationError.InvalidFrame : AnimationError.None))
                    throw new InvalidOperationException("unexpected Evaluate status at " + i + ": " + job.Status[i]);
                if (expectedRed) continue;
                var geo = job.Geometry[i];
                if (geo.Revision != job.RevisionBase + (ulong)(i+1) || geo.Definition != job.Profile.Definition || geo.Retarget.Target != Target)
                    throw new InvalidOperationException("stale or wrong geometry output");
                if (cohort >= 2)
                {
                    uint expect = cohort == 2 ? 0x3fffffffu : cohort == 3 ? 0x3f000000u : 0x3f800000u;
                    if (Bits(job.Lengths[i*job.Rows.Length+3]) != expect) throw new InvalidOperationException("boundary bit mismatch");
                    if (cohort >= 4)
                    {
                        if (Bits(geo.Retarget.HeightRatio) != 0x3f800000u ||
                            Bits(geo.BaseHipHeight) != Bits(geo.HipHeight) || geo.GroundShift != 0f)
                            throw new InvalidOperationException("non-neutral geometry");
                        for (int k = 0; k < poses.Length; k++)
                        {
                            var a = poses[k].Position; var b = job.Offsets[i*poses.Length+k];
                            if (Bits(a.X) != Bits(b.X) || Bits(a.Y) != Bits(b.Y) || Bits(a.Z) != Bits(b.Z))
                                throw new InvalidOperationException("non-neutral offset");
                        }
                    }
                }
                Pack(job, i, scratch);
                int off = (i%9)*scratch.Length;
                if (seed && i < 9) Array.Copy(scratch,0,firstNine,off,scratch.Length);
                else if (!scratch.AsSpan().SequenceEqual(firstNine.AsSpan(off,scratch.Length)))
                    throw new InvalidOperationException("per-field result drift at invocation " + i);
            }
        }

        // Unique revision range and poisoned sentinels before EVERY invocation; never inside measured clocks.
        static void Prepare(ref ShapeCostJob job, ulong revisionBase, int count)
        {
            job.RevisionBase = revisionBase;
            job.Count = count;
            job.Marker[0] = -1;
            job.Marker[1] = -1;
            job.Status.AsSpan().Slice(0,count).Fill((AnimationError)255);
        }

        static void RunCohort(StreamWriter log, bool stock, int cohort, long resolution, int tid, int managedThread)
        {
            int n = cohort == 1 ? 17 : 8;
            MakeRig(n, out var poses, out var rows, out var binding);
            MakeCase(cohort, out var channels, out var effects, out var skin, out var input, out var profile);
            using var r = new NativeArray<RetargetRow>(rows,Allocator.TempJob);
            using var c = new NativeArray<ShapeChannel>(channels,Allocator.TempJob);
            using var e = new NativeArray<OffsetEffect>(effects,Allocator.TempJob);
            using var s = new NativeArray<SkinEffect>(skin,Allocator.TempJob);
            using var v = new NativeArray<float>(input,Allocator.TempJob);
            int cells = n*Calls;
            using var o = new NativeArray<Float3>(cells,Allocator.TempJob);
            using var l = new NativeArray<float>(cells,Allocator.TempJob);
            using var m = new NativeArray<float>(cells,Allocator.TempJob);
            using var sk = new NativeArray<Float3>(cells,Allocator.TempJob);
            using var d = new NativeArray<Affine>(cells,Allocator.TempJob);
            using var mo = new NativeArray<RigidPose>(cells,Allocator.TempJob);
            using var g = new NativeArray<ShapeGeometry>(Calls,Allocator.TempJob);
            using var status = new NativeArray<AnimationError>(Calls,Allocator.TempJob);
            using var marker = new NativeArray<int>(2,Allocator.TempJob);
            var j = new ShapeCostJob { Rows=r, Channels=c, Effects=e, Skin=s, Inputs=v, Binding=binding, Profile=profile,
                Offsets=o, Lengths=l, Motion=m, SkinScales=sk, Deforms=d, Models=mo, Geometry=g, Status=status, Marker=marker, Count=1 };
            var scratch = new uint[8+27*n];
            var firstNine = new uint[9*scratch.Length];
            ulong start = (ulong)(cohort+1)*100000UL;
            Prepare(ref j,start,1);
            j.Execute();
            Assert.AreEqual(0, marker[0], "managed sentinel control");
            Assert.AreEqual(1, marker[1]);
            Prepare(ref j,start+4096UL,Warm);
            j.Run();
            bool red = stock && cohort >= 2;
            log.WriteLine("WARM cohort=" + Names[cohort] + " native=" + marker[0] + " count=" + marker[1] + " actualFirstStatus=" + status[0]);
            Validate(j,cohort,Warm,red,true,firstNine,scratch,poses);
            if (red)
            {
                log.WriteLine("RED cohort=" + Names[cohort] + " actual=InvalidFrame count=" + Warm);
                return;
            }
            var hex = new StringBuilder(firstNine.Length*8);
            foreach (uint word in firstNine) hex.Append(word.ToString("x8",Inv));
            log.WriteLine("BITS cohort=" + Names[cohort] + " fields=" + scratch.Length + " cases=9 data=" + hex);
            Prepare(ref j,start+8192UL,Calls);
            // An explicit untimed full batch writes every output slot before measurement.
            j.Run();
            Validate(j,cohort,Calls,false,false,firstNine,scratch,poses);
            log.WriteLine("PRETOUCH cohort=" + Names[cohort] + " calls=" + Calls);
            // Warm the clock/counter path, not the measured batches.
            _ = Cpu(); _ = Stopwatch.GetTimestamp(); _ = GC.GetAllocatedBytesForCurrentThread();
            for (int sample = 0; sample < Samples; sample++)
            {
                Prepare(ref j,start+12288UL+(ulong)sample*4096UL,Calls);
                Assert.AreEqual(tid, ThreadId());
                Assert.AreEqual(managedThread, Environment.CurrentManagedThreadId);
                int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
                long cpu0 = Cpu(), wall0 = Stopwatch.GetTimestamp(), gc0 = GC.GetAllocatedBytesForCurrentThread();
                j.Run();
                long gc1 = GC.GetAllocatedBytesForCurrentThread(), wall1 = Stopwatch.GetTimestamp(), cpu1 = Cpu();
                int col0 = GC.CollectionCount(0)-gen0, col1 = GC.CollectionCount(1)-gen1, col2 = GC.CollectionCount(2)-gen2;
                long cpu = checked(cpu1-cpu0), ticks = checked(wall1-wall0), bytes = checked(gc1-gc0);
                Assert.AreEqual(tid,ThreadId());
                Assert.AreEqual(managedThread,Environment.CurrentManagedThreadId);
                log.WriteLine("SAMPLE cohort=" + Names[cohort] + " i=" + sample + " calls=" + Calls + " cpuNs=" + cpu +
                    " elapsedTicks=" + ticks + " gcBytes=" + bytes + " collections=" + col0 + "," + col1 + "," + col2 +
                    " native=" + marker[0] + " returned=" + marker[1]);
                Assert.GreaterOrEqual(cpu, checked(100L*resolution));
                Assert.Greater(ticks,0L);
                Assert.AreEqual(0L,bytes,"warmed calling-thread managed bytes");
                Assert.IsTrue(col0 == 0 && col1 == 0 && col2 == 0,"GC collection in measured window");
                Validate(j,cohort,Calls,false,false,firstNine,scratch,poses);
                log.WriteLine("VERIFIED cohort=" + Names[cohort] + " i=" + sample);
            }
        }
    }
}
