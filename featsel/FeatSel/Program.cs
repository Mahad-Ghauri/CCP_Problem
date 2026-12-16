// Program.cs - CCP Part 1 prototype: wrapper feature selection (C#, .NET).
// Classifier: k-nearest neighbours (k = 5, Euclidean, ties broken by training-row index).
// Fitness(mask) = validation accuracy - LAMBDA * |mask| / 40. Test data is used only once, at the end.
//
// Usage:
//   dotnet run -c Release -- gen    rows seed out.csv          Breiman waveform v2 generator (x22..x40 = noise)
//   dotnet run -c Release -- base   data.csv                   baselines: all 40 features, features 1..21
//   dotnet run -c Release -- costk  data.csv                   time of one evaluation vs number of features k
//   dotnet run -c Release -- greedy data.csv                   greedy forward selection
//   dotnet run -c Release -- ga     data.csv [seed pop gens threads]
//        threads = 1 : sequential baseline
//        threads > 1 : each generation's new masks are evaluated by 'threads' worker threads
//                      (System.Threading.Thread + Interlocked work counter + Join barrier)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

static class Program
{
    const int D = 40, KNN = 5;
    const double LAMBDA = 0.02;
    const ulong ALL = (1UL << D) - 1;

    sealed class DataSet { public int N; public float[][] X; public int[] Y; } // column-major: X[f][i]
    static DataSet TR, VA, TE;

    // ---------- deterministic RNG (splitmix64) ----------
    sealed class Rng
    {
        ulong s;
        public Rng(ulong seed) { s = seed; }
        public ulong U64()
        {
            ulong z = (s += 0x9E3779B97F4A7C15UL);
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
        public double Unif() => (U64() >> 11) * (1.0 / 9007199254740992.0);
        public int Below(int n) => (int)(U64() % (ulong)n);
    }

    static double Ms(long a, long b) => (b - a) * 1000.0 / Stopwatch.Frequency;
    static long Now() => Stopwatch.GetTimestamp();
    static int Pop(ulong m) => BitOperations.PopCount(m);

    // ---------- data generator: Breiman waveform v2 ----------
    static void Generate(long rows, ulong seed, string path)
    {
        var rng = new Rng(seed);
        double Gauss()
        {
            double u1 = rng.Unif(), u2 = rng.Unif();
            if (u1 < 1e-300) u1 = 1e-300;
            return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(6.283185307179586 * u2);
        }
        var h = new double[3, 21]; // three triangular base waves, peaks at t = 11, 7, 15
        for (int t = 1; t <= 21; t++)
        {
            h[0, t - 1] = Math.Max(6.0 - Math.Abs(t - 11.0), 0.0);
            h[1, t - 1] = Math.Max(6.0 - Math.Abs(t - 7.0), 0.0);
            h[2, t - 1] = Math.Max(6.0 - Math.Abs(t - 15.0), 0.0);
        }
        int[] pa = { 0, 0, 1 }, pb = { 1, 2, 2 }; // class c mixes waves pa[c] and pb[c]
        using var w = new StreamWriter(path);
        var ci = CultureInfo.InvariantCulture;
        for (long r = 0; r < rows; r++)
        {
            int c = (int)(rng.U64() % 3);
            double u = rng.Unif();
            w.Write(c);
            for (int t = 0; t < 21; t++) { w.Write(','); w.Write((u * h[pa[c], t] + (1 - u) * h[pb[c], t] + Gauss()).ToString("F4", ci)); }
            for (int t = 21; t < 40; t++) { w.Write(','); w.Write(Gauss().ToString("F4", ci)); } // x22..x40: noise
            w.Write('\n');
        }
    }

