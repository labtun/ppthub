package api

import (
	"context"
	"encoding/json"
	"io/fs"
	"log"
	"net"
	"net/http"
	"path"
	"strings"
	"time"

	"ppt-server/internal/auth"
	"ppt-server/internal/config"
	"ppt-server/internal/hub"
	"ppt-server/internal/store"
)

// Version 是服务端版本号。
const Version = "1.0.0"

// Server 汇总 HTTP 依赖。
type Server struct {
	cfg       config.Config
	store     *store.Store
	hub       *hub.Hub
	auth      *auth.Auth
	webFS     fs.FS
	maxUpload int64
}

// New 创建 API 服务。
func New(cfg config.Config, st *store.Store, h *hub.Hub, a *auth.Auth, webFS fs.FS) *Server {
	return &Server{
		cfg:       cfg,
		store:     st,
		hub:       h,
		auth:      a,
		webFS:     webFS,
		maxUpload: cfg.MaxUploadMB << 20,
	}
}

// Routes 返回完整的路由处理器。
func (s *Server) Routes() http.Handler {
	mux := http.NewServeMux()

	mux.HandleFunc("POST /api/auth/login", s.handleLogin)
	mux.HandleFunc("POST /api/auth/logout", s.handleLogout)
	mux.Handle("GET /api/auth/me", s.authenticated(http.HandlerFunc(s.handleMe)))
	mux.Handle("PUT /api/auth/password", s.adminOnly(http.HandlerFunc(s.handlePassword)))

	// 查询类接口对游客开放；修改、控制与下载仅管理员可用。
	mux.Handle("GET /api/devices", s.authenticated(http.HandlerFunc(s.handleListDevices)))
	mux.Handle("POST /api/devices", s.adminOnly(http.HandlerFunc(s.handleCreateDevice)))
	mux.Handle("POST /api/devices/batch", s.adminOnly(http.HandlerFunc(s.handleBatchCommand)))
	mux.Handle("GET /api/devices/{id}", s.authenticated(http.HandlerFunc(s.handleGetDevice)))
	mux.Handle("PATCH /api/devices/{id}", s.adminOnly(http.HandlerFunc(s.handlePatchDevice)))
	mux.Handle("PATCH /api/contents/{id}", s.adminOnly(http.HandlerFunc(s.handleRenameContent)))
	mux.Handle("DELETE /api/devices/{id}", s.adminOnly(http.HandlerFunc(s.handleDeleteDevice)))
	mux.Handle("POST /api/devices/{id}/command", s.adminOnly(http.HandlerFunc(s.handleDeviceCommand)))
	mux.Handle("POST /api/devices/{id}/wake", s.adminOnly(http.HandlerFunc(s.handleDeviceWake)))
	mux.Handle("PUT /api/devices/{id}/mode", s.adminOnly(http.HandlerFunc(s.handleDeviceMode)))
	mux.Handle("PUT /api/devices/{id}/default-ppt", s.adminOnly(http.HandlerFunc(s.handleDeviceDefaultPPT)))
	mux.Handle("PUT /api/devices/{id}/welcome", s.adminOnly(http.HandlerFunc(s.handleDeviceWelcome)))
	mux.Handle("GET /api/devices/{id}/screenshot", s.authenticated(http.HandlerFunc(s.handleDeviceScreenshot)))
	mux.Handle("GET /api/devices/{id}/documents", s.adminOnly(http.HandlerFunc(s.handleListDeviceDocuments)))
	mux.Handle("POST /api/devices/{id}/documents/rename", s.adminOnly(http.HandlerFunc(s.handleRenameDeviceDocument)))
	mux.Handle("POST /api/devices/{id}/documents/delete", s.adminOnly(http.HandlerFunc(s.handleDeleteDeviceDocument)))
	mux.Handle("POST /api/devices/{id}/documents/import", s.adminOnly(http.HandlerFunc(s.handleImportDeviceDocument)))
	mux.Handle("POST /api/devices/{id}/documents/push", s.adminOnly(http.HandlerFunc(s.handlePushContentToDevice)))

	mux.Handle("GET /api/contents", s.adminOnly(http.HandlerFunc(s.handleListContents)))
	mux.Handle("POST /api/contents", s.adminOnly(http.HandlerFunc(s.handleUploadContent)))
	mux.Handle("DELETE /api/contents/{id}", s.adminOnly(http.HandlerFunc(s.handleDeleteContent)))
	mux.Handle("GET /api/contents/{id}/file", s.adminOnly(http.HandlerFunc(s.handleContentFile)))

	mux.Handle("GET /api/client-updates", s.adminOnly(http.HandlerFunc(s.handleListUpdates)))
	mux.Handle("POST /api/client-updates", s.adminOnly(http.HandlerFunc(s.handleUploadUpdate)))
	mux.Handle("DELETE /api/client-updates/{id}", s.adminOnly(http.HandlerFunc(s.handleDeleteUpdate)))
	mux.Handle("GET /api/client-updates/{id}/file", s.adminOnly(http.HandlerFunc(s.handleUpdateFile)))

	mux.Handle("GET /api/system", s.authenticated(http.HandlerFunc(s.handleSystem)))

	// 公告内容对未登录的首页开放，修改仅管理员可用。
	mux.HandleFunc("GET /api/announcement", s.handleGetAnnouncement)
	mux.Handle("PUT /api/announcement", s.adminOnly(http.HandlerFunc(s.handleUpdateAnnouncement)))

	mux.HandleFunc("POST /api/device/register", s.handleDeviceRegister)
	mux.HandleFunc("GET /api/device/ws", s.handleDeviceWS)
	mux.HandleFunc("GET /api/device/files/{id}", s.handleDeviceFile)
	mux.HandleFunc("GET /api/device/client-update", s.handleDeviceUpdateInfo)
	mux.HandleFunc("GET /api/device/client-update/file", s.handleDeviceUpdateFile)
	mux.HandleFunc("POST /api/device/screenshot", s.handleDeviceUploadScreenshot)
	mux.HandleFunc("POST /api/device/documents/import", s.handleDeviceImportDocument)

	mux.HandleFunc("/", s.handleSPA)

	return s.withCommonHeaders(s.withLogging(mux))
}

