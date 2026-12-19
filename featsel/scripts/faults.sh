#!/bin/bash
# Fault-tolerance experiments on 3 nodes with 300 masks per generation. Each scenario must give the fault-free output.
set -euo pipefail
cd "$(dirname "$0")/.."; source scripts/cluster.sh
REPS=${REPS:-5}; OUT=results/faults.csv; TMP=$(mktemp -d); trap 'stopall; rm -r "$TMP"' EXIT
echo "scenario,run,total_ms,detect_ms,requeued,same_output" > $OUT; : > results/faults_master.log
now() { python3 -c 'import time;print(int(time.time()*1000))'; }
offset() { # clock of VM $1 minus our clock, in ms; the try with the shortest round trip wins
  local best=999999 o=0 a v b
  for _ in 1 2 3 4 5; do a=$(now); v=$(vm $1 date +%s%3N); b=$(now); if [ $((b - a)) -lt $best ]; then best=$((b - a)); o=$((v - (a + b) / 2)); fi; done
  echo $o
}
for r in $(seq $REPS); do for sc in none kill freeze kill2 master; do
  stopall; quiet >&2; start fs1 fs2 fs3; L=$TMP/log; : > $L; rm -f $TMP/ck $TMP/out
  go() { $B ga W5k.csv 1 300 50 --kernel simd --listen $PORT --nodes 3 --ckpt $TMP/ck --out $TMP/out --csv $TMP/csv > /dev/null 2>> $L; }
  OFF=$(offset fs2); rm -f $TMP/csv; echo "== $sc, run $r $(date +%T)" >&2
  go & P=$!; det=0
  hit() { vm $1 "date +%s%3N; pkill -$2 -x FeatSel"; }
  if [ $sc != none ]; then waitlog 'GEN 25$' $L; fi
  case $sc in
    kill|kill2) K=$(hit fs2 KILL) ;;
    freeze) K=$(hit fs2 STOP) ;;        # process still exists and TCP stays open: only the heartbeat can notice
    master) pkill -9 -P $P -x FeatSel || true; wait $P 2>/dev/null || true; K=0; go & P=$! ;;
  esac
  if [ $sc = kill2 ]; then waitlog 'GEN 40$' $L; hit fs3 KILL >/dev/null; fi
  wait $P
  case $sc in kill|kill2|freeze) D=$(grep -m1 DEAD $L | cut -d' ' -f1); det=$((D - (K - OFF))) ;; esac
  if [ $sc = none ] && [ $r = 1 ]; then cp $TMP/out results/ref_ga300.txt; fi
  ok=no; cmp -s $TMP/out results/ref_ga300.txt && ok=yes
  # search time from the first GEN line to the end of the last generation; includes detection, redo and master restart
  A=$(grep -m1 'GEN 0$' $L | cut -d' ' -f1); Z=$(grep NODE $L | tail -1 | cut -d' ' -f1)
  echo "$sc,$r,$((Z - A)),$det,$(awk '/DEAD/ {for (i = 1; i < NF; i++) if ($i == "requeued") q += $(i + 1)} END {print q + 0}' $L),$ok" | tee -a $OUT
  { echo "### $sc run $r"; cat $L; } >> results/faults_master.log
done; done
