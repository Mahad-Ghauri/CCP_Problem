// Core.cs - data set, deterministic RNG, and the kNN hotspot (scalar and SIMD kernels).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;

// Deterministic RNG (splitmix64). The state is one ulong, so it is easy to checkpoint.
sealed class Rng
{
    public ulong State;
    public Rng(ulong seed) { State = seed; }
    public ulong U64()
    {
        ulong z = (State += 0x9E3779B97F4A7C15UL);
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
    public double Unif() => (U64() >> 11) * (1.0 / 9007199254740992.0);
    public int Below(int n) => (int)(U64() % (ulong)n);
}

sealed class DataSet { public int N; public float[][] X; public int[] Y; } // column-major: X[f][i]

static class Core
{
    public const int D = 40, KNN = 5, CLASSES = 3, FOLDS = 5;
    public const ulong ALL = (1UL << D) - 1;
    public static double Lambda = 0.02;      // penalty for using many features
    public static bool UseSimd = false;      // kernel choice; both kernels give bit-identical results
    public static bool UseCv = false;        // false: hold-out validation, true: 5-fold cross-validation

    public static DataSet TR, VA, TE;
    public static double[] Mean, Sd;
    static DataSet[] foldTrain, foldEval;
    public static ulong Fingerprint;         // hash of the prepared data; master and workers must agree

    public static readonly CultureInfo CI = CultureInfo.InvariantCulture;
    public static long Now() => Stopwatch.GetTimestamp();
    public static double Ms(long a, long b) => (b - a) * 1000.0 / Stopwatch.Frequency;
    public static int Pop(ulong m) => BitOperations.PopCount(m);

    /// Number of rows that are scored for one mask (the denominator of the accuracy).
    public static int EvalRows => UseCv ? TR.N + VA.N : VA.N;

    public static double FitnessOf(ulong mask, long correct) =>
        mask == 0 ? -1.0 : (double)correct / EvalRows - Lambda * Pop(mask) / D;

    // ---------- Breiman waveform v2 generator ----------
    static readonly double[,] H = MakeWaves();
    static double[,] MakeWaves()
    {
        var h = new double[3, 21]; // three triangular base waves, peaks at t = 11, 7, 15
        for (int t = 1; t <= 21; t++)
        {
            h[0, t - 1] = Math.Max(6.0 - Math.Abs(t - 11.0), 0.0);
            h[1, t - 1] = Math.Max(6.0 - Math.Abs(t - 7.0), 0.0);
            h[2, t - 1] = Math.Max(6.0 - Math.Abs(t - 15.0), 0.0);
        }
        return h;
    }
    static double Gauss(Rng r)
    {
        double u1 = r.Unif(), u2 = r.Unif();
        if (u1 < 1e-300) u1 = 1e-300;
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(6.283185307179586 * u2);
    }
    public static int NextRow(Rng r, double[] x)
    {
        int c = (int)(r.U64() % 3);
        int a = c == 2 ? 1 : 0, b = c == 0 ? 1 : 2;   // class c mixes two of the waves
        double u = r.Unif();
        for (int t = 0; t < 21; t++) x[t] = u * H[a, t] + (1 - u) * H[b, t] + Gauss(r);
        for (int t = 21; t < D; t++) x[t] = Gauss(r);  // x22..x40: pure noise
        return c;
    }
    public static void Generate(long rows, ulong seed, string path)
    {
        var rng = new Rng(seed); var x = new double[D];
        using var w = new StreamWriter(path);
        for (long r = 0; r < rows; r++)
        {
            w.Write(NextRow(rng, x));
            for (int t = 0; t < D; t++) { w.Write(','); w.Write(x[t].ToString("F4", CI)); }
            w.Write('\n');
        }
    }

