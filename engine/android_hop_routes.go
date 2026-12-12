package main

import (
	"encoding/binary"
	"sync"
	"time"

	"gvisor.dev/gvisor/pkg/tcpip/stack"
)

type hopFlowKey struct {
	Src, Dst         string
	SrcPort, DstPort uint16
	Protocol         byte
}
type hopFlowRoute struct {
	Mask  uint8
	Flags uint8
	Seen  time.Time
}
type androidHopRoutes struct {
	sync.Mutex
	flows map[hopFlowKey]hopFlowRoute
	dials map[uint8]Dial
}

func (r *androidHopRoutes) packet(data []byte) ([]byte, bool) {
	if len(data) < 3 || data[0] != 0 || (data[1] != 1 && data[1] != 2) {
		return nil, false
	}
	mask := data[2]
	flags := uint8(0)
	if data[1] == 2 {
		if len(data) < 4 || data[3] > 7 {
			return nil, false
		}
		flags = data[3]
		data = data[4:]
	} else {
		data = data[3:]
	}
	if _, ok := r.dials[mask]; !ok {
		return nil, false
	}
	key, header, ok := packetFlowKey(data)
	if !ok {
		return nil, false
	}
	newTCP := key.Protocol == 6 && len(data) > header+13 && data[header+13]&0x12 == 2
	r.Lock()
	defer r.Unlock()
	previous, exists := r.flows[key]
	if exists && (previous.Mask != mask || previous.Flags != flags) && !newTCP {
		// A reused socket tuple must never enter an old endpoint with another
		// application's hop route. Wait for the endpoint/tuple to expire instead.
		return nil, false
	}
	if !exists || newTCP {
		if len(r.flows) >= 8192 {
			for k, v := range r.flows {
				if time.Since(v.Seen) > time.Minute {
					delete(r.flows, k)
				}
			}
			if len(r.flows) >= 8192 {
				return nil, false
			}
		}
		r.flows[key] = hopFlowRoute{Mask: mask, Flags: flags, Seen: time.Now()}
	}
	return data, true
}
func (r *androidHopRoutes) flow(id stack.TransportEndpointID, protocol byte) (uint8, bool) {
	key := hopFlowKey{Src: string(id.RemoteAddress.AsSlice()), Dst: string(id.LocalAddress.AsSlice()), SrcPort: id.RemotePort, DstPort: id.LocalPort, Protocol: protocol}
	r.Lock()
	defer r.Unlock()
	v, ok := r.flows[key]
	return v.Mask, ok
}

func packetFlowKey(data []byte) (hopFlowKey, int, bool) {
	var key hopFlowKey
	offset := 0
	if len(data) >= 20 && data[0]>>4 == 4 {
		offset = int(data[0]&15) * 4
		if offset < 20 || data[6]&0x3f != 0 || data[7] != 0 {
			return key, 0, false
		}
		key = hopFlowKey{Src: string(data[12:16]), Dst: string(data[16:20]), Protocol: data[9]}
	} else if len(data) >= 40 && data[0]>>4 == 6 {
		offset = 40
		protocol := data[6]
		for steps := 0; protocol == 0 || protocol == 43 || protocol == 60; steps++ {
			if steps > 8 || offset+2 > len(data) {
				return key, 0, false
			}
			next := data[offset]
			offset += (int(data[offset+1]) + 1) * 8
			protocol = next
		}
		key = hopFlowKey{Src: string(data[8:24]), Dst: string(data[24:40]), Protocol: protocol}
	} else {
		return key, 0, false
	}
	if key.Protocol != 6 && key.Protocol != 17 || offset+4 > len(data) {
		return key, 0, false
	}
	key.SrcPort = binary.BigEndian.Uint16(data[offset:])
	key.DstPort = binary.BigEndian.Uint16(data[offset+2:])
	return key, offset, true
}
func (r *androidHopRoutes) flags(id stack.TransportEndpointID, protocol byte) uint8 {
	key := hopFlowKey{Src: string(id.RemoteAddress.AsSlice()), Dst: string(id.LocalAddress.AsSlice()), SrcPort: id.RemotePort, DstPort: id.LocalPort, Protocol: protocol}
	r.Lock()
	defer r.Unlock()
	return r.flows[key].Flags
}
