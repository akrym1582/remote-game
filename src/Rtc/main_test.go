package main

import (
	"bytes"
	"encoding/hex"
	"testing"
)

func TestHeader(t *testing.T) {
	b, _ := hex.DecodeString("01010100020000000300000004000000000000000500000002000000ABCD")
	id, s, err := read(bytes.NewReader(b))
	if err != nil || id != 1 || s.Duration.Microseconds() != 5 || len(s.Data) != 2 {
		t.Fatal(err)
	}
	b[27] = 1
	if _, _, err = read(bytes.NewReader(b)); err == nil {
		t.Fatal("oversize")
	}
}
