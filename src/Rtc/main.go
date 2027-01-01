// One child per authenticated stream. Only anonymous pipes cross the process boundary.
package main

import (
	"bufio"
	"encoding/binary"
	"encoding/json"
	"errors"
	"github.com/pion/rtcp"
	"github.com/pion/webrtc/v4"
	"github.com/pion/webrtc/v4/pkg/media"
	"io"
	"os"
	"sync"
	"time"
)

type setup struct {
	Offer webrtc.SessionDescription
	Codec string
	Audio bool
	Ice   []webrtc.ICEServer
}

var lock sync.Mutex

func emit(v any) {
	lock.Lock()
	defer lock.Unlock()
	if json.NewEncoder(os.Stdout).Encode(v) != nil {
		os.Exit(2)
	}
}
func check(e error) {
	if e != nil {
		os.Exit(1)
	}
}

type source struct {
	header [28]byte
	opus   [4096]byte
}

func (src *source) read(r io.Reader) (int, media.Sample, error) {
	h := src.header[:]
	_, err := io.ReadFull(r, h[:])
	if err != nil {
		return 0, media.Sample{}, err
	}
	n := binary.LittleEndian.Uint32(h[24:])
	if h[0] != 1 || h[1] < 1 || h[1] > 2 || n == 0 || n > 4194304 {
		return 0, media.Sample{}, errors.New("frame")
	}
	s := media.Sample{Duration: time.Duration(binary.LittleEndian.Uint32(h[20:])) * time.Microsecond}
	if h[1] == 2 {
		if n > uint32(len(src.opus)) || (s.Duration != 10*time.Millisecond && s.Duration != 20*time.Millisecond) {
			return 0, media.Sample{}, errors.New("opus")
		}
		// Pion copies the Opus payload synchronously in WriteSample.
		s.Data = src.opus[:n]
	} else {
		// Video payloaders can retain parameter sets after WriteSample.
		s.Data = make([]byte, n)
	}
	_, err = io.ReadFull(r, s.Data)
	return int(h[1]), s, err
}
func feedback(report rtcp.ReceptionReport) map[string]uint32 {
	return map[string]uint32{
		"videoLoss":   (uint32(report.FractionLost)*100 + 128) / 256,
		"videoJitter": report.Jitter / 90, // 90 kHz clock to ms
	}
}

func main() {
	r := bufio.NewReader(os.Stdin)
	line, e := r.ReadBytes('\n')
	check(e)
	var cfg setup
	check(json.Unmarshal(line, &cfg))
	var se webrtc.SettingEngine
	// Nominate viable direct NAT paths earlier, retaining host priority and TURN.
	se.SetSrflxAcceptanceMinWait(150 * time.Millisecond)
	se.SetPrflxAcceptanceMinWait(300 * time.Millisecond)
	se.SetIncludeLoopbackCandidate(os.Getenv("RTC_LOCAL_TEST") == "1")
	check(se.SetEphemeralUDPPortRange(50000, 50049))
	pc, e := webrtc.NewAPI(webrtc.WithSettingEngine(se)).NewPeerConnection(webrtc.Configuration{ICEServers: cfg.Ice})
	check(e)
	defer pc.Close()
	add := func(id int, t webrtc.TrackLocal) {
		sender, e := pc.AddTrack(t)
		check(e)
		go func() {
			var lastReport time.Time
			for {
				packets, _, err := sender.ReadRTCP()
				if err != nil {
					return
				}
				for _, p := range packets {
					switch rr := p.(type) {
					case *rtcp.ReceiverReport:
						if id == 1 && len(rr.Reports) > 0 && time.Since(lastReport) >= 500*time.Millisecond {
							lastReport = time.Now()
							emit(feedback(rr.Reports[0]))
						}
					case *rtcp.PictureLossIndication, *rtcp.FullIntraRequest:
						emit(map[string]bool{"key": true})
					}
				}
			}
		}()
	}
	cap := webrtc.RTPCodecCapability{MimeType: "video/" + cfg.Codec, ClockRate: 90000}
	if cfg.Codec == "H264" {
		cap.SDPFmtpLine = "level-asymmetry-allowed=1;packetization-mode=1;profile-level-id=42e01f"
	}
	clock, e := newVideoClock(cap.MimeType)
	check(e)
	video, e := webrtc.NewTrackLocalStaticRTP(cap, "video", "desktop")
	check(e)
	add(1, video)
	var audio *webrtc.TrackLocalStaticSample
	if cfg.Audio {
		audio, e = webrtc.NewTrackLocalStaticSample(webrtc.RTPCodecCapability{
			MimeType: webrtc.MimeTypeOpus, ClockRate: 48000, Channels: 2}, "audio", "desktop")
		check(e)
		add(2, audio)
	}
	pc.OnDataChannel(func(dc *webrtc.DataChannel) {
		if dc.Label() != "pad" {
			return
		}
		dc.OnMessage(func(m webrtc.DataChannelMessage) {
			if !m.IsString && len(m.Data) == 28 {
				emit(map[string][]byte{"pad": m.Data})
			}
		})
	})
	check(pc.SetRemoteDescription(cfg.Offer))
	a, e := pc.CreateAnswer(nil)
	check(e)
	gather := webrtc.GatheringCompletePromise(pc)
	check(pc.SetLocalDescription(a))
	select {
	case <-gather:
	case <-time.After(8 * time.Second):
		return
	}
	emit(map[string]any{"answer": pc.LocalDescription()})
	var src source
	for {
		id, s, err := src.read(r)
		if err != nil || (id == 2 && audio == nil) {
			return
		}
		if id == 2 {
			check(audio.WriteSample(s))
		} else {
			captureMicros := binary.LittleEndian.Uint64(src.header[12:])
			for _, packet := range clock.packets(s.Data, captureMicros) {
				check(video.WriteRTP(packet))
			}
		}
	}
}
