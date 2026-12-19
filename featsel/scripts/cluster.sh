# Helper functions for distributed runs on the VMs (sourced by part3.sh, faults.sh and demo.sh).
# Commands go over SSH: "multipass exec" sometimes never returns, which stopped a whole test series.
B=FeatSel/bin/out/FeatSel; PORT=${PORT:-5050}; KEY=${KEY:-$HOME/.ssh/featsel_vms}
IPS=$(multipass list --format csv | awk -F, '$1 ~ /^fs[123]$/ {print $1"="$3}')
ip() { echo "$IPS" | sed -n "s/^$1=//p"; }
SSHO=(-i "$KEY" -o IdentitiesOnly=yes -o BatchMode=yes -o ConnectTimeout=10 -o ServerAliveInterval=5 -o StrictHostKeyChecking=no -o UserKnownHostsFile=/dev/null -o LogLevel=ERROR -o ControlMaster=auto -o ControlPath=/tmp/fs-%C -o ControlPersist=3600)
vm() { local v=$1; shift; ssh -n "${SSHO[@]}" ubuntu@$(ip $v) "$*"; }      # vm fs1 'command'
get() { scp -q "${SSHO[@]}" ubuntu@$(ip $1):$2 "$3"; }                      # get fs1 remote local
if [ ! -f "$KEY" ]; then ssh-keygen -q -t ed25519 -N '' -C featsel-vms -f "$KEY"; fi
for v in fs1 fs2 fs3; do vm $v true 2>/dev/null || multipass exec $v -- bash -c "echo '$(cat "$KEY.pub")' >> ~/.ssh/authorized_keys" < /dev/null; done
for v in fs1 fs2 fs3; do ssh -fnN "${SSHO[@]}" ubuntu@$(ip $v) > /dev/null 2>&1 || true; done   # one shared connection per VM
HOSTIP=$(vm fs1 "ip route show default" | awk '{print $3}')          # the master runs on the VM host
start() { for v in "$@"; do vm $v "nohup ./FeatSel worker W5k.csv $HOSTIP $PORT --threads 2 --name $v --bulk D2.bin --stay 1 --retry 1e9 > worker.log 2>&1 < /dev/null &"; done; }
stopall() { for v in fs1 fs2 fs3; do vm $v 'pkill -CONT -x FeatSel; pkill -9 -x FeatSel; true'; done; }
waitlog() { for _ in $(seq 6000); do grep -q "$1" "$2" && return 0; sleep 0.05; done; echo "timeout waiting for $1" >&2; return 1; }
if command -v caffeinate > /dev/null; then caffeinate -dimsu -w $$ > /dev/null 2>&1 & fi   # "user active": keeps macOS idle-time services paused
quiet() { # with all workers stopped: wait (at most 5 minutes) until the host CPU is at least 88% idle
  local i idle
  if command -v pmset > /dev/null && pmset -g batt | grep -q "'Battery Power'"; then   # a laptop on battery lowers its clock
    echo "POWER: on battery, waiting for the charger $(date +%T)"
    while pmset -g batt | grep -q "'Battery Power'"; do sleep 5; done; sleep 60; echo "POWER: charger connected $(date +%T)"
  fi
  for i in $(seq 60); do
    idle=$(top -l 2 -s 2 -n 0 | awk '/CPU usage/ {v=$7} END {print int(v)}'); pgrep -x mediaanalysisd > /dev/null && ps -axo %cpu=,comm= | awk '/mediaanalysisd/ && $1 > 15 {b=1} END {exit !b}' && idle=0
    [ "$idle" -ge 88 ] && { [ $i -gt 1 ] && echo "host quiet again"; return 0; }
    [ $i = 2 ] && echo "BUSY HOST: only $idle% idle, waiting"; sleep 3
  done
  echo "NOISY: host still busy after 5 minutes, measuring anyway"
}
