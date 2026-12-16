// Tasks.cs - the unit of work. The same three task kinds run on the sequential, threaded and distributed back ends.
using System;
using System.IO;
using Microsoft.Win32.SafeHandles;

enum Kind : byte
{
    Score = 0,    // score one feature mask                       value = correct predictions
    Exhaust = 1,  // score every mask in one slice of a full search  value = correct count of the best mask, aux = that mask
    Bulk = 2      // classify records [A, B) of the big file      value = correct predictions, aux = checksum of all predictions
}

struct TaskItem { public Kind Kind; public ulong Mask; public long A, B; }
struct TaskResult { public long Value; public ulong Aux; public double ComputeMs; }

static class Tasks
{
    public static string BulkPath;           // local copy of the 10M-record file (only needed for Bulk tasks)
    static SafeFileHandle bulk; static readonly object bulkLock = new();

    public static TaskResult Run(in TaskItem t)
    {
        long t0 = Core.Now(); var r = new TaskResult();
        switch (t.Kind)
        {
            case Kind.Score: r.Value = Core.ScoreMask(t.Mask); break;
            case Kind.Exhaust: (r.Value, r.Aux) = ExhaustSlice(t.Mask, t.A, (int)t.B); break;
            case Kind.Bulk: (r.Value, r.Aux) = ClassifyRecords(t.Mask, t.A, t.B); break;
            default: throw new InvalidDataException("unknown task kind " + t.Kind);
        }
        r.ComputeMs = Core.Ms(t0, Core.Now());
        return r;
    }

    // ---------- full search over all subsets of 'allowed' ----------
    // A slice fixes which of the first (m - h) allowed features are used (the bits of 'prefix') and tries all 2^h
    // subsets of the last h. Subsets are visited depth first, always adding a higher-numbered feature, so each subset
    // costs ONE feature addition instead of |mask|: the distances of its parent are reused. Features are still added
    // in increasing order, so the floating-point sums are bit-identical to ScoreMask.
    static (long, ulong) ExhaustSlice(ulong allowed, long prefix, int h)
    {
        if (Core.UseCv) throw new InvalidOperationException("the full search uses hold-out scoring");
        var f = Core.Features(allowed); int low = f.Length - h;
        DataSet T = Core.TR, E = Core.VA;
        var count = new int[1 << h]; var dist = new float[h + 1][];
        for (int i = 0; i <= h; i++) dist[i] = new float[T.N];
        for (int v = 0; v < E.N; v++)
        {
            Array.Clear(dist[0]);
            for (int b = 0; b < low; b++) if (((prefix >> b) & 1) != 0) Core.AddFeature(dist[0], dist[0], T.X[f[b]], E.X[f[b]][v]);
            void Visit(int level, int sub, int from)
            {
                if (Core.Vote(dist[level], T.Y) == E.Y[v]) count[sub]++;
                for (int b = from; b < h; b++)
                {
                    int j = f[low + b];
                    Core.AddFeature(dist[level], dist[level + 1], T.X[j], E.X[j][v]);
                    Visit(level + 1, sub | (1 << b), b + 1);
                }
            }
            Visit(0, 0, 0);
        }
        ulong pre = 0; for (int b = 0; b < low; b++) if (((prefix >> b) & 1) != 0) pre |= 1UL << f[b];
        long bestC = -1; ulong bestM = 0;
        for (int s = 0; s < count.Length; s++)
        {
            ulong m = pre; for (int b = 0; b < h; b++) if (((s >> b) & 1) != 0) m |= 1UL << f[low + b];
            if (m != 0 && Better(m, count[s], bestM, bestC)) { bestC = count[s]; bestM = m; }
        }
        return (bestC, bestM);
    }
    /// Total order on (mask, score): higher fitness, then lower mask. Makes the merge independent of arrival order.
    public static bool Better(ulong m, long c, ulong m2, long c2)
    {
        double a = Core.FitnessOf(m, c), b = Core.FitnessOf(m2, c2);
        return a > b || (a == b && m < m2);
    }

    // ---------- 10M-record file: 1 label byte + 40 float32 per record, 161 bytes ----------
    public const int REC = 1 + 4 * Core.D, BLOCK = 50_000;

    public static void GenerateBulk(long rows, ulong seed, string path, int threads)
    {
        using var fh = File.OpenHandle(path, FileMode.Create, FileAccess.Write, FileShare.None, FileOptions.None, rows * REC);
        long next = -1, blocks = (rows + BLOCK - 1) / BLOCK;
        Threads.RunAll(threads, _ =>
        {
            var x = new double[Core.D]; var buf = new byte[BLOCK * REC];
            for (long b; (b = System.Threading.Interlocked.Increment(ref next)) < blocks;)
            {   // every block has its own seed, so the file does not depend on the number of threads
                var rng = new Rng(new Rng(seed ^ (ulong)(b + 1) * 0xD1342543DE82EF95UL).U64());
                int n = (int)Math.Min(BLOCK, rows - b * BLOCK);
                for (int r = 0, o = 0; r < n; r++)
                {
                    buf[o++] = (byte)Core.NextRow(rng, x);
                    for (int j = 0; j < Core.D; j++, o += 4) BitConverter.TryWriteBytes(buf.AsSpan(o, 4), (float)(Math.Round(x[j] * 1e4) / 1e4));
                }
                RandomAccess.Write(fh, buf.AsSpan(0, n * REC), b * BLOCK * REC);
            }
        });
    }
    static SafeFileHandle OpenBulk()
    {
        lock (bulkLock) return bulk ??= File.OpenHandle(BulkPath ?? throw new InvalidOperationException("this node needs --bulk <file>"));
    }
    public static long BulkRecords() => RandomAccess.GetLength(OpenBulk()) / REC;

    static (long, ulong) ClassifyRecords(ulong mask, long a, long b)
    {
        var fh = OpenBulk(); var T = Core.TR; var f = Core.Features(mask);
        var dist = new float[T.N]; var buf = new byte[(int)Math.Min(b - a, 5000) * REC];
        long correct = 0; ulong sum = 0; Span<float> q = stackalloc float[Core.D];
        for (long r = a; r < b;)
        {
            int n = (int)Math.Min(b - r, 5000), got = 0;
            while (got < n * REC)
            {
                int k = RandomAccess.Read(fh, buf.AsSpan(got, n * REC - got), r * REC + got);
                if (k <= 0) throw new EndOfStreamException("big data file is shorter than expected");
                got += k;
            }
            for (int i = 0; i < n; i++, r++)
            {
                int o = i * REC;
                for (int k = 0; k < f.Length; k++) q[k] = Core.Scale(BitConverter.ToSingle(buf, o + 1 + 4 * f[k]), f[k]);
                Core.Distances(f, dist, T, q);
                int c = Core.Vote(dist, T.Y);
                if (c == buf[o]) correct++;
                sum += new Rng((ulong)r * 3 + (ulong)c).U64();   // order-independent checksum over every (record, prediction) pair
            }
        }
        return (correct, sum);
    }
}
