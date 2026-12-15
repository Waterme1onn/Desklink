package main

import (
	"context"
	"encoding/binary"
	"encoding/hex"
	"errors"
	"fmt"
	"net/netip"
	"strings"
	"sync/atomic"
	"time"

	"github.com/pion/webrtc/v4"
)

const mtu = 1280

// Only called for validated IPv4 packets from the host.
func videoPacket(frame []byte) bool {
	return frame[9] == 17 && binary.BigEndian.Uint16(frame[20:22]) == 47998
}

// Allow a video burst to drain without discarding the tail of each frame.
// Keep a separate reserve for audio, session setup and input responses.
func withinSendBudget(frame []byte, host bool, queued uint64) bool {
	if !host {
		return queued < 64*1024
	}
	if videoPacket(frame) {
		return queued < 192*1024
	}
	return queued < 224*1024
}

type adapter interface {
	Read([][]byte, []int, int) (int, error)
	Write([][]byte, int) (int, error)
	Close() error
}

const (
	negotiating uint32 = iota
	connected
	superseded
)

type connection struct {
	id, own, other string
	host           bool
	started        time.Time
	cancel         context.CancelFunc
	ctx            context.Context
	answers        chan string
	control        chan message
	exchange       chan string
	phase          atomic.Uint32
	done           chan struct{}
}

func (p *connection) ready() bool {
	return p.phase.Load() == connected
}

// A new offer from the same device can replace only an unfinished inbound
// handshake. The final data-channel handshake and the retry race for this state.
func (p *connection) supersedePending(offer message) bool {
	return p.host && p.other == offer.From && offer.Session != p.id &&
		p.phase.CompareAndSwap(negotiating, superseded)
}

func start(ctx context.Context, id, own, other, sdp string, out chan<- message,
	getPeer func() (*webrtc.PeerConnection, error), getAdapter func(netip.Prefix) (adapter, error)) *connection {
	ctx, cancel := context.WithCancel(ctx)
	p := &connection{id: id, own: own, other: other, host: sdp != "", started: time.Now(), cancel: cancel, ctx: ctx, answers: make(chan string, 1), exchange: make(chan string, 32), control: make(chan message, 2), done: make(chan struct{})}
	go func() {
		var err error
		defer func() {
			if err != nil && ctx.Err() == nil {
				p.notify(out, message{Kind: "error", Detail: err.Error()})
			}
			close(p.done)
		}()
		err = p.run(sdp, out, getPeer, getAdapter)
	}()
	return p
}
func (p *connection) close() {
	p.cancel()
	select {
	case <-p.done:
	case <-time.After(time.Second):
	}
}
func (p *connection) notify(out chan<- message, m message) {
	m.Session = p.id
	m.To = p.other
	select {
	case out <- m:
	case <-p.ctx.Done():
	}
}

func addresses(id string, host bool) (netip.Addr, netip.Addr) {
	// Keep the host's /30 stable across pair and stream. No default route is added.
	b, _ := hex.DecodeString(id)
	server := netip.AddrFrom4([4]byte{198, 18 + (b[0] & 1), b[1], (b[2] & 252) + 1})
	client := server.Next()
	if host {
		return server, client
	}
	return client, server
}

