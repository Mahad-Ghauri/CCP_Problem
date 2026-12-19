// Net.cs - distributed back end: one master, many workers, TCP sockets.
//
// Frame:  int32 length | byte type | payload (little endian)
//   HELLO  w->m  version, threads, data fingerprint, has-bulk-file, name
//   WELCOME m->w worker id, scoring mode, kernel
//   PING   m->w  bytes  (latency / bandwidth probe; later an empty keep-alive every 0.5 s)
//   PONG   w->m  same bytes
//   TASKS  m->w  up to 4 tasks: id, kind, mask, a, b
//   RESULT w->m  finished tasks: id, value, aux, compute time, time held by the worker
//   BEAT   w->m  heartbeat every 0.5 s
//   BYE    m->w  job finished
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

enum Msg : byte { Hello = 1, Welcome, Ping, Pong, Tasks, Result, Beat, Bye }

static class Wire
{
    public const int VERSION = 1, BEAT_MS = 500, DEAD_MS = 1500, MAX_FRAME = 4 << 20, BATCH = 4, PROBE = 1 << 20;
    public static byte[] Frame(Msg t, Action<BinaryWriter> body = null)
    {
        var ms = new MemoryStream(); var w = new BinaryWriter(ms);
        w.Write(0); w.Write((byte)t); body?.Invoke(w); w.Flush();
        var b = ms.ToArray(); BitConverter.TryWriteBytes(b, b.Length - 4);
        return b;
    }
    public static (Msg, BinaryReader, int) Read(Stream s)
    {
        var h = new byte[4]; s.ReadExactly(h);
        int n = BitConverter.ToInt32(h);
        if (n < 1 || n > MAX_FRAME) throw new InvalidDataException("bad frame length " + n);
        var b = new byte[n]; s.ReadExactly(b);
        return ((Msg)b[0], new BinaryReader(new MemoryStream(b, 1, n - 1)), n + 4);
    }
}

// =====================================================================================================
sealed class Master : Backend
{
    sealed class Job { public int Index, Id; public TaskItem T; public bool Done; public long Sent; public int Holders; }
    sealed class Node
    {
        public int Id, Threads; public string Name; public TcpClient Tcp; public NetworkStream S; public bool Dead;
        public readonly Dictionary<int, Job> Out = new();          // tasks this worker is holding right now
        public readonly BlockingCollection<byte[]> Outbox = new(); // one sender thread per worker, so a slow link blocks nobody
        public long LastSeen, Tasks; public double ComputeMs, RttMs, Mbps;
    }
    readonly object L = new();                 // guards everything below
    readonly List<Node> nodes = new();
    readonly LinkedList<Job> queue = new();
    readonly Dictionary<int, Job> jobs = new();
    TaskResult[] res; int remaining, nextJob, nextNode, cores; double avgMs = 50; bool stop, needBulk;
    readonly TcpListener lis; readonly double giveUpMs;
    public long Tx, Rx, Messages; public int Deaths, Requeued, Speculative, Duplicates;
    public double NetMs; long netN;            // per-task time outside the worker (two network legs + master queueing)
    public double RttMs, Mbps;
    public override int Cores => cores;

    public Master(int port, int wantNodes, bool bulk, double giveUpSeconds = 120)
    {
        needBulk = bulk; giveUpMs = giveUpSeconds * 1000;
        lis = new TcpListener(IPAddress.Any, port); lis.Server.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        lis.Start();
        Start(Accept); Start(Monitor_);
        Console.Error.WriteLine($"{Log.Stamp} MASTER listening on port {port}, waiting for {wantNodes} worker(s)");
        lock (L)
        {
            while (nodes.Count < wantNodes) Monitor.Wait(L);
            cores = nodes.Sum(n => n.Threads); RttMs = nodes.Average(n => n.RttMs); Mbps = nodes.Average(n => n.Mbps);
            Tx = Rx = Messages = 0;            // do not count the bandwidth probe
        }
    }
    static void Start(ThreadStart f) => new Thread(f) { IsBackground = true }.Start();

    void Accept()
    {
        try { while (true) { var c = lis.AcceptTcpClient(); Start(() => Serve(c)); } }
        catch (Exception) when (stop) { }
    }

