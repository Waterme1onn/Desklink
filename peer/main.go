package main

import (
	"context"
	"crypto/rand"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"net/http"
	"os"
	"strings"
	"time"

	"github.com/coder/websocket"
	"github.com/coder/websocket/wsjson"
	"github.com/pion/webrtc/v4"
)

type message struct {
	Versions    map[string]string `json:"versions,omitempty"`
	Kind        string            `json:"kind"`
	To          string            `json:"to,omitempty"`
	From        string            `json:"from,omitempty"`
	Session     string            `json:"session,omitempty"`
	SDP         string            `json:"sdp,omitempty"`
	Devices     []string          `json:"devices"`
	SignedIn    []string          `json:"signedIn,omitempty"`
	Address     string            `json:"address,omitempty"`
	Detail      string            `json:"detail,omitempty"`
	RTTMs       int               `json:"rttMs,omitempty"`
	FPS         int               `json:"fps,omitempty"`
	VideoKbps   *int              `json:"videoKbps,omitempty"`
	FromVersion *string           `json:"fromVersion,omitempty"`
}

type config struct {
	Device, Cookie, Version, Ticket, AssistID, Owner string
	Receive                                          bool
}

var renewSignal = errors.New("renewing account connection")

func main() {
	decoder := json.NewDecoder(os.Stdin)
	var cfg config
	if err := decoder.Decode(&cfg); err != nil || cfg.Device == "" || (cfg.Cookie == "" && cfg.Ticket == "") {
		return
	}
	if cfg.Ticket != "" {
		if _, err := hex.DecodeString(cfg.Ticket); err != nil || len(cfg.Ticket) != 64 || cfg.Cookie != "" {
			return
		}
	}
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	commands := make(chan message, 2)
	signals := make(chan message, 8)
	var active *connection
	defer func() {
		if active != nil {
			active.close()
		}
	}()
	go func() {
		defer cancel()
		for {
			var command message
			if decoder.Decode(&command) != nil || command.Kind == "exit" {
				return
			}
			select {
			case commands <- command:
			case <-ctx.Done():
				return
			}
		}
	}()
	for ctx.Err() == nil {
		err := signal(ctx, cfg, commands, signals, &active)
		if cfg.Ticket != "" {
			if err != nil && ctx.Err() == nil {
				emit(message{Kind: "signal-error", Detail: err.Error()})
			}
			return
		}
		if ctx.Err() != nil {
			return
		}
		if errors.Is(err, renewSignal) {
			continue
		}
		emit(message{Kind: "signal-error", Detail: err.Error()})
		select {
		case <-ctx.Done():
			return
		case <-time.After(3 * time.Second):
		}
	}
}

func emit(m message) { _ = json.NewEncoder(os.Stdout).Encode(m) }

