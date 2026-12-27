package api

import (
	"errors"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"time"

	"ppt-server/internal/hub"
	"ppt-server/internal/store"
	"ppt-server/internal/wol"
)

type pptRef struct {
	ID       string `json:"id"`
	Name     string `json:"name"`
	Filename string `json:"filename"`
	URL      string `json:"url"`
}

type updateRef struct {
	Version string `json:"version"`
	URL     string `json:"url"`
}

type stateMessage struct {
	Type         string     `json:"type"`
	Mode         string     `json:"mode"`
	PPT          *pptRef    `json:"ppt"`
	WelcomeHTML  string     `json:"welcome_html"`
	WebURL       string     `json:"web_url"`
	ClientUpdate *updateRef `json:"client_update,omitempty"`
}

type commandMessage struct {
	Type      string `json:"type"`
	ID        string `json:"id"`
	Action    string `json:"action"`
	Path      string `json:"path,omitempty"`
	Name      string `json:"name,omitempty"`
	NewName   string `json:"new_name,omitempty"`
	ContentID string `json:"content_id,omitempty"`
	Filename  string `json:"filename,omitempty"`
}

func (s *Server) screenshotPath(id string) string {
	return filepath.Join(s.cfg.DataDir, "screenshots", id+".jpg")
}

func (s *Server) decorate(d *store.Device, withHTML bool) *store.Device {
	d.Online = s.hub.IsOnline(d.ID)
	if d.PPTContentID != "" {
		if c, err := s.store.ContentByID(d.PPTContentID); err == nil {
			d.PPTName = c.Name
		}
	}
	if _, err := os.Stat(s.screenshotPath(d.ID)); err == nil {
		d.HasScreenshot = true
	}
	if !withHTML {
		d.WelcomeHTML = ""
	}
	return d
}

func (s *Server) handleListDevices(w http.ResponseWriter, r *http.Request) {
	list, err := s.store.ListDevices()
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取设备失败")
		return
	}
	out := make([]*store.Device, 0, len(list))
	for _, d := range list {
		out = append(out, s.decorate(d, false))
	}
	writeJSON(w, http.StatusOK, map[string]any{"devices": out})
}