    // ---------- load, stratified 60/20/20 split (seed 7), standardise with train statistics ----------
    static void Load(string path)
    {
        var y = new List<int>();
        var rows = new List<float[]>();
        foreach (var line in File.ReadLines(path))
        {
            if (line.Length == 0) continue;
            var p = line.Split(',');
            y.Add(int.Parse(p[0], CultureInfo.InvariantCulture));
            var r = new float[D];
            for (int j = 0; j < D; j++) r[j] = float.Parse(p[j + 1], CultureInfo.InvariantCulture);
            rows.Add(r);
        }
        var rng = new Rng(7);
        var idx = new List<int>[] { new(), new(), new() };
        for (int i = 0; i < y.Count; i++) idx[y[i]].Add(i);
        List<int> tr = new(), va = new(), te = new();
        foreach (var v in idx)
        {
            for (int i = v.Count - 1; i > 0; i--) { int k = rng.Below(i + 1); (v[i], v[k]) = (v[k], v[i]); }
            int a = (int)(v.Count * 0.6), b = (int)(v.Count * 0.8);
            tr.AddRange(v.GetRange(0, a)); va.AddRange(v.GetRange(a, b - a)); te.AddRange(v.GetRange(b, v.Count - b));
        }
        tr.Sort(); va.Sort(); te.Sort();
        var mean = new double[D]; var sd = new double[D];
        for (int j = 0; j < D; j++)
        {
            double s = 0, s2 = 0;
            foreach (int i in tr) { s += rows[i][j]; s2 += (double)rows[i][j] * rows[i][j]; }
            mean[j] = s / tr.Count;
            sd[j] = Math.Max(1e-9, Math.Sqrt(s2 / tr.Count - mean[j] * mean[j]));
        }
        DataSet Fill(List<int> ids)
        {
            var S = new DataSet { N = ids.Count, X = new float[D][], Y = new int[ids.Count] };
            for (int j = 0; j < D; j++) S.X[j] = new float[S.N];
            for (int k = 0; k < S.N; k++)
            {
                S.Y[k] = y[ids[k]];
                for (int j = 0; j < D; j++) S.X[j][k] = (float)((rows[ids[k]][j] - mean[j]) / sd[j]);
            }
            return S;
        }
        TR = Fill(tr); VA = Fill(va); TE = Fill(te);
    }

    // ---------- the hotspot: kNN correct-count on set E using the features in mask ----------
    // Reads only shared, read-only data; all scratch memory is local, so many threads may call it at once.
    static int KnnCorrect(ulong mask, DataSet E)
    {
        var feats = new List<int>();
        for (int j = 0; j < D; j++) if (((mask >> j) & 1) != 0) feats.Add(j);
        int n = TR.N;
        var dist = new float[n];
        Span<int> bi = stackalloc int[KNN];
        Span<float> bd = stackalloc float[KNN];
        Span<int> votes = stackalloc int[3];
        int correct = 0;
        for (int v = 0; v < E.N; v++)
        {
            Array.Clear(dist);
            foreach (int j in feats)
            {
                float xv = E.X[j][v];
                float[] t = TR.X[j];
                for (int i = 0; i < n; i++) { float d = t[i] - xv; dist[i] += d * d; }
            }
            int m = 0; // 5 smallest, sorted; ties -> lower index
            for (int i = 0; i < n; i++)
            {
                float d = dist[i];
                if (m == KNN && d >= bd[KNN - 1]) continue;
                int p = (m < KNN) ? m++ : KNN - 1;
                while (p > 0 && bd[p - 1] > d) { bd[p] = bd[p - 1]; bi[p] = bi[p - 1]; p--; }
                bd[p] = d; bi[p] = i;
            }
            votes.Clear();
            for (int k = 0; k < KNN; k++) votes[TR.Y[bi[k]]]++;
            int best = TR.Y[bi[0]]; // tie -> class of the nearest neighbour
            for (int c = 0; c < 3; c++) if (votes[c] > votes[best]) best = c;
            if (best == E.Y[v]) correct++;
        }
        return correct;
    }