    void Serve(TcpClient c)                    // one thread per worker: handshake, then read results and heartbeats
    {
        var n = new Node { Tcp = c };
        try
        {
            c.NoDelay = true; c.ReceiveTimeout = 10_000; n.S = c.GetStream();
            var (t, r, _) = Wire.Read(n.S);
            if (t != Msg.Hello || r.ReadInt32() != Wire.VERSION) throw new InvalidDataException("not a FeatSel worker of this version");
            n.Threads = r.ReadInt32(); ulong fp = r.ReadUInt64(); bool hasBulk = r.ReadBoolean(); n.Name = r.ReadString();
            if (n.Threads < 1 || n.Threads > 1024) throw new InvalidDataException("bad thread count");
            if (fp != Core.Fingerprint) throw new InvalidDataException($"worker {n.Name} has different data; copy the same CSV file to it");
            if (needBulk && !hasBulk) throw new InvalidDataException($"worker {n.Name} has no copy of the big file (--bulk)");
            lock (L) n.Id = ++nextNode;
            n.S.Write(Wire.Frame(Msg.Welcome, w => { w.Write(n.Id); w.Write(Core.UseCv); w.Write(Core.UseSimd); }));
            double Echo(int size)
            {
                long a = Core.Now(); n.S.Write(Wire.Frame(Msg.Ping, w => w.Write(new byte[size])));
                while (true) { var (m, _, _) = Wire.Read(n.S); if (m == Msg.Pong) return Core.Ms(a, Core.Now()); }
            }
            Echo(Wire.PROBE);
            var small = Enumerable.Range(0, 21).Select(_ => Echo(8)).OrderBy(x => x).ToArray(); n.RttMs = small[10];
            n.Mbps = 2.0 * Wire.PROBE * 8 / 1000 / Math.Max(1e-3, Enumerable.Range(0, 3).Min(_ => Echo(Wire.PROBE)) - n.RttMs);
            c.ReceiveTimeout = 0;
            Start(() => Send(n));
            lock (L)
            {
                n.LastSeen = Core.Now(); nodes.Add(n);
                Console.Error.WriteLine($"{Log.Stamp} JOIN worker {n.Id} {n.Name} threads={n.Threads} rtt_ms={n.RttMs.ToString("F3", Core.CI)} mbps={n.Mbps.ToString("F0", Core.CI)}");
                Monitor.PulseAll(L); Dispatch();
            }
            while (true)
            {
                var (m, b, size) = Wire.Read(n.S); long now = Core.Now();
                lock (L)
                {
                    if (n.Dead) return;
                    n.LastSeen = now; Rx += size; Messages++;
                    if (m == Msg.Result) { OnResults(n, b, now); Dispatch(); }
                    else if (m != Msg.Beat && m != Msg.Pong) throw new InvalidDataException("unexpected message " + m);
                }
            }
        }
        catch (Exception e) { if (n.Name == null || n.Id == 0) { if (!stop) Console.Error.WriteLine($"{Log.Stamp} REJECT {e.Message}"); c.Close(); } else Bury(n, e is IOException ? "connection closed" : e.Message); }
    }

    void Send(Node n)
    {
        try { foreach (var f in n.Outbox.GetConsumingEnumerable()) { n.S.Write(f); lock (L) { Tx += f.Length; Messages++; } } }
        catch (Exception) { Bury(n, "send failed"); }
    }

    // ---------- everything below runs while holding L ----------
    void OnResults(Node n, BinaryReader b, long now)
    {
        for (int k = b.ReadInt32(); k > 0; k--)
        {
            int id = b.ReadInt32(); var r = new TaskResult { Value = b.ReadInt64(), Aux = b.ReadUInt64(), ComputeMs = b.ReadDouble() };
            double held = b.ReadDouble();
            if (!n.Out.Remove(id, out var j)) continue;            // not something we gave to this worker
            j.Holders--; n.Tasks++; n.ComputeMs += r.ComputeMs;
            if (j.Done) { Duplicates++; continue; }                // first result wins; scores are deterministic
            j.Done = true; jobs.Remove(id); res[j.Index] = r;
            avgMs = 0.95 * avgMs + 0.05 * r.ComputeMs;
            NetMs += Math.Max(0, Core.Ms(j.Sent, now) - held); netN++;
            if (--remaining == 0) Monitor.PulseAll(L);
        }
    }

