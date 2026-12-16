// Search.cs - the search methods. They run on the master only; every batch of masks goes to a Backend.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

sealed class Search
{
    readonly Backend be;
    readonly Dictionary<ulong, int> cache = new();
    public long Evals, Hits;
    public Search(Backend b) { be = b; }

    static string F4(double x) => x.ToString("F4", Core.CI);

    /// Score every mask that is not cached yet (in parallel), then fill the cache in a fixed order.
    int ScoreNew(IEnumerable<ulong> masks)
    {
        var todo = new List<ulong>(); var seen = new HashSet<ulong>();
        foreach (var m in masks) if (m != 0 && !cache.ContainsKey(m) && seen.Add(m)) todo.Add(m);
        var res = be.Run(todo.Select(m => new TaskItem { Kind = Kind.Score, Mask = m }).ToArray());
        for (int i = 0; i < todo.Count; i++) cache[todo[i]] = (int)res[i].Value;
        Evals += todo.Count;
        return todo.Count;
    }
    double Fit(ulong m) { if (m == 0) return -1; return Core.FitnessOf(m, cache[m]); }

    /// Deterministic result line: no times, so outputs of different back ends can be compared with diff.
    public string Describe(string name, ulong m)
    {
        ScoreNew(new[] { m });
        var sb = new StringBuilder($"{name},mask={m:x10},k={Core.Pop(m)},correct={cache[m]}/{Core.EvalRows},fitness={F4(Fit(m))}," +
            $"val_acc={F4((double)Core.KnnCorrect(m, Core.TR, Core.VA) / Core.VA.N)},test_acc={F4((double)Core.KnnCorrect(m, Core.TR, Core.TE) / Core.TE.N)},evals={Evals}\n  features:");
        foreach (int j in Core.Features(m)) sb.Append($" x{j + 1}");
        return sb.ToString();
    }

    // ---------- genetic algorithm with checkpoint/restart ----------
    public ulong Ga(ulong seed, int POP, int GENS, ulong allowed, string ckpt, List<string> trace, Action<int> onGen = null)
    {
        string id = $"{seed}|{POP}|{GENS}|{allowed}|{Core.Lambda.ToString("R", Core.CI)}|{Core.UseCv}|{Core.Fingerprint}";
        var R = new Rng(seed); var pop = new ulong[POP]; int g0 = 0;
        if (ckpt != null && File.Exists(ckpt))
        {
            g0 = LoadCheckpoint(ckpt, id, R, ref pop, trace);
            Console.Error.WriteLine($"{Log.Stamp} RESUME from checkpoint at generation {g0}");
        }
        else
        {
            for (int i = 0; i < POP; i++) { ulong m = 0; for (int j = 0; j < Core.D; j++) if (R.Unif() < 0.5) m |= 1UL << j; pop[i] = m & allowed; }
            trace.Add("gen,best_fitness,best_mask,best_k,new_evals");
        }
        var fit = new double[POP];
        for (int g = g0; ; g++)
        {
            onGen?.Invoke(g);
            int fresh = ScoreNew(pop);                                   // <- the parallel part + barrier
            Hits += POP - fresh;
            for (int i = 0; i < POP; i++) fit[i] = Fit(pop[i]);
            var ord = Enumerable.Range(0, POP).ToArray();
            Array.Sort(ord, (x, y) => fit[x] != fit[y] ? fit[y].CompareTo(fit[x]) : pop[x].CompareTo(pop[y]));
            ulong best = pop[ord[0]];
            trace.Add($"{g},{F4(fit[ord[0]])},{best:x10},{Core.Pop(best)},{fresh}");
            if (g == GENS) { if (ckpt != null) File.Delete(ckpt); return best; }
            ulong Tour() { int w = R.Below(POP); for (int t = 1; t < 3; t++) { int c = R.Below(POP); if (fit[c] > fit[w]) w = c; } return pop[w]; }
            var nxt = new List<ulong> { pop[ord[0]], pop[ord[1]] };      // elitism: keep best 2
            while (nxt.Count < POP)
            {
                ulong p1 = Tour(), p2 = Tour(), c = p1;
                if (R.Unif() < 0.9) { ulong mix = R.U64() & Core.ALL; c = (p1 & mix) | (p2 & ~mix); }
                for (int j = 0; j < Core.D; j++) if (R.Unif() < 1.0 / Core.D) c ^= 1UL << j;
                nxt.Add(c & allowed);
            }
            pop = nxt.ToArray();
            if (ckpt != null) SaveCheckpoint(ckpt, id, g + 1, R, pop, trace);
        }
    }

