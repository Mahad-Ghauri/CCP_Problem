# CCP Part 1 - Parallel feature selection (problem idea 5), C# version

Every number in the Part 1 report comes from these files. Language: **C# (.NET 10)**.
Multithreading uses `System.Threading.Thread`, `Interlocked.Increment` and `Join()`.
Measured on an Intel Core i9-8950HK (6 physical cores, 12 hardware threads), macOS 15.8.

```sh
cd FeatSel && dotnet build -c Release -o bin/out && cd ..
B=FeatSel/bin/out/FeatSel

$B gen    5000 42 W5k.csv                 # D1: Breiman waveform v2, 40 features (x22-x40 noise)
$B base   W5k.csv                         # baselines: all 40, x1-x21
$B costk  W5k.csv > cs_results/cost_k.csv # evaluation time vs k
$B greedy W5k.csv                         # greedy forward selection  -> cs_results/greedy.out/.err
$B ga     W5k.csv <seed> 100 50 1         # sequential GA (1 thread)  -> cs_results/ga_seed*.out/.err
$B ga     W5k.csv 1 100 50 <threads>      # multithreaded GA          -> cs_results/timing_threads.csv
python3 model.py                          # Amdahl / Gustafson / comm model -> cs_results/model.json
python3 -I report/diagrams.py             # black-and-white figures (SVG)
```

Files:
- `FeatSel/Program.cs` - the whole prototype (generator, kNN, GA, greedy, threaded evaluation).
- `cs_results/` - all measured outputs used in the report.
- `report/build_report.py` - builds `CCP_Part1_Design_Report.docx` (python-docx).

Older C++/OpenMP files (`fs_seq.cpp`, `gen_waveform.cpp`, the `*.out/*.err` files in this folder) are the
first prototype and are no longer used by the report. Values marked "assumed" in the report (latency,
bandwidth) are measured in Part 3.
