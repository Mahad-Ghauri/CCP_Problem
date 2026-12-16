# Helper functions for distributed runs on the VMs (sourced by part3.sh and demo.sh).
B=FeatSel/bin/out/FeatSel; PORT=${PORT:-5050}
HOSTIP=$(multipass exec fs1 -- ip route show default | awk '{print $3}')    # the master runs on the VM host
start() { for v in "$@"; do multipass exec $v -- bash -c "nohup ./FeatSel worker W5k.csv $HOSTIP $PORT --threads 2 --name $v --bulk D2.bin --stay 1 --retry 1e9 > worker.log 2>&1 < /dev/null &"; done; }
stopall() { for v in fs1 fs2 fs3; do multipass exec $v -- bash -c 'pkill -CONT -x FeatSel; pkill -9 -x FeatSel; true'; done; }
waitlog() { for _ in $(seq 6000); do grep -q "$1" "$2" && return 0; sleep 0.05; done; echo "timeout waiting for $1" >&2; return 1; }