    /// Workers pull: each one may hold (its threads + 2 spare) tasks, and every result it returns frees a place.
    /// Near the end of a generation the spare places are withdrawn, so no small task waits behind a busy worker.
    void Dispatch()
    {
        bool more = true;
        while (more && queue.Count > 0)
        {
            more = false;
            foreach (var n in nodes)                               // one batch per worker per turn, so the start is fair
            {
                int window = n.Threads + (queue.Count > cores ? 2 : 0);
                int k = Math.Min(Wire.BATCH, Math.Min(window - n.Out.Count, queue.Count));
                if (k <= 0) continue;
                var batch = new List<Job>(k);
                while (batch.Count < k && queue.Count > 0) { batch.Add(queue.First.Value); queue.RemoveFirst(); }
                Give(n, batch); more = true;
            }
        }
    }
    void Give(Node n, List<Job> batch)
    {
        long now = Core.Now();
        foreach (var j in batch) { j.Sent = now; j.Holders++; n.Out[j.Id] = j; }
        n.Outbox.Add(Wire.Frame(Msg.Tasks, w =>
        {
            w.Write(batch.Count);
            foreach (var j in batch) { w.Write(j.Id); w.Write((byte)j.T.Kind); w.Write(j.T.Mask); w.Write(j.T.A); w.Write(j.T.B); }
        }));
    }

    void Bury(Node n, string why)              // declare a worker dead and put its unfinished tasks back at the FRONT
    {
        lock (L)
        {
            if (n.Dead) return;
            n.Dead = true; bool member = nodes.Remove(n); n.Outbox.CompleteAdding(); n.Tcp.Close();
            if (stop || !member) return;
            int back = 0;
            foreach (var j in n.Out.Values.Reverse()) { j.Holders--; if (!j.Done && j.Holders == 0) { queue.AddFirst(j); back++; } }
            n.Out.Clear(); Deaths++; Requeued += back;
            Console.Error.WriteLine($"{Log.Stamp} DEAD worker {n.Id} {n.Name} ({why}); requeued {back} task(s), {nodes.Count} worker(s) left");
            Dispatch(); Monitor.PulseAll(L);
        }
    }

    void Monitor_()                            // failure detector, keep-alive and straggler handling
    {
        var ping = Wire.Frame(Msg.Ping); int tick = 0;
        while (!stop)
        {
            Thread.Sleep(100); tick++;
            lock (L)
            {
                if (stop) return;                  // Dispose() ran while this thread slept: the outboxes are closed
                long now = Core.Now();
                foreach (var n in nodes.Where(n => Core.Ms(n.LastSeen, now) > Wire.DEAD_MS).ToArray()) Bury(n, "no heartbeat for 1.5 s");
                if (tick % 5 == 0) foreach (var n in nodes) n.Outbox.Add(ping);
                // A task that is far slower than normal on a live worker is also given to an idle worker.
                if (queue.Count == 0 && remaining > 0)
                    foreach (var n in nodes)
                    {
                        if (n.Out.Count >= n.Threads) continue;
                        var j = jobs.Values.FirstOrDefault(j => j.Holders == 1 && !n.Out.ContainsKey(j.Id) && Core.Ms(j.Sent, now) > Math.Max(500, 6 * avgMs));
                        if (j != null) { Speculative++; Give(n, new List<Job> { j }); }
                    }
            }
        }
    }

    protected override void Execute(TaskItem[] tasks, int[] order, TaskResult[] results)
    {
        lock (L)
        {
            res = results; remaining = tasks.Length; jobs.Clear(); queue.Clear();
            foreach (int i in order) { var j = new Job { Index = i, Id = ++nextJob, T = tasks[i] }; jobs[j.Id] = j; queue.AddLast(j); }
            Dispatch();
            long alone = 0;
            while (remaining > 0)
            {
                Monitor.Wait(L, 1000);
                if (nodes.Count > 0) { alone = 0; continue; }
                if (alone == 0) alone = Core.Now();                // no worker left: wait for one to (re)join
                else if (Core.Ms(alone, Core.Now()) > giveUpMs) throw new Exception("all workers are gone; start workers and rerun with the same --ckpt file");
            }
        }
    }
    public double NetMsPerTask => netN == 0 ? 0 : NetMs / netN;

    public override void Dispose()
    {
        lock (L)
        {
            stop = true;
            foreach (var n in nodes)
            {
                Console.Error.WriteLine($"{Log.Stamp} NODE {n.Id} {n.Name} threads={n.Threads} tasks={n.Tasks} compute_ms={n.ComputeMs.ToString("F0", Core.CI)}");
                n.Outbox.Add(Wire.Frame(Msg.Bye)); n.Outbox.CompleteAdding();
            }
        }
        Thread.Sleep(200); lis.Stop();
    }
}