func (s *Server) handleCreateDevice(w http.ResponseWriter, r *http.Request) {
	var req struct {
		Name     string `json:"name"`
		Location string `json:"location"`
		Code     string `json:"code"`
		MAC      string `json:"mac"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	if strings.TrimSpace(req.Code) == "" {
		writeErr(w, http.StatusBadRequest, "设备码不能为空")
		return
	}
	d, err := s.store.CreateDevice(req.Name, req.Location, req.Code, req.MAC)
	if err != nil {
		if strings.Contains(err.Error(), "已存在") {
			writeErr(w, http.StatusConflict, err.Error())
			return
		}
		writeErr(w, http.StatusInternalServerError, "创建设备失败")
		return
	}
	writeJSON(w, http.StatusOK, s.decorate(d, true))
}

func (s *Server) handleGetDevice(w http.ResponseWriter, r *http.Request) {
	d, err := s.store.DeviceByID(r.PathValue("id"))
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "设备不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取设备失败")
		return
	}
	writeJSON(w, http.StatusOK, s.decorate(d, true))
}

func (s *Server) handlePatchDevice(w http.ResponseWriter, r *http.Request) {
	d, err := s.store.DeviceByID(r.PathValue("id"))
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "设备不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取设备失败")
		return
	}
	var req struct {
		Name     *string  `json:"name"`
		Location *string  `json:"location"`
		MAC      *string  `json:"mac"`
		MapX     *float64 `json:"map_x"`
		MapY     *float64 `json:"map_y"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	if req.Name != nil {
		d.Name = strings.TrimSpace(*req.Name)
		if d.Name == "" {
			d.Name = "未命名设备"
		}
	}
	if req.Location != nil {
		d.Location = strings.TrimSpace(*req.Location)
	}
	if req.MAC != nil {
		d.MAC = strings.TrimSpace(*req.MAC)
	}
	if req.MapX != nil {
		d.MapX = clamp01(*req.MapX)
	}
	if req.MapY != nil {
		d.MapY = clamp01(*req.MapY)
	}
	if err := s.store.SaveDevice(d); err != nil {
		writeErr(w, http.StatusInternalServerError, "保存失败")
		return
	}
	writeJSON(w, http.StatusOK, s.decorate(d, false))
}

func clamp01(v float64) float64 {
	if v < 0 {
		return 0
	}
	if v > 1 {
		return 1
	}
	return v
}

func (s *Server) handleDeleteDevice(w http.ResponseWriter, r *http.Request) {
	id := r.PathValue("id")
	s.hub.Kick(id)
	_ = os.Remove(s.screenshotPath(id))
	if err := s.store.DeleteDevice(id); err != nil {
		writeErr(w, http.StatusInternalServerError, "删除失败")
		return
	}
	w.WriteHeader(http.StatusNoContent)
}

var allowedActions = map[string]bool{
	"next": true, "prev": true, "restart_client": true, "reboot": true,
	"shutdown": true, "reload": true, "screenshot": true,
}

// 批量操作开放播放重启、电源与客户端维护类动作。
var allowedBatchActions = map[string]bool{
	"reload": true, "restart_client": true, "reboot": true, "shutdown": true, "wake": true,
}

type batchResult struct {
	ID    string `json:"id"`
	OK    bool   `json:"ok"`
	Error string `json:"error,omitempty"`
}

func (s *Server) handleBatchCommand(w http.ResponseWriter, r *http.Request) {
	var req struct {
		Action string   `json:"action"`
		IDs    []string `json:"ids"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	if !allowedBatchActions[req.Action] {
		writeErr(w, http.StatusBadRequest, "不支持的批量操作")
		return
	}

	seen := make(map[string]bool, len(req.IDs))
	ids := make([]string, 0, len(req.IDs))
	for _, id := range req.IDs {
		id = strings.TrimSpace(id)
		if id == "" || seen[id] {
			continue
		}
		seen[id] = true
		ids = append(ids, id)
	}
	if len(ids) == 0 {
		writeErr(w, http.StatusBadRequest, "请选择至少一台设备")
		return
	}
	if len(ids) > 200 {
		writeErr(w, http.StatusBadRequest, "单次最多操作 200 台设备")
		return
	}

	results := make([]batchResult, 0, len(ids))
	sent, failed := 0, 0
	for _, id := range ids {
		res := batchResult{ID: id}
		d, err := s.store.DeviceByID(id)
		switch {
		case errors.Is(err, store.ErrNotFound):
			res.Error = "设备不存在"
		case err != nil:
			res.Error = "读取设备失败"
		case req.Action == "wake":
			if d.MAC == "" {
				res.Error = "设备未登记 MAC 地址"
			} else if wakeErr := wol.Wake(d.MAC, s.cfg.WOLBroadcast); wakeErr != nil {
				res.Error = "发送唤醒包失败: " + wakeErr.Error()
			} else {
				res.OK = true
			}
		default:
			msg := commandMessage{Type: "command", ID: store.RandomHex(8), Action: req.Action}
			if !s.hub.Send(id, msg) {
				res.Error = "设备离线"
			} else {
				res.OK = true
			}
		}
		if res.OK {
			sent++
		} else {
			failed++
		}
		results = append(results, res)
	}
	writeJSON(w, http.StatusOK, map[string]any{"results": results, "sent": sent, "failed": failed})
}

func (s *Server) handleDeviceCommand(w http.ResponseWriter, r *http.Request) {
	id := r.PathValue("id")
	if _, err := s.store.DeviceByID(id); errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "设备不存在")
		return
	}
	var req struct {
		Action string `json:"action"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	if !allowedActions[req.Action] {
		writeErr(w, http.StatusBadRequest, "不支持的操作")
		return
	}
	msg := commandMessage{Type: "command", ID: store.RandomHex(8), Action: req.Action}
	if !s.hub.Send(id, msg) {
		writeErr(w, http.StatusConflict, "设备离线")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"sent": true, "id": msg.ID})
}

// handleDeviceDefaultPPT 远程设置客户端默认 PPT 路径并立即播放。
func (s *Server) handleDeviceDefaultPPT(w http.ResponseWriter, r *http.Request) {
	d, err := s.store.DeviceByID(r.PathValue("id"))
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "设备不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取设备失败")
		return
	}
	var req struct {
		Path string `json:"path"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	path := strings.TrimSpace(req.Path)
	if path == "" {
		writeErr(w, http.StatusBadRequest, "PPT 路径不能为空")
		return
	}
	msg := commandMessage{Type: "command", ID: store.RandomHex(8), Action: "set_default_ppt", Path: path}
	ack, err := s.hub.SendAndWait(d.ID, msg, msg.ID, 8*time.Second)
	switch {
	case errors.Is(err, hub.ErrOffline):
		writeErr(w, http.StatusConflict, "设备离线")
		return
	case errors.Is(err, hub.ErrAckTimeout):
		writeErr(w, http.StatusGatewayTimeout, "设备未响应")
		return
	case err != nil:
		writeErr(w, http.StatusInternalServerError, "下发指令失败")
		return
	}
	if !ack.OK {
		msg := ack.Error
		if msg == "" {
			msg = "设置默认 PPT 失败"
		}
		writeErr(w, http.StatusBadRequest, msg)
		return
	}
	if err := s.store.UpdateDeviceDefaultPPTPath(d.ID, path); err != nil {
		writeErr(w, http.StatusInternalServerError, "保存失败")
		return
	}
	d.DefaultPPTPath = path
	// 设置默认 PPT 后立即切换到 PPT 模式并播放该文件（不使用内容库内容）。
	d.Mode = "ppt"
	d.PPTContentID = ""
	if err := s.store.SaveDevice(d); err != nil {
		writeErr(w, http.StatusInternalServerError, "保存失败")
		return
	}
	s.pushState(d.ID)
	writeJSON(w, http.StatusOK, s.decorate(d, false))
}

func (s *Server) handleDeviceWake(w http.ResponseWriter, r *http.Request) {
	d, err := s.store.DeviceByID(r.PathValue("id"))
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "设备不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取设备失败")
		return
	}
	if d.MAC == "" {
		writeErr(w, http.StatusBadRequest, "设备未登记 MAC 地址")
		return
	}
	if err := wol.Wake(d.MAC, s.cfg.WOLBroadcast); err != nil {
		writeErr(w, http.StatusBadRequest, "发送唤醒包失败: "+err.Error())
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"sent": true, "mac": d.MAC})
}

func (s *Server) handleDeviceMode(w http.ResponseWriter, r *http.Request) {
	d, err := s.store.DeviceByID(r.PathValue("id"))
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "设备不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取设备失败")
		return
	}
	var req struct {
		Mode         string `json:"mode"`
		PPTContentID string `json:"ppt_content_id"`
		WebURL       string `json:"web_url"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	switch req.Mode {
	case "ppt", "welcome", "web":
	default:
		writeErr(w, http.StatusBadRequest, "模式必须是 ppt、welcome 或 web")
		return
	}
	if req.PPTContentID != "" {
		if _, err := s.store.ContentByID(req.PPTContentID); errors.Is(err, store.ErrNotFound) {
			writeErr(w, http.StatusBadRequest, "PPT 内容不存在")
			return
		}
	}
	if req.Mode == "web" && strings.TrimSpace(req.WebURL) == "" {
		writeErr(w, http.StatusBadRequest, "网页模式需要填写 URL")
		return
	}
	d.Mode = req.Mode
	d.PPTContentID = req.PPTContentID
	d.WebURL = strings.TrimSpace(req.WebURL)
	if err := s.store.SaveDevice(d); err != nil {
		writeErr(w, http.StatusInternalServerError, "保存失败")
		return
	}
	s.pushState(d.ID)
	writeJSON(w, http.StatusOK, s.decorate(d, false))
}

