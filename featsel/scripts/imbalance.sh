#!/bin/bash
# Load imbalance, before and after: 200 masks of 1 to 40 features in size order, 6 threads. -> results/imbalance.csv
set -euo pipefail
cd "$(dirname "$0")/.."; B=FeatSel/bin/out/FeatSel; CSV=results/imbalance.csv; rm -f $CSV; T=$(mktemp -d); trap 'rm -r "$T"' EXIT
$B sweep W5k.csv --out $T/ref >/dev/null 2>&1
for r in $(seq ${REPS:-5}); do for s in static guided dynamic lpt parfor; do
  $B sweep W5k.csv --threads 6 --sched $s --csv $CSV --tag imbalance --out $T/out >/dev/null 2>&1; cmp $T/ref $T/out
done; done
