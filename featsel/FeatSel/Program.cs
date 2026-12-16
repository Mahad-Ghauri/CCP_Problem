// Program.cs - command line. See README.md for examples.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

static class Program
{
    const string Usage = @"usage: FeatSel <command> [args] [--option value]
  gen     rows seed out.csv                 search data set (Breiman waveform v2; x22..x40 are noise)
  genbig  rows seed out.bin                 big record file for 'bulk' (161 bytes per record)
  base | greedy | costk  data.csv
  ga      data.csv [seed pop gens threads]  genetic algorithm
  random  data.csv seed n                   n random masks
  sweep   data.csv                          200 masks of very uneven size (load-balance test)
  exhaust data.csv allowedMaskHex           every subset of the allowed features
  bulk    data.csv maskHex big.bin [rows]   classify every record of the big file
  worker  data.csv masterHost port          join a distributed run
  test                                      correctness tests
back end:   --threads T  --sched static|dynamic|guided|lpt|parfor      (T = 1: sequential baseline)
            --listen PORT --nodes N  [--sched lpt|dynamic]             (distributed master)
options:    --kernel scalar|simd  --score holdout|cv  --lambda 0.02  --allow maskHex  --ckpt file
            --out file (result, no times)  --csv file --tag text (append one timing line)  --chunk rows
            --remote 1 (bulk: only the workers have the big file; give the number of rows)
worker:     --threads T --name text --bulk big.bin --stay 1 --retry seconds";

    static int Main(string[] argv)
    {
        var a = new List<string>(); var o = new Dictionary<string, string>();
        for (int i = 0; i < argv.Length; i++)
            if (argv[i].StartsWith("--") && i + 1 < argv.Length) { o[argv[i][2..]] = argv[++i]; } else a.Add(argv[i]);
        string Opt(string k, string d) => o.Remove(k, out var v) ? v : d;
        if (a.Count == 0) { Console.Error.WriteLine(Usage); return 1; }
        try { return Run(a, Opt, o); }
        catch (Exception e) when (e is ArgumentException or FormatException or IOException or InvalidOperationException)
        { Console.Error.WriteLine("error: " + e.Message); return 1; }
    }

