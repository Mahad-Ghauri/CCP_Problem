// Tests.cs - correctness tests with known answers. Run: FeatSel test
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

static class Tests
{
    static int failed;
    static void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name); if (!ok) failed++; }

    public static int Run()
    {
        string dir = Directory.CreateTempSubdirectory("featsel").FullName;
        try { All(dir); } finally { Directory.Delete(dir, true); }
        Console.WriteLine(failed == 0 ? "ALL TESTS PASSED" : $"{failed} TEST(S) FAILED");
        return failed == 0 ? 0 : 1;
    }

    static DataSet Tiny(int[] y, params float[][] cols)
    {
        var X = new float[Core.D][]; for (int j = 0; j < Core.D; j++) X[j] = j < cols.Length ? cols[j] : new float[y.Length];
        return new DataSet { N = y.Length, X = X, Y = y };
    }

    static void All(string dir)
    {
        // 1. Six training rows on a line, answers worked out by hand (k = 5):
        //    x1 = 0 1 2 | 10 11 12, classes 0 0 0 | 1 1 1
        //    query  1: five nearest = 1,0,2,10,11     -> votes 3:2 -> class 0
        //    query 11: five nearest = 11,10,12,2,1    -> votes 2:3 -> class 1
        //    query  6: distances 6 5 4 | 4 5 6 (tie between rows 2 and 3, and between rows 0 and 5 for 5th place;
        //              lower index wins, so row 0 gets in) -> rows 2,3,1,4,0 -> votes 3:2 -> class 0
        //    x2 is x1 reversed, so queries 1 and 11 flip to the wrong class and only query 6 stays correct -> 1 of 3
        var T = Tiny(new[] { 0, 0, 0, 1, 1, 1 }, new float[] { 0, 1, 2, 10, 11, 12 }, new float[] { 12, 11, 10, 2, 1, 0 });
        var E = Tiny(new[] { 0, 1, 0 }, new float[] { 1, 11, 6 }, new float[] { 1, 11, 6 });
        foreach (bool simd in new[] { false, true })
        {
            Core.UseSimd = simd; string k = simd ? "simd" : "scalar";
            Check($"hand-made kNN, feature x1 ({k}): 3 of 3 correct", Core.KnnCorrect(1, T, E) == 3);
            Check($"hand-made kNN, reversed feature x2 ({k}): 1 of 3 correct", Core.KnnCorrect(2, T, E) == 1);
        }

        string csv = Path.Combine(dir, "t.csv"); Core.Generate(700, 5, csv); Core.Load(csv);
        Check("split is 60/20/20 and covers all rows", Core.TR.N + Core.VA.N + Core.TE.N == 700 && Math.Abs(Core.TR.N - 420) <= 3);

        // 2. scalar and SIMD kernels agree on many random masks, for both scoring methods
        var rng = new Rng(3); bool same = true, samecv = true;
        for (int i = 0; i < 60; i++)
        {
            ulong m = rng.U64() & Core.ALL; Core.UseCv = false;
            Core.UseSimd = false; int a = Core.ScoreMask(m); Core.UseSimd = true; same &= a == Core.ScoreMask(m);
            Core.UseCv = true; Core.UseSimd = false; a = Core.ScoreMask(m); Core.UseSimd = true; samecv &= a == Core.ScoreMask(m);
        }
        Core.UseCv = false;
        Check("scalar kernel == SIMD kernel (60 random masks, hold-out)", same);
        Check("scalar kernel == SIMD kernel (60 random masks, 5-fold CV)", samecv);

        // 3. every schedule and thread count gives the sequential result
        string GaRun(Backend b, string ck = null) { using (b) { var t = new List<string>(); var s = new Search(b); ulong m = s.Ga(1, 30, 8, Core.ALL, ck, t); t.Add(s.Describe("ga", m)); return string.Join("\n", t); } }
        string seq = GaRun(new Sequential());
        foreach (var sc in ThreadBackend.Schedules)
            Check($"GA with {sc} schedule == sequential (2, 3, 8 threads)", new[] { 2, 3, 8 }.All(t => GaRun(new ThreadBackend(t, sc)) == seq));

        // 4. full search: the fast depth-first version == scoring every mask one by one; same for any thread count
        ulong allowed = 0b1010_0110_0000_0111_1011UL; int nf = Core.Pop(allowed); var fs = Core.Features(allowed);
        ulong bm = 0; long bc = -1;
        for (int s = 1; s < 1 << nf; s++) { ulong m = 0; for (int b = 0; b < nf; b++) if ((s >> b & 1) != 0) m |= 1UL << fs[b]; int c = Core.ScoreMask(m); if (bm == 0 || Tasks.Better(m, c, bm, bc)) { bm = m; bc = c; } }
        Check($"depth-first full search == brute force over {(1 << nf) - 1} masks", new Search(new Sequential()).Exhaust(allowed, 6) == bm);
        Check("full search: 4 threads, other slice size, same best mask", new Search(new ThreadBackend(4, "dynamic")).Exhaust(allowed, 3) == bm);

        // 5. big file: content does not depend on threads; threaded result == sequential result, record by record
        string b1 = Path.Combine(dir, "1.bin"), b4 = Path.Combine(dir, "4.bin");
        Tasks.GenerateBulk(120_001, 9, b1, 1); Tasks.GenerateBulk(120_001, 9, b4, 4);
        Check("big-file generator: 1 thread == 4 threads", File.ReadAllBytes(b1).AsSpan().SequenceEqual(File.ReadAllBytes(b4)));
        Tasks.BulkPath = b1;
        var r1 = new Search(new Sequential()).Bulk(0xFFF0, 120_001, 20_000);
        Check("bulk classification: 4 threads, other chunk size == sequential", new Search(new ThreadBackend(4, "dynamic")).Bulk(0xFFF0, 120_001, 7_777) == r1);

        // 6. stop after a generation, restart from the checkpoint -> same output
        string ck = Path.Combine(dir, "ck"); bool crashed = false;
        try { GaCrash(ck, 5); } catch (OperationCanceledException) { crashed = true; }
        Check("checkpoint: crash at generation 5, resume == uninterrupted run", crashed && File.Exists(ck) && GaRun(new Sequential(), ck) == seq && !File.Exists(ck));

        // 7. distributed over loopback: 3 workers (own threads inside this process) == sequential
        int port = 20000 + Environment.ProcessId % 20000;
        var ws = Enumerable.Range(1, 3).Select(i => new Thread(() => Worker.Run("127.0.0.1", port, 2, "t" + i, false, 10))).ToArray();
        foreach (var w in ws) w.Start();
        Check("distributed GA, 3 workers x 2 threads == sequential", GaRun(new Master(port, 3, false)) == seq);
        foreach (var w in ws) w.Join();
    }
    static void GaCrash(string ck, int at)
    {
        new Search(new Sequential()).Ga(1, 30, 8, Core.ALL, ck, new List<string>(), g => { if (g == at) throw new OperationCanceledException(); });
    }
}
