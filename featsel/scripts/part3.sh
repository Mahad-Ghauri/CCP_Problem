#!/bin/bash
# Part 3 experiments: master on this computer, workers on 1, 2, 3 nodes (VMs fs1..fs3, 2 threads each).
set -euo pipefail
cd "$(dirname "$0")/.."; source scripts/cluster.sh
REPS=${REPS:-5}; CSV=results/part3.csv; BCSV=results/part3_baseline.csv; TMP=$(mktemp -d); trap 'cp $TMP/log results/part3_master.log 2>/dev/null; stopall; rm -r "$TMP"' EXIT
MASK=200203defe; ROWS=$(($(vm fs1 stat -c %s D2.bin) / 161))
rm -f $CSV $BCSV
same() { cmp $TMP/out $1 || { echo "MISMATCH against $1"; exit 1; }; }
# Every repetition runs the baseline and 1, 2, 3 nodes one after the other, so slow changes of the host hit all of them alike.
quiet  # defined in cluster.sh: waits until other programs on the host are idle
base() { vm fs1 "./FeatSel $* --csv base.csv --out out.txt" >/dev/null 2>&1; get fs1 out.txt $TMP/out; }
vm fs1 rm -f base.csv
for r in $(seq $REPS); do
  echo "== sequential baseline, repetition $r $(date +%T)"; stopall; quiet
  base ga W5k.csv 1 100 50 --kernel scalar --tag strong; [ $r = 1 ] && cp $TMP/out results/ref_ga100.txt; same results/ref_ga100.txt
  base ga W5k.csv 1 100 50 --kernel simd --tag strong; same results/ref_ga100.txt
  base bulk W5k.csv $MASK D2.bin $ROWS --kernel simd --tag bulk; [ $r = 1 ] && cp $TMP/out results/ref_bulk.txt; same results/ref_bulk.txt
  get fs1 base.csv $BCSV
  for n in 1 2 3; do
    stopall; quiet; start $(echo fs1 fs2 fs3 | cut -d' ' -f1-$n); D="--listen $PORT --nodes $n --csv $CSV --out $TMP/out"
    echo "== $n node(s), repetition $r $(date +%T)"
    for k in scalar simd; do $B ga W5k.csv 1 100 50 --kernel $k --tag strong $D >/dev/null 2>>$TMP/log; same results/ref_ga100.txt; done
    $B bulk W5k.csv $MASK none $ROWS --remote 1 --kernel simd --tag bulk $D >/dev/null 2>>$TMP/log; same results/ref_bulk.txt
    $B bulk W5k.csv $MASK none $((ROWS / 3 * n)) --remote 1 --kernel simd --tag weak $D >/dev/null 2>>$TMP/log
    $B ga W5k.csv 1 $((100 * n)) 50 --kernel simd --tag weakga $D >/dev/null 2>>$TMP/log
  done
done
cp $TMP/log results/part3_master.log
echo "all outputs identical to the sequential runs; timings in $CSV"
