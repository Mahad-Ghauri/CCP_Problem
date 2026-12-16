#!/bin/bash
# Search quality: GA vs greedy vs random search, hold-out vs cross-validation scoring, penalty, and the 20-feature full search.
set -euo pipefail
cd "$(dirname "$0")/.."
B=FeatSel/bin/out/FeatSel; O=results/quality.txt; A="--kernel simd --threads ${T:-6}"; : > $O
q() { echo "# $*" >> $O; $B "$@" $A 2>/dev/null | grep -v '^[0-9g][0-9e]*[n,]' >> $O; }
for sc in holdout cv; do
  q greedy W5k.csv --score $sc
  for s in 1 2 3 4 5; do q ga W5k.csv $s 100 50 --score $sc; q random W5k.csv $s 3700 --score $sc; done
done
for l in 0 0.01 0.05; do q ga W5k.csv 1 100 50 --lambda $l; done
SUB=7FE003FF    # x1..x10 and x22..x31
for s in 1 2 3 4 5; do q ga W5k.csv $s 100 50 --allow $SUB; done
q exhaust W5k.csv $SUB
cat $O
