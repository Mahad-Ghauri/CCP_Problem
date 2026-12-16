# Measured results

Made by scripts/analyze.py from the CSV files in this folder. Times are medians.

## Threads on one computer, scalar kernel (6 physical cores)

| threads | runs | median s | range s | speedup | efficiency | Karp-Flatt | idle % | core compute s |
|---|---|---|---|---|---|---|---|---|
| 1 | 2 | 100.28 | 97.6 to 103.0 | 1.00 | 100% | - | 0.0 | 100.3 |
| 2 | 2 | 51.16 | 51.1 to 51.3 | 1.96 | 98% | 0.020 | 0.6 | 101.7 |
| 4 | 2 | 29.32 | 29.3 to 29.3 | 3.42 | 86% | 0.056 | 1.6 | 115.4 |
| 6 | 2 | 22.37 | 22.4 to 22.4 | 4.48 | 75% | 0.068 | 2.5 | 130.9 |
| 8 | 2 | 22.94 | 22.6 to 23.2 | 4.37 | 55% | 0.119 | 3.0 | 177.9 |
| 12 | 2 | 23.09 | 22.9 to 23.3 | 4.34 | 36% | 0.160 | 3.5 | 267.0 |

## Threads on one computer, simd kernel (6 physical cores)

| threads | runs | median s | range s | speedup | efficiency | Karp-Flatt | idle % | core compute s |
|---|---|---|---|---|---|---|---|---|
| 1 | 2 | 24.24 | 22.8 to 25.7 | 1.00 | 100% | - | 0.0 | 24.2 |
| 2 | 2 | 12.82 | 11.7 to 13.9 | 1.89 | 95% | 0.058 | 0.6 | 25.4 |
| 4 | 2 | 6.73 | 6.6 to 6.8 | 3.60 | 90% | 0.037 | 2.1 | 26.3 |
| 6 | 2 | 5.43 | 5.3 to 5.6 | 4.47 | 74% | 0.069 | 3.5 | 31.3 |
| 8 | 2 | 5.05 | 5.0 to 5.1 | 4.80 | 60% | 0.095 | 4.2 | 38.6 |
| 12 | 2 | 4.70 | 4.6 to 4.8 | 5.16 | 43% | 0.121 | 5.7 | 53.0 |

## Schedules, 6 threads, scalar kernel

| schedule | runs | median s | range s | idle % (barrier wait) |
|---|---|---|---|---|
| static | 2 | 24.31 | 22.8 to 25.8 | 5.3 |
| dynamic | 2 | 24.22 | 22.9 to 25.5 | 3.8 |
| guided | 2 | 24.07 | 23.2 to 25.0 | 3.7 |
| lpt | 2 | 23.63 | 22.8 to 24.4 | 2.3 |
| parfor | 2 | 24.91 | 24.6 to 25.2 | 11.8 |

## Input size, SIMD kernel

| rows | 1 thread s | 6 threads s | speedup |
|---|---|---|---|
| 2500 | 9.14 | 1.75 | 5.23 |
| 5000 | 24.24 | 5.43 | 4.47 |
| 10000 | 91.98 | 21.53 | 4.27 |
