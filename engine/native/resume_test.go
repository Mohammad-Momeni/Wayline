package native

import (
	"bufio"
	"context"
	"net/http"
	"sync/atomic"
	"testing"
)

func TestLoginClientUsesFreshTLSVerification(t *testing.T) {
	var resumed atomic.Int32
	_, options := fakeGateway(t, func(w http.ResponseWriter, r *http.Request) {
		if r.TLS.DidResume {
			resumed.Add(1)
		}
		w.Write([]byte("ok"))
	})
	client, e := NewClient(options)
	if e != nil {
		t.Fatal(e)
	}
	for i := 0; i < 2; i++ {
		conn, e := client.connect(context.Background())
		if e != nil {
			t.Fatal(e)
		}
		wire := &wireHTTP{conn: conn, reader: bufio.NewReader(conn), client: client}
		_, _, e = wire.request(context.Background(), "GET", "/test", "", "", 1024)
		conn.Close()
		if e != nil {
			t.Fatal(e)
		}
	}
	if resumed.Load() != 0 {
		t.Fatal("TLS connections must keep fresh handshakes for certificate changes", resumed.Load())
	}
}
