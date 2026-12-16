# Changes from the Part 1 design

The brief allows changes when they are recorded with reasons. Measured evidence is in `results/summary.md`.

| Part 1 design | Now | Reason |
|---|---|---|
| A worker takes 4 masks, scores them, `Join()`s, then asks again | A worker holds up to (threads + 2) tasks; each result frees a place. Messages still carry at most 4 tasks | With 6 threads and 4 masks, two threads would always be idle, and every batch would have its own barrier |
| Six threads share one `Interlocked` counter in the worker | Counter kept for one-computer runs; a worker's threads take tasks from a local blocking queue | Tasks now arrive continuously, so there is no fixed array to index |
| Four message kinds | Added WELCOME, PING/PONG and BYE | Settings must match on all nodes; PING measures latency and bandwidth and lets a worker notice a dead master |
| Under 1 KB per generation | More: every task also carries an id, kind and range, and every result carries timings | Needed to measure compute and communication time separately |
| Scalar kernel only | Added a SIMD kernel (`--kernel simd`) with bit-identical results | Faster on every core; the scalar kernel stays the baseline for comparison with Part 1 |
| Full search scores every mask separately | Depth-first search that reuses the parent's distances | One feature addition per mask instead of up to 20 |
| No stage with 10 million records | Added `bulk`: the chosen mask classifies a 10-million-record file (1.61 GB) on all nodes | The brief asks for 1 GB or 10 million records |
| Slow worker: not handled unless it dies | A task much slower than normal is also given to an idle worker; first result wins | One straggler would hold up the whole generation |
