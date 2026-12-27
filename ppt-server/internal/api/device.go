package api

import (
	"crypto/subtle"
	"encoding/json"
	"errors"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"time"

	"github.com/gorilla/websocket"

	"ppt-server/internal/hub"
	"ppt-server/internal/store"
)

var upgrader = websocket.Upgrader{
	ReadBufferSize:  4096,
	WriteBufferSize: 4096,
	CheckOrigin:     func(r *http.Request) bool { return true },
}

func (s *Server) handleDeviceRegister(w http.ResponseWriter, r *http.Request) {
	var req struct {
		Code          string `json:"code"`
		Hostname      string `json:"hostname"`
		MAC           string `json:"mac"`
		ClientVersion string `json:"client_version"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	d, err := s.store.DeviceByCode(req.Code)
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "设备码未在管理端登记")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取设备失败")
		return
	}
	token := store.RandomHex(32)
	if err := s.store.SetToken(d.ID, token); err != nil {
		writeErr(w, http.StatusInternalServerError, "生成设备令牌失败")
		return
	}
	s.hub.Kick(d.ID)
	_ = s.store.UpdateDeviceStatus(d.ID, remoteIP(r), req.Hostname, req.MAC, req.ClientVersion)
	writeJSON(w, http.StatusOK, map[string]string{
		"device_id": d.ID,
		"token":     token,
		"name":      d.Name,
		"mode":      d.Mode,
	})
}

func (s *Server) deviceFromRequest(r *http.Request) (*store.Device, bool) {
	id := strings.TrimSpace(r.Header.Get("X-Device-Id"))
	token := strings.TrimSpace(r.Header.Get("X-Device-Token"))
	if id == "" || token == "" {
		return nil, false
	}
	d, err := s.store.DeviceByID(id)
	if err != nil || d.Token == "" {
		return nil, false
	}
	if subtle.ConstantTimeCompare([]byte(d.Token), []byte(token)) != 1 {
		return nil, false
	}
	return d, true
}

func (s *Server) handleDeviceWS(w http.ResponseWriter, r *http.Request) {
	d, ok := s.deviceFromRequest(r)
	if !ok {
		writeErr(w, http.StatusUnauthorized, "设备认证失败")
		return
	}
	ws, err := upgrader.Upgrade(w, r, nil)
	if err != nil {
		return
	}
	conn := hub.NewConn(d.ID, ws)
	s.hub.Add(conn)
	defer func() {
		s.hub.Remove(conn)
		conn.Close()
	}()

	_ = s.store.UpdateDeviceStatus(d.ID, remoteIP(r), "", "", "")
	if err := conn.WriteJSON(s.buildState(d)); err != nil {
		return
	}

	done := make(chan struct{})
	defer close(done)
	go func() {
		ticker := time.NewTicker(25 * time.Second)
		defer ticker.Stop()
		for {
			select {
			case <-done:
				return
			case <-ticker.C:
				if err := conn.WritePing(); err != nil {
					conn.Close()
					return
				}
			}
		}
	}()

	_ = ws.SetReadDeadline(time.Now().Add(60 * time.Second))
	ws.SetPongHandler(func(string) error {
		return ws.SetReadDeadline(time.Now().Add(60 * time.Second))
	})
	ws.SetPingHandler(func(data string) error {
		_ = ws.SetReadDeadline(time.Now().Add(60 * time.Second))
		return ws.WriteControl(websocket.PongMessage, []byte(data), time.Now().Add(5*time.Second))
	})

	for {
		_, data, err := ws.ReadMessage()
		if err != nil {
			return
		}
		_ = ws.SetReadDeadline(time.Now().Add(60 * time.Second))
		var msg struct {
			Type           string          `json:"type"`
			ID             string          `json:"id"`
			OK             bool            `json:"ok"`
			Error          string          `json:"error"`
			Mode           string          `json:"mode"`
			Playing        bool            `json:"playing"`
			PPTID          string          `json:"ppt_id"`
			PPTName        string          `json:"ppt_name"`
			ClientVersion  string          `json:"client_version"`
			IP             string          `json:"ip"`
			MAC            string          `json:"mac"`
			Hostname       string          `json:"hostname"`
			Message        string          `json:"message"`
			DefaultPPTPath *string         `json:"default_ppt_path"`
			Data           json.RawMessage `json:"data"`
		}
		if json.Unmarshal(data, &msg) != nil {
			continue
		}
		switch msg.Type {
		case "status":
			ip := msg.IP
			if ip == "" {
				ip = remoteIP(r)
			}
			_ = s.store.UpdateDeviceStatus(d.ID, ip, msg.Hostname, msg.MAC, msg.ClientVersion)
			if msg.DefaultPPTPath != nil {
				_ = s.store.UpdateDeviceDefaultPPTPath(d.ID, *msg.DefaultPPTPath)
			}
		case "ack":
			if msg.ID != "" {
				conn.ResolveAck(msg.ID, hub.Ack{OK: msg.OK, Error: msg.Error, Data: msg.Data})
			}
		case "pong":
			// 读截止时间已在上面刷新
		}
	}
}

func (s *Server) handleDeviceFile(w http.ResponseWriter, r *http.Request) {
	if _, ok := s.deviceFromRequest(r); !ok {
		writeErr(w, http.StatusUnauthorized, "设备认证失败")
		return
	}
	c, err := s.store.ContentByID(r.PathValue("id"))
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "文件不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取文件失败")
		return
	}
	w.Header().Set("Content-Type", "application/octet-stream")
	w.Header().Set("Content-Disposition", "attachment; filename=\""+c.Filename+"\"")
	http.ServeFile(w, r, c.Path)
}

func (s *Server) handleDeviceUpdateInfo(w http.ResponseWriter, r *http.Request) {
	if _, ok := s.deviceFromRequest(r); !ok {
		writeErr(w, http.StatusUnauthorized, "设备认证失败")
		return
	}
	u, err := s.store.LatestClientUpdate()
	if errors.Is(err, store.ErrNotFound) {
		writeJSON(w, http.StatusOK, map[string]string{"version": ""})
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取升级信息失败")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{
		"version":  u.Version,
		"url":      "/api/device/client-update/file",
		"filename": u.Filename,
		"size":     u.Size,
		"sha256":   u.SHA256,
	})
}

func (s *Server) handleDeviceUpdateFile(w http.ResponseWriter, r *http.Request) {
	if _, ok := s.deviceFromRequest(r); !ok {
		writeErr(w, http.StatusUnauthorized, "设备认证失败")
		return
	}
	u, err := s.store.LatestClientUpdate()
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "暂无升级包")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取升级包失败")
		return
	}
	w.Header().Set("Content-Type", "application/octet-stream")
	w.Header().Set("Content-Disposition", "attachment; filename=\""+u.Filename+"\"")
	http.ServeFile(w, r, u.Path)
}

func (s *Server) handleDeviceUploadScreenshot(w http.ResponseWriter, r *http.Request) {
	d, ok := s.deviceFromRequest(r)
	if !ok {
		writeErr(w, http.StatusUnauthorized, "设备认证失败")
		return
	}
	r.Body = http.MaxBytesReader(w, r.Body, 16<<20)
	if err := r.ParseMultipartForm(8 << 20); err != nil {
		if tooLarge(err) {
			writeErr(w, http.StatusRequestEntityTooLarge, "截图过大")
			return
		}
		writeErr(w, http.StatusBadRequest, "上传格式不正确")
		return
	}
	file, _, err := r.FormFile("file")
	if err != nil {
		writeErr(w, http.StatusBadRequest, "缺少文件")
		return
	}
	defer file.Close()
	dir := filepath.Join(s.cfg.DataDir, "screenshots")
	if err := os.MkdirAll(dir, 0o755); err != nil {
		writeErr(w, http.StatusInternalServerError, "保存截图失败")
		return
	}
	if _, _, _, err := saveUpload(dir, d.ID+".jpg", file); err != nil {
		writeErr(w, http.StatusInternalServerError, "保存截图失败")
		return
	}
	_ = s.store.SetScreenshotAt(d.ID, time.Now().Unix())
	w.WriteHeader(http.StatusNoContent)
}
