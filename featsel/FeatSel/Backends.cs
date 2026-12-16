// Backends.cs - where tasks run: on one core, or on several threads with a choice of schedules (shared memory).
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

static class Threads
{
    /// Start n threads, run body(threadIndex) on each, wait for all (Join = barrier), and re-throw the first error.
    public static void RunAll(int n, Action<int> body)
    {
        Exception err = null; var pool = new Thread[n];
        for (int t = 0; t < n; t++)
        {
            int id = t;
            pool[t] = new Thread(() => { try { body(id); } catch (Exception e) { Interlocked.CompareExchange(ref err, e, null); } });
            pool[t].Start();
        }
        foreach (var th in pool) th.Join();
        if (err != null) throw new Exception("worker thread failed: " + err.Message, err);
    }
}

abstract class Backend : IDisposable
{
    public string Sched = "lpt";
    public double WallMs, ComputeMs;          // time inside Run(); sum of pure compute time over all cores
    public virtual int Cores => 1;
    /// Run all tasks and return results in task order. Returning only when all are done is the generation barrier.
    public TaskResult[] Run(TaskItem[] tasks)
    {
        if (tasks.Length == 0) return Array.Empty<TaskResult>();
        long a = Core.Now();
        // biggest first (longest processing time rule); cost grows linearly with the number of features
        int[] order = Enumerable.Range(0, tasks.Length).ToArray();
        if (Sched == "lpt") order = order.OrderByDescending(i => tasks[i].Kind == Kind.Score ? Core.Pop(tasks[i].Mask) : 0).ToArray();
        var res = new TaskResult[tasks.Length];
        Execute(tasks, order, res);
        WallMs += Core.Ms(a, Core.Now());
        foreach (var r in res) ComputeMs += r.ComputeMs;
        return res;
    }
    protected abstract void Execute(TaskItem[] tasks, int[] order, TaskResult[] res);
    /// Share of core time that was not spent computing (waiting at the barrier, scheduling, communication).
    public double IdlePct => WallMs <= 0 ? 0 : 100 * (1 - ComputeMs / (WallMs * Cores));
    public virtual void Dispose() { }
}

sealed class Sequential : Backend
{
    public Sequential() { Sched = "seq"; }
    protected override void Execute(TaskItem[] tasks, int[] order, TaskResult[] res)
    { for (int i = 0; i < tasks.Length; i++) res[i] = Tasks.Run(tasks[i]); }
}

// No locks are needed: an index is handed to exactly one thread, and that thread alone writes res[index].
sealed class ThreadBackend : Backend
{
    readonly int T; public override int Cores => T;
    public static readonly string[] Schedules = { "static", "dynamic", "guided", "lpt", "parfor" };
    public ThreadBackend(int threads, string sched)
    {
        if (!Schedules.Contains(sched)) throw new ArgumentException("unknown schedule " + sched);
        T = threads; Sched = sched;
    }
    protected override void Execute(TaskItem[] tasks, int[] order, TaskResult[] res)
    {
        int n = tasks.Length, next = 0;
        void Do(int k) { int i = order[k]; res[i] = Tasks.Run(tasks[i]); }
        switch (Sched)
        {
            case "static":            // equal blocks, fixed before the run
                Threads.RunAll(T, t => { for (int k = (int)((long)n * t / T); k < (int)((long)n * (t + 1) / T); k++) Do(k); });
                break;
            case "guided":            // blocks of remaining/(2T), shrinking to 1
                Threads.RunAll(T, _ =>
                {
                    while (true)
                    {
                        int s = Volatile.Read(ref next); if (s >= n) break;
                        int len = Math.Max(1, (n - s) / (2 * T));
                        if (Interlocked.CompareExchange(ref next, s + len, s) != s) continue;
                        for (int k = s; k < s + len; k++) Do(k);
                    }
                });
                break;
            case "parfor":            // the .NET library's own scheduler, as a reference
                Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = T }, Do);
                break;
            default:                  // dynamic, lpt: one shared atomic counter
                Threads.RunAll(T, _ => { for (int k; (k = Interlocked.Increment(ref next) - 1) < n;) Do(k); });
                break;
        }
    }
}
