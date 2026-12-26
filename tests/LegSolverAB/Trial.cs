extern alias baseline;
extern alias identical;
extern alias cache;
extern alias axis;
extern alias operators;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

class Trial
{
    static Probe Load(string variant, int count, int legs, int terrain) => variant switch
    {
        "reference" => new baseline::Population(count, legs, terrain),
        "control" => new identical::Population(count, legs, terrain),
        "tilt-cache" => new cache::Population(count, legs, terrain),
        "tilt-y-up" => new axis::Population(count, legs, terrain),
        "five-operators" => new operators::Population(count, legs, terrain),
        _ => throw new ArgumentOutOfRangeException(nameof(variant))
    };

    static double Quantile(double[] a, double q) => a.Order().ElementAt((int)((a.Length - 1) * q));

    static void Main(string[] argv)
    {
        string variant = argv[1];
        int legs = int.Parse(argv[2]), terrain = int.Parse(argv[3]), flip = int.Parse(argv[4]);
        bool audit = argv[0] == "audit";
        Probe New(string name) => Load(name, audit ? 101 : 2000, legs, terrain);
        var a = New("reference"); var b = New(variant);
        using var ha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var hb = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (audit)
        {
            var pelvisA = New("reference"); var pelvisB = New(variant);
            Span<byte> shiftA = stackalloc byte[SHA256.HashSizeInBytes];
            Span<byte> shiftB = stackalloc byte[SHA256.HashSizeInBytes];
            for (int f = 0; f < 180; ++f)
            {
                a.Drive(f); b.Drive(f); a.Solve(); b.Solve();
                a.AssertSolved(); b.AssertSolved();
                a.Hash(ha); b.Hash(hb);
                if (!ha.GetHashAndReset().SequenceEqual(hb.GetHashAndReset()))
                    throw new InvalidDataException($"State mismatch: {variant}, legs={legs}, terrain={terrain}, frame={f}.");
                pelvisA.Drive(f); pelvisB.Drive(f);
                pelvisA.AuditPelvis(ha); pelvisB.AuditPelvis(hb);
                ha.GetHashAndReset(shiftA); hb.GetHashAndReset(shiftB);
                if (!shiftA.SequenceEqual(shiftB))
                    throw new InvalidDataException($"Pelvis return mismatch: {variant}, legs={legs}, terrain={terrain}, frame={f}.");
            }
            if (variant == "control")
            {
                b.FlipContact(); a.Hash(ha); b.Hash(hb);
                if (ha.GetHashAndReset().SequenceEqual(hb.GetHashAndReset())) throw new InvalidDataException("Cannot detect a changed contact flag.");
            }
            Console.WriteLine(JsonSerializer.Serialize(new { kind = "parity", variant, legs, terrain, frames = 180, rigs = 101 }));
            return;
        }
        var w = Stopwatch.StartNew();
        for (int f = 0; w.Elapsed.TotalSeconds < 4; f++)
        {
            a.Drive(f); b.Drive(f);
            if (((f + flip) & 1) == 0) { a.Solve(); b.Solve(); } else { b.Solve(); a.Solve(); }
        }
        a = New("reference"); b = New(variant);
        const int n = 64;
        double[] at = new double[n], bt = new double[n], delta = new double[n];
        long alloc = 0; double contact = 0;
        for (int f = 0; f < n + 24; ++f)
        {
            a.Drive(f); b.Drive(f);
            long x,y, start = GC.GetAllocatedBytesForCurrentThread();
            if ((((f + flip * 2) / 2) & 1) == 0) { x = a.Solve(); y = b.Solve(); } else { y = b.Solve(); x = a.Solve(); }
            alloc += GC.GetAllocatedBytesForCurrentThread() - start;
            if (f < 24) continue;
            int j = f - 24;
            at[j] = x * 1e9 / (Stopwatch.Frequency * 2000L * legs);
            bt[j] = y * 1e9 / (Stopwatch.Frequency * 2000L * legs);
            delta[j] = 100.0 * (y - x) / x;
            contact += a.Planted();
        }
        if (contact <= 0 || contact >= n) throw new InvalidDataException("No mixed-contact gait.");
        a.AssertSolved(); b.AssertSolved();
        a.Hash(ha); b.Hash(hb);
        if (!ha.GetHashAndReset().SequenceEqual(hb.GetHashAndReset()))
            throw new InvalidDataException("Timed trajectory diverged.");
        Console.WriteLine(JsonSerializer.Serialize(new { kind = "timing", variant, legs, terrain, flip, rounds = n,
            reference_ns_leg = Quantile(at, .5), candidate_ns_leg = Quantile(bt, .5),
            paired_p25_pct = Quantile(delta, .25), paired_p50_pct = Quantile(delta, .5), paired_p75_pct = Quantile(delta, .75),
            planted_fraction = contact / n, combined_thread_alloc_bytes = alloc }));
    }
}