// =====================================================================================================
// Worker: receiver thread -> local queue -> T compute threads -> sender thread, plus a heartbeat thread.
static class Worker
{
    /// Connect and serve; reconnect when the link or the master fails. Returns after BYE unless 'stay'.
    public static int Run(string host, int port, int threads, string name, bool stay, double retrySeconds)
    {
        long lost = Core.Now();
        while (true)
        {
            TcpClient c = null;
            try
            {
                c = new TcpClient { NoDelay = true, ReceiveTimeout = 5000, SendTimeout = 5000 }; // the master pings every 0.5 s
                c.Connect(host, port);
                if (Session(c, threads, name, () => lost = Core.Now()) && !stay) return 0;
                lost = Core.Now();
            }
            catch (Exception e) when (e is IOException or SocketException or InvalidDataException or ObjectDisposedException)
            {
                if (Core.Ms(lost, Core.Now()) > retrySeconds * 1000) { Console.Error.WriteLine($"worker {name}: giving up: {e.Message}"); return 2; }
            }
            finally { c?.Close(); }
            Thread.Sleep(250);
        }
    }

    static bool Session(TcpClient c, int T, string name, Action joined)
    {
        var s = c.GetStream(); var io = new object(); Exception fail = null;
        void Send(byte[] f) { lock (io) s.Write(f); }
        Send(Wire.Frame(Msg.Hello, w => { w.Write(Wire.VERSION); w.Write(T); w.Write(Core.Fingerprint); w.Write(Tasks.BulkPath != null); w.Write(name); }));
        var (t, r, _) = Wire.Read(s);
        if (t != Msg.Welcome) throw new InvalidDataException("expected WELCOME");
        int id = r.ReadInt32(); Core.UseCv = r.ReadBoolean(); Core.UseSimd = r.ReadBoolean();
        Core.WarmUp(); joined();
        Console.Error.WriteLine($"{Log.Stamp} worker {name} joined as {id}, threads={T}");

        using var todo = new BlockingCollection<(int id, TaskItem t, long at)>();
        using var done = new BlockingCollection<(int id, TaskResult r, long at)>();
        bool over = false;
        var compute = Enumerable.Range(0, T).Select(_ => new Thread(() =>
        {
            foreach (var x in todo.GetConsumingEnumerable())
            {
                if (Volatile.Read(ref over)) break;
                try { done.Add((x.id, Tasks.Run(x.t), x.at)); }
                catch (Exception e) { fail = e; c.Close(); break; }   // e.g. missing file: leave, so that others take the task
            }
        })).ToArray();
        var sender = new Thread(() =>
        {
            try
            {
                foreach (var first in done.GetConsumingEnumerable())
                {
                    var b = new List<(int id, TaskResult r, long at)> { first };
                    while (done.TryTake(out var x)) b.Add(x);         // join everything that is ready into one message
                    long now = Core.Now();
                    Send(Wire.Frame(Msg.Result, w =>
                    {
                        w.Write(b.Count);
                        foreach (var x in b) { w.Write(x.id); w.Write(x.r.Value); w.Write(x.r.Aux); w.Write(x.r.ComputeMs); w.Write(Core.Ms(x.at, now)); }
                    }));
                }
            }
            catch (Exception) { c.Close(); }
        });
        var beat = new Thread(() =>
        {
            var f = Wire.Frame(Msg.Beat);
            try { while (!Volatile.Read(ref over)) { Send(f); Thread.Sleep(Wire.BEAT_MS); } } catch (Exception) { c.Close(); }
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        foreach (var th in compute) th.Start(); sender.Start(); beat.Start();
        try
        {
            while (true)                                              // receiver
            {
                var (m, b, _) = Wire.Read(s);
                if (m == Msg.Bye) return true;
                if (m == Msg.Ping) { var p = b.ReadBytes(Wire.MAX_FRAME); if (p.Length > 0) Send(Wire.Frame(Msg.Pong, w => w.Write(p))); continue; }
                if (m != Msg.Tasks) throw new InvalidDataException("unexpected message " + m);
                long now = Core.Now();
                for (int k = b.ReadInt32(); k > 0; k--)
                    todo.Add((b.ReadInt32(), new TaskItem { Kind = (Kind)b.ReadByte(), Mask = b.ReadUInt64(), A = b.ReadInt64(), B = b.ReadInt64() }, now));
            }
        }
        catch (Exception) when (fail != null) { throw new InvalidOperationException("task failed on this worker: " + fail.Message, fail); }
        finally
        {
            Volatile.Write(ref over, true); todo.CompleteAdding(); foreach (var th in compute) th.Join();
            done.CompleteAdding(); sender.Join(); beat.Join();
        }
    }
}
