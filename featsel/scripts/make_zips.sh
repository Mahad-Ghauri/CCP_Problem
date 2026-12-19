#!/bin/bash
# Builds the two submission files in submission/. Commit everything first: Part 3 contains the Git history (git bundle).
set -euo pipefail
cd "$(dirname "$0")/.."; ROOT=$(git rev-parse --show-toplevel); OUT=$ROOT/submission; R=233523_233539_233559
[ -z "$(git status --porcelain -- "$ROOT")" ] || echo "WARNING: uncommitted changes; the Git history in the Part 3 ZIP will not contain them"
mkdir -p "$OUT"; T=$(mktemp -d); trap 'rm -rf "$T"' EXIT
code() { rsync -a --exclude bin --exclude obj --exclude build --exclude '*.bin' --exclude '*.ckpt' --exclude __pycache__ --exclude .DS_Store --exclude /report --exclude /LAB_SESSION.md --exclude /scripts/lab.sh --exclude '/results/lab*' --exclude /fs_seq --exclude /fs_omp --exclude /gen_waveform "$@" ./ "$D/featsel/"; }
D=$T/CCP_Part2_$R; mkdir -p "$D"
code --exclude '/results/part3*' --exclude '/results/faults*' --exclude /results/discarded --exclude '/scripts/part3.sh' --exclude '/scripts/faults.sh' --exclude '/scripts/demo.sh'
cp report/CCP_Part2_Progress_Report.pdf "$D/"
D=$T/CCP_Part3_$R; mkdir -p "$D"; code
mkdir "$D/featsel/report"; cp report/{report_lib.py,build_part2.py,build_part3.py,build_report.py,au_logo.png} "$D/featsel/report/"
cp report/{CCP_Part3_Final_Report,CCP_Contribution_Statement}.pdf "$D/"; git bundle create -q "$D/git_history.bundle" HEAD main
for n in 2 3; do rm -f "$OUT/CCP_Part${n}_$R.zip"; (cd "$T" && zip -qr "$OUT/CCP_Part${n}_$R.zip" "CCP_Part${n}_$R"); done
ls -lh "$OUT"
