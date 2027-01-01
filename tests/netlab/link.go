// Test-only Pion network adapter. Delay encrypted outbound video datagrams
// in FIFO order, including retransmissions. No packet contents are logged.
package main

import (
	"fmt"
	"github.com/pion/transport/v5"
	"github.com/pion/transport/v5/stdnet"
	"math/rand"
	"net"
	"os"
	"strconv"
	"time"
)

type link struct{ transport.Net }

func newLink() *link { n, err := stdnet.NewNet(); check(err); return &link{n} }

type datagram struct {
	due  time.Time
	data []byte
	addr net.Addr
}
type wire struct {
	transport.UDPConn
	queue chan datagram
	done  chan struct{}
}

func (l *link) ListenUDP(network string, a *net.UDPAddr) (transport.UDPConn, error) {
	c, e := l.Net.ListenUDP(network, a)
	if e != nil {
		return nil, e
	}
	w := &wire{c, make(chan datagram, 4096), make(chan struct{})}
	go w.run()
	return w, nil
}
func (w *wire) Close() error {
	err := w.UDPConn.Close()
	if err == nil {
		close(w.done)
	}
	return err
}
func (w *wire) WriteTo(b []byte, a net.Addr) (int, error) {
	if len(b) < 12 || b[0]>>6 != 2 || b[1]&127 < 96 {
		return w.UDPConn.WriteTo(b, a)
	}
	delay, _ := strconv.Atoi(os.Getenv("LINK_MS"))
	select {
	case w.queue <- datagram{time.Now().Add(time.Duration(delay) * time.Millisecond), append([]byte(nil), b...), a}:
		return len(b), nil
	case <-w.done:
		return 0, net.ErrClosed
	}
}
func (w *wire) run() {
	seed, _ := strconv.Atoi(os.Getenv("LATENCY_SEED"))
	r := rand.New(rand.NewSource(int64(seed)))
	loss, _ := strconv.Atoi(os.Getenv("LOSS_PER_MILLE"))
	n, drops := 0, 0
	for {
		select {
		case <-w.done:
			return
		case p := <-w.queue:
			n++
			drop := r.Intn(1000) < loss
			if drop {
				drops++
			}
			if n%100 == 0 {
				f, e := os.OpenFile(os.Getenv("LINK_STATS"), os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0600)
				if e == nil {
					fmt.Fprintln(f, n, drops)
					f.Close()
				}
			}
			if !drop {
				time.Sleep(time.Until(p.due))
				w.UDPConn.WriteTo(p.data, p.addr)
			}
		}
	}
}
