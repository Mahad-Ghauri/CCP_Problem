::: {custom-style="Title"}
Air University, Islamabad
:::

::: {custom-style="Subtitle"}
Parallel and Distributed Computing (CS-426), BSCS-VII

Complex Computing Problem (CCP)

**Parallel Search for an Optimal Feature Subset for Machine Learning**

Part 1: Problem Analysis and Design Report

Problem idea 5: Optimal feature selection

Submitted by

Mahad 233523

Mahateer 233539

Wajahat 233559

Instructor: Malik Kashif
:::

```{=openxml}
<w:p><w:r><w:br w:type="page"/></w:r></w:p>
```

# 1. Overview

## 1.1 What problem are we solving?

We have a classification dataset with 40 features. Some features help, some repeat others, and some are only noise. We need a **subset of features** that gives high accuracy on new data while keeping the number of features small. A subset is a 40-bit mask: bit *j* = 1 means feature *j* is used. Scoring one mask means training a classifier on those features and measuring its accuracy on validation data. There are 2^40^ = 1,099,511,627,776 masks. At our measured 11 ms per evaluation (Section 3), checking every mask would take about **380 years on one core**. So we search with heuristics (a genetic algorithm and greedy selection), and use parallel and distributed computing to make those searches fast enough to run many times.

* **Input.** A labelled table: class label (3 classes) and 40 numeric features.
* **Output.** The best mask found, the number of selected features *k*, validation accuracy, fitness, test accuracy (computed once, at the end), number of evaluations and run time.
* **Fitness.** fitness(mask) = validation accuracy − λ · k / 40, with λ = 0.02. The empty mask gets fitness −1.
* **Classifier.** k-nearest neighbours (k = 5, Euclidean, deterministic tie-breaking): no training step, no randomness, the same answer on every machine.

## 1.2 Why this problem

Each evaluation is independent, so the core work parallelises well. The search around it does not: (1) a genetic algorithm (GA) must wait for all evaluations of one generation before it can build the next, which is a **barrier**; (2) the cost of one evaluation grows with *k*, from 3.4 ms to 20.2 ms, so tasks are **uneven**; (3) duplicate masks are served from a cache, so each generation has fewer new tasks (100 at the start, about 40 at the end), which leaves cores idle; (4) the search result must stay **exactly the same** when a worker crashes.

## 1.3 Where each Part 1 task is answered

Dataset, problem and assumptions: Sections 1–2. Targets: 2.3. Prototype and profiling: 3. Decomposition, mapping, communication, synchronisation and load balance: 4. Failure model and recovery: 5. Design comparison: 6. Amdahl, Gustafson and communication model: 7. Test plan, experiments and division of work: 8.

## 1.4 Key words used in this report

| Word | Plain meaning |
|---|---|
| Mask | A 40-bit number; bit *j* = 1 means feature *j* is selected. |
| Evaluation | Scoring one mask: kNN over the validation set using only the selected features. |
| Fitness cache | A table from mask to its correct count, so a mask is never evaluated twice. |
| Barrier | A point where all workers must finish before anyone continues. |
| Karp-Flatt (*e*) | Serial fraction worked out from a measured speedup: *e* = (1/S − 1/p) / (1 − 1/p). |

# 2. Dataset, assumptions and targets

## 2.1 Dataset

We use **Breiman's waveform data, version 2** [1], the dataset behind the UCI "Waveform Database Generator (Version 2)". It has 3 classes and **exactly 40 features**. Features x1–x21 are noisy mixtures of two triangular waves; **features x22–x40 are pure Gaussian noise** by design. This gives us a known ground truth: a good search should keep mostly x1–x21 and drop x22–x40. Our generator (gen_waveform.cpp) uses a fixed, portable RNG, so every node rebuilds the same data from (rows, seed).

* **D1 (main):** 5,000 rows, seed 42, 1.48 MB CSV. Split once, stratified by class, with a fixed seed (7): 60% train (2,998 rows), 20% validation (1,001), 20% test (1,001). Features are standardised using training-set means and standard deviations only.
* **Scaling the work.** For this problem the work is set by the size of the search (population × generations, or the size of an exhaustive slice), not by the size of the file. Weak scaling therefore grows the population with the number of nodes (Section 8). The 1 GB / 10 million-record rule in the brief does not fit this problem idea. We will confirm this with the instructor at the design review. The generator can produce larger files if a larger dataset is required.

## 2.2 Assumptions

