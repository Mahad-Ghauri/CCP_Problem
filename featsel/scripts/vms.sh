#!/bin/bash
# Creates (or removes) the three worker VMs and installs the program and data on them.
#   scripts/vms.sh up      create fs1 fs2 fs3 (2 cores, 2 GB each), copy program + data, generate the 10M-record file
#   scripts/vms.sh deploy  copy a new build only
#   scripts/vms.sh down    delete the three VMs
set -euo pipefail
cd "$(dirname "$0")/.."
VMS="fs1 fs2 fs3"
BULK_ROWS=${BULK_ROWS:-10000000}
deploy() {
  dotnet publish FeatSel -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true -o build/linux | tail -1
  for v in $VMS; do
    multipass exec $v -- pkill -x FeatSel || true
    multipass transfer build/linux/FeatSel W5k.csv $v:/home/ubuntu/
    multipass exec $v -- chmod +x FeatSel
  done
}
case "${1:-}" in
  up)
    for v in $VMS; do multipass info $v >/dev/null 2>&1 || multipass launch "${IMAGE:-26.04}" --name $v --cpus 2 --memory 2G --disk 8G; done
    deploy
    for v in $VMS; do   # same seed on every node, so every node builds the same file
      multipass exec $v -- bash -c "test -s D2.bin || ./FeatSel genbig $BULK_ROWS 2026 D2.bin --threads 2"
      multipass exec $v -- sha256sum D2.bin
    done ;;
  deploy) deploy ;;
  down) multipass delete --purge $VMS ;;
  *) sed -n 2,5p "$0"; exit 1 ;;
esac
