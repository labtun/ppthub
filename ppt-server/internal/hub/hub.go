package hub

import (
	"encoding/json"
	"errors"
	"sync"
	"time"

	"github.com/gorilla/websocket"
)

// ErrOffline 表示设备当前没有在线连接。
var ErrOffline = errors.New("设备离线")

// ErrAckTimeout 表示等待设备应答超时。
var ErrAckTimeout = errors.New("等待设备响应超时")

// Ack 是设备对带 ID 消息的应答。
type Ack struct {
	OK    bool
	Error string
	Data  json.RawMessage
}

// NewConn 创建连接对象。
func NewConn(deviceID string, ws *websocket.Conn) *Conn {
	return &Conn{DeviceID: deviceID, ws: ws, pending: make(map[string]chan Ack)}
}

// Conn 表示一个设备 WebSocket 连接。
type Conn struct {
	DeviceID string
	ws       *websocket.Conn
	mu       sync.Mutex
	pending  map[string]chan Ack
}

// Hub 维护在线设备连接。
type Hub struct {
	mu    sync.RWMutex
	conns map[string]*Conn
}

// New 创建 Hub。
func New() *Hub {
	return &Hub{conns: make(map[string]*Conn)}
}

// Add 注册连接，同一设备的新连接会替换旧连接。
func (h *Hub) Add(c *Conn) *Conn {
	h.mu.Lock()
	old := h.conns[c.DeviceID]
	h.conns[c.DeviceID] = c
	h.mu.Unlock()
	if old != nil && old != c {
		old.Close()
	}
	return old
}

// Remove 移除连接；只有当前连接与 c 一致时才移除。
func (h *Hub) Remove(c *Conn) {
	h.mu.Lock()
	if h.conns[c.DeviceID] == c {
		delete(h.conns, c.DeviceID)
	}
	h.mu.Unlock()
}

// Get 返回设备连接。
func (h *Hub) Get(id string) *Conn {
	h.mu.RLock()
	defer h.mu.RUnlock()
	return h.conns[id]
}

// IsOnline 判断设备是否在线。
func (h *Hub) IsOnline(id string) bool {
	return h.Get(id) != nil
}

// OnlineIDs 返回在线设备集合。
func (h *Hub) OnlineIDs() map[string]bool {
	h.mu.RLock()
	defer h.mu.RUnlock()
	out := make(map[string]bool, len(h.conns))
	for id := range h.conns {
		out[id] = true
	}
	return out
}

// Send 向设备发送 JSON 消息，返回是否在线。
func (h *Hub) Send(deviceID string, v any) bool {
	c := h.Get(deviceID)
	if c == nil {
		return false
	}
	if err := c.WriteJSON(v); err != nil {
		c.Close()
		h.Remove(c)
		return false
	}
	return true
}

// Kick 主动断开设备连接。
func (h *Hub) Kick(id string) {
	c := h.Get(id)
	if c == nil {
		return
	}
	c.Close()
	h.Remove(c)
}

// SendAndWait 发送消息并等待设备返回同 ID 的 ack。
func (h *Hub) SendAndWait(deviceID string, v any, id string, timeout time.Duration) (Ack, error) {
	c := h.Get(deviceID)
	if c == nil {
		return Ack{}, ErrOffline
	}
	ch := c.registerAck(id)
	if err := c.WriteJSON(v); err != nil {
		c.unregisterAck(id)
		c.Close()
		h.Remove(c)
		return Ack{}, ErrOffline
	}
	timer := time.NewTimer(timeout)
	defer timer.Stop()
	select {
	case ack := <-ch:
		return ack, nil
	case <-timer.C:
		c.unregisterAck(id)
		return Ack{}, ErrAckTimeout
	}
}

func (c *Conn) registerAck(id string) chan Ack {
	ch := make(chan Ack, 1)
	c.mu.Lock()
	c.pending[id] = ch
	c.mu.Unlock()
	return ch
}

func (c *Conn) unregisterAck(id string) {
	c.mu.Lock()
	delete(c.pending, id)
	c.mu.Unlock()
}

// ResolveAck 把设备应答交给等待中的调用方。
func (c *Conn) ResolveAck(id string, ack Ack) {
	c.mu.Lock()
	ch, ok := c.pending[id]
	if ok {
		delete(c.pending, id)
	}
	c.mu.Unlock()
	if ok {
		ch <- ack
	}
}

// WriteJSON 线程安全地写 JSON。
func (c *Conn) WriteJSON(v any) error {
	data, err := json.Marshal(v)
	if err != nil {
		return err
	}
	c.mu.Lock()
	defer c.mu.Unlock()
	_ = c.ws.SetWriteDeadline(time.Now().Add(10 * time.Second))
	return c.ws.WriteMessage(websocket.TextMessage, data)
}

// WritePing 发送 WebSocket ping。
func (c *Conn) WritePing() error {
	c.mu.Lock()
	defer c.mu.Unlock()
	_ = c.ws.SetWriteDeadline(time.Now().Add(10 * time.Second))
	return c.ws.WriteMessage(websocket.PingMessage, nil)
}

// Close 关闭连接。
func (c *Conn) Close() {
	_ = c.ws.Close()
}
