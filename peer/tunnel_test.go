package main

import (
	"context"
	"encoding/binary"
	"io"
	"net/netip"
	"strings"
	"testing"
	"time"

	"github.com/pion/webrtc/v4"
)

type testAdapter struct {
	input, output chan []byte
	closed        chan struct{}
}

func (a *testAdapter) Read(buf [][]byte, sizes []int, _ int) (int, error) {
	select {
	case p := <-a.input:
		sizes[0] = copy(buf[0], p)
		return 1, nil
	case <-a.closed:
		return 0, io.EOF
	}
}
func (a *testAdapter) Write(buf [][]byte, _ int) (int, error) {
	a.output <- append([]byte(nil), buf[0]...)
	return 1, nil
}
func (a *testAdapter) Close() error { close(a.closed); return nil }

func udp(src, dst netip.Addr, source, destination uint16) []byte {
	p := make([]byte, 30)
	p[0] = 0x45
	p[9] = 17
	binary.BigEndian.PutUint16(p[2:], uint16(len(p)))
	copy(p[12:16], src.AsSlice())
	copy(p[16:20], dst.AsSlice())
	binary.BigEndian.PutUint16(p[20:], source)
	binary.BigEndian.PutUint16(p[22:], destination)
	binary.BigEndian.PutUint16(p[24:], 10)
	p[28] = 42
	return p
}

func TestVideoBurstBudget(t *testing.T) {
	h, c := addresses("653493ac3fa2480eac40b768cd688511", true)
	video := udp(h, c, 47998, 53007)
	audio := udp(h, c, 48000, 53008)
	if !withinSendBudget(video, true, 96*1024) || withinSendBudget(video, true, 192*1024) ||
		!withinSendBudget(audio, true, 192*1024) || withinSendBudget(audio, true, 224*1024) {
		t.Fatal("unexpected video burst budget or lost audio reserve")
	}
}

func TestRetryAfterRouteChange(t *testing.T) {
	p := &connection{id: "old", host: true, other: "controller"}
	retry := message{From: "controller", Session: "new"}
	if p.supersedePending(message{From: "another", Session: "new"}) ||
		p.supersedePending(message{From: "controller", Session: "old"}) {
		t.Fatal("unrelated or duplicate offer replaced a pending connection")
	}
	if !p.supersedePending(retry) || p.phase.CompareAndSwap(negotiating, connected) {
		t.Fatal("failed handshake blocked retry or completed after replacement")
	}
	active := &connection{id: "old", host: true, other: "controller"}
	active.phase.Store(connected)
	outgoing := &connection{id: "old", other: "controller"}
	if active.supersedePending(retry) || !active.ready() || outgoing.supersedePending(retry) {
		t.Fatal("retry interrupted an established or outbound connection")
	}
}

func TestPacketScope(t *testing.T) {
	h, c := addresses("653493ac3fa2480eac40b768cd688511", true)
	packet := udp(c, h, 53007, 47999)
	if !allowed(packet, c, h, false) {
		t.Fatal("control packet blocked")
	}
	packet[6] = 0x20
	if allowed(packet, c, h, false) {
		t.Fatal("fragment accepted")
	}
	if allowed(udp(c, h, 53007, 47990), c, h, false) {
		t.Fatal("admin port accepted")
	}
	if allowed(udp(h, c, 47998, 53007), c, h, false) {
		t.Fatal("wrong endpoints accepted")
	}
}

func TestFrameCadence(t *testing.T) {
	c := frameCadence{}
	clearPacket := make([]byte, 60)
	clearPacket[9] = 17
	clearPacket[20], clearPacket[21] = 0xbb, 0x7e // UDP source port 47998
	clearPacket[28] = 0x90
	clearPacket[48] = 11
	c.observe(clearPacket)
	c.observe(clearPacket)
	encrypted := make([]byte, 65)
	copy(encrypted[:28], clearPacket)
	encrypted[39], encrypted[40] = 'V', 12
	c.observe(encrypted)
	c.observe(encrypted)
	c.observe(clearPacket)
	if !c.seen || c.count != 2 {
		t.Fatalf("duplicate packets or parity shards inflated received frame cadence: %d", c.count)
	}
}

