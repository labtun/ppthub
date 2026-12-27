package wol

import (
	"bytes"
	"testing"
)

func TestParseMAC(t *testing.T) {
	for _, s := range []string{"AA:BB:CC:DD:EE:FF", "aa-bb-cc-dd-ee-ff", "AABBCCDDEEFF", "aa.bb.cc.dd.ee.ff"} {
		mac, err := ParseMAC(s)
		if err != nil {
			t.Fatalf("ParseMAC(%q): %v", s, err)
		}
		if !bytes.Equal(mac, []byte{0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF}) {
			t.Fatalf("ParseMAC(%q) = %v", s, mac)
		}
	}
	if _, err := ParseMAC("bad"); err == nil {
		t.Fatal("expected error for bad mac")
	}
}

func TestMagicPacket(t *testing.T) {
	mac, _ := ParseMAC("AA:BB:CC:DD:EE:FF")
	p := MagicPacket(mac)
	if len(p) != 102 {
		t.Fatalf("packet length = %d", len(p))
	}
	for i := 0; i < 6; i++ {
		if p[i] != 0xFF {
			t.Fatalf("byte %d = %x", i, p[i])
		}
	}
	for i := 0; i < 16; i++ {
		off := 6 + i*6
		if !bytes.Equal(p[off:off+6], mac) {
			t.Fatalf("mac block %d = %v", i, p[off:off+6])
		}
	}
}

func TestWake(t *testing.T) {
	if err := Wake("AA:BB:CC:DD:EE:FF", "127.0.0.1"); err != nil {
		t.Fatalf("Wake: %v", err)
	}
	if err := Wake("not-a-mac", "127.0.0.1"); err == nil {
		t.Fatal("expected error")
	}
}