* **The test set is never used during the search**; it is used once, on the final mask and the baselines. Every compared run uses the same split, classifier, λ and seeds.
* All nodes run the same binary (same compiler flags), so an evaluation returns the same integer correct count everywhere.
* Lab PCs on a LAN of 100 Mbit/s or more. The master does not fail during a run (checkpoint and restart covers it, Section 5).

## 2.3 Measurable targets

| ID | Target | How measured |
|---|---|---|
| T1 Correctness | The parallel and distributed GA returns **exactly the same best mask, fitness and per-generation trace** as the sequential GA for the same seed | diff of output files, seeds 1–5 |
| T2 Node speedup | ≥ 4.0× with 6 threads on one 6-core node (probe already reaches 4.33×) | median of 5 runs |
| T3 Strong scaling | ≥ 8× on 3 nodes × 6 cores for D1, pop 100, 50 generations (model predicts 9.1×) | median of 5 runs |
| T4 Weak scaling | Efficiency ≥ 70% when the population grows by 100 per node | time per generation |
| T5 Time | One GA run (pop 100, 50 gens) in ≤ 6 s on 3 nodes (sequential: 37.4 s) | wall clock |
| T6 Recovery | After a worker is killed: same output as T1, detection ≤ 2 s, total overhead ≤ 10% of the run | kill −9 during generation 25 |
| T7 Search quality | GA fitness ≥ greedy fitness; within 0.005 of the true optimum on a 20-feature exhaustive slice | report fitness, *k*, test accuracy |

# 3. Sequential prototype and profiling

## 3.1 Prototype and platform

fs_seq.cpp (C++17, about 260 lines) loads the data, splits and standardises it, and runs one of four modes: the GA, greedy forward selection, the baselines, and a cost-versus-*k* probe. Platform: Intel Core i9-8950HK (**6 physical cores, 12 hardware threads**), macOS 15.8, Apple clang 17, -O2. GA settings: population 100, 50 generations, tournament of 3, uniform crossover (p = 0.9), bit-flip mutation (rate 1/40), and the best 2 kept each generation.

| Phase (GA, seed 1, D1) | Time (ms) | Share |
|---|---|---|
| Load, split, standardise | 13.0 | 0.03% |
| **Fitness evaluations (3,385 kNN runs)** | **37,398.6** | **99.95%** |
| GA operators (sort, selection, crossover, mutation) | 1.2 | < 0.01% |
| Cache look-ups and other | 5.0 | 0.01% |
| Total | 37,417.8 | 100% |

The serial work (everything except evaluations) is 19.5 ms, so the **serial fraction is f ≈ 0.0005**. Across 5 seeds a GA run took 37.4–50.1 s and needed 3,385–4,180 new evaluations; the cache handled 920–1,716 repeated masks.

## 3.2 Hotspots

**The single hotspot is the distance loop in knn_correct.** For every validation row it adds (x~train~ − x~val~)^2^ over the selected features for all 2,998 training rows, then keeps the 5 nearest. Data is stored by column, so the loop reads memory in order and vectorises: about 3.0 million multiply-adds per selected feature.

## 3.3 Uneven work: cost depends on *k*

We timed one evaluation for every *k* from 1 to 40 (median of 5). A straight-line fit gives **t(k) = 2.93 + 0.437·k ms** (3.4 ms at k = 1, 20.2 ms at k = 40). Tasks therefore differ in cost by up to 6×. The GA also produces fewer new masks over time (100 in generation 0, 36–50 in the last 10 generations) because the cache removes repeats. With 18 cores and 40 uneven tasks, the barrier at the end of each generation causes idle time. This is the main load-balancing problem.

## 3.4 Search results and a validation warning

| Method | k | Val. acc. | Fitness | Test acc. | Evaluations | Time |
|---|---|---|---|---|---|---|
| All 40 features | 40 | 0.799 | 0.779 | 0.779 | 1 | – |
| x1–x21 (known signal) | 21 | 0.820 | 0.810 | 0.823 | 1 | – |
| Greedy forward selection | 12 | 0.842 | 0.836 | 0.822 | 442 | 3.0 s |
| GA, 5 seeds (range) | 14–17 | 0.858–0.861 | 0.850–0.854 | 0.803–0.821 | 3,385–4,180 | 37–50 s |

