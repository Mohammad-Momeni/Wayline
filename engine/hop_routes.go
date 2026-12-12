package main

import (
	"context"
	"errors"
	"math/bits"
	"sort"
	"strings"
	"sync"
)

type hopRoutePlan struct {
	Default uint8
	Full    uint8
	Apps    map[uint8][]string
	Masks   []uint8
}

func hopRulesActive(hops []Hop) bool {
	for _, h := range hops {
		if h.AppFilterMode == "include" || h.AppFilterMode == "exclude" {
			return true
		}
	}
	return false
}
func hopMask(hops []Hop, app string, insensitive bool) uint8 {
	var mask uint8
	for i, h := range hops {
		match := false
		for _, v := range h.AppFilterApps {
			if v == app || insensitive && strings.EqualFold(v, app) {
				match = true
				break
			}
		}
		if h.AppFilterMode != "include" && h.AppFilterMode != "exclude" || h.AppFilterMode == "include" && match || h.AppFilterMode == "exclude" && !match {
			mask |= 1 << i
		}
	}
	return mask
}
func planHopRoutes(hops []Hop, insensitive bool) (*hopRoutePlan, error) {
	p := &hopRoutePlan{Default: hopMask(hops, "", insensitive), Full: uint8((1 << len(hops)) - 1), Apps: map[uint8][]string{}}
	apps := map[string]string{}
	masks := map[uint8]bool{p.Default: true, p.Full: true}
	for _, h := range hops {
		if h.AppFilterMode != "include" && h.AppFilterMode != "exclude" {
			continue
		}
		for _, app := range h.AppFilterApps {
			key := app
			if insensitive {
				key = strings.ToLower(app)
			}
			apps[key] = app
		}
	}
	if len(apps) > 512 {
		return nil, errors.New("at most 512 distinct apps can have hop rules")
	}
	names := make([]string, 0, len(apps))
	for _, app := range apps {
		names = append(names, app)
	}
	sort.Strings(names)
	for _, app := range names {
		mask := hopMask(hops, app, insensitive)
		if mask != p.Default {
			p.Apps[mask] = append(p.Apps[mask], app)
		}
		masks[mask] = true
	}
	if len(masks) > 32 {
		return nil, errors.New("hop app rules create more than 32 different chains; simplify the app selections")
	}
	for mask := range masks {
		p.Masks = append(p.Masks, mask)
	}
	stages := map[uint8]bool{}
	managed := 0
	for mask := range masks {
		for prefix := mask; prefix != 0; {
			i := bits.Len8(prefix) - 1
			if !stages[prefix] {
				stages[prefix] = true
				if hops[i].Type == "xray" {
					managed++
				}
			}
			prefix &^= 1 << i
		}
	}
	if managed > 32 {
		return nil, errors.New("hop app rules require more than 32 managed Xray stages; simplify the app selections")
	}
	sort.Slice(p.Masks, func(i, j int) bool { return p.Masks[i] < p.Masks[j] })
	return p, nil
}