func signal(ctx context.Context, cfg config, commands <-chan message, signals chan message, active **connection) error {
	url := "wss://dove.best/api/account/desk-signal?update=1&device=" + cfg.Device
	if cfg.Version != "" {
		url += "&version=" + cfg.Version
	}
	if cfg.Receive {
		url += "&receive=1"
	}
	deadline, stop := context.WithTimeout(ctx, 12*time.Second)
	headers := http.Header{"Cookie": []string{"__Host-dove_account=" + cfg.Cookie}}
	if cfg.Ticket != "" {
		url = "wss://dove.best/api/desk-assist"
		role := "guest"
		if cfg.Receive {
			role = "host"
		}
		headers = http.Header{"X-Desk-Ticket": {cfg.Ticket}, "X-Desk-Role": {role}}
		headers.Set("X-Desk-ID", cfg.AssistID)
		if cfg.Receive {
			headers.Set("X-Desk-Owner", cfg.Owner)
		}
	}
	ws, response, err := websocket.Dial(deadline, url, &websocket.DialOptions{
		HTTPHeader: headers,
		HTTPClient: &http.Client{CheckRedirect: func(_ *http.Request, _ []*http.Request) error { return http.ErrUseLastResponse }},
	})
	stop()
	if err != nil {
		if response != nil {
			return fmt.Errorf("HTTP %d", response.StatusCode)
		}
		return errors.New("connection to dove.best failed")
	}
	defer ws.CloseNow()
	ws.SetReadLimit(20000)
	sessionCtx, endSession := context.WithCancel(ctx)
	defer endSession()
	incoming := make(chan message, 8)
	failed := make(chan error, 1)
	go func() {
		for {
			var m message
			if e := wsjson.Read(sessionCtx, ws, &m); e != nil {
				failed <- e
				return
			}
			select {
			case incoming <- m:
			case <-sessionCtx.Done():
				return
			}
		}
	}()
	send := func(m message) error {
		t, stop := context.WithTimeout(sessionCtx, 5*time.Second)
		defer stop()
		return wsjson.Write(t, ws, m)
	}
	peer := *active
	defer func() {
		if peer != nil && !peer.ready() {
			peer.close()
			peer = nil
		}
		*active = peer
	}()
	heartbeat := time.NewTicker(35 * time.Second)
	defer heartbeat.Stop()
	lastPong := time.Now()
	ticks := time.NewTicker(250 * time.Millisecond)
	defer ticks.Stop()
	expiry := time.NewTimer(10 * time.Minute)
	defer expiry.Stop()
	emit(message{Kind: "online"})
	for {
		select {
		case <-ctx.Done():
			return ctx.Err()
		case e := <-failed:
			return e
		case <-heartbeat.C:
			if time.Since(lastPong) > 80*time.Second {
				return errors.New("signaling heartbeat timed out")
			}
			if err := send(message{Kind: "ping"}); err != nil {
				return err
			}
		case <-expiry.C:
			// Revalidate server session between connections without interrupting an active stream.
			if peer == nil {
				return renewSignal
			}
			expiry.Reset(time.Minute)
		case <-ticks.C:
			if peer != nil && time.Since(peer.started) > 30*time.Second && peer.phase.CompareAndSwap(negotiating, superseded) {
				peer.close()
				peer = nil
				emit(message{Kind: "error", Detail: "no direct UDP path"})
			}
		case m := <-signals:
			if peer == nil || m.Session != peer.id {
				continue
			}
			switch m.Kind {
			case "offer", "answer", "busy":
				if err := send(m); err != nil {
					return err
				}
			case "error":
				if peer.host {
					_ = send(message{Kind: "busy", Session: peer.id, To: peer.other})
				}
				peer.close()
				peer = nil
				emit(m)
			default:
				if cfg.Ticket != "" && m.Kind == "exchange" {
					continue
				}
				emit(m)
			}
		case cmd := <-commands:
			if cfg.Ticket != "" {
				if (cmd.Kind == "assist-accept" || cmd.Kind == "assist-preparing") && cfg.Receive {
					if err := send(message{Kind: cmd.Kind}); err != nil {
						return err
					}
					continue
				}
				if cmd.Kind != "disconnect" && cmd.Kind != "connect" && cmd.Kind != "pair-pin" && cmd.Kind != "pair-result" {
					continue
				}
			}
			if cmd.Kind == "update-status" {
				if err := send(cmd); err != nil {
					return err
				}
				continue
			}
			if cmd.Kind == "exchange" && peer != nil && peer.id == cmd.Session && peer.ready() && len(cmd.Detail) <= 16384 {
				select {
				case peer.exchange <- cmd.Detail:
				default:
					emit(message{Kind: "exchange", Session: peer.id, Detail: "reset"})
				}
				continue
			}
			if (cmd.Kind == "pair-pin" || cmd.Kind == "pair-result" || cmd.Kind == "lock-after" || cmd.Kind == "wallpaper" || cmd.Kind == "hardware") && peer != nil && peer.id == cmd.Session {
				select {
				case peer.control <- cmd:
				default:
				}
				continue
			}
			if cmd.Kind == "disconnect" {
				if peer != nil {
					peer.close()
					peer = nil
				}
				emit(message{Kind: "closed"})
			}
			if cmd.Kind != "connect" {
				continue
			}
			if peer != nil {
				emit(message{Kind: "error", Detail: "already connected"})
				continue
			}
			var raw [16]byte
			if _, err := rand.Read(raw[:]); err != nil {
				return err
			}
			peer = start(ctx, hex.EncodeToString(raw[:]), cfg.Device, cmd.To, "", signals, newPeer, openAdapter)
		case m := <-incoming:
			if cfg.Ticket != "" {
				if m.Kind == "answer" {
					m.From = cfg.Ticket[:32]
				}
				if m.Kind == "offer" {
					m.From = cfg.Ticket[32:]
				}
			}
			switch m.Kind {
			case "assist-request", "assist-ready", "assist-exhausted", "assist-preparing":
				if cfg.Ticket != "" {
					emit(message{Kind: m.Kind})
				}
			case "pong":
				lastPong = time.Now()
			case "check-update":
				if cfg.Receive {
					emit(m)
				}
			case "presence", "update-status":
				emit(m)
			case "offer":
				if peer != nil && peer.host && peer.other == m.From && peer.id == m.Session {
					continue
				}
				if cfg.Receive && peer != nil && peer.supersedePending(m) {
					peer.close()
					emit(message{Kind: "superseded", Session: peer.id})
					peer = nil
				}
				if !cfg.Receive || peer != nil {
					if err := send(message{Kind: "busy", To: m.From, Session: m.Session}); err != nil {
						return err
					}
					continue
				}
				peer = start(ctx, m.Session, cfg.Device, m.From, m.SDP, signals, newPeer, openAdapter)
				emit(message{Kind: "incoming", Session: m.Session, From: m.From, FromVersion: m.FromVersion})
			case "answer":
				if peer != nil && !peer.host && peer.id == m.Session && peer.other == m.From {
					emit(message{Kind: "remote-version", Session: m.Session, FromVersion: m.FromVersion})
					select {
					case peer.answers <- m.SDP:
					default:
					}
				}
			case "offline", "busy":
				if peer != nil && peer.id == m.Session && !peer.host {
					peer.close()
					peer = nil
					emit(m)
				}
			}
		}
	}
}

func newPeer() (*webrtc.PeerConnection, error) {
	var settings webrtc.SettingEngine
	settings.SetNetworkTypes([]webrtc.NetworkType{webrtc.NetworkTypeUDP4, webrtc.NetworkTypeUDP6})
	settings.SetIncludeLoopbackCandidate(false)
	settings.SetInterfaceFilter(func(name string) bool { return !strings.HasPrefix(name, "DoveDesk-P2P") })
	// No TURN server is configured. DTLS verifies peers against the fingerprints exchanged in SDP.
	return webrtc.NewAPI(webrtc.WithSettingEngine(settings)).NewPeerConnection(webrtc.Configuration{
		ICEServers: []webrtc.ICEServer{{URLs: []string{"stun:stun.cloudflare.com:3478"}}},
	})
}

func gather(ctx context.Context, pc *webrtc.PeerConnection, description webrtc.SessionDescription) (string, error) {
	done := webrtc.GatheringCompletePromise(pc)
	if err := pc.SetLocalDescription(description); err != nil {
		return "", err
	}
	select {
	case <-ctx.Done():
		return "", ctx.Err()
	case <-done:
	case <-time.After(4 * time.Second):
	}
	local := pc.LocalDescription()
	if local == nil || !strings.Contains(local.SDP, "a=candidate:") {
		return "", errors.New("no UDP candidates")
	}
	return local.SDP, nil
}
