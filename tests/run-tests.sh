#!/usr/bin/env bash
# Protocol tests: decodes the same desktop with every encoding and checks it matches Raw pixel-for-pixel,
# then checks Apple Remote Desktop (ARD) login against a fake macOS server.
# Needs: mono, tigervnc-standalone-server, imagemagick, xterm, python3 + cryptography.
set -euo pipefail
cd "$(dirname "$0")/.."
T=$(mktemp -d)
mcs -r:System.Drawing.dll -r:System.Numerics.dll -out:$T/harness.exe tests/Harness.cs \
    src/SmoothVNC/RfbClient.cs src/SmoothVNC/Inflater.cs >/dev/null

printf 'secret12\nsecret12\nn\n' | vncpasswd $T/passwd >/dev/null 2>&1
Xvnc :55 -geometry 1280x800 -depth 24 -rfbport 5955 -SecurityTypes VncAuth -rfbauth $T/passwd >$T/xvnc.log 2>&1 &
XPID=$!
trap 'kill $XPID 2>/dev/null || true; rm -rf $T' EXIT
sleep 2
export DISPLAY=:55
xsetroot -solid '#335577'
convert -size 480x320 plasma:fractal $T/photo.png
xterm -geometry 80x24+20+20 -e bash -c 'ls --color=always /usr/bin | head -100; for i in $(seq 0 255); do printf "\e[48;5;${i}m  "; done; sleep 600' >/dev/null 2>&1 &
display -geometry +600+60 $T/photo.png >/dev/null 2>&1 &
sleep 3

H() { mono $T/harness.exe 127.0.0.1 5955 "" secret12 "$1" "$2" "$T/$3.ppm" >/dev/null; }
H 0 Lossless raw
fail=0
for e in "5 hextile" "16 zrle" "7 tight"; do
  set -- $e
  H "$1" Lossless "$2"
  ae=$(compare -metric AE $T/raw.ppm $T/$2.ppm null: 2>&1 || true)
  if [ "$ae" = "0" ]; then echo "PASS $2 (pixel-exact)"; else echo "FAIL $2 ($ae pixels differ)"; fail=1; fi
done
H default Auto jpeg
psnr=$(compare -metric PSNR $T/raw.ppm $T/jpeg.ppm null: 2>&1 | cut -d' ' -f1 || true)
echo "INFO tight+jpeg PSNR $psnr dB"

python3 -u tests/ard_stub.py > $T/ard.log 2>&1 &
STUB=$!
for i in $(seq 1 50); do grep -q listening $T/ard.log && break; sleep 0.1; done
if mono $T/harness.exe 127.0.0.1 5960 m1 "p@ss wörd" default Auto $T/ard.ppm > $T/ard-client.log 2>&1; then ok=1; else ok=0; fi
wait $STUB 2>/dev/null || true
if [ $ok = 1 ] && grep -q "got m1" $T/ard.log; then
  echo "PASS ARD (Apple) login"
else
  echo "FAIL ARD login"; echo "--- server:"; cat $T/ard.log; echo "--- client:"; cat $T/ard-client.log; fail=1
fi
exit $fail
