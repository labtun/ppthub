package api

import (
	"errors"
	"net/http"
	"os"
	"path/filepath"
	"strings"

	"ppt-server/internal/store"
)

func (s *Server) handleListUpdates(w http.ResponseWriter, r *http.Request) {
	list, err := s.store.ListClientUpdates()
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取升级包失败")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"updates": list})
}

func (s *Server) handleUploadUpdate(w http.ResponseWriter, r *http.Request) {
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
	version := strings.TrimSpace(r.FormValue("version"))
	if version == "" {
		writeErr(w, http.StatusBadRequest, "版本号不能为空")
		return
	}
	filename := sanitizeFilename(hdr.Filename)
	id := store.RandomHex(16)
	dir := filepath.Join(s.cfg.DataDir, "updates", id)
	path, size, sum, err := saveUpload(dir, filename, file)
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "保存文件失败")
		return
	}
	u := &store.ClientUpdate{ID: id, Version: version, Filename: filename, Path: path, Size: size, SHA256: sum}
	if err := s.store.InsertClientUpdate(u); err != nil {
		_ = os.RemoveAll(dir)
		writeErr(w, http.StatusInternalServerError, "保存记录失败")
		return
	}
	s.pushStateToAll()
	writeJSON(w, http.StatusOK, u)
}

func (s *Server) handleDeleteUpdate(w http.ResponseWriter, r *http.Request) {
	id := r.PathValue("id")
	u, err := s.store.ClientUpdateByID(id)
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "升级包不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取升级包失败")
		return
	}
	if err := s.store.DeleteClientUpdate(id); err != nil {
		writeErr(w, http.StatusInternalServerError, "删除失败")
		return
	}
	_ = os.RemoveAll(filepath.Dir(u.Path))
	s.pushStateToAll()
	w.WriteHeader(http.StatusNoContent)
}

func (s *Server) handleUpdateFile(w http.ResponseWriter, r *http.Request) {
	u, err := s.store.ClientUpdateByID(r.PathValue("id"))
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "升级包不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取升级包失败")
		return
	}
	w.Header().Set("Content-Disposition", "attachment; filename=\""+u.Filename+"\"")
	http.ServeFile(w, r, u.Path)
}

func (s *Server) handleSystem(w http.ResponseWriter, r *http.Request) {
	devices, _ := s.store.ListDevices()
	contents, _ := s.store.ListContents()
	online := len(s.hub.OnlineIDs())
	writeJSON(w, http.StatusOK, map[string]any{
		"version":       Version,
		"device_count":  len(devices),
		"online_count":  online,
		"content_count": len(contents),
	})
}