func TestDirectTunnel(t *testing.T) {
	ctx, stop := context.WithTimeout(context.Background(), 15*time.Second)
	defer stop()
	getPeer := func() (*webrtc.PeerConnection, error) {
		var settings webrtc.SettingEngine
		settings.SetIncludeLoopbackCandidate(true)
		settings.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4})
		return webrtc.NewAPI(webrtc.WithSettingEngine(settings)).NewPeerConnection(webrtc.Configuration{})
	}
	makeAdapter := func() *testAdapter {
		return &testAdapter{make(chan []byte, 2), make(chan []byte, 2), make(chan struct{})}
	}
	host, client := makeAdapter(), makeAdapter()
	factory := func(a *testAdapter) func(netip.Prefix) (adapter, error) {
		return func(netip.Prefix) (adapter, error) { return a, nil }
	}
	next := func(events chan message, kind string) message {
		t.Helper()
		select {
		case m := <-events:
			if m.Kind != kind {
				t.Fatalf("wanted %s, received %v", kind, m)
			}
			return m
		case <-ctx.Done():
			t.Fatalf("timed out waiting for %s", kind)
			return message{}
		}
	}
	sid, hid, cid := "0123456789abcdef0123456789abcdef", "653493ac3fa2480eac40b768cd688511", "0a23456789abcdef0123456789abcdef"
	offers, answers := make(chan message, 8), make(chan message, 8)
	controller := start(ctx, sid, cid, hid, "", offers, getPeer, factory(client))
	defer controller.close()
	receiver := start(ctx, sid, hid, cid, next(offers, "offer").SDP, answers, getPeer, factory(host))
	defer receiver.close()
	controller.answers <- next(answers, "answer").SDP
	next(offers, "ready")
	next(answers, "ready")
	controller.control <- message{Kind: "pair-pin", Detail: "4712"}
	if m := next(answers, "pair-pin"); m.Detail != "4712" || m.Session != sid {
		t.Fatal("PIN not scoped to the direct session")
	}
	receiver.control <- message{Kind: "pair-result", Detail: "ok"}
	if m := next(offers, "pair-result"); m.Detail != "ok" {
		t.Fatal("pair acknowledgement missing")
	}
	controller.exchange <- "test"
	if m := next(answers, "exchange"); m.Detail != "test" || m.Session != sid {
		t.Fatal("file channel")
	}
	receiver.exchange <- "reply"
	if m := next(offers, "exchange"); m.Detail != "reply" {
		t.Fatal("reverse file channel")
	}
	thumbnail := "HD:" + strings.Repeat("A", 160001)
	receiver.control <- message{Kind: "hardware", Detail: "Y3B1CmdwdQoxNgp3aW4="}
	if m := next(offers, "hardware"); m.Detail != "Y3B1CmdwdQoxNgp3aW4=" || m.Session != sid {
		t.Fatal("missing device details")
	}
	receiver.control <- message{Kind: "wallpaper", Detail: thumbnail}
	if m := next(offers, "wallpaper"); m.Detail != thumbnail || m.Session != sid {
		t.Fatal("wallpaper transfer failed")
	}
	for _, value := range []string{"on", "off"} {
		controller.control <- message{Kind: "lock-after", Detail: value}
		if m := next(answers, "lock-after"); m.Detail != value || m.Session != sid {
			t.Fatal("lock preference must use the established session")
		}
	}
	h, c := addresses(hid, true)
	client.input <- udp(c, h, 50672, 47999)
	host.input <- udp(h, c, 47998, 50673)
	for _, a := range []*testAdapter{host, client} {
		select {
		case got := <-a.output:
			if got[28] != 42 {
				t.Fatal("payload altered")
			}
		case <-ctx.Done():
			t.Fatal("no payload")
		}
	}
	next(answers, "video")
	// Drive a frame larger than the old 64 KiB queue through both real WebRTC peers.
	for i := 0; i < 90; i++ {
		packet := append(udp(h, c, 47998, 50673), make([]byte, 1090)...)
		binary.BigEndian.PutUint16(packet[2:], uint16(len(packet)))
		binary.BigEndian.PutUint16(packet[24:], uint16(len(packet)-20))
		packet[29] = byte(i)
		select {
		case host.input <- packet:
		case <-ctx.Done():
			t.Fatal("video sender stalled")
		}
	}
	host.input <- udp(h, c, 48000, 50674)
	var seen [90]bool
	audio := false
	for i := 0; i < 91; i++ {
		select {
		case packet := <-client.output:
			if videoPacket(packet) {
				seen[packet[29]] = true
			} else if binary.BigEndian.Uint16(packet[20:22]) == 48000 {
				audio = true
			}
		case <-ctx.Done():
			t.Fatalf("burst stalled after %d packets", i)
		}
	}
	for i, ok := range seen {
		if !ok || !audio {
			t.Fatalf("missing media in burst: video %d received %v, audio %v", i, ok, audio)
		}
	}
	if stats := next(answers, "latency"); stats.RTTMs < 1 || stats.Session != sid {
		t.Fatal("direct path latency missing")
	}
	controller.close()
	next(answers, "error")
}
