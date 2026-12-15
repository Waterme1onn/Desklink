package main

import (
	"net/netip"

	"golang.zx2c4.com/wireguard/tun"
	"golang.zx2c4.com/wireguard/windows/tunnel/winipcfg"
)

func openAdapter(local netip.Prefix) (adapter, error) {
	dev, err := tun.CreateTUN("DoveDesk-P2P-"+local.Addr().String(), mtu)
	if err != nil {
		return nil, err
	}
	luid := winipcfg.LUID(dev.(*tun.NativeTun).LUID())
	settings, err := luid.IPInterface(winipcfg.AddressFamily(2))
	if err == nil {
		settings.NLMTU = mtu
		settings.DadTransmits = 0
		err = settings.Set()
	}
	if err == nil {
		err = luid.AddIPAddress(local)
	}
	if err != nil {
		_ = dev.Close()
		return nil, err
	}
	return dev, nil
}
