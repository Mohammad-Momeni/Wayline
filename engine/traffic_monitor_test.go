package main

import (
	"bufio"
	"context"
	"encoding/json"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"strconv"
	"strings"
	"testing"
	"time"
)

func TestTrafficSamplerDirectionsAndDeltas(t *testing.T) {
	sampler := trafficSampler{}
	parse := func(value string) trafficSnapshot {
		var s trafficSnapshot
		if e := json.Unmarshal([]byte(value), &s); e != nil {
			t.Fatal(e)
		}
		return s
	}
	first := parse(`{"connections":[{"id":"one","upload":100,"download":900,"metadata":{"processPath":"browser"}}]}`)
	rows := sampler.sample(first, 1)
	if len(rows) != 1 || rows[0].Upload != 100 || rows[0].Download != 900 || rows[0].UpRate != 100 || rows[0].DownRate != 900 {
		t.Fatal(rows)
	}
	next := parse(`{"connections":[{"id":"one","upload":150,"download":1100,"metadata":{"processPath":"browser"}}]}`)
	rows = sampler.sample(next, 2)
	if rows[0].Upload != 150 || rows[0].Download != 1100 || rows[0].UpRate != 25 || rows[0].DownRate != 100 {
		t.Fatal(rows)
	}
	rows = sampler.sample(trafficSnapshot{}, 1)
	if rows[0].Connections != 0 || rows[0].UpRate != 0 || rows[0].Upload != 150 {
		t.Fatal(rows)
	}
	unknown := sampler.sample(parse(`{"connections":[{"id":"two","upload":7,"download":12,"metadata":{}}]}`), 1)
	if len(unknown) != 2 {
		t.Fatal(unknown)
	}
}
func TestTrafficControllerStartsWithAuthentication(t *testing.T) {
	binary := os.Getenv("WAYLINE_SINGBOX")
	if binary == "" {
		t.Skip("set WAYLINE_SINGBOX")
	}
	port, secret, e := monitorEndpoint()
	if e != nil {
		t.Fatal(e)
	}
	c := Config{ListenPort: 1080, monitorPort: port, monitorSecret: secret}
	config := tunConfig(c, []string{"192.0.2.53"}, nil, 1090)
	config["inbounds"] = []any{map[string]any{"type": "mixed", "listen": "127.0.0.1", "listen_port": 0}}
	path := filepath.Join(t.TempDir(), "config.json")
	data, _ := json.Marshal(config)
	if e = os.WriteFile(path, data, 0600); e != nil {
		t.Fatal(e)
	}
	ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
	defer cancel()
	cmd := exec.CommandContext(ctx, binary, "run", "-c", path)
	configureProcess(cmd)
	pipe, e := cmd.StdoutPipe()
	if e != nil {
		t.Fatal(e)
	}
	cmd.Stderr = cmd.Stdout
	if e = cmd.Start(); e != nil {
		t.Fatal(e)
	}
	defer func() { cancel(); cmd.Wait() }()
	started := false
	scanner := bufio.NewScanner(pipe)
	output := ""
	for scanner.Scan() {
		line := scanner.Text()
		output += line + "\n"
		if strings.Contains(line, "sing-box started") {
			started = true
			break
		}
	}
	if !started {
		t.Fatal(output)
	}
	client := &http.Client{Transport: &http.Transport{Proxy: nil}, Timeout: time.Second}
	defer client.CloseIdleConnections()
	url := "http://127.0.0.1:" + strconv.Itoa(port) + "/connections"
	response, e := client.Get(url)
	if e != nil {
		t.Fatal(e)
	}
	response.Body.Close()
	if response.StatusCode != 401 {
		t.Fatal("unauthenticated controller", response.StatusCode)
	}
	request, _ := http.NewRequest("GET", url, nil)
	request.Header.Set("Authorization", "Bearer "+secret)
	response, e = client.Do(request)
	if e != nil {
		t.Fatal(e)
	}
	defer response.Body.Close()
	var snapshot trafficSnapshot
	if response.StatusCode != 200 || json.NewDecoder(response.Body).Decode(&snapshot) != nil {
		t.Fatal("authenticated sample failed", response.StatusCode)
	}
}
