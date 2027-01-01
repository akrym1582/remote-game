#!/usr/bin/env bash
# Run with the Linux smoke-test dependencies and RG_TEST_HOST set.
set -euo pipefail
client_dir=$(realpath "${1:-src/Desktop/bin/Release/net10.0}")
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
export RTC_LOCAL_TEST=1 DESKTOP_ONLY=1 DESKTOP_TRANSPORT=auto SAMPLES=3
export RG_TEST_DESKTOP="$client_dir/RemoteGame.Desktop.dll"

EXPECT_DESKTOP_ROUTE='WebRTC (Direct)' python3 tests/desktop_latency.py

cp -a "$client_dir" "$work/fixture"
export RG_TEST_DESKTOP="$work/fixture/RemoteGame.Desktop.dll"
# Require relay candidates in the test receiver. The published receiver uses
# ordinary ICE with both direct and TURN candidates available.
sed 's/ICEServers: cfg.Ice}/ICEServers: cfg.Ice, ICETransportPolicy: webrtc.ICETransportPolicyRelay}/' \
    src/Rtc/cmd/receiver/main.go > "$work/receiver.go"
(cd src/Rtc && go build -o "$work/fixture/receiver" "$work/receiver.go")
RG_TEST_RELAY=1 EXPECT_DESKTOP_ROUTE='WebRTC (TURN)' python3 tests/desktop_latency.py

# Gather no host candidates to simulate a network with no usable ICE route.
sed '/engine.SetICETimeouts/a\	engine.SetIPFilter(func(ip net.IP) bool { return false })' \
    src/Rtc/cmd/receiver/main.go | sed '/"io"/a\	"net"' > "$work/receiver.go"
(cd src/Rtc && go build -o "$work/fixture/receiver" "$work/receiver.go")
EXPECT_DESKTOP_ROUTE=WSS EXPECT_DESKTOP_FALLBACK=1 python3 tests/desktop_latency.py

# End the receiver after it starts delivering video to exercise a live switch.
sed -e '/^var lock sync.Mutex/a\var stopVideo sync.Once' \
    -e '/^[[:space:]]*write(1, frame)/a\                stopVideo.Do(func() { time.AfterFunc(2*time.Second, func() { os.Exit(1) }) })' \
    src/Rtc/cmd/receiver/main.go > "$work/receiver.go"
(cd src/Rtc && go build -o "$work/fixture/receiver" "$work/receiver.go")
EXPECT_DESKTOP_ROUTE=WSS EXPECT_DESKTOP_FALLBACK=1 EXPECT_DESKTOP_PRIOR_ROUTE='WebRTC (Direct)' \
    python3 tests/desktop_latency.py