    // ---------- load, stratified 60/20/20 split (seed 7), standardise with train statistics ----------
    public static void Load(string path)
    {
        var y = new List<int>(); var rows = new List<float[]>();
        foreach (var line in File.ReadLines(path))
        {
            if (line.Length == 0) continue;
            var p = line.Split(',');
            if (p.Length != D + 1) throw new InvalidDataException($"{path}: expected {D + 1} columns, found {p.Length}");
            int label = int.Parse(p[0], CI);
            if (label < 0 || label >= CLASSES) throw new InvalidDataException($"{path}: class label {label} is out of range");
            y.Add(label);
            var r = new float[D];
            for (int j = 0; j < D; j++) r[j] = float.Parse(p[j + 1], CI);
            rows.Add(r);
        }
        var rng = new Rng(7);
        var idx = new List<int>[CLASSES];
        for (int c = 0; c < CLASSES; c++) idx[c] = new();
        for (int i = 0; i < y.Count; i++) idx[y[i]].Add(i);
        List<int> tr = new(), va = new(), te = new();
        foreach (var v in idx)
        {
            for (int i = v.Count - 1; i > 0; i--) { int k = rng.Below(i + 1); (v[i], v[k]) = (v[k], v[i]); }
            int a = (int)(v.Count * 0.6), b = (int)(v.Count * 0.8);
            tr.AddRange(v.GetRange(0, a)); va.AddRange(v.GetRange(a, b - a)); te.AddRange(v.GetRange(b, v.Count - b));
        }
        tr.Sort(); va.Sort(); te.Sort();
        if (tr.Count < KNN || va.Count == 0) throw new InvalidDataException($"{path}: not enough rows");
        Mean = new double[D]; Sd = new double[D];
        for (int j = 0; j < D; j++)
        {
            double s = 0, s2 = 0;
            foreach (int i in tr) { s += rows[i][j]; s2 += (double)rows[i][j] * rows[i][j]; }
            Mean[j] = s / tr.Count;
            Sd[j] = Math.Max(1e-9, Math.Sqrt(s2 / tr.Count - Mean[j] * Mean[j]));
        }
        DataSet Fill(List<int> ids)
        {
            var S = new DataSet { N = ids.Count, X = new float[D][], Y = new int[ids.Count] };
            for (int j = 0; j < D; j++) S.X[j] = new float[S.N];
            for (int k = 0; k < S.N; k++)
            {
                S.Y[k] = y[ids[k]];
                for (int j = 0; j < D; j++) S.X[j][k] = Scale(rows[ids[k]][j], j);
            }
            return S;
        }
        TR = Fill(tr); VA = Fill(va); TE = Fill(te);

        // 5 fixed folds over train+validation (test rows are never touched). Rows of each class are dealt
        // out in turn, so the folds are stratified.
        var fold = new List<int>[FOLDS]; for (int f = 0; f < FOLDS; f++) fold[f] = new();
        var seen = new int[CLASSES];
        var pool = new List<int>(tr); pool.AddRange(va); pool.Sort();
        foreach (int i in pool) fold[seen[y[i]]++ % FOLDS].Add(i);
        foldTrain = new DataSet[FOLDS]; foldEval = new DataSet[FOLDS];
        for (int f = 0; f < FOLDS; f++)
        {
            var rest = new List<int>();
            for (int g = 0; g < FOLDS; g++) if (g != f) rest.AddRange(fold[g]);
            rest.Sort();
            foldTrain[f] = Fill(rest); foldEval[f] = Fill(fold[f]);
        }

        ulong h = 14695981039346656037UL; // FNV-1a
        foreach (var S in new[] { TR, VA, TE })
        {
            foreach (int c in S.Y) h = (h ^ (ulong)c) * 1099511628211UL;
            foreach (var col in S.X) foreach (float v in col) h = (h ^ (uint)BitConverter.SingleToInt32Bits(v)) * 1099511628211UL;
        }
        Fingerprint = h;
    }
    public static float Scale(float v, int j) => (float)((v - Mean[j]) / Sd[j]);

    // ---------- the hotspot ----------
    public static int[] Features(ulong mask)
    {
        var f = new int[Pop(mask)]; int n = 0;
        for (int j = 0; j < D; j++) if (((mask >> j) & 1) != 0) f[n++] = j;
        return f;
    }

    /// dst[i] = src[i] + (col[i] - q)^2
    public static void AddFeature(float[] src, float[] dst, float[] col, float q)
    {
        int n = col.Length, i = 0;
        if (UseSimd)
        {
            int W = Vector<float>.Count; var vq = new Vector<float>(q);
            CheckLength(src, n); CheckLength(dst, n);
            ref float s0 = ref src[0], o0 = ref dst[0], c0 = ref col[0];
            for (; i <= n - W; i += W) { var d = Vector.LoadUnsafe(ref c0, (nuint)i) - vq; (Vector.LoadUnsafe(ref s0, (nuint)i) + d * d).StoreUnsafe(ref o0, (nuint)i); }
        }
        for (; i < n; i++) { float d = col[i] - q; dst[i] = src[i] + d * d; }
    }

    static void CheckLength(float[] a, int n) { if (a.Length < n || n == 0) throw new ArgumentException("distance buffer is too short"); }

