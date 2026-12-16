# FeatSel: parallel and distributed feature selection (CS-426 CCP, problem idea 5)

Finds a small subset of 40 features that still classifies well. There are 2^40 subsets, so a genetic algorithm (GA)
searches them. Scoring a subset (kNN, k = 5) is 99.9% of the work and runs on one core, on many threads, or on many
computers over TCP. **The answer is identical in every case**, also when a worker or the master crashes.

Language: C# (.NET 10), no external packages. `FeatSel/`:

| File | Contents |
|---|---|
| `Core.cs` | data generator, split, kNN kernel (scalar and SIMD), fitness |
| `Tasks.cs` | the three task kinds: score a mask, full-search slice, classify records of the big file |
| `Backends.cs` | sequential baseline; threads with static, dynamic, guided, biggest-first and Parallel.For schedules |
| `Net.cs` | TCP master and worker: pull scheduling, heartbeats, re-sending lost tasks, stragglers |
| `Search.cs` | GA with checkpoint/restart, greedy, random and full search |
| `Tests.cs` | correctness tests with known answers |

## Build and test
```sh
dotnet build FeatSel -c Release -o FeatSel/bin/out
B=FeatSel/bin/out/FeatSel
$B test                                          # all lines must say PASS
$B gen 5000 42 W5k.csv                           # data set D1 (already in the folder)
```

## Run
```sh
$B ga W5k.csv 1 100 50                           # sequential baseline: seed 1, 100 masks, 50 generations
$B ga W5k.csv 1 100 50 --threads 6               # shared memory; add --sched static|dynamic|guided|lpt|parfor
$B ga W5k.csv 1 100 50 --threads 6 --kernel simd # faster kernel, same result
```
`--out file` writes the result without times, so two runs can be compared with `cmp`. `--csv file` appends the timings.

### Distributed, on real computers in one LAN
1. Make one self-contained program per system (no .NET needed on the other computers):
   `dotnet publish FeatSel -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o build/win` (or `linux-x64`, `osx-x64`).
2. Copy the program and `W5k.csv` to every worker. Allow TCP port 5050 through the master's firewall.
3. Master: `FeatSel ga W5k.csv 1 100 50 --listen 5050 --nodes 3 --ckpt run.ckpt --out dist.txt`
4. Each worker: `FeatSel worker W5k.csv <master-ip> 5050 --threads 6 --name pc1`

The master starts when 3 workers have joined. More can join later. If the master crashes, run the same command again: it
continues from `run.ckpt` and the workers reconnect. There is no password or encryption: use it on a trusted LAN only.

### Distributed, on three virtual machines (Multipass)
`scripts/vms.sh up` creates `fs1 fs2 fs3` (2 cores, 2 GB each), installs everything and builds the 10-million-record file.
`scripts/vms.sh down` deletes them.

### 10 million records
```sh
$B genbig 10000000 2026 D2.bin --threads 6       # 1.61 GB, 161 bytes per record
$B bulk W5k.csv 200203defe D2.bin --kernel simd  # sequential
$B bulk W5k.csv 200203defe none 10000000 --remote 1 --kernel simd --listen 5050 --nodes 3   # workers need --bulk D2.bin
```
Output: correct predictions and a checksum over all (record, prediction) pairs, so equal output means every record matches.

## Reproduce the results
```sh
scripts/part2.sh      # threads, schedules, kernels, input sizes   -> results/part2.csv
scripts/imbalance.sh  # load imbalance before and after the fix    -> results/imbalance.csv
scripts/quality.sh    # GA / greedy / random / full search         -> results/quality.txt
scripts/part3.sh      # 1, 2, 3 nodes: strong and weak scaling     -> results/part3.csv
scripts/faults.sh     # kill, freeze, two kills, master restart    -> results/faults.csv
python3 scripts/analyze.py                                         # -> results/summary.md
scripts/demo.sh       # live demo: kill a worker during a run
```
Design changes since Part 1 are in `CHANGES.md`. `cs_results/`, `report/`, `model.py` and the C++ files belong to Part 1.

Tools: .NET 10, Python standard library, Multipass. Claude (Anthropic) was used as a coding and writing assistant.