// Cache shared chain prefixes. A managed Xray process is shared by all routes
// with the same preceding hops instead of being restarted for each application.
func prepareHopRoutes(parent context.Context, base, direct Dial, hops []Hop, plan *hopRoutePlan, localFirst bool) (map[uint8]Dial, func(), <-chan error, error) {
	return prepareHopRoutesWith(parent, base, direct, hops, plan, localFirst, prepareChain)
}
func prepareHopRoutesWith(parent context.Context, base, direct Dial, hops []Hop, plan *hopRoutePlan, localFirst bool, prepare func(context.Context, Dial, Dial, []Hop) (Dial, func(), <-chan error, error)) (map[uint8]Dial, func(), <-chan error, error) {
	ctx, cancel := context.WithCancel(parent)
	var stops []func()
	var workers sync.WaitGroup
	failures := make(chan error, 256)
	stop := func() {
		cancel()
		for i := len(stops) - 1; i >= 0; i-- {
			stops[i]()
		}
		workers.Wait()
	}
	type stage struct {
		done chan struct{}
		dial Dial
		err  error
	}
	stages := map[uint8]*stage{0: {done: make(chan struct{}), dial: base}}
	close(stages[0].done)
	var include func(uint8)
	include = func(mask uint8) {
		if _, ok := stages[mask]; ok {
			return
		}
		stages[mask] = &stage{done: make(chan struct{})}
		include(mask &^ (1 << (bits.Len8(mask) - 1)))
	}
	for _, mask := range plan.Masks {
		include(mask)
	}
	slots := make(chan struct{}, 2)
	var stageWorkers sync.WaitGroup
	var stopMu sync.Mutex
	var failureOnce sync.Once
	var failureCause error
	for mask, item := range stages {
		if mask == 0 {
			continue
		}
		stageWorkers.Add(1)
		go func(mask uint8, item *stage) {
			defer stageWorkers.Done()
			defer close(item.done)
			i := bits.Len8(mask) - 1
			previous := stages[mask&^(1<<i)]
			select {
			case <-previous.done:
			case <-ctx.Done():
				item.err = ctx.Err()
				return
			}
			if previous.err != nil {
				item.err = previous.err
				return
			}
			select {
			case slots <- struct{}{}:
			case <-ctx.Done():
				item.err = ctx.Err()
				return
			}
			defer func() { <-slots }()
			upstream := previous.dial
			if i == 0 && localFirst {
				upstream = direct
			}
			dial, closeHop, exited, err := prepare(ctx, upstream, direct, []Hop{hops[i]})
			if err != nil {
				item.err = err
				failureOnce.Do(func() { failureCause = err })
				cancel()
				return
			}
			item.dial = dial
			stopMu.Lock()
			stops = append(stops, closeHop)
			stopMu.Unlock()
			workers.Add(1)
			go func() {
				defer workers.Done()
				select {
				case err := <-exited:
					select {
					case failures <- err:
					case <-ctx.Done():
					}
				case <-ctx.Done():
				}
			}()
		}(mask, item)
	}
	stageWorkers.Wait()
	result := map[uint8]Dial{0: base}
	for _, mask := range plan.Masks {
		item := stages[mask]
		if item.err != nil {
			stop()
			if parent.Err() != nil {
				return nil, nil, nil, parent.Err()
			}
			if failureCause != nil {
				return nil, nil, nil, failureCause
			}
			return nil, nil, nil, item.err
		}
		result[mask] = item.dial
	}
	return result, stop, failures, nil
}

// Profile policy gates the entire After chain, intersecting per-hop policies.
// Explicit local proxy clients always retain the full chain; app identity is a TUN property.
func planProfileHopRoutes(hops []Hop, mode string, apps []string, insensitive bool) (*hopRoutePlan, error) {
	p, e := planHopRoutes(hops, insensitive)
	if e != nil {
		return nil, e
	}
	if mode != "include" && mode != "exclude" {
		return p, nil
	}
	allowed := func(app string) bool {
		match := false
		for _, v := range apps {
			if v == app || insensitive && strings.EqualFold(v, app) {
				match = true
				break
			}
		}
		return mode == "include" && match || mode == "exclude" && !match
	}
	names := map[string]bool{}
	for _, values := range p.Apps {
		for _, v := range values {
			names[v] = true
		}
	}
	for _, v := range apps {
		names[v] = true
	}
	if len(names) > 512 {
		return nil, errors.New("at most 512 distinct apps can have After-chain rules")
	}
	p.Default = hopMask(hops, "", insensitive)
	if !allowed("") {
		p.Default = 0
	}
	p.Apps = map[uint8][]string{}
	masks := map[uint8]bool{0: true, p.Full: true, p.Default: true}
	for name := range names {
		mask := hopMask(hops, name, insensitive)
		if !allowed(name) {
			mask = 0
		}
		if mask != p.Default {
			p.Apps[mask] = append(p.Apps[mask], name)
		}
		masks[mask] = true
	}
	p.Masks = nil
	for mask := range masks {
		p.Masks = append(p.Masks, mask)
	}
	sort.Slice(p.Masks, func(i, j int) bool { return p.Masks[i] < p.Masks[j] })
	for _, names := range p.Apps {
		sort.Strings(names)
	}
	if len(p.Masks) > 32 {
		return nil, errors.New("After-chain app rules create more than 32 routes")
	}
	return p, nil
}