func (p *connection) run(sdp string, out chan<- message,
	getPeer func() (*webrtc.PeerConnection, error), getAdapter func(netip.Prefix) (adapter, error)) error {
	bytes, err := hex.DecodeString(p.id)
	if err != nil || len(bytes) != 16 {
		return errors.New("invalid session ID")
	}
	hostID := p.other
	if p.host {
		hostID = p.own
	}
	if raw, e := hex.DecodeString(hostID); e != nil || len(raw) != 16 {
		return errors.New("invalid device ID")
	}
	pc, err := getPeer()
	if err != nil {
		return err
	}
	defer pc.Close()
	local, remote := addresses(hostID, p.host)
	packets := make(chan []byte, 64)
	videoPackets := make(chan []byte, 256)
	open := make(chan *webrtc.DataChannel, 1)
	linkError := make(chan error, 1)
	report := func(err error) {
		select {
		case linkError <- err:
		default:
		}
	}
	remoteReady := make(chan struct{}, 1)
	videoStarted := make(chan struct{}, 1)
	controlReady := make(chan *webrtc.DataChannel, 1)
	receivedPair := make(chan message, 4)
	var exchangeInstalled atomic.Bool
	var controlInstalled atomic.Bool
	var gotCover, gotHardware atomic.Bool
	install := func(dc *webrtc.DataChannel) {
		if dc.Label() == "desklink-exchange-v1" && !exchangeInstalled.Swap(true) {
			p.installExchange(dc, out)
			return
		}
		if dc.Label() == "dovedesk-pair-v1" && !controlInstalled.Swap(true) {
			var cover strings.Builder
			dc.OnOpen(func() { controlReady <- dc })
			dc.OnMessage(func(m webrtc.DataChannelMessage) {
				if !m.IsString || !p.ready() {
					return
				}
				value := string(m.Data)
				var packet message
				if !p.host && !gotCover.Load() && len(value) > 3 && len(value) <= 16003 && (strings.HasPrefix(value, "hd+") || strings.HasPrefix(value, "hd!")) {
					if cover.Len()+len(value)-3 > 800000 {
						gotCover.Store(true)
						return
					}
					cover.WriteString(value[3:])
					if value[2] == '!' && gotCover.CompareAndSwap(false, true) {
						packet = message{Kind: "wallpaper", Detail: cover.String()}
					}
				}
				if !p.host && len(value) > 9 && len(value) <= 3081 && strings.HasPrefix(value, "hardware:") && gotHardware.CompareAndSwap(false, true) {
					packet = message{Kind: "hardware", Detail: value[9:]}
				}
				if !p.host && len(value) == 40966 && strings.HasPrefix(value, "cover:") && gotCover.CompareAndSwap(false, true) {
					packet = message{Kind: "wallpaper", Detail: value[6:]}
				}
				if p.host && pinValid(value) {
					packet = message{Kind: "pair-pin", Detail: value}
				}
				if p.host && (value == "lock-on" || value == "lock-off") {
					packet = message{Kind: "lock-after", Detail: value[5:]}
				}
				if !p.host && (value == "ok" || value == "error") {
					packet = message{Kind: "pair-result", Detail: value}
				}
				if packet.Kind != "" {
					select {
					case receivedPair <- packet:
					default:
					}
				}
			})
			return
		}
		if dc.Label() != "dovedesk-v1" {
			_ = dc.Close()
			return
		}
		dc.OnClose(func() { report(errors.New("peer disconnected")) })
		dc.OnError(report)
		dc.OnOpen(func() {
			select {
			case open <- dc:
			default:
			}
		})
		dc.OnMessage(func(m webrtc.DataChannelMessage) {
			if m.IsString {
				return
			}
			if len(m.Data) == 1 && m.Data[0] == 1 {
				select {
				case remoteReady <- struct{}{}:
				default:
				}
			} else if len(m.Data) == 1 && m.Data[0] == 2 {
				report(errors.New("peer disconnected"))
			} else if allowed(m.Data, remote, local, !p.host) {
				// Pion already copies each message out of its reusable read buffer.
				queue := packets
				if !p.host && videoPacket(m.Data) {
					queue = videoPackets
				}
				select {
				case queue <- m.Data:
				default:
				}
			}
		})
	}
	pc.OnConnectionStateChange(func(state webrtc.PeerConnectionState) {
		if state == webrtc.PeerConnectionStateFailed {
			report(errors.New("no direct path, or direct path lost"))
		}
	})
	var description webrtc.SessionDescription
	if p.host {
		pc.OnDataChannel(install)
		if err = pc.SetRemoteDescription(webrtc.SessionDescription{Type: webrtc.SDPTypeOffer, SDP: sdp}); err != nil {
			return err
		}
		description, err = pc.CreateAnswer(nil)
	} else {
		ordered, maxRetransmits := false, uint16(0)
		dc, e := pc.CreateDataChannel("dovedesk-v1", &webrtc.DataChannelInit{Ordered: &ordered, MaxRetransmits: &maxRetransmits})
		if e != nil {
			return e
		}
		install(dc)
		control, e := pc.CreateDataChannel("dovedesk-pair-v1", nil)
		if e != nil {
			return e
		}
		install(control)
		exchange, e := pc.CreateDataChannel("desklink-exchange-v1", nil)
		if e != nil {
			return e
		}
		install(exchange)
		description, err = pc.CreateOffer(nil)
	}
	if err != nil {
		return err
	}
	sdp, err = gather(p.ctx, pc, description)
	if err != nil {
		return err
	}
	kind := "offer"
	if p.host {
		kind = "answer"
	}
	p.notify(out, message{Kind: kind, SDP: sdp})
	if !p.host {
		select {
		case <-p.ctx.Done():
			return p.ctx.Err()
		case sdp = <-p.answers:
			if err = pc.SetRemoteDescription(webrtc.SessionDescription{Type: webrtc.SDPTypeAnswer, SDP: sdp}); err != nil {
				return err
			}
		}
	}
	var dc *webrtc.DataChannel
	select {
	case <-p.ctx.Done():
		return p.ctx.Err()
	case err = <-linkError:
		return err
	case dc = <-open:
	}
	if err = direct(pc); err != nil {
		return err
	}
	nic, err := getAdapter(netip.PrefixFrom(local, 30))
	if err != nil {
		return fmt.Errorf("Windows adapter: %w", err)
	}
	defer nic.Close()
	go func() {
		buffer := [][]byte{make([]byte, mtu+64)}
		sizes := make([]int, 1)
		videoReported := false
		for p.ctx.Err() == nil {
			n, err := nic.Read(buffer, sizes, 0)
			if err != nil {
				report(err)
				return
			}
			if n == 0 || sizes[0] > mtu {
				continue
			}
			frame := buffer[0][:sizes[0]]
			if !allowed(frame, local, remote, p.host) || !withinSendBudget(frame, p.host, dc.BufferedAmount()) {
				continue
			}
			if err = dc.Send(frame); err != nil {
				report(err)
				return
			}
			if p.host && !videoReported && p.ready() && videoPacket(frame) {
				videoReported = true
				videoStarted <- struct{}{}
			}
		}
	}()
	rdy := time.NewTicker(400 * time.Millisecond)
	defer rdy.Stop()
	_ = dc.Send([]byte{1})
	var pairing *webrtc.DataChannel
	var commands <-chan message
	var cadence frameCadence
	var videoBytes int64
	var intervalStart time.Time
	for {
		select {
		case <-p.ctx.Done():
			for i := 0; i < 3; i++ {
				_ = dc.Send([]byte{2})
				time.Sleep(25 * time.Millisecond)
			}
			return p.ctx.Err()
		case err = <-linkError:
			return err
		case <-rdy.C:
			_ = dc.Send([]byte{1})
			if p.ready() {
				stats, ok := pc.SCTP().Transport().ICETransport().GetSelectedCandidatePairStats()
				// Windows can report a completed loopback check within one clock tick.
				if ok && (stats.CurrentRoundTripTime > 0 || stats.ResponsesReceived > 0) {
					p.notify(out, message{Kind: "latency", RTTMs: max(1, int(stats.CurrentRoundTripTime*1000+.5))})
				}
				now := time.Now()
				if cadence.seen && !intervalStart.IsZero() {
					fps := int(float64(cadence.count)/now.Sub(intervalStart).Seconds() + .5)
					kbps := int(float64(videoBytes)*8/1000/now.Sub(intervalStart).Seconds() + .5)
					p.notify(out, message{Kind: "video-fps", FPS: fps, VideoKbps: &kbps})
				}
				cadence.count = 0
				videoBytes = 0
				intervalStart = now
			}
		case pairing = <-controlReady:
			commands = p.control
		case cmd := <-commands:
			if p.ready() && p.host && cmd.Kind == "hardware" && len(cmd.Detail) > 0 && len(cmd.Detail) <= 3072 {
				_ = pairing.SendText("hardware:" + cmd.Detail)
			}
			if p.ready() && p.host && cmd.Kind == "wallpaper" && strings.HasPrefix(cmd.Detail, "HD:") && len(cmd.Detail) <= 800000 {
				go func(channel *webrtc.DataChannel, data string) {
					for len(data) > 16000 {
						if channel.SendText("hd+"+data[:16000]) != nil {
							return
						}
						data = data[16000:]
						select {
						case <-p.ctx.Done():
							return
						case <-time.After(35 * time.Millisecond):
						}
					}
					_ = channel.SendText("hd!" + data)
				}(pairing, cmd.Detail)
			} else if p.ready() && p.host && cmd.Kind == "wallpaper" && len(cmd.Detail) == 40960 {
				_ = pairing.SendText("cover:" + cmd.Detail)
			}
			if p.ready() && ((!p.host && cmd.Kind == "pair-pin" && pinValid(cmd.Detail)) ||
				(p.host && cmd.Kind == "pair-result" && (cmd.Detail == "ok" || cmd.Detail == "error"))) {
				_ = pairing.SendText(cmd.Detail)
			}
			if p.ready() && !p.host && cmd.Kind == "lock-after" && (cmd.Detail == "on" || cmd.Detail == "off") {
				_ = pairing.SendText("lock-" + cmd.Detail)
			}
		case m := <-receivedPair:
			p.notify(out, m)
		case <-videoStarted:
			p.notify(out, message{Kind: "video"})
		case <-remoteReady:
			if p.phase.CompareAndSwap(negotiating, connected) {
				_ = dc.Send([]byte{1})
				rdy.Reset(2 * time.Second)
				p.notify(out, message{Kind: "ready", Address: remote.String(), Detail: kind})
			}
		case frame := <-packets:
			if _, err = nic.Write([][]byte{frame}, 0); err != nil {
				return err
			}
		case frame := <-videoPackets:
			if _, err = nic.Write([][]byte{frame}, 0); err != nil {
				return err
			}
			cadence.observe(frame)
			videoBytes += int64(len(frame))
		}
	}
}