func (s *Server) handleDeviceWelcome(w http.ResponseWriter, r *http.Request) {
	d, err := s.store.DeviceByID(r.PathValue("id"))
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "设备不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取设备失败")
		return
	}
	var req struct {
		HTML string `json:"html"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	if len(req.HTML) > 2<<20 {
		writeErr(w, http.StatusRequestEntityTooLarge, "欢迎页 HTML 不能超过 2MB")
		return
	}
	d.WelcomeHTML = req.HTML
	if err := s.store.SaveDevice(d); err != nil {
		writeErr(w, http.StatusInternalServerError, "保存失败")
		return
	}
	s.pushState(d.ID)
	writeJSON(w, http.StatusOK, map[string]bool{"ok": true})
}

func (s *Server) handleDeviceScreenshot(w http.ResponseWriter, r *http.Request) {
	path := s.screenshotPath(r.PathValue("id"))
	if _, err := os.Stat(path); err != nil {
		writeErr(w, http.StatusNotFound, "暂无截图")
		return
	}
	w.Header().Set("Cache-Control", "no-cache")
	http.ServeFile(w, r, path)
}

func (s *Server) pushState(deviceID string) {
	d, err := s.store.DeviceByID(deviceID)
	if err != nil {
		return
	}
	s.hub.Send(deviceID, s.buildState(d))
}

func (s *Server) pushStateToAll() {
	devices, err := s.store.ListDevices()
	if err != nil {
		return
	}
	for _, d := range devices {
		s.pushState(d.ID)
	}
}

func (s *Server) buildState(d *store.Device) stateMessage {
	msg := stateMessage{
		Type:        "state",
		Mode:        d.Mode,
		WelcomeHTML: d.WelcomeHTML,
		WebURL:      d.WebURL,
	}
	if d.PPTContentID != "" {
		if c, err := s.store.ContentByID(d.PPTContentID); err == nil {
			msg.PPT = &pptRef{ID: c.ID, Name: c.Name, Filename: c.Filename, URL: "/api/device/files/" + c.ID}
		}
	}
	if u, err := s.store.LatestClientUpdate(); err == nil {
		msg.ClientUpdate = &updateRef{Version: u.Version, URL: "/api/device/client-update/file"}
	}
	return msg
}