func (s *Server) withCommonHeaders(next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("X-Content-Type-Options", "nosniff")
		w.Header().Set("X-Frame-Options", "SAMEORIGIN")
		w.Header().Set("Referrer-Policy", "same-origin")
		next.ServeHTTP(w, r)
	})
}

func (s *Server) withLogging(next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		start := time.Now()
		next.ServeHTTP(w, r)
		if !strings.HasPrefix(r.URL.Path, "/assets/") {
			log.Printf("%s %s %s", r.Method, r.URL.Path, time.Since(start).Round(time.Millisecond))
		}
	})
}

type userContextKey struct{}

// currentUser 返回当前请求的登录账号。
func currentUser(ctx context.Context) *store.User {
	u, _ := ctx.Value(userContextKey{}).(*store.User)
	return u
}

// authenticated 要求已登录，任意角色均可通过。
func (s *Server) authenticated(next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		c, err := r.Cookie(auth.CookieName)
		if err != nil {
			writeErr(w, http.StatusUnauthorized, "请先登录")
			return
		}
		username, ok := s.auth.Verify(c.Value)
		if !ok {
			writeErr(w, http.StatusUnauthorized, "登录已过期，请重新登录")
			return
		}
		u, err := s.store.UserByName(username)
		if err != nil {
			writeErr(w, http.StatusUnauthorized, "登录已过期，请重新登录")
			return
		}
		ctx := context.WithValue(r.Context(), userContextKey{}, u)
		next.ServeHTTP(w, r.WithContext(ctx))
	})
}

// adminOnly 要求管理员角色。
func (s *Server) adminOnly(next http.Handler) http.Handler {
	return s.authenticated(http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		u := currentUser(r.Context())
		if u == nil || u.Role != store.RoleAdmin {
			writeErr(w, http.StatusForbidden, "无权限执行此操作")
			return
		}
		next.ServeHTTP(w, r)
	}))
}

func writeJSON(w http.ResponseWriter, code int, v any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.WriteHeader(code)
	_ = json.NewEncoder(w).Encode(v)
}

func writeErr(w http.ResponseWriter, code int, msg string) {
	writeJSON(w, code, map[string]string{"error": msg})
}

func decodeJSON(w http.ResponseWriter, r *http.Request, v any) bool {
	r.Body = http.MaxBytesReader(w, r.Body, 4<<20)
	defer r.Body.Close()
	if err := json.NewDecoder(r.Body).Decode(v); err != nil {
		writeErr(w, http.StatusBadRequest, "请求格式不正确")
		return false
	}
	return true
}

func remoteIP(r *http.Request) string {
	host, _, err := net.SplitHostPort(r.RemoteAddr)
	if err != nil {
		return r.RemoteAddr
	}
	return host
}

func (s *Server) handleSPA(w http.ResponseWriter, r *http.Request) {
	if strings.HasPrefix(r.URL.Path, "/api/") {
		writeErr(w, http.StatusNotFound, "接口不存在")
		return
	}
	p := strings.TrimPrefix(path.Clean(r.URL.Path), "/")
	if p == "" || p == "." {
		p = "index.html"
	}
	data, err := fs.ReadFile(s.webFS, p)
	if err != nil {
		p = "index.html"
		data, err = fs.ReadFile(s.webFS, p)
		if err != nil {
			http.Error(w, "管理界面未构建，请先运行 npm run build", http.StatusServiceUnavailable)
			return
		}
	}
	ctype := "application/octet-stream"
	switch {
	case strings.HasSuffix(p, ".html"):
		ctype = "text/html; charset=utf-8"
	case strings.HasSuffix(p, ".js"):
		ctype = "application/javascript; charset=utf-8"
	case strings.HasSuffix(p, ".css"):
		ctype = "text/css; charset=utf-8"
	case strings.HasSuffix(p, ".json"):
		ctype = "application/json; charset=utf-8"
	case strings.HasSuffix(p, ".svg"):
		ctype = "image/svg+xml"
	case strings.HasSuffix(p, ".png"):
		ctype = "image/png"
	case strings.HasSuffix(p, ".jpg"), strings.HasSuffix(p, ".jpeg"):
		ctype = "image/jpeg"
	case strings.HasSuffix(p, ".ico"):
		ctype = "image/x-icon"
	case strings.HasSuffix(p, ".woff2"):
		ctype = "font/woff2"
	}
	w.Header().Set("Content-Type", ctype)
	if p == "index.html" {
		w.Header().Set("Cache-Control", "no-cache")
	} else {
		w.Header().Set("Cache-Control", "public, max-age=3600")
	}
	_, _ = w.Write(data)
}
