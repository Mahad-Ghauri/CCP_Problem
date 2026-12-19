#!/bin/bash
# Live demo: 3 nodes, worker fs2 is killed at generation 15; the output must equal the sequential reference.
set -euo pipefail
cd "$(dirname "$0")/.."; source scripts/cluster.sh
TMP=$(mktemp -d); trap 'stopall; rm -r "$TMP"' EXIT
stopall; start fs1 fs2 fs3
$B ga W5k.csv 1 100 50 --kernel ${KERNEL:-scalar} --listen $PORT --nodes 3 --out $TMP/out > /dev/null 2> $TMP/log & P=$!
tail -f $TMP/log & TP=$!
waitlog 'GEN 15$' $TMP/log; echo "######## killing worker fs2 (kill -9) ########"; vm fs2 pkill -9 -x FeatSel
wait $P; kill $TP; wait $TP 2>/dev/null || true; tail -2 $TMP/out
cmp $TMP/out results/ref_W5k.txt && echo "RESULT IS IDENTICAL TO THE SEQUENTIAL RUN"
