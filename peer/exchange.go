package main

import (
	"github.com/pion/webrtc/v4"
	"time"
)

// Ordered reliable delivery, independent of the lossy video channel.
// Keep the SCTP queue small so a copy cannot monopolize the input path.
func (p *connection) installExchange(dc *webrtc.DataChannel, out chan<- message) {
	dc.OnMessage(func(m webrtc.DataChannelMessage) {
		if p.ready() && m.IsString && len(m.Data) > 0 && len(m.Data) <= 16384 {
			p.notify(out, message{Kind: "exchange", Detail: string(m.Data)})
		}
	})
	dc.OnOpen(func() {
		go func() {
			for {
				select {
				case <-p.ctx.Done():
					return
				case data := <-p.exchange:
					for dc.BufferedAmount() > 32768 {
						select {
						case <-p.ctx.Done():
							return
						case <-time.After(12 * time.Millisecond):
						}
					}
					if dc.SendText(data) != nil {
						return
					}
					if len(data) > 1024 {
						select {
						case <-p.ctx.Done():
							return
						case <-time.After(16 * time.Millisecond):
						}
					}
				}
			}
		}()
	})
}
