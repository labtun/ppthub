package main

import (
	"context"
	"errors"
	"log"
	"net/http"
	"os"
	"os/signal"
	"path/filepath"
	"syscall"
	"time"

	"ppt-server/internal/api"
	"ppt-server/internal/auth"
	"ppt-server/internal/config"
	"ppt-server/internal/hub"
	"ppt-server/internal/store"
	"ppt-server/web"
)

func main() {
	cfg := config.Load()

	dirs := []string{
		cfg.DataDir,
		filepath.Join(cfg.DataDir, "screenshots"),
		filepath.Join(cfg.DataDir, "contents"),
		filepath.Join(cfg.DataDir, "updates"),
	}
	for _, d := range dirs {
		if err := os.MkdirAll(d, 0o755); err != nil {
			log.Fatalf("创建目录 %s 失败: %v", d, err)
		}
	}

	st, err := store.Open(cfg.DataDir)
	if err != nil {
		log.Fatalf("打开数据库失败: %v", err)
	}
	defer st.Close()

	if err := api.EnsureDefaultUsers(st, cfg.AdminUser, cfg.AdminPassword, cfg.GuestUser, cfg.GuestPassword); err != nil {
		log.Fatalf("初始化默认账号失败: %v", err)
	}
	if cfg.ResetAdminPassword != "" {
		if err := api.ResetAdminPassword(st, cfg.AdminUser, cfg.ResetAdminPassword); err != nil {
			log.Fatalf("重置管理员密码失败: %v", err)
		}
		log.Printf("管理员 %s 密码已重置，请重新启动服务端并登录后修改密码", cfg.AdminUser)
		return
	}
	secret, err := st.GetOrCreateSetting("session_secret", store.RandomHex(32))
	if err != nil {
		log.Fatalf("初始化会话密钥失败: %v", err)
	}

	h := hub.New()
	a := auth.New([]byte(secret))
	srv := api.New(cfg, st, h, a, web.FS(cfg.WebDir))

	httpSrv := &http.Server{
		Addr:              cfg.Addr,
		Handler:           srv.Routes(),
		ReadHeaderTimeout: 10 * time.Second,
	}

	go func() {
		ch := make(chan os.Signal, 1)
		signal.Notify(ch, os.Interrupt, syscall.SIGTERM)
		<-ch
		ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
		defer cancel()
		_ = httpSrv.Shutdown(ctx)
	}()

	log.Printf("PPT 控制服务端已启动: http://%s  数据目录: %s", cfg.Addr, cfg.DataDir)
	if err := httpSrv.ListenAndServe(); err != nil && !errors.Is(err, http.ErrServerClosed) {
		log.Fatalf("HTTP 服务启动失败: %v", err)
	}
}