The GA beats greedy on validation fitness in every run. Its masks contain 13–15 signal features and 1–2 noise features (x38 appears in all 5). **Test accuracy is about 5 points lower than validation accuracy.** The GA tunes itself to the 1,001 validation rows. This is a real finding, so we add a second fitness option: **F2 = mean accuracy over 5 fixed cross-validation folds of the 80% train+validation part** (folds fixed by seed, so every run uses the same split; the test set is still untouched). F2 should cost about 4.3× more per evaluation (5 folds of 800 × 3,200 rows instead of 1,001 × 2,998). That extra cost is an extra reason to parallelise. Part 2 will measure F2 and choose between F1 and F2 using the validation–test gap.

## 3.5 Correctness evidence

A quick OpenMP version (Section 6, probe) evaluates each generation's new masks in parallel and fills the cache in mask order. With 1, 2, 4, 6, 8 and 12 threads it printed **the same best mask, fitness and all 51 per-generation lines** as the sequential program (checked with diff). The baseline rows in 3.4 also behave as expected: dropping the 19 noise features raises test accuracy from 0.779 to 0.823.

# 4. Design

## 4.1 Architecture

![Figure 1. Master–worker design: one master runs the GA; 3 worker nodes evaluate masks with 6 OpenMP threads each.](arch.png){width=5.6in}

The **master** owns all search state: the population, the RNG, the fitness cache and the task queue. **Worker nodes** only evaluate masks. They build the training and validation data themselves from (rows, seed), so the dataset is never sent over the network. Communication uses plain TCP sockets, not MPI, because a standard MPI job aborts when one process dies (Section 5).

## 4.2 Decomposition and mapping

* **Decomposition: task decomposition over masks.** One task = one uncached mask of the current generation. Tasks share nothing and write one integer each.
* **Inside a node:** a receiver thread puts masks in a local queue; an OpenMP parallel for with schedule(dynamic, 1) spreads them over 6 threads (one per physical core). Each thread has its own distance buffer, so there is no shared write and no false sharing in the hotspot.
* **Across nodes:** workers **pull** work in small batches (B = 4 masks) rather than receiving a fixed share. Fast nodes simply take more.
* **Master:** runs the GA operators (1.2 ms per run) and the cache. It does no evaluations itself, so it stays responsive to heartbeats.

## 4.3 Load balance and synchronisation

* **Longest task first.** The master sorts each generation's new masks by predicted cost t(k) = 2.93 + 0.437·k, largest first (LPT order), so the 20 ms tasks do not end up last and alone.
* **Dynamic pull** absorbs the 6× cost spread and any difference in machine speed.
* **One barrier per generation.** The master waits until every new mask of generation *g* has a result, then builds generation *g*+1. This barrier is required: selection needs all the fitness values. It is the main limit on speedup, and the model in Section 7 includes it.
* **Determinism.** Only the master uses random numbers, and it uses them only between barriers. The order in which results arrive therefore cannot change the search, which gives target T1.

## 4.4 Communication

| Message | Size | When |
|---|---|---|
| Hello: dataset (rows, seed), λ, fitness type | ~32 B | once per worker |
| Task batch: generation, up to 4 masks | 4 + 8·B B | per request |
| Results: (mask, correct count) | 12 B per mask | per batch |
| Heartbeat | 8 B | every 0.5 s |

A generation with about 70 new masks moves under 1 KB. The cost is dominated by **latency, not bandwidth**: about 3 ms per generation on 3 nodes (model, Section 7), against about 57 ms of compute per generation at 18 cores. Batching keeps the number of round trips low.

# 5. Fault tolerance

## 5.1 Failure model and detection

* **Covered:** crash-stop of a worker process or a whole worker node (kill −9, power off, cable pulled). A worker that cannot be reached is treated as crashed.
* **Not covered:** wrong results from a worker (Byzantine faults). Master failure is covered only by checkpoint and restart, not live.
* **Detection:** a worker sends a heartbeat every 0.5 s. The master declares it dead after **3 missed heartbeats (1.5 s)**, or immediately when the TCP connection resets.

## 5.2 Recovery and consistency

* The master keeps the list of masks sent to each worker and not yet answered. When a worker dies, **those masks go back to the front of the queue** and the other workers pull them. No other work is lost.
* **Evaluations are pure functions of the mask.** If a "dead" worker comes back and sends a late result, the result is identical to the re-run one; the master keeps the first and ignores the second. Repeating a task is therefore always safe.
* **Consistency:** the GA moves to the next generation only when every mask in the generation has a result, and only the master changes state. A crash can delay a generation but cannot change it, so the output stays bit-identical (T1, T6).
* **Master checkpoint:** after each generation the master writes the population, the RNG state and the cache to a file (about 60 KB at 4,000 entries) and renames it into place atomically. After a restart it continues from the last complete generation, with identical results.
* **Expected overhead:** 1.5 s detection + re-running at most one batch (4 × 20 ms) ≈ 1.6 s, plus slower generations afterwards with 12 cores instead of 18. For the predicted 4.1 s run this exceeds 10%, so **T6 is measured on the larger weak-scaling run (pop 300)**. The 10% limit is not realistic on a 4-second run.

