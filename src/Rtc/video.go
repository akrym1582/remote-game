package main

import (
	"errors"

	"github.com/pion/rtp"
	"github.com/pion/rtp/codecs"
	"github.com/pion/webrtc/v4"
)

// The capture clock can pause for a static desktop or skip an obsolete frame.
// Advance the 90 kHz clock before packetizing, without queueing a future frame
// or creating a sequence gap that a receiver would interpret as packet loss.
type videoClock struct {
	packetizer rtp.Packetizer
	last       uint64
	started    bool
}

func newVideoClock(codec string) (*videoClock, error) {
	var payloader rtp.Payloader
	switch codec {
	case webrtc.MimeTypeH264:
		payloader = &codecs.H264Payloader{}
	case webrtc.MimeTypeH265:
		payloader = &codecs.H265Payloader{}
	case webrtc.MimeTypeAV1:
		payloader = &codecs.AV1Payloader{}
	default:
		return nil, errors.New("unsupported video codec")
	}
	return &videoClock{packetizer: rtp.NewPacketizerWithOptions(
		1200, payloader, rtp.NewRandomSequencer(), 90000)}, nil
}

func (c *videoClock) packets(data []byte, captureMicros uint64) []*rtp.Packet {
	// Use the absolute position to avoid accumulating rounding errors at 60/90/120 Hz.
	ticks := captureMicros * 9 / 100
	if c.started {
		if ticks <= c.last {
			ticks = c.last + 1
		}
		c.packetizer.SkipSamples(uint32(ticks - c.last))
	}
	c.last = ticks
	c.started = true
	return c.packetizer.Packetize(data, 0)
}
