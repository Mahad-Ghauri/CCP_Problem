#!/bin/bash
# Fault-tolerance experiments on 3 nodes with 300 masks per generation. Each scenario must give the fault-free output.
set -euo pipefail
cd "$(dirname "$0")/.."; source scripts/cluster.sh
REPS=${REPS:-5}; OUT=results/faults.csv; TMP=$(mktemp -d); trap 'stopall; rm -r "$TMP"' EXIT
echo "scenario,run,total_ms,detect_ms,requeued,same_output" > $OUT; : > results/faults_master.log
offset() { # clock of VM $1 minus our clock, in ms
  python3 - "$1" <<'P'
import subprocess,sys,time
best=None
for _ in range(5):
    a=time.time(); v=int(subprocess.check_output(['multipass','exec',sys.argv[1],'--','date','+%s%3N'])); b=time.time()
    if best is None or b-a<best[0]: best=(b-a, v-(a+b)/2*1000)
print(round(best[1]))
P
}
for r in $(seq $REPS); do for sc in none kill freeze kill2 master; do
  stopall; start fs1 fs2 fs3; L=$TMP/log; : > $L; rm -f $TMP/ck $TMP/out
  go() { $B ga W5k.csv 1 300 50 --kernel simd --listen $PORT --nodes 3 --ckpt $TMP/ck --out $TMP/out --csv $TMP/csv > /dev/null 2>> $L; }
  OFF=$(offset fs2); rm -f $TMP/csv; T0=$(python3 -c 'import time;print(int(time.time()*1000))')
  go & P=$!; det=0
  hit() { multipass exec $1 -- bash -c "date +%s%3N; pkill -$2 -x FeatSel"; }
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
  echo "$sc,$r,$((Z - A)),$det,$(grep DEAD $L | sed -E 's/.*requeued ([0-9]+).*/\1/' | paste -sd+ - | sed 's/^$/0/' | bc),$ok" | tee -a $OUT
  { echo "### $sc run $r"; cat $L; } >> results/faults_master.log
done; done
