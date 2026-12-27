package api

import (
	"encoding/json"
	"errors"
	"net/http"
	"path/filepath"
	"strings"
	"time"

	"ppt-server/internal/hub"
	"ppt-server/internal/store"
)

type documentFile struct {
	Name       string `json:"name"`
	Path       string `json:"path"`
	Size       int64  `json:"size"`
	ModifiedAt int64  `json:"modified_at"`
}

type documentList struct {
	Dir   string         `json:"dir"`
	Files []documentFile `json:"files"`
}

func (s *Server) deviceForDocument(w http.ResponseWriter, r *http.Request) (*store.Device, bool) {
	d, err := s.store.DeviceByID(r.PathValue("id"))
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "设备不存在")
		return nil, false
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取设备失败")
		return nil, false
	}
	return d, true
}

// sendDeviceCommand 向设备下发带 ID 指令并等待 ack。状态码为 0 表示成功。
func (s *Server) sendDeviceCommand(d *store.Device, msg commandMessage, timeout time.Duration) (hub.Ack, int, string) {
	if msg.ID == "" {
		msg.ID = store.RandomHex(8)
	}
	ack, err := s.hub.SendAndWait(d.ID, msg, msg.ID, timeout)
	switch {
	case errors.Is(err, hub.ErrOffline):
		return hub.Ack{}, http.StatusConflict, "设备离线"
	case errors.Is(err, hub.ErrAckTimeout):
		return hub.Ack{}, http.StatusGatewayTimeout, "设备未响应"
	case err != nil:
		return hub.Ack{}, http.StatusInternalServerError, "下发指令失败"
	}
	if !ack.OK {
		text := ack.Error
		if text == "" {
			text = "设备执行失败"
		}
		return ack, http.StatusBadRequest, text
	}
	return ack, 0, ""
}

func (s *Server) handleListDeviceDocuments(w http.ResponseWriter, r *http.Request) {
	d, ok := s.deviceForDocument(w, r)
	if !ok {
		return
	}
	ack, status, errMsg := s.sendDeviceCommand(d, commandMessage{Type: "command", Action: "list_ppt_files"}, 8*time.Second)
	if status != 0 {
		writeErr(w, status, errMsg)
		return
	}
	var out documentList
	if len(ack.Data) > 0 {
		if err := json.Unmarshal(ack.Data, &out); err != nil {
			writeErr(w, http.StatusInternalServerError, "解析设备返回失败")
			return
		}
	}
	if out.Files == nil {
		out.Files = []documentFile{}
	}
	writeJSON(w, http.StatusOK, out)
}

func (s *Server) handleRenameDeviceDocument(w http.ResponseWriter, r *http.Request) {
	d, ok := s.deviceForDocument(w, r)
	if !ok {
		return
	}
	var req struct {
		Name    string `json:"name"`
		NewName string `json:"new_name"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	name := strings.TrimSpace(req.Name)
	newName := strings.TrimSpace(req.NewName)
	if name == "" || newName == "" {
		writeErr(w, http.StatusBadRequest, "文件名不能为空")
		return
	}
	ack, status, errMsg := s.sendDeviceCommand(d, commandMessage{
		Type: "command", Action: "rename_ppt_file", Name: name, NewName: newName,
	}, 8*time.Second)
	if status != 0 {
		writeErr(w, status, errMsg)
		return
	}
	out := map[string]any{"ok": true, "name": newName}
	var data struct {
		Name string `json:"name"`
	}
	if len(ack.Data) > 0 && json.Unmarshal(ack.Data, &data) == nil && data.Name != "" {
		out["name"] = data.Name
	}
	writeJSON(w, http.StatusOK, out)
}

func (s *Server) handleDeleteDeviceDocument(w http.ResponseWriter, r *http.Request) {
	d, ok := s.deviceForDocument(w, r)
	if !ok {
		return
	}
	var req struct {
		Name string `json:"name"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	name := strings.TrimSpace(req.Name)
	if name == "" {
		writeErr(w, http.StatusBadRequest, "文件名不能为空")
		return
	}
	_, status, errMsg := s.sendDeviceCommand(d, commandMessage{
		Type: "command", Action: "delete_ppt_file", Name: name,
	}, 8*time.Second)
	if status != 0 {
		writeErr(w, status, errMsg)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"ok": true})
}

func (s *Server) handleImportDeviceDocument(w http.ResponseWriter, r *http.Request) {
	d, ok := s.deviceForDocument(w, r)
	if !ok {
		return
	}
	var req struct {
		Name string `json:"name"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	name := strings.TrimSpace(req.Name)
	if name == "" {
		writeErr(w, http.StatusBadRequest, "文件名不能为空")
		return
	}
	// 客户端会主动把文件上传到设备接口 /api/device/documents/import，等待 ack 直到上传完成。
	_, status, errMsg := s.sendDeviceCommand(d, commandMessage{
		Type: "command", Action: "import_ppt_file", Name: name,
	}, 120*time.Second)
	if status != 0 {
		writeErr(w, status, errMsg)
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"ok": true})
}

func (s *Server) handlePushContentToDevice(w http.ResponseWriter, r *http.Request) {
	d, ok := s.deviceForDocument(w, r)
	if !ok {
		return
	}
	var req struct {
		ContentID string `json:"content_id"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	id := strings.TrimSpace(req.ContentID)
	if id == "" {
		writeErr(w, http.StatusBadRequest, "请选择要下发的内容")
		return
	}
	c, err := s.store.ContentByID(id)
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "内容不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取内容失败")
		return
	}
	// 纯文件下发：客户端只把文件保存到 文档\ppt-rc，不切换模式、不改变默认 PPT、不自动播放。
	ack, status, errMsg := s.sendDeviceCommand(d, commandMessage{
		Type: "command", Action: "push_content", ContentID: c.ID, Filename: c.Filename,
	}, 120*time.Second)
	if status != 0 {
		writeErr(w, status, errMsg)
		return
	}
	out := map[string]any{"ok": true, "filename": c.Filename}
	var data struct {
		Filename string `json:"filename"`
	}
	if len(ack.Data) > 0 && json.Unmarshal(ack.Data, &data) == nil && data.Filename != "" {
		out["filename"] = data.Filename
	}
	writeJSON(w, http.StatusOK, out)
}

// handleDeviceImportDocument 接收客户端上传的文档并存入内容库。
func (s *Server) handleDeviceImportDocument(w http.ResponseWriter, r *http.Request) {
	if _, ok := s.deviceFromRequest(r); !ok {
		writeErr(w, http.StatusUnauthorized, "设备认证失败")
		return
	}
	r.Body = http.MaxBytesReader(w, r.Body, s.maxUpload)
	if err := r.ParseMultipartForm(32 << 20); err != nil {
		if tooLarge(err) {
			writeErr(w, http.StatusRequestEntityTooLarge, "文件过大")
			return
		}
		writeErr(w, http.StatusBadRequest, "上传格式不正确")
		return
	}
	file, hdr, err := r.FormFile("file")
	if err != nil {
		writeErr(w, http.StatusBadRequest, "缺少文件")
		return
	}
	defer file.Close()

	filename := sanitizeFilename(hdr.Filename)
	name := strings.TrimSpace(r.FormValue("name"))
	if name == "" {
		name = strings.TrimSuffix(filename, filepath.Ext(filename))
	}
	c, err := s.saveContentFromUpload(file, filename, name)
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "保存内容失败")
		return
	}
	writeJSON(w, http.StatusOK, c)
}
