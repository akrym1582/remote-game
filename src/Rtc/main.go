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
func read(r io.Reader) (int, media.Sample, error) {
	var h [28]byte
	_, err := io.ReadFull(r, h[:])
	if err != nil {
		return 0, media.Sample{}, err
	}
	n := binary.LittleEndian.Uint32(h[24:])
	if h[0] != 1 || h[1] < 1 || h[1] > 2 || n == 0 || n > 4194304 {
		return 0, media.Sample{}, errors.New("frame")
	}
	s := media.Sample{Data: make([]byte, n), Duration: time.Duration(binary.LittleEndian.Uint32(h[20:])) * time.Microsecond}
	_, err = io.ReadFull(r, s.Data)
	return int(h[1]), s, err
}
func main() {
	r := bufio.NewReader(os.Stdin)
	line, e := r.ReadBytes('\n')
	check(e)
	var cfg setup
	check(json.Unmarshal(line, &cfg))
	var se webrtc.SettingEngine
	se.SetIncludeLoopbackCandidate(os.Getenv("RTC_LOCAL_TEST") == "1")
	check(se.SetEphemeralUDPPortRange(50000, 50049))
	pc, e := webrtc.NewAPI(webrtc.WithSettingEngine(se)).NewPeerConnection(webrtc.Configuration{ICEServers: cfg.Ice})
	check(e)
	defer pc.Close()
	tracks := map[int]*webrtc.TrackLocalStaticSample{}
	add := func(id int, cap webrtc.RTPCodecCapability) {
		t, e := webrtc.NewTrackLocalStaticSample(cap, cap.MimeType[0:5], "desktop")
		check(e)
		sender, e := pc.AddTrack(t)
		check(e)
		tracks[id] = t
		go func() {
			for {
				packets, _, err := sender.ReadRTCP()
				if err != nil {
					return
				}
				for _, p := range packets {
					switch p.(type) {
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
	add(1, cap)
	if cfg.Audio {
		add(2, webrtc.RTPCodecCapability{MimeType: webrtc.MimeTypeOpus, ClockRate: 48000, Channels: 2})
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
	for {
		id, s, err := read(r)
		if err != nil || tracks[id] == nil {
			return
		}
		check(tracks[id].WriteSample(s))
	}
}
