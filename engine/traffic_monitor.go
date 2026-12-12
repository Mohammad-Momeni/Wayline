package main

import (
	"context"
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"fmt"
	"io"
	"net"
	"net/http"
	"time"
)

type trafficRow struct {
	App         string  `json:"app"`
	Upload      int64   `json:"upload"`
	Download    int64   `json:"download"`
	UpRate      float64 `json:"upRate"`
	DownRate    float64 `json:"downRate"`
	Connections int     `json:"connections"`
}
type trafficSnapshot struct {
	Connections []struct {
		ID       string `json:"id"`
		Upload   int64  `json:"upload"`
		Download int64  `json:"download"`
		Metadata struct {
			Process     string `json:"process"`
			ProcessPath string `json:"processPath"`
		} `json:"metadata"`
	} `json:"connections"`
}
type trafficPrevious struct{ up, down int64 }
type trafficSampler struct {
	previous map[string]trafficPrevious
	totals   map[string]*trafficRow
}

func (s *trafficSampler) sample(snapshot trafficSnapshot, seconds float64) []trafficRow {
	if s.totals == nil {
		s.totals = map[string]*trafficRow{}
	}
	if seconds <= 0 {
		seconds = 1
	}
	for _, row := range s.totals {
		row.UpRate = 0
		row.DownRate = 0
		row.Connections = 0
	}
	next := map[string]trafficPrevious{}
	for _, c := range snapshot.Connections {
		app := c.Metadata.ProcessPath
		if app == "" {
			app = c.Metadata.Process
		}
		if app == "" {
			app = "Unknown / shared proxy client"
		}
		if s.totals[app] == nil {
			if len(s.totals) >= 256 {
				app = "Other apps"
			}
			if s.totals[app] == nil {
				s.totals[app] = &trafficRow{App: app}
			}
		}
		old := s.previous[c.ID]
		up, down := max(0, c.Upload-old.up), max(0, c.Download-old.down)
		row := s.totals[app]
		row.Upload += up
		row.Download += down
		row.UpRate += float64(up) / seconds
		row.DownRate += float64(down) / seconds
		row.Connections++
		if len(next) < 16384 {
			next[c.ID] = trafficPrevious{c.Upload, c.Download}
		}
	}
	s.previous = next
	rows := []trafficRow{}
	for _, row := range s.totals {
		rows = append(rows, *row)
	}
	return rows
}
func monitorEndpoint() (int, string, error) {
	l, e := net.Listen("tcp4", "127.0.0.1:0")
	if e != nil {
		return 0, "", e
	}
	port := l.Addr().(*net.TCPAddr).Port
	l.Close()
	key := make([]byte, 24)
	if _, e = rand.Read(key); e != nil {
		return 0, "", e
	}
	return port, hex.EncodeToString(key), nil
}
func pollTraffic(ctx context.Context, port int, secret string) {
	client := &http.Client{Transport: &http.Transport{Proxy: nil}, Timeout: 1500 * time.Millisecond}
	defer client.CloseIdleConnections()
	ticker := time.NewTicker(2 * time.Second)
	defer ticker.Stop()
	sampler := trafficSampler{}
	last := time.Now()
	reported := false
	for {
		select {
		case <-ctx.Done():
			return
		case <-ticker.C:
			request, e := http.NewRequestWithContext(ctx, "GET", fmt.Sprintf("http://127.0.0.1:%d/connections", port), nil)
			if e != nil {
				return
			}
			request.Header.Set("Authorization", "Bearer "+secret)
			response, e := client.Do(request)
			if e != nil {
				continue
			}
			var snapshot trafficSnapshot
			e = json.NewDecoder(io.LimitReader(response.Body, 8<<20)).Decode(&snapshot)
			response.Body.Close()
			if response.StatusCode != 200 || e != nil {
				if !reported {
					emit("log", "App monitor unavailable; connection remains active")
					reported = true
				}
				continue
			}
			if ctx.Err() != nil {
				return
			}
			now := time.Now()
			rows := sampler.sample(snapshot, now.Sub(last).Seconds())
			last = now
			emit("traffic", "", map[string]any{"apps": rows, "scope": "Sampled device-VPN connections; short-lived flows may be missed. Totals exclude tunnel overhead."})
		}
	}
}