type frameCadence struct {
	recent [256]uint32
	count  int
	seen   bool
}

func (c *frameCadence) observe(ip []byte) {
	if len(ip) < 28+32 || ip[9] != 17 || binary.BigEndian.Uint16(ip[20:22]) != 47998 {
		return
	}
	packet := ip[28:]
	var index uint32
	// Apollo exposes a frame index in the clear RTP payload or in the AES-GCM prefix.
	if packet[8] == 0 && packet[9] == 0 && packet[10] == 0 && packet[11] == 'V' {
		index = binary.LittleEndian.Uint32(packet[12:16])
	} else if packet[0] == 0x90 {
		index = binary.LittleEndian.Uint32(packet[20:24])
	}
	slot := index % uint32(len(c.recent))
	if index != 0 && c.recent[slot] != index {
		c.recent[slot] = index
		c.count++
		c.seen = true
	}
}

func pinValid(value string) bool {
	if len(value) != 4 {
		return false
	}
	for _, b := range []byte(value) {
		if b < '0' || b > '9' {
			return false
		}
	}
	return true
}

func direct(pc *webrtc.PeerConnection) error {
	pair, err := pc.SCTP().Transport().ICETransport().GetSelectedCandidatePair()
	if err != nil {
		return err
	}
	if pair == nil || pair.Local.Typ == webrtc.ICECandidateTypeRelay || pair.Remote.Typ == webrtc.ICECandidateTypeRelay {
		return errors.New("no direct candidate pair")
	}
	return nil
}

func allowed(packet []byte, from, to netip.Addr, fromHost bool) bool {
	if len(packet) < 24 || len(packet) > mtu || packet[0] != 0x45 ||
		int(binary.BigEndian.Uint16(packet[2:4])) != len(packet) ||
		binary.BigEndian.Uint16(packet[6:8])&0x3fff != 0 {
		return false
	}
	if [4]byte(packet[12:16]) != from.As4() || [4]byte(packet[16:20]) != to.As4() {
		return false
	}
	offset := 22
	if fromHost {
		offset = 20
	}
	port := binary.BigEndian.Uint16(packet[offset : offset+2])
	switch packet[9] {
	case 6:
		return len(packet) >= 40 && (port == 47984 || port == 47989 || port == 48010)
	case 17:
		return len(packet) >= 28 && (port == 47998 || port == 47999 || port == 48000 || port == 48002 || port == 48010)
	}
	return false
}
