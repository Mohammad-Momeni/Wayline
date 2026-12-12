package main

import (
	"bytes"
	"gvisor.dev/gvisor/pkg/buffer"
	"testing"
)

func TestAndroidIngressOwnsReusedReadBuffer(t *testing.T) {
	packet := bytes.Repeat([]byte{0x5a}, 1300)
	owned := buffer.MakeWithData(packet)
	defer owned.Release()
	clear(packet)
	if !bytes.Equal(owned.Flatten(), bytes.Repeat([]byte{0x5a}, 1300)) {
		t.Fatal("ingress retained mutable socket buffer")
	}
}
func BenchmarkAndroidPacketIngress(b *testing.B) {
	data := make([]byte, 1300)
	for _, extra := range []bool{true, false} {
		name := "owned-copy"
		if extra {
			name = "previous-extra-copy"
		}
		b.Run(name, func(b *testing.B) {
			b.ReportAllocs()
			for i := 0; i < b.N; i++ {
				payload := data
				if extra {
					payload = append([]byte(nil), data...)
				}
				v := buffer.MakeWithData(payload)
				v.Release()
			}
		})
	}
}
