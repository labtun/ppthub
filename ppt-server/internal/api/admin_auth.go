package api

import (
	"errors"
	"net/http"
	"strings"
	"time"

	"ppt-server/internal/auth"
	"ppt-server/internal/store"
)

func (s *Server) handleLogin(w http.ResponseWriter, r *http.Request) {
	var req struct {
		Username string `json:"username"`
		Password string `json:"password"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	username := strings.TrimSpace(req.Username)
	u, err := s.store.UserByName(username)
	if err != nil || !auth.CheckPassword(u.PasswordHash, req.Password) {
		writeErr(w, http.StatusUnauthorized, "用户名或密码错误")
		return
	}
	token := s.auth.Issue(u.Username, 7*24*time.Hour)
	http.SetCookie(w, &http.Cookie{
		Name:     auth.CookieName,
		Value:    token,
		Path:     "/",
		HttpOnly: true,
		SameSite: http.SameSiteLaxMode,
		MaxAge:   7 * 24 * 3600,
	})
	writeJSON(w, http.StatusOK, map[string]string{"user": u.Username, "role": u.Role})
}

func (s *Server) handleLogout(w http.ResponseWriter, r *http.Request) {
	http.SetCookie(w, &http.Cookie{
		Name:     auth.CookieName,
		Value:    "",
		Path:     "/",
		HttpOnly: true,
		SameSite: http.SameSiteLaxMode,
		MaxAge:   -1,
	})
	w.WriteHeader(http.StatusNoContent)
}

func (s *Server) handleMe(w http.ResponseWriter, r *http.Request) {
	u := currentUser(r.Context())
	if u == nil {
		writeErr(w, http.StatusUnauthorized, "请先登录")
		return
	}
	writeJSON(w, http.StatusOK, map[string]string{"user": u.Username, "role": u.Role})
}

func (s *Server) handlePassword(w http.ResponseWriter, r *http.Request) {
	u := currentUser(r.Context())
	if u == nil {
		writeErr(w, http.StatusUnauthorized, "请先登录")
		return
	}
	var req struct {
		OldPassword string `json:"old_password"`
		NewPassword string `json:"new_password"`
	}
	if !decodeJSON(w, r, &req) {
		return
	}
	if len(req.NewPassword) < 4 {
		writeErr(w, http.StatusBadRequest, "新密码至少 4 位")
		return
	}
	if !auth.CheckPassword(u.PasswordHash, req.OldPassword) {
		writeErr(w, http.StatusBadRequest, "原密码不正确")
		return
	}
	newHash, err := auth.HashPassword(req.NewPassword)
	if err != nil {
		writeErr(w, http.StatusInternalServerError, "密码处理失败")
		return
	}
	if err := s.store.UpdateUserPassword(u.Username, newHash); err != nil {
		writeErr(w, http.StatusInternalServerError, "保存失败")
		return
	}
	w.WriteHeader(http.StatusNoContent)
}

// EnsureDefaultUsers 在首次启动时创建默认管理员与游客账号。
// 旧版本只保存了 admin_password_hash，这里复用它，避免升级后管理员密码失效。
func EnsureDefaultUsers(st *store.Store, adminUser, adminPassword, guestUser, guestPassword string) error {
	adminUser = strings.TrimSpace(adminUser)
	if adminUser == "" {
		adminUser = "admin"
	}
	guestUser = strings.TrimSpace(guestUser)
	if guestUser == "" {
		guestUser = "guest"
	}
	if strings.EqualFold(adminUser, guestUser) {
		return errors.New("管理员与游客用户名不能相同")
	}

	ok, err := st.HasUser(adminUser)
	if err != nil {
		return err
	}
	if !ok {
		hash := ""
		legacy, legacyErr := st.GetSetting("admin_password_hash")
		switch {
		case legacyErr == nil:
			hash = legacy
		case errors.Is(legacyErr, store.ErrNotFound):
			h, hashErr := auth.HashPassword(adminPassword)
			if hashErr != nil {
				return hashErr
			}
			hash = h
		default:
			return legacyErr
		}
		if err := st.CreateUser(adminUser, hash, store.RoleAdmin); err != nil {
			return err
		}
	}

	ok, err = st.HasUser(guestUser)
	if err != nil {
		return err
	}
	if !ok {
		hash, hashErr := auth.HashPassword(guestPassword)
		if hashErr != nil {
			return hashErr
		}
		if err := st.CreateUser(guestUser, hash, store.RoleGuest); err != nil {
			return err
		}
	}
	return nil
}

// ResetAdminPassword 将管理员密码重置为指定值（用于忘记密码）。
// 管理员账号不存在时会自动创建。
func ResetAdminPassword(st *store.Store, username, password string) error {
	username = strings.TrimSpace(username)
	if username == "" {
		username = "admin"
	}
	if password == "" {
		return errors.New("新密码不能为空")
	}
	hash, err := auth.HashPassword(password)
	if err != nil {
		return err
	}
	ok, err := st.HasUser(username)
	if err != nil {
		return err
	}
	if !ok {
		return st.CreateUser(username, hash, store.RoleAdmin)
	}
	return st.UpdateUserPassword(username, hash)
}