    /// dist[i] = squared distance from row i of T to the query, over 'feats'; q(k) is the query value of feats[k].
    /// The SIMD version adds four features per pass, so dist is loaded and stored once instead of four times.
    /// Features are still added one after another in the same order, so every rounding step is the same.
    public static void Distances(int[] feats, float[] dist, DataSet T, ReadOnlySpan<float> q)
    {
        Array.Clear(dist);
        int k = 0, n = T.N;
        if (UseSimd)
        {
            CheckLength(dist, n); ref float o = ref dist[0]; int W = Vector<float>.Count;
            for (; k + 4 <= feats.Length; k += 4)
            {
                float[] A = T.X[feats[k]], B = T.X[feats[k + 1]], C = T.X[feats[k + 2]], F = T.X[feats[k + 3]];
                CheckLength(A, n); CheckLength(B, n); CheckLength(C, n); CheckLength(F, n);
                ref float a = ref A[0], b = ref B[0], c = ref C[0], f = ref F[0];
                float qa = q[k], qb = q[k + 1], qc = q[k + 2], qf = q[k + 3];
                Vector<float> va = new(qa), vb = new(qb), vc = new(qc), vf = new(qf);
                int i = 0;
                for (; i <= n - W; i += W)
                {
                    nuint p = (nuint)i; var s = Vector.LoadUnsafe(ref o, p);
                    var d = Vector.LoadUnsafe(ref a, p) - va; s += d * d;
                    d = Vector.LoadUnsafe(ref b, p) - vb; s += d * d;
                    d = Vector.LoadUnsafe(ref c, p) - vc; s += d * d;
                    d = Vector.LoadUnsafe(ref f, p) - vf; s += d * d;
                    s.StoreUnsafe(ref o, p);
                }
                for (; i < n; i++)
                {
                    float s = dist[i], d = A[i] - qa; s += d * d; d = B[i] - qb; s += d * d; d = C[i] - qc; s += d * d; d = F[i] - qf; s += d * d;
                    dist[i] = s;
                }
            }
        }
        if (UseSimd) { for (; k < feats.Length; k++) AddFeature(dist, dist, T.X[feats[k]], q[k]); return; }
        for (; k < feats.Length; k++) AddScalar(dist.AsSpan(0, n), T.X[feats[k]].AsSpan(0, n), q[k]);
    }

    // Scalar baseline: the loop of the Part 1 prototype. Equal-length spans let the JIT drop the bounds checks.
    static void AddScalar(Span<float> dist, ReadOnlySpan<float> col, float q)
    {
        col = col.Slice(0, dist.Length);
        for (int i = 0; i < dist.Length; i++) { float d = col[i] - q; dist[i] += d * d; }
    }

    /// Majority class of the 5 nearest rows. Distance ties -> lower row index; vote ties -> class of the nearest row.
    public static int Vote(float[] dist, int[] Y)
    {
        if (dist.Length < Y.Length) throw new ArgumentException("distance buffer is too short");
        Span<int> bi = stackalloc int[KNN]; Span<float> bd = stackalloc float[KNN]; Span<int> votes = stackalloc int[CLASSES];
        int n = Y.Length, m = 0, i = 0;
        for (; i < n && m < KNN; i++) Insert(bd, bi, m++, dist[i], i);
        if (UseSimd)
        {   // skip whole blocks in which no distance beats the current 5th best
            int W = Vector<float>.Count; var worst = new Vector<float>(bd[KNN - 1]);
            ref float d0 = ref dist[0];
            for (; i <= n - W; i += W)
            {
                if (!Vector.LessThanAny(Vector.LoadUnsafe(ref d0, (nuint)i), worst)) continue;
                for (int k = i; k < i + W; k++) if (dist[k] < bd[KNN - 1]) Insert(bd, bi, KNN - 1, dist[k], k);
                worst = new Vector<float>(bd[KNN - 1]);
            }
        }
        for (; i < n; i++) if (dist[i] < bd[KNN - 1]) Insert(bd, bi, KNN - 1, dist[i], i);
        votes.Clear();
        for (int k = 0; k < KNN; k++) votes[Y[bi[k]]]++;
        int best = Y[bi[0]];
        for (int c = 0; c < CLASSES; c++) if (votes[c] > votes[best]) best = c;
        return best;
    }
    static void Insert(Span<float> bd, Span<int> bi, int p, float d, int i)
    {
        while (p > 0 && bd[p - 1] > d) { bd[p] = bd[p - 1]; bi[p] = bi[p - 1]; p--; }
        bd[p] = d; bi[p] = i;
    }

    /// Correct predictions on set E, training rows T. Shared data is only read and all scratch memory is local,
    /// so any number of threads may call this at once without locks.
    public static int KnnCorrect(ulong mask, DataSet T, DataSet E)
    {
        var feats = Features(mask); var dist = new float[T.N]; int correct = 0;
        Span<float> q = stackalloc float[D];
        for (int v = 0; v < E.N; v++)
        {
            for (int k = 0; k < feats.Length; k++) q[k] = E.X[feats[k]][v];
            Distances(feats, dist, T, q);
            if (Vote(dist, T.Y) == E.Y[v]) correct++;
        }
        return correct;
    }

    /// The score of one mask: an integer, so it is exactly the same on every computer.
    public static int ScoreMask(ulong mask)
    {
        if (!UseCv) return KnnCorrect(mask, TR, VA);
        int c = 0; for (int f = 0; f < FOLDS; f++) c += KnnCorrect(mask, foldTrain[f], foldEval[f]);
        return c;
    }

    /// Let the JIT compile the hot loops before anything is timed.
    public static void WarmUp() { for (int i = 0; i < 4; i++) KnnCorrect(ALL, TR, VA); }
}