# 6. Alternative designs

| | A: Master–worker GA (sockets + OpenMP) | B: Island-model GA (MPI) | C: Static split of the mask space |
|---|---|---|---|
| Idea | One GA; workers evaluate masks | 3 independent GAs; best masks swap every 5 generations | Give each node a fixed range of masks; exhaustive search |
| Same result as sequential? | **Yes, exactly** | No, it is a different search | Yes (but only feasible for ≤ ~20 features) |
| Barrier | Every generation (1 per 0.7 s seq.) | Only at migration | None |
| Load balance | Dynamic pull + LPT | Uneven: each island has its own cost mix | Static: ranges with large *k* are slower |
| Communication | ~1 KB per generation | ~200 B per migration | Final results only |
| Fault tolerance | Re-queue lost masks; output unchanged | An island is lost; MPI job aborts unless checkpointed | Re-run the lost range |
| Covers 2^40^? | Yes (heuristic) | Yes (heuristic) | No: 2^40^ × 11 ms ≈ 380 years |

**Decision: design A.** It is the only design that meets T1 (output exactly equal to the sequential baseline) for the 40-feature problem, and it recovers from a crash without changing the answer. Design B has less synchronisation but changes the search, so its answers can only be compared statistically; we will run it in Part 3 as a comparison if time allows. **Design C is kept as a ground-truth tool:** on a 20-feature slice (x1–x10 and x22–x31: 10 signal, 10 noise; 2^20^ = 1,048,576 masks), it finds the true optimum to check T7. Its expected sequential time is 2^20^ × t(10) ≈ 2^20^ × 7.3 ms ≈ 2.1 h; about 12 min on 18 cores.

# 7. Performance prediction

## 7.1 Measurements used

* Sequential GA (seed 1): T~1~ = 37.4 s, evaluations 99.95%, serial part 19.5 ms, so **f = 0.00052**. Mean evaluation 11.05 ms.
* OpenMP probe on one node (median of 3 runs each):

| Threads | 1 | 2 | 4 | 6 | 8 | 12 |
|---|---|---|---|---|---|---|
| Time (s) | 39.67 | 20.37 | 12.37 | 9.17 | 8.74 | 8.81 |
| Speedup | 1.00 | 1.95 | 3.21 | **4.33** | 4.54 | 4.50 |
| Karp-Flatt *e* | – | 0.027 | 0.082 | 0.077 | 0.109 | 0.151 |

![Figure 2. Measured speedup of the GA on one node.](speedup.png){width=3.4in}

Amdahl's law with f = 0.00052 alone would allow 5.98× on 6 cores. We measured 4.33× (efficiency 72%), and Karp-Flatt rises from 0.03 to 0.15. **The loss therefore comes from overhead, not from serial code:** the per-generation barrier with uneven tasks, and probably lower all-core turbo clock speed. Threads 7–12 are hyper-threads and add almost nothing, since the hotspot is a compute-bound vector loop. Part 2 will separate these causes.

## 7.2 Model

For each generation *g* with n~g~ new masks (taken from the real seed-1 trace), mean cost t̄ = 11.05 ms, maximum cost t~max~ = t(40) = 20.4 ms, nodes N and effective cores P~eff~ = P × 0.72 (node efficiency from the probe):

T~gen~(g) = n~g~·t̄ / P~eff~ + t~max~ (the last task finishes alone) + T~comm~, where T~comm~ = 2αN + 12·n~g~/β

with α = 0.5 ms and β = 100 Mbit/s (both assumed; measured by ping-pong in Part 3). T(P) = serial part + Σ~g~ T~gen~(g).

## 7.3 Predicted speedup

| Configuration | Amdahl (f only) | Gustafson (scaled) | **Our model** | Predicted time |
|---|---|---|---|---|
| 1 node × 6 cores | 5.98 | 6.00 | **3.85** (measured 4.33) | 9.7 s |
| 2 nodes × 6 cores | 11.93 | 11.99 | **6.81** | 5.5 s |
| 3 nodes × 6 cores | 17.84 | 17.99 | **9.12** | 4.1 s |

