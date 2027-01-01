package main

import (
	"github.com/pion/rtp/codecs"
	"testing"
)

func TestFragmentedIDR(t *testing.T) {
	for _, typ := range []byte{0x65, 0x41} {
		var dep codecs.H264Packet
		var pay codecs.H264Payloader
		var frame []byte
		data := append([]byte{0, 0, 0, 1, typ}, make([]byte, 4000)...)
		for _, packet := range pay.Payload(1200, data) {
			part, err := dep.Unmarshal(packet)
			if err != nil {
				t.Fatal(err)
			}
			frame = append(frame, part...)
		}
		if len(frame) != len(data) || hasIDR(frame) != (typ == 0x65) {
			t.Fatal("IDR detection")
		}
	}
}