    // ---------- multithreaded evaluation of one batch (the parallel part) ----------
    // T worker threads share one counter. Interlocked.Increment hands out task indexes atomically,
    // so a thread that finishes early simply takes the next mask (dynamic load balancing).
    // Each thread writes only res[i] for the i it took, so no lock is needed. Join() is the barrier.
    static int[] EvaluateBatch(ulong[] todo, int threads)
    {
        var res = new int[todo.Length];
        if (threads <= 1) { for (int i = 0; i < todo.Length; i++) res[i] = KnnCorrect(todo[i], VA); return res; }
        int next = -1;
        var pool = new Thread[threads];
        for (int t = 0; t < threads; t++)
        {
            pool[t] = new Thread(() =>
            {
                while (true)
                {
                    int i = Interlocked.Increment(ref next);
                    if (i >= todo.Length) break;
                    res[i] = KnnCorrect(todo[i], VA);
                }
            });
            pool[t].Start();
        }
        foreach (var th in pool) th.Join();
        return res;
    }

    static long nEval = 0, nHit = 0;
    static double tEval = 0;
    static readonly Dictionary<ulong, int> cache = new();

    static double Fitness(ulong mask)
    {
        if (mask == 0) return -1.0;
        if (cache.TryGetValue(mask, out int c)) nHit++;
        else
        {
            long a = Now();
            c = KnnCorrect(mask, VA);
            tEval += Ms(a, Now());
            nEval++;
            cache[mask] = c;
        }
        return (double)c / VA.N - LAMBDA * Pop(mask) / D;
    }

    static string F4(double x) => x.ToString("F4", CultureInfo.InvariantCulture);

    static void Report(string name, ulong m, double ttotal)
    {
        Console.WriteLine($"{name},mask={m:x10},k={Pop(m)},val_acc={F4((double)KnnCorrect(m, VA) / VA.N)},fitness={F4(Fitness(m))}," +
                          $"test_acc={F4((double)KnnCorrect(m, TE) / TE.N)},evals={nEval},cache_hits={nHit},time_ms={ttotal.ToString("F1", CultureInfo.InvariantCulture)}");
        Console.Write("  features:");
        for (int j = 0; j < D; j++) if (((m >> j) & 1) != 0) Console.Write($" x{j + 1}");
        Console.WriteLine();
    }

