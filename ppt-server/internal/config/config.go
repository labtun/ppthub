package config

import (
	"flag"
	"os"
	"strconv"
)

// Config 保存服务端运行参数。
type Config struct {
	Addr               string
	DataDir            string
	AdminUser          string
	AdminPassword      string
	GuestUser          string
	GuestPassword      string
	WOLBroadcast       string
	WebDir             string
	MaxUploadMB        int64
	ResetAdminPassword string
}

func envOr(key, def string) string {
	if v := os.Getenv(key); v != "" {
		return v
	}
	return def
}

// Load 从命令行参数与环境变量读取配置，命令行优先。
func Load() Config {
	cfg := Config{}

	flag.StringVar(&cfg.Addr, "addr", envOr("PPT_ADDR", ":8080"), "HTTP 监听地址")
	flag.StringVar(&cfg.DataDir, "data", envOr("PPT_DATA_DIR", "./data"), "数据目录")
	flag.StringVar(&cfg.AdminUser, "admin-user", envOr("PPT_ADMIN_USER", "admin"), "默认管理员用户名")
	flag.StringVar(&cfg.AdminPassword, "admin-password", envOr("PPT_ADMIN_PASSWORD", "admin"), "首次启动的管理员密码")
	flag.StringVar(&cfg.GuestUser, "guest-user", envOr("PPT_GUEST_USER", "guest"), "默认游客用户名")
	flag.StringVar(&cfg.GuestPassword, "guest-password", envOr("PPT_GUEST_PASSWORD", "guest"), "首次启动的游客密码")
	flag.StringVar(&cfg.WOLBroadcast, "wol-broadcast", envOr("PPT_WOL_BROADCAST", "255.255.255.255"), "WOL 广播地址")
	flag.StringVar(&cfg.WebDir, "web-dir", envOr("PPT_WEB_DIR", ""), "开发时使用的前端目录；为空则使用内嵌资源")
	flag.StringVar(&cfg.ResetAdminPassword, "reset-admin-password", "", "将管理员密码重置为该值后退出（忘记密码时使用）")
	maxMB := envOr("PPT_MAX_UPLOAD_MB", "1024")
	flag.Int64Var(&cfg.MaxUploadMB, "max-upload-mb", parseInt(maxMB, 1024), "上传文件大小上限（MB）")
	flag.Parse()

	if cfg.MaxUploadMB <= 0 {
		cfg.MaxUploadMB = 1024
	}
	return cfg
}

func parseInt(s string, def int64) int64 {
	v, err := strconv.ParseInt(s, 10, 64)
	if err != nil {
		return def
	}
	return v
}
