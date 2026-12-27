package api

import (
	"net/http"
)

const (
	announcementSettingKey = "announcement_html"
	announcementMaxBytes   = 64 << 10
)

// handleGetAnnouncement 返回首页公告 HTML 片段，未登录也可访问。
func (s *Server) handleGetAnnouncement(w http.ResponseWriter, r *http.Request) {
	html, err := s.store.GetSetting(announcementSettingKey)
	if err != nil {
		html = ""
	}
	writeJSON(w, http.StatusOK, map[string]string{"html": html})
}

// handleUpdateAnnouncement 由管理员保存公告 HTML 片段；空内容表示关闭公告。
func (s *Server) handleUpdateAnnouncement(w http.ResponseWriter, r *http.Request) {
	var req struct {
		HTML string `json:"html"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	if len(req.HTML) > announcementMaxBytes {
		writeErr(w, http.StatusRequestEntityTooLarge, "公告内容不能超过 64 KB")
		return
	}
	if err := s.store.SetSetting(announcementSettingKey, req.HTML); err != nil {
		writeErr(w, http.StatusInternalServerError, "保存公告失败")
		return
	}
	writeJSON(w, http.StatusOK, map[string]string{"html": req.HTML})
}
