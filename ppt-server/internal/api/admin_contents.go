package api

import (
	"crypto/sha256"
	"encoding/hex"
	"errors"
	"io"
	"mime/multipart"
	"net/http"
	"os"
	"path/filepath"
	"strings"
	"unicode/utf8"

	"ppt-server/internal/store"
)

func sanitizeFilename(name string) string {
	name = filepath.Base(strings.ReplaceAll(name, "\\", "/"))
	name = strings.TrimSpace(name)
	if name == "" || name == "." || name == ".." {
		return "file"
	}
	return name
}

// saveUpload 将上传文件写入 dir，返回落盘路径、大小和 SHA-256。
func saveUpload(dir, filename string, src io.Reader) (string, int64, string, error) {
	if err := os.MkdirAll(dir, 0o755); err != nil {
		return "", 0, "", err
	}
	dst := filepath.Join(dir, filename)
	tmp := dst + ".tmp"
	out, err := os.Create(tmp)
	if err != nil {
		return "", 0, "", err
	}
	h := sha256.New()
	n, copyErr := io.Copy(io.MultiWriter(out, h), src)
	closeErr := out.Close()
	if copyErr != nil {
		_ = os.Remove(tmp)
		return "", 0, "", copyErr
	}
	if closeErr != nil {
		_ = os.Remove(tmp)
		return "", 0, "", closeErr
	}
	if err := os.Rename(tmp, dst); err != nil {
		_ = os.Remove(tmp)
		return "", 0, "", err
	}
	return dst, n, hex.EncodeToString(h.Sum(nil)), nil
}

func tooLarge(err error) bool {
	var mbe *http.MaxBytesError
	return errors.As(err, &mbe)
}

func (s *Server) handleListContents(w http.ResponseWriter, r *http.Request) {
	list, err := s.store.ListContents()
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取内容失败")
		return
	}
	writeJSON(w, http.StatusOK, map[string]any{"contents": list})
}

func (s *Server) handleUploadContent(w http.ResponseWriter, r *http.Request) {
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
	c, err := s.saveContentFromUpload(file, filename, name)
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "保存内容失败")
		return
	}
	writeJSON(w, http.StatusOK, c)
}

// saveContentFromUpload 把上传的文件保存到内容库目录并写入记录。
func (s *Server) saveContentFromUpload(file multipart.File, filename, name string) (*store.Content, error) {
	id := store.RandomHex(16)
	dir := filepath.Join(s.cfg.DataDir, "contents", id)
	path, size, sum, err := saveUpload(dir, filename, file)
	if err != nil {
		return nil, err
	}
	if name == "" {
		name = strings.TrimSuffix(filename, filepath.Ext(filename))
	}
	c := &store.Content{ID: id, Name: name, Filename: filename, Path: path, Size: size, SHA256: sum}
	if err := s.store.InsertContent(c); err != nil {
		_ = os.RemoveAll(dir)
		return nil, err
	}
	return c, nil
}

func (s *Server) handleRenameContent(w http.ResponseWriter, r *http.Request) {
	c, err := s.store.ContentByID(r.PathValue("id"))
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "内容不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取内容失败")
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
		writeErr(w, http.StatusBadRequest, "名称不能为空")
		return
	}
	if utf8.RuneCountInString(name) > 120 {
		writeErr(w, http.StatusBadRequest, "名称不能超过 120 个字符")
		return
	}
	if strings.ContainsAny(name, `\/:*?"<>|`) {
		writeErr(w, http.StatusBadRequest, "名称包含非法字符")
		return
	}
	ext := filepath.Ext(c.Filename)
	if ext == "" {
		ext = filepath.Ext(c.Name)
	}
	filename := name
	if ext != "" && !strings.EqualFold(filepath.Ext(name), ext) {
		filename = name + ext
	}
	if err := s.store.UpdateContentMeta(c.ID, name, filename); err != nil {
		if errors.Is(err, store.ErrNotFound) {
			writeErr(w, http.StatusNotFound, "内容不存在")
			return
		}
		writeErr(w, http.StatusInternalServerError, "保存失败")
		return
	}
	c.Name = name
	c.Filename = filename
	writeJSON(w, http.StatusOK, c)
}

func (s *Server) handleDeleteContent(w http.ResponseWriter, r *http.Request) {
	id := r.PathValue("id")
	c, err := s.store.ContentByID(id)
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "内容不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取内容失败")
		return
	}
	devices, _ := s.store.ListDevices()
	var affected []string
	for _, d := range devices {
		if d.PPTContentID == id {
			affected = append(affected, d.ID)
		}
	}
	if err := s.store.ClearContentRefs(id); err != nil {
		writeErr(w, http.StatusInternalServerError, "清除引用失败")
		return
	}
	if err := s.store.DeleteContent(id); err != nil {
		writeErr(w, http.StatusInternalServerError, "删除失败")
		return
	}
	_ = os.RemoveAll(filepath.Dir(c.Path))
	for _, deviceID := range affected {
		s.pushState(deviceID)
	}
	w.WriteHeader(http.StatusNoContent)
}

func (s *Server) handleContentFile(w http.ResponseWriter, r *http.Request) {
	c, err := s.store.ContentByID(r.PathValue("id"))
	if errors.Is(err, store.ErrNotFound) {
		writeErr(w, http.StatusNotFound, "内容不存在")
		return
	}
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "读取内容失败")
		return
	}
	w.Header().Set("Content-Disposition", "attachment; filename=\""+c.Filename+"\"")
	http.ServeFile(w, r, c.Path)
}
