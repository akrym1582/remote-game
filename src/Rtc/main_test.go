package main

import (
	"bytes"
	"encoding/binary"
	"encoding/hex"
	"github.com/pion/rtcp"
	"testing"
)

func TestHeader(t *testing.T) {
	b, _ := hex.DecodeString("01010100020000000300000004000000000000000500000002000000ABCD")
	var src source
	id, s, err := src.read(bytes.NewReader(b))
	if err != nil || id != 1 || s.Duration.Microseconds() != 5 || len(s.Data) != 2 {
		t.Fatal(err)
	}
	b[27] = 1
	if _, _, err = src.read(bytes.NewReader(b)); err == nil {
		t.Fatal("oversize")
	}
}

func TestLowDelayAudio(t *testing.T) {
	var src source
	for _, us := range []uint32{10000, 20000, 0, 50000} {
		b := make([]byte, 31)
		b[0], b[1] = 1, 2
		binary.LittleEndian.PutUint32(b[20:], us)
		binary.LittleEndian.PutUint32(b[24:], 3)
		_, s, err := src.read(bytes.NewReader(b))
		if us == 10000 || us == 20000 {
			if err != nil || s.Duration.Microseconds() != int64(us) {
				t.Fatal(err)
			}
		} else if err == nil {
			t.Fatal("invalid audio duration")
		}
	}
}

func TestVideoReport(t *testing.T) {
	msg := feedback(rtcp.ReceptionReport{FractionLost: 16, Jitter: 1800})
	if msg["videoJitter"] != 20 || msg["videoLoss"] != 6 {
		t.Fatal(msg)
	}
}

func TestVariableCaptureClock(t *testing.T) {
	for _, codec := range []string{"video/H264", "video/H265", "video/AV1"} {
		if _, err := newVideoClock(codec); err != nil {
			t.Fatal(err)
		}
	}
	c, err := newVideoClock("video/H264")
	if err != nil {
		t.Fatal(err)
	}
	data := append([]byte{0, 0, 0, 1, 0x65}, bytes.Repeat([]byte{0x42}, 2700)...)
	var timestamp uint32
	var sequence uint16
	for i, us := range []uint64{1000000, 1016667, 1116667, 1116667, 1116000, 1250000, 50000000000} {
		packets := c.packets(data, us)
		if len(packets) < 2 {
			t.Fatal("missing video fragments")
		}
		if i == 0 {
			timestamp = packets[0].Timestamp
			sequence = packets[0].SequenceNumber
		}
		// Differences are modulo 2^32, including RTP wraparound.
		offset := []uint64{0, 1500, 10500, 10501, 10502, 22500, 4499910000}[i]
		for j, p := range packets {
			if p.Timestamp != timestamp+uint32(offset) || p.SequenceNumber != sequence ||
				p.Marker != (j == len(packets)-1) || p.MarshalSize() > 1200 {
				t.Fatal("RTP timestamp, continuity, marker or MTU")
			}
			sequence++
		}
	}
}
