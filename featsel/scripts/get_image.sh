#!/bin/bash
# Downloads the Ubuntu 26.04 VM image (resumes after a break) and checks its SHA-256. -> build/vm/u2604.img
set -euo pipefail
cd "$(dirname "$0")/.."; mkdir -p build/vm; F=build/vm/u2604.img; N=ubuntu-26.04-server-cloudimg-amd64.img
U=https://cloud-images.ubuntu.com/releases/resolute/release
SUM=$(curl -fsSL --retry 5 $U/SHA256SUMS | awk -v n="$N" '$2 ~ n"$" {print $1}'); [ -n "$SUM" ]
SIZE=$(curl -fsSIL --retry 5 $U/$N | tr -d '\r' | awk 'tolower($1)=="content-length:" {s=$2} END {print s}')
for _ in $(seq 100); do
  [ "$(stat -f %z $F 2>/dev/null || echo 0)" -ge "$SIZE" ] && break
  curl -fsSL -C - --speed-limit 1000 --speed-time 60 -o $F $U/$N || sleep 5
done
echo "$SUM  $F" | shasum -a 256 -c
