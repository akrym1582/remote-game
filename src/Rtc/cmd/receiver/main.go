// Receive encoded media only. Authentication and ordered input stay on WSS.
package main

import (
	"encoding/binary"
	"encoding/json"
	"io"
	"os"
	"os/signal"
	"sync"
	"time"

	"github.com/pion/rtcp"
	"github.com/pion/rtp/codecs"
	"github.com/pion/webrtc/v4"
)

func check(err error) {
	if err != nil {
		os.Exit(1)
	}
}

var lock sync.Mutex

func write(kind byte, payload []byte) {
	lock.Lock()
	defer lock.Unlock()
	var header [5]byte
	header[0] = kind
	binary.LittleEndian.PutUint32(header[1:], uint32(len(payload)))
	_, err := os.Stdout.Write(header[:])
	check(err)
	_, err = os.Stdout.Write(payload)
	check(err)
}

// Pion emits Annex B units. Starting mid-GOP or losing a fragment requires
// a clean IDR before another dependent picture can be decoded.
func hasIDR(frame []byte) bool {
	for i := 4; i < len(frame); i++ {
		if frame[i]&31 == 5 && frame[i-1] == 1 && frame[i-2] == 0 && frame[i-3] == 0 && frame[i-4] == 0 {
			return true
		}
	}
	return false
}

func latePacket(previous, next uint16) bool { return int16(next-previous) <= 0 }

func receive(pc *webrtc.PeerConnection, t *webrtc.TrackRemote) {
	video := t.Kind() == webrtc.RTPCodecTypeVideo
	var frame []byte
	var timestamp uint32
	var received int
	var seq uint16
	var lastPLI time.Time
	var dep codecs.H264Packet
	first, broken := true, false
	waiting := true
	for {
		p, _, err := t.ReadRTP()
		if err != nil {
			return
		}
		if !video {
			if len(p.Payload) > 0 && len(p.Payload) <= 4096 {
				write(2, p.Payload)
			}
			continue
		}
		// Do not treat late retransmissions as gaps in the next frame.
		if !first && latePacket(seq, p.SequenceNumber) {
			continue
		}
		if first || timestamp != p.Timestamp {
			timestamp = p.Timestamp
			received = 0
			broken = len(frame) != 0
			frame = frame[:0]
			dep = codecs.H264Packet{}
		}
		received += len(p.Payload)
		if received > 4194304 {
			broken = true
		}
		if !first && seq+1 != p.SequenceNumber {
			broken = true
		}
		first = false
		seq = p.SequenceNumber
		if !broken {
			data, e := dep.Unmarshal(p.Payload)
			if e != nil || len(frame)+len(data) > 4194304 {
				broken = true
			} else {
				frame = append(frame, data...)
			}
		}
		if broken {
			waiting = true
		}
		if waiting && p.Marker && !broken && hasIDR(frame) {
			waiting = false
		}
		if waiting && (broken || p.Marker) && time.Since(lastPLI) > 90*time.Millisecond {
			lastPLI = time.Now()
			_ = pc.WriteRTCP([]rtcp.Packet{&rtcp.PictureLossIndication{MediaSSRC: uint32(t.SSRC())}})
		}
		if p.Marker {
			if !waiting && !broken && len(frame) > 0 {
				write(1, frame)
			}
			frame = frame[:0]
		}
	}
}

func main() {
	// The parent handles Ctrl+C and closes stdin after releasing input.
	signal.Ignore(os.Interrupt)
	in := json.NewDecoder(os.Stdin)
	var cfg struct {
		Ice         []webrtc.ICEServer
		Audio       bool
		ReportRoute bool
	}
	check(in.Decode(&cfg))
	var engine webrtc.SettingEngine
	engine.SetICETimeouts(4*time.Second, 4*time.Second, 2*time.Second)
	engine.SetSrflxAcceptanceMinWait(150 * time.Millisecond)
	engine.SetPrflxAcceptanceMinWait(300 * time.Millisecond)
	engine.SetIncludeLoopbackCandidate(os.Getenv("RTC_LOCAL_TEST") == "1")
	pc, err := webrtc.NewAPI(webrtc.WithSettingEngine(engine)).NewPeerConnection(webrtc.Configuration{ICEServers: cfg.Ice})
	check(err)
	defer pc.Close()
	pc.OnICEConnectionStateChange(func(state webrtc.ICEConnectionState) {
		if state == webrtc.ICEConnectionStateFailed {
			os.Exit(1) // End the pipe so the desktop can leave the failed session.
		}
	})
	add := func(kind webrtc.RTPCodecType, mime string) {
		t, e := pc.AddTransceiverFromKind(kind, webrtc.RTPTransceiverInit{Direction: webrtc.RTPTransceiverDirectionRecvonly})
		check(e)
		for _, c := range t.Receiver().GetParameters().Codecs {
			if c.MimeType == mime && (kind == webrtc.RTPCodecTypeAudio || c.SDPFmtpLine == "level-asymmetry-allowed=1;packetization-mode=1;profile-level-id=42e01f") {
				check(t.SetCodecPreferences([]webrtc.RTPCodecParameters{c}))
				return
			}
		}
		os.Exit(2)
	}
	add(webrtc.RTPCodecTypeVideo, webrtc.MimeTypeH264)
	if cfg.Audio {
		add(webrtc.RTPCodecTypeAudio, webrtc.MimeTypeOpus)
	}
	pc.OnTrack(func(t *webrtc.TrackRemote, r *webrtc.RTPReceiver) {
		if cfg.ReportRoute && t.Kind() == webrtc.RTPCodecTypeVideo {
			ice := r.Transport().ICETransport()
			// Report only the path type. Candidate addresses stay inside ICE.
			report := func(pair *webrtc.ICECandidatePair) {
				if pair == nil {
					return
				}
				route := byte(1)
				if pair.Local.Typ == webrtc.ICECandidateTypeRelay || pair.Remote.Typ == webrtc.ICECandidateTypeRelay {
					route = 2
				}
				write(3, []byte{route})
			}
			ice.OnSelectedCandidatePairChange(report)
			if pair, err := ice.GetSelectedCandidatePair(); err == nil {
				report(pair)
			}
		}
		receive(pc, t)
	})
	offer, err := pc.CreateOffer(nil)
	check(err)
	gathered := webrtc.GatheringCompletePromise(pc)
	check(pc.SetLocalDescription(offer))
	select {
	case <-gathered:
	case <-time.After(8 * time.Second):
		return
	}
	check(json.NewEncoder(os.Stdout).Encode(pc.LocalDescription()))
	var answer webrtc.SessionDescription
	check(in.Decode(&answer))
	check(pc.SetRemoteDescription(answer))
	_, _ = io.Copy(io.Discard, os.Stdin)
}
