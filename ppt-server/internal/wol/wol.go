package wol

import (
	"errors"
	"net"
	"strings"
	"time"
)

// ParseMAC 解析常见格式的 MAC 地址。
func ParseMAC(s string) (net.HardwareAddr, error) {
	clean := strings.NewReplacer(":", "", "-", "", ".", "", " ", "").Replace(strings.TrimSpace(s))
	if len(clean) != 12 {
		return nil, errors.New("MAC 地址格式不正确")
	}
	b := make([]byte, 6)
	for i := 0; i < 6; i++ {
		var v byte
		for j := 0; j < 2; j++ {
			c := clean[i*2+j]
			var n byte
			switch {
			case c >= '0' && c <= '9':
				n = c - '0'
			case c >= 'a' && c <= 'f':
				n = c - 'a' + 10
			case c >= 'A' && c <= 'F':
				n = c - 'A' + 10
			default:
				return nil, errors.New("MAC 地址包含非法字符")
			}
			v = v<<4 | n
		}
		b[i] = v
	}
	return net.HardwareAddr(b), nil
}

// MagicPacket 构造 102 字节 WOL 魔术包。
func MagicPacket(mac net.HardwareAddr) []byte {
	p := make([]byte, 0, 102)
	for i := 0; i < 6; i++ {
		p = append(p, 0xFF)
	}
	for i := 0; i < 16; i++ {
		p = append(p, mac...)
	}
	return p
}

// Wake 向局域网广播魔术包。broadcast 为空时使用 255.255.255.255。
func Wake(macStr, broadcast string) error {
	mac, err := ParseMAC(macStr)
	if err != nil {
		return err
	}
	packet := MagicPacket(mac)

	targets := map[string]bool{"255.255.255.255": true}
	if broadcast != "" {
		targets[broadcast] = true
	}
	// 同时向各网卡的定向广播地址发送，兼容部分交换机/路由器配置。
	if ifaces, err := net.Interfaces(); err == nil {
		for _, iface := range ifaces {
			if iface.Flags&net.FlagUp == 0 || iface.Flags&net.FlagBroadcast == 0 {
				continue
			}
			addrs, err := iface.Addrs()
			if err != nil {
				continue
			}
			for _, a := range addrs {
				ipn, ok := a.(*net.IPNet)
				if !ok || ipn.IP.To4() == nil {
					continue
				}
				ip := ipn.IP.To4()
				mask := ipn.Mask
				bcast := make(net.IP, 4)
				for i := 0; i < 4; i++ {
					bcast[i] = ip[i] | ^mask[i]
				}
				targets[bcast.String()] = true
			}
		}
	}

	conn, err := net.ListenUDP("udp4", &net.UDPAddr{IP: net.IPv4zero, Port: 0})
	if err != nil {
		return err
	}
	defer conn.Close()

	var lastErr error
	for host := range targets {
		for _, port := range []int{9, 7} {
			dst := &net.UDPAddr{IP: net.ParseIP(host), Port: port}
			if dst.IP == nil {
				continue
			}
			_ = conn.SetWriteDeadline(time.Now().Add(2 * time.Second))
			if _, err := conn.WriteToUDP(packet, dst); err != nil {
				lastErr = err
			}
		}
	}
	return lastErr
}
