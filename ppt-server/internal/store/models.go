package store

// 管理端账号角色。
const (
	RoleAdmin = "admin"
	RoleGuest = "guest"
)

// User 是管理端登录账号。
type User struct {
	Username     string `json:"username"`
	PasswordHash string `json:"-"`
	Role         string `json:"role"`
	CreatedAt    int64  `json:"created_at"`
}

// Device 是服务端保存的终端设备。
type Device struct {
	ID             string  `json:"id"`
	Code           string  `json:"code"`
	Token          string  `json:"-"`
	Name           string  `json:"name"`
	Location       string  `json:"location"`
	MAC            string  `json:"mac"`
	LastIP         string  `json:"last_ip"`
	Hostname       string  `json:"hostname"`
	ClientVersion  string  `json:"client_version"`
	Online         bool    `json:"online"`
	Mode           string  `json:"mode"`
	PPTContentID   string  `json:"ppt_content_id"`
	PPTName        string  `json:"ppt_name"`
	DefaultPPTPath string  `json:"default_ppt_path"`
	WelcomeHTML    string  `json:"welcome_html,omitempty"`
	WebURL         string  `json:"web_url"`
	MapX           float64 `json:"map_x"`
	MapY           float64 `json:"map_y"`
	LastSeen       int64   `json:"last_seen"`
	HasScreenshot  bool    `json:"has_screenshot"`
	ScreenshotAt   int64   `json:"screenshot_at"`
	CreatedAt      int64   `json:"created_at"`
	UpdatedAt      int64   `json:"updated_at"`
}

// Content 是上传的 PPT 文件。
type Content struct {
	ID        string `json:"id"`
	Name      string `json:"name"`
	Filename  string `json:"filename"`
	Path      string `json:"-"`
	Size      int64  `json:"size"`
	SHA256    string `json:"sha256"`
	CreatedAt int64  `json:"created_at"`
}

// ClientUpdate 是客户端升级包。
type ClientUpdate struct {
	ID        string `json:"id"`
	Version   string `json:"version"`
	Filename  string `json:"filename"`
	Path      string `json:"-"`
	Size      int64  `json:"size"`
	SHA256    string `json:"sha256"`
	CreatedAt int64  `json:"created_at"`
}