    // Write to a temporary file, flush it to disk, then rename: a crash never leaves a half-written checkpoint.
    void SaveCheckpoint(string path, string id, int gen, Rng R, ulong[] pop, List<string> trace)
    {
        string tmp = path + ".tmp";
        using (var fs = File.Create(tmp))
        {
            using var w = new BinaryWriter(fs, Encoding.UTF8, true);
            w.Write(id); w.Write(gen); w.Write(R.State); w.Write(Evals); w.Write(Hits);
            foreach (var m in pop) w.Write(m);
            w.Write(cache.Count); foreach (var kv in cache) { w.Write(kv.Key); w.Write(kv.Value); }
            w.Write(trace.Count); foreach (var s in trace) w.Write(s);
            w.Flush(); fs.Flush(true);
        }
        File.Move(tmp, path, true);
    }
    int LoadCheckpoint(string path, string id, Rng R, ref ulong[] pop, List<string> trace)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        if (r.ReadString() != id) throw new InvalidDataException($"checkpoint {path} belongs to a run with other settings; delete it first");
        int gen = r.ReadInt32(); R.State = r.ReadUInt64(); Evals = r.ReadInt64(); Hits = r.ReadInt64();
        for (int i = 0; i < pop.Length; i++) pop[i] = r.ReadUInt64();
        for (int n = r.ReadInt32(); n > 0; n--) { ulong m = r.ReadUInt64(); cache[m] = r.ReadInt32(); }
        for (int n = r.ReadInt32(); n > 0; n--) trace.Add(r.ReadString());
        return gen;
    }

    // ---------- comparison methods ----------
    public ulong Greedy()
    {   // forward selection: add the best feature each step, stop when fitness stops improving
        ulong cur = 0; double fcur = -1;
        while (true)
        {
            var cand = Enumerable.Range(0, Core.D).Where(j => ((cur >> j) & 1) == 0).Select(j => cur | (1UL << j)).ToArray();
            ScoreNew(cand);
            ulong best = 0; double bf = fcur;
            foreach (var m in cand) if (Fit(m) > bf) { bf = Fit(m); best = m; }
            if (best == 0) return cur;
            cur = best; fcur = bf;
        }
    }
    public ulong Random(ulong seed, int n)
    {   // n random masks: what the same amount of computing gives without a heuristic
        var R = new Rng(seed); var ms = new ulong[n];
        for (int i = 0; i < n; i++) { do ms[i] = R.U64() & Core.ALL; while (ms[i] == 0); }
        ScoreNew(ms);
        ulong best = ms[0]; foreach (var m in ms) if (Tasks.Better(m, cache[m], best, cache[best])) best = m;
        return best;
    }
    /// Uneven workload: 5 random masks of every size 1..40, in size order (task cost varies about 16 times).
    public ulong Sweep()
    {
        var R = new Rng(99); var ms = new List<ulong>();
        for (int k = 1; k <= Core.D; k++)
            for (int r = 0; r < 5; r++)
            {
                var p = Enumerable.Range(0, Core.D).ToArray();
                for (int i = Core.D - 1; i > 0; i--) { int q = R.Below(i + 1); (p[i], p[q]) = (p[q], p[i]); }
                ulong m = 0; for (int j = 0; j < k; j++) m |= 1UL << p[j];
                ms.Add(m);
            }
        ScoreNew(ms);
        ulong best = ms[0]; foreach (var m in ms) if (Tasks.Better(m, cache[m], best, cache[best])) best = m;
        return best;
    }
    /// Design C: all 2^m subsets of 'allowed', split into slices of 2^h masks.
    public ulong Exhaust(ulong allowed, int h)
    {
        int low = Core.Pop(allowed) - h; if (low < 0) { h += low; low = 0; }
        var res = be.Run(Enumerable.Range(0, 1 << low).Select(p => new TaskItem { Kind = Kind.Exhaust, Mask = allowed, A = p, B = h }).ToArray());
        ulong best = 0; long bc = -1;
        foreach (var r in res) if (r.Value >= 0 && (best == 0 || Tasks.Better(r.Aux, r.Value, best, bc))) { best = r.Aux; bc = r.Value; }
        Evals += (1L << (low + h)) - 1; cache[best] = (int)bc;
        return best;
    }
    /// Classify records [0, rows) of the big file; returns (correct, checksum of all predictions).
    public (long, ulong) Bulk(ulong mask, long rows, int chunk)
    {
        var ts = new List<TaskItem>();
        for (long a = 0; a < rows; a += chunk) ts.Add(new TaskItem { Kind = Kind.Bulk, Mask = mask, A = a, B = Math.Min(rows, a + chunk) });
        long c = 0; ulong s = 0; foreach (var r in be.Run(ts.ToArray())) { c += r.Value; s += r.Aux; }
        return (c, s);
    }
}

static class Log { public static string Stamp => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(); }