    static int Main(string[] args)
    {
        if (args.Length < 2) { Console.Error.WriteLine("usage: FeatSel gen rows seed out.csv | ga|greedy|costk|base data.csv [seed pop gens threads]"); return 1; }
        string mode = args[0];
        var ci = CultureInfo.InvariantCulture;
        if (mode == "gen") { Generate(long.Parse(args[1]), ulong.Parse(args[2]), args[3]); return 0; }

        long t0 = Now();
        Load(args[1]);
        long t1 = Now();
        Console.Error.WriteLine($"rows train/val/test = {TR.N}/{VA.N}/{TE.N}, load+split+scale = {Ms(t0, t1).ToString("F1", ci)} ms");

        if (mode == "costk")
        {   // cost model: one evaluation vs k, 5 reps, median (after a warm-up so the JIT has compiled the hot loop)
            for (int w = 0; w < 3; w++) KnnCorrect(ALL, VA);
            Console.WriteLine("k,eval_ms_median");
            var rng = new Rng(99);
            for (int k = 1; k <= D; k++)
            {
                var ts = new List<double>();
                for (int r = 0; r < 5; r++)
                {
                    var p = Enumerable.Range(0, D).ToArray();
                    for (int i = D - 1; i > 0; i--) { int q = rng.Below(i + 1); (p[i], p[q]) = (p[q], p[i]); }
                    ulong m = 0; for (int j = 0; j < k; j++) m |= 1UL << p[j];
                    long a = Now(); KnnCorrect(m, VA); ts.Add(Ms(a, Now()));
                }
                ts.Sort();
                Console.WriteLine($"{k},{ts[2].ToString("F3", ci)}");
            }
            return 0;
        }
        if (mode == "base") { Report("all40", ALL, 0); Report("x1-x21", (1UL << 21) - 1, 0); return 0; }
        if (mode == "greedy")
        {   // forward selection, stop when fitness stops improving
            long a = Now();
            ulong cur = 0; double fcur = -1; int step = 0;
            while (true)
            {
                ulong bestm = 0; double bestf = fcur;
                for (int j = 0; j < D; j++) if (((cur >> j) & 1) == 0)
                {
                    double f = Fitness(cur | (1UL << j));
                    if (f > bestf) { bestf = f; bestm = cur | (1UL << j); }
                }
                if (bestm == 0) break;
                cur = bestm; fcur = bestf; step++;
                Console.Error.WriteLine($"step {step} k={step} fitness={F4(fcur)} candidates={D - step + 1}");
            }
            Report("greedy", cur, Ms(a, Now()));
            return 0;
        }

        // ---------- genetic algorithm ----------
        ulong seed = args.Length > 2 ? ulong.Parse(args[2]) : 1;
        int POP = args.Length > 3 ? int.Parse(args[3]) : 100, GENS = args.Length > 4 ? int.Parse(args[4]) : 50;
        int THREADS = args.Length > 5 ? int.Parse(args[5]) : 1;
        var R = new Rng(seed);
        double tOps = 0;
        long ga0 = Now();
        var pop = new ulong[POP];
        for (int i = 0; i < POP; i++) { ulong m = 0; for (int j = 0; j < D; j++) if (R.Unif() < 0.5) m |= 1UL << j; pop[i] = m; }
        var fit = new double[POP];
        Console.WriteLine("gen,best_fitness,best_k,new_evals");
        for (int g = 0; g <= GENS; g++)
        {
            long before = nEval;
            // 1) collect this generation's new (uncached, distinct) masks  2) evaluate them  3) fill cache in order
            var todo = new List<ulong>(); var seen = new HashSet<ulong>();
            foreach (var m in pop) if (m != 0 && !cache.ContainsKey(m) && seen.Add(m)) todo.Add(m);
            long e0 = Now();
            int[] res = EvaluateBatch(todo.ToArray(), THREADS);   // <- the parallel part
            tEval += Ms(e0, Now());
            for (int i = 0; i < todo.Count; i++) { cache[todo[i]] = res[i]; nEval++; }
            for (int i = 0; i < POP; i++) fit[i] = Fitness(pop[i]);

            long b = Now();
            var ord = Enumerable.Range(0, POP).ToArray();
            Array.Sort(ord, (x, y) => fit[x] != fit[y] ? fit[y].CompareTo(fit[x]) : pop[x].CompareTo(pop[y]));
            Console.WriteLine($"{g},{F4(fit[ord[0]])},{Pop(pop[ord[0]])},{nEval - before}");
            if (g == GENS) { tOps += Ms(b, Now()); break; }
            ulong Tour() { int w = R.Below(POP); for (int t = 1; t < 3; t++) { int c = R.Below(POP); if (fit[c] > fit[w]) w = c; } return pop[w]; }
            var nxt = new List<ulong> { pop[ord[0]], pop[ord[1]] }; // elitism: keep best 2
            while (nxt.Count < POP)
            {
                ulong p1 = Tour(), p2 = Tour(), c = p1;
                if (R.Unif() < 0.9) { ulong mix = R.U64() & ALL; c = (p1 & mix) | (p2 & ~mix); }
                for (int j = 0; j < D; j++) if (R.Unif() < 1.0 / D) c ^= 1UL << j;
                nxt.Add(c);
            }
            pop = nxt.ToArray();
            tOps += Ms(b, Now());
        }
        double ttot = Ms(ga0, Now());
        int bi = 0; for (int i = 1; i < POP; i++) if (fit[i] > fit[bi] || (fit[i] == fit[bi] && pop[i] < pop[bi])) bi = i;
        Console.Error.WriteLine($"PROFILE threads={THREADS} total_ms={ttot.ToString("F1", ci)} eval_ms={tEval.ToString("F1", ci)} " +
                                $"ga_ops_ms={tOps.ToString("F1", ci)} other_ms={(ttot - tEval - tOps).ToString("F1", ci)} evals={nEval} hits={nHit}");
        Report("ga", pop[bi], ttot);
        return 0;
    }
}
