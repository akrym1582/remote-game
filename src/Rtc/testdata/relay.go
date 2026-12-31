// Local browser fixture only. Both listener and relay are bound to loopback.
package main

import (
	"crypto/rand"
	"encoding/json"
	"github.com/pion/turn/v5"
	"net"
	"os"
)

func main() {
	l, e := net.Listen("tcp4", "127.0.0.1:0")
	if e != nil {
		panic(e)
	}
	pass := rand.Text()
	server, e := turn.NewServer(turn.ServerConfig{Realm: "test", AuthHandler: func(a *turn.RequestAttributes) (string, []byte, bool) {
		return "test", turn.GenerateAuthKey("test", "test", pass), a.Username == "test"
	}, ListenerConfigs: []turn.ListenerConfig{{Listener: l, PermissionHandler: func(_ net.Addr, ip net.IP) bool { return ip.IsLoopback() }, RelayAddressGenerator: &turn.RelayAddressGeneratorStatic{Address: "127.0.0.1", RelayAddress: net.IPv4(127, 0, 0, 1)}}}})
	if e != nil {
		panic(e)
	}
	defer server.Close()
	json.NewEncoder(os.Stdout).Encode(map[string]string{"urls": "turn:" + l.Addr().String() + "?transport=tcp", "username": "test", "credential": pass})
	os.Stdin.Read(make([]byte, 1))
}