    static int Run(List<string> a, Func<string, string, string> Opt, Dictionary<string, string> left)
    {
        var ci = Core.CI; string cmd = a[0];
        int Need(int n) => a.Count > n ? n : throw new ArgumentException($"'{cmd}' needs {n} argument(s)\n{Usage}");
        ulong Hex(string s) { ulong m = Convert.ToUInt64(s, 16); return (m & ~Core.ALL) == 0 ? m : throw new ArgumentException("mask has more than 40 bits"); }

        int threads = int.Parse(Opt("threads", a.Count > 5 && cmd == "ga" ? a[5] : "1"));
        if (threads < 1) throw new ArgumentException("--threads must be at least 1");
        if (cmd == "test") return Tests.Run();
        if (cmd == "gen") { Need(3); Core.Generate(long.Parse(a[1]), ulong.Parse(a[2]), a[3]); return 0; }
        if (cmd == "genbig") { Need(3); Tasks.GenerateBulk(long.Parse(a[1]), ulong.Parse(a[2]), a[3], threads); return 0; }

        string Pick(string k, string d, params string[] ok) { var v = Opt(k, d); return ok.Contains(v) ? v : throw new ArgumentException($"--{k} must be one of: {string.Join(", ", ok)}"); }
        Core.UseSimd = Pick("kernel", "scalar", "scalar", "simd") == "simd";
        Core.UseCv = Pick("score", "holdout", "holdout", "cv") == "cv";
        Core.Lambda = double.Parse(Opt("lambda", "0.02"), ci);
        string sched = Opt("sched", "lpt"), outFile = Opt("out", null), csv = Opt("csv", null), tag = Opt("tag", ""), ckpt = Opt("ckpt", null);
        ulong allow = Hex(Opt("allow", Core.ALL.ToString("x")));
        int port = int.Parse(Opt("listen", "0")), want = int.Parse(Opt("nodes", "3")), chunk = int.Parse(Opt("chunk", "20000"));
        string name = Opt("name", Environment.MachineName), bulk = Opt("bulk", null); bool stay = Opt("stay", "0") == "1"; double retry = double.Parse(Opt("retry", "30"), ci);
        bool remote = Opt("remote", "0") == "1";   // bulk: the master itself has no copy of the big file
        if (left.Count > 0) throw new ArgumentException("unknown option --" + left.Keys.First());

        Need(1);
        long t0 = Core.Now(); Core.Load(a[1]); double loadMs = Core.Ms(t0, Core.Now());
        Console.Error.WriteLine($"rows train/val/test = {Core.TR.N}/{Core.VA.N}/{Core.TE.N}, load+split+scale = {loadMs.ToString("F1", ci)} ms");
        if (cmd == "worker")
        {
            Need(3); if (bulk != null && !File.Exists(bulk)) throw new FileNotFoundException("no such file: " + bulk);
            Tasks.BulkPath = bulk; return Worker.Run(a[2], int.Parse(a[3]), threads, name, stay, retry);
        }
        if (cmd == "bulk") { Need(remote ? 4 : 3); if (!remote) Tasks.BulkPath = a[3]; }
        if (cmd == "costk") { CostK(); return 0; }
        Core.WarmUp();

        using Backend be = port > 0 ? new Master(port, want, cmd == "bulk") { Sched = sched == "lpt" || sched == "dynamic" ? sched : throw new ArgumentException("the master supports --sched lpt or dynamic") }
                         : threads == 1 ? new Sequential() : new ThreadBackend(threads, sched);
        var S = new Search(be); var text = new List<string>();
        long g0 = Core.Now(); double total = 0; ulong best = 0;
        void Stop() => total = Core.Ms(g0, Core.Now());
        string what = cmd;
        switch (cmd)
        {
            case "base": text.Add(S.Describe("all40", Core.ALL)); text.Add(S.Describe("x1-x21", (1UL << 21) - 1)); Stop(); break;
            case "greedy": best = S.Greedy(); Stop(); text.Add(S.Describe("greedy", best)); break;
            case "random": Need(3); best = S.Random(ulong.Parse(a[2]), int.Parse(a[3])); Stop(); text.Add(S.Describe("random", best)); break;
            case "sweep": best = S.Sweep(); Stop(); text.Add(S.Describe("sweep", best)); break;
            case "exhaust": Need(2); best = S.Exhaust(Hex(a[2]), 10); Stop(); text.Add(S.Describe("exhaust", best)); break;
            case "ga":
                ulong seed = a.Count > 2 ? ulong.Parse(a[2]) : 1; int pop = a.Count > 3 ? int.Parse(a[3]) : 100, gens = a.Count > 4 ? int.Parse(a[4]) : 50;
                if (pop < 2 || gens < 0) throw new ArgumentException("need pop >= 2 and gens >= 0");
                best = S.Ga(seed, pop, gens, allow, ckpt, text, port > 0 ? g => Console.Error.WriteLine($"{Log.Stamp} GEN {g}") : null);
                Stop(); text.Add(S.Describe("ga", best)); what = $"ga-s{seed}-p{pop}-g{gens}"; break;
            case "bulk":
                long rows = a.Count > 4 ? long.Parse(a[4]) : Tasks.BulkRecords();
                if (!remote && rows > Tasks.BulkRecords()) throw new ArgumentException("the file has fewer records than that");
                var (c, sum) = S.Bulk(Hex(a[2]), rows, chunk); Stop();
                text.Add($"bulk,mask={Hex(a[2]):x10},records={rows},correct={c},accuracy={((double)c / rows).ToString("F6", ci)},predictions_checksum={sum:x16}");
                what = $"bulk-{rows}"; break;
            default: throw new ArgumentException($"unknown command '{cmd}'\n{Usage}");
        }
        foreach (var l in text) Console.WriteLine(l);
        if (outFile != null) File.WriteAllLines(outFile, text);

        var M = be as Master;
        string N(double x, string f = "F1") => x.ToString(f, ci);
        const string head = "tag,work,kernel,score,sched,nodes,cores,total_ms,eval_wall_ms,compute_core_ms,idle_pct,evals,tx_bytes,rx_bytes,messages,rtt_ms,mbps,net_ms_per_task,deaths,requeued,speculative,duplicates,best";
        string line = string.Join(',', tag, what, Core.UseSimd ? "simd" : "scalar", Core.UseCv ? "cv" : "holdout", be.Sched, M == null ? 1 : want, be.Cores,
            N(total), N(be.WallMs), N(be.ComputeMs), N(be.IdlePct), S.Evals, M?.Tx ?? 0, M?.Rx ?? 0, M?.Messages ?? 0, N(M?.RttMs ?? 0, "F3"), N(M?.Mbps ?? 0, "F0"),
            N(M?.NetMsPerTask ?? 0, "F3"), M?.Deaths ?? 0, M?.Requeued ?? 0, M?.Speculative ?? 0, M?.Duplicates ?? 0, best.ToString("x10"));
        Console.Error.WriteLine(head + "\n" + line);
        if (csv != null) { if (!File.Exists(csv)) File.WriteAllText(csv, head + "\n"); File.AppendAllText(csv, line + "\n"); }
        return 0;
    }

    static void CostK()
    {   // cost model: one evaluation vs number of features, 5 random masks each, median
        Core.WarmUp(); Console.WriteLine("k,eval_ms_median"); var rng = new Rng(99);
        for (int k = 1; k <= Core.D; k++)
        {
            var ts = new List<double>();
            for (int r = 0; r < 5; r++)
            {
                var p = Enumerable.Range(0, Core.D).ToArray();
                for (int i = Core.D - 1; i > 0; i--) { int q = rng.Below(i + 1); (p[i], p[q]) = (p[q], p[i]); }
                ulong m = 0; for (int j = 0; j < k; j++) m |= 1UL << p[j];
                ts.Add(Tasks.Run(new TaskItem { Kind = Kind.Score, Mask = m }).ComputeMs);
            }
            ts.Sort(); Console.WriteLine($"{k},{ts[2].ToString("F3", Core.CI)}");
        }
    }
}
