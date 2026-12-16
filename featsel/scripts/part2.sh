#!/bin/bash
# Part 2 experiments on one computer. Every setting runs REPS times; repetitions are interleaved so that a slow
# period of the laptop does not hit one setting only. Output: results/part2.csv and result files compared with diff.
set -euo pipefail
cd "$(dirname "$0")/.."
REPS=${REPS:-5}; CSV=results/part2.csv; TMP=$(mktemp -d); trap 'rm -r "$TMP"' EXIT
dotnet build FeatSel -c Release -o FeatSel/bin/out | tail -3 | head -1
B=FeatSel/bin/out/FeatSel
mkdir -p results; rm -f $CSV
$B test > results/tests.txt 2>/dev/null || { cat results/tests.txt; exit 1; }
[ -f $TMP/W2500.csv ] || $B gen 2500 42 $TMP/W2500.csv; $B gen 10000 42 $TMP/W10k.csv
run() { # tag data args...
  local tag=$1 data=$2; shift 2
  $B ga $data 1 100 50 --csv $CSV --tag $tag --out $TMP/out "$@" >/dev/null 2>&1
  local ref=results/ref_$(basename $data .csv).txt          # written by the first (sequential) run
  [ -f $ref ] || cp $TMP/out $ref
  cmp $TMP/out $ref || { echo "MISMATCH: $tag $*"; exit 1; }
}
rm -f results/ref_*.txt
for r in $(seq $REPS); do
  echo "== repetition $r $(date +%T)"
  for t in 1 2 4 6 8 12; do run threads W5k.csv --threads $t --kernel scalar; done
  for t in 1 2 4 6 8 12; do run threads W5k.csv --threads $t --kernel simd; done
  for s in static dynamic guided lpt parfor; do run sched W5k.csv --threads 6 --sched $s --kernel scalar; done
  for t in 1 6; do run size2500 $TMP/W2500.csv --threads $t --kernel simd; run size10000 $TMP/W10k.csv --threads $t --kernel simd; done
done
echo "all outputs identical to the sequential run; timings in $CSV"