The model is slightly pessimistic on one node (3.85 against the measured 4.33), because it assumes the slowest task always finishes last; LPT ordering will reduce that. Communication is only about 3 ms of the about 57 ms per generation at 18 cores, so **the barrier, not the network, limits strong scaling**. Gustafson's law shows the fix: with a population of 100 per node, each generation has about 3× more tasks, the barrier matters less, and we predict weak-scaling efficiency above 70% (T4).

# 8. Test and experiment plan

## 8.1 Tests

| Test | Pass condition |
|---|---|
| Known answers: 6-row hand-made dataset with kNN results worked out by hand | exact correct counts |
| Masks x1–x21 and all 40 on D1 | val/test accuracies equal to Section 3.4 |
| Sequential GA vs OpenMP GA vs distributed GA, seeds 1–5 | identical output files (diff) |
| Kill one worker at generation 25 (and a second at generation 40) | identical output; detection time logged |
| Kill and restart the master from its checkpoint | identical output |
| 16-feature exhaustive slice, sequential vs parallel | same optimum mask |

## 8.2 Experiments (each repeated 5 times; median reported)

1. **Node level (Part 2):** 1, 2, 4, 6, 8 threads; static vs dynamic vs guided schedules; with and without LPT ordering; before/after fixing the main bottleneck (barrier idle time).
2. **Strong scaling (Part 3):** D1, pop 100, 50 generations on 1, 2 and 3 nodes × 6 threads; computation and communication time recorded separately.
3. **Weak scaling:** population 100 per node (100, 200, 300).
4. **Fault tolerance:** recovery overhead = (time with crash − time without) for 1 and 2 crashes.
5. **Search quality:** GA vs greedy vs random search with equal evaluation budgets; F1 vs F2 fitness (validation–test gap); λ ∈ {0, 0.01, 0.02, 0.05}; 20-feature exhaustive optimum.
6. Reported for every run: speedup, efficiency, Karp-Flatt, fitness, *k*, validation and test accuracy, evaluations, cache hits.

## 8.3 Division of work

| Member | Part 1 (redesign) | Part 2 (8–14 Dec) | Part 3 (15–21 Dec) |
|---|---|---|---|
| Mahad (233523) | Prototype, profiling, performance model | OpenMP evaluator, schedules, LPT, F2 fitness | Strong/weak scaling, Karp-Flatt, comparison with model |
| Mahateer (233539) | Architecture, failure model, design comparison | Socket protocol, master task queue | Heartbeats, re-queueing, checkpoint, live demo |
| Wajahat (233559) | Data generator, tests, report | Known-answer tests, experiment scripts, CSV and plots | Exhaustive slice (design C), quality experiments, final report |

**Change of topic.** Our first Part 1 report covered Domain C (server-log brute-force detection). The group has switched to problem idea 5. This report replaces the earlier one; the new design keeps the same tools (C++, OpenMP, TCP sockets) and the same team roles.

# Acknowledgements and references

We used Breiman's waveform generator [1] (re-implemented), OpenMP via libomp [4], Apple clang, Python (standard library only) for the model, and Claude (Anthropic) as a writing and coding assistant. All numbers come from the scripts in the submitted featsel folder.

[1] L. Breiman, J. Friedman, R. Olshen and C. Stone, *Classification and Regression Trees*. Wadsworth, 1984. Dataset: "Waveform Database Generator (Version 2)", UCI Machine Learning Repository, doi:10.24432/C56014.

[2] G. M. Amdahl, "Validity of the single processor approach to achieving large scale computing capabilities," *Proc. AFIPS Spring Joint Computer Conf.*, 1967, pp. 483–485.

[3] J. L. Gustafson, "Reevaluating Amdahl's law," *Commun. ACM*, vol. 31, no. 5, pp. 532–533, 1988.

[4] OpenMP Architecture Review Board, "OpenMP Application Programming Interface, Version 5.2," 2021.

[5] A. H. Karp and H. P. Flatt, "Measuring parallel processor performance," *Commun. ACM*, vol. 33, no. 5, pp. 539–543, 1990.

[6] I. Guyon and A. Elisseeff, "An introduction to variable and feature selection," *J. Mach. Learn. Res.*, vol. 3, pp. 1157–1182, 2003.

[7] E. Cantú-Paz, *Efficient and Accurate Parallel Genetic Algorithms*. Kluwer, 2000.
