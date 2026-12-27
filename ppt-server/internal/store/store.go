package store

import (
	"crypto/rand"
	"database/sql"
	"encoding/hex"
	"errors"
	"fmt"
	"path/filepath"
	"strings"
	"time"

	_ "modernc.org/sqlite"
)

// ErrNotFound 表示记录不存在。
var ErrNotFound = errors.New("not found")

// Store 封装 SQLite 数据访问。
type Store struct {
	db      *sql.DB
	DataDir string
}

// Open 打开数据库并初始化表结构。
func Open(dataDir string) (*Store, error) {
	path := filepath.Join(dataDir, "ppt.db")
	dsn := "file:" + filepath.ToSlash(path) + "?_pragma=busy_timeout(5000)&_pragma=journal_mode(WAL)&_pragma=foreign_keys(1)"
	db, err := sql.Open("sqlite", dsn)
	if err != nil {
		return nil, err
	}
	db.SetMaxOpenConns(1)
	if err := db.Ping(); err != nil {
		return nil, err
	}
	s := &Store{db: db, DataDir: dataDir}
	if err := s.initSchema(); err != nil {
		return nil, err
	}
	return s, nil
}

func (s *Store) Close() error { return s.db.Close() }

func (s *Store) initSchema() error {
	stmts := []string{
		`CREATE TABLE IF NOT EXISTS devices (
			id TEXT PRIMARY KEY,
			code TEXT NOT NULL UNIQUE,
			token TEXT NOT NULL DEFAULT '',
			name TEXT NOT NULL DEFAULT '',
			location TEXT NOT NULL DEFAULT '',
			mac TEXT NOT NULL DEFAULT '',
			last_ip TEXT NOT NULL DEFAULT '',
			hostname TEXT NOT NULL DEFAULT '',
			client_version TEXT NOT NULL DEFAULT '',
			mode TEXT NOT NULL DEFAULT 'ppt',
			ppt_content_id TEXT NOT NULL DEFAULT '',
			default_ppt_path TEXT NOT NULL DEFAULT '',
			welcome_html TEXT NOT NULL DEFAULT '',
			web_url TEXT NOT NULL DEFAULT '',
			map_x REAL NOT NULL DEFAULT 0,
			map_y REAL NOT NULL DEFAULT 0,
			last_seen INTEGER NOT NULL DEFAULT 0,
			screenshot_at INTEGER NOT NULL DEFAULT 0,
			created_at INTEGER NOT NULL DEFAULT 0,
			updated_at INTEGER NOT NULL DEFAULT 0
		)`,
		`CREATE TABLE IF NOT EXISTS contents (
			id TEXT PRIMARY KEY,
			name TEXT NOT NULL DEFAULT '',
			filename TEXT NOT NULL DEFAULT '',
			path TEXT NOT NULL DEFAULT '',
			size INTEGER NOT NULL DEFAULT 0,
			sha256 TEXT NOT NULL DEFAULT '',
			created_at INTEGER NOT NULL DEFAULT 0
		)`,
		`CREATE TABLE IF NOT EXISTS client_updates (
			id TEXT PRIMARY KEY,
			version TEXT NOT NULL DEFAULT '',
			filename TEXT NOT NULL DEFAULT '',
			path TEXT NOT NULL DEFAULT '',
			size INTEGER NOT NULL DEFAULT 0,
			sha256 TEXT NOT NULL DEFAULT '',
			created_at INTEGER NOT NULL DEFAULT 0
		)`,
		`CREATE TABLE IF NOT EXISTS settings (
			key TEXT PRIMARY KEY,
			value TEXT NOT NULL DEFAULT ''
		)`,
		`CREATE TABLE IF NOT EXISTS users (
			username TEXT PRIMARY KEY,
			password_hash TEXT NOT NULL,
			role TEXT NOT NULL DEFAULT 'guest',
			created_at INTEGER NOT NULL DEFAULT 0
		)`,
	}
	for _, q := range stmts {
		if _, err := s.db.Exec(q); err != nil {
			return err
		}
	}
	// 旧数据库补列：设备上报的默认 PPT 路径。
	return s.ensureColumn("devices", "default_ppt_path", "TEXT NOT NULL DEFAULT ''")
}

// ensureColumn 在列不存在时补充列，用于兼容旧数据库。
func (s *Store) ensureColumn(table, column, definition string) error {
	rows, err := s.db.Query(`PRAGMA table_info(` + table + `)`)
	if err != nil {
		return err
	}
	found := false
	for rows.Next() {
		var cid, notnull, pk int
		var name, ctype string
		var dflt sql.NullString
		if err := rows.Scan(&cid, &name, &ctype, &notnull, &dflt, &pk); err != nil {
			rows.Close()
			return err
		}
		if name == column {
			found = true
		}
	}
	err = rows.Err()
	rows.Close()
	if err != nil {
		return err
	}
	if found {
		return nil
	}
	_, err = s.db.Exec(`ALTER TABLE ` + table + ` ADD COLUMN ` + column + ` ` + definition)
	return err
}

// RandomHex 生成 n 字节的随机十六进制字符串。
func RandomHex(n int) string {
	b := make([]byte, n)
	if _, err := rand.Read(b); err != nil {
		panic(err)
	}
	return hex.EncodeToString(b)
}

// NormalizeCode 统一设备码格式：去分隔符、大写，16 位十六进制时按 4 位分组。
func NormalizeCode(code string) string {
	clean := strings.ToUpper(strings.TrimSpace(code))
	clean = strings.ReplaceAll(clean, "-", "")
	clean = strings.ReplaceAll(clean, " ", "")
	if len(clean) == 16 && isHex(clean) {
		return clean[0:4] + "-" + clean[4:8] + "-" + clean[8:12] + "-" + clean[12:16]
	}
	return strings.ToUpper(strings.TrimSpace(code))
}

func isHex(s string) bool {
	for _, c := range s {
		if !((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F')) {
			return false
		}
	}
	return true
}

func now() int64 { return time.Now().Unix() }

// CreateDevice 创建设备记录。
func (s *Store) CreateDevice(name, location, code, mac string) (*Device, error) {
	code = NormalizeCode(code)
	if code == "" {
		return nil, errors.New("设备码不能为空")
	}
	d := &Device{
		ID:        RandomHex(16),
		Code:      code,
		Token:     RandomHex(32),
		Name:      strings.TrimSpace(name),
		Location:  strings.TrimSpace(location),
		MAC:       strings.TrimSpace(mac),
		Mode:      "ppt",
		CreatedAt: now(),
		UpdatedAt: now(),
	}
	if d.Name == "" {
		d.Name = "未命名设备"
	}
	_, err := s.db.Exec(`INSERT INTO devices
		(id, code, token, name, location, mac, mode, created_at, updated_at)
		VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)`,
		d.ID, d.Code, d.Token, d.Name, d.Location, d.MAC, d.Mode, d.CreatedAt, d.UpdatedAt)
	if err != nil {
		if strings.Contains(strings.ToLower(err.Error()), "unique") {
			return nil, fmt.Errorf("设备码已存在")
		}
		return nil, err
	}
	return d, nil
}

const deviceCols = `id, code, token, name, location, mac, last_ip, hostname, client_version,
	mode, ppt_content_id, default_ppt_path, welcome_html, web_url, map_x, map_y, last_seen, screenshot_at, created_at, updated_at`

func scanDevice(sc interface{ Scan(...any) error }) (*Device, error) {
	var d Device
	err := sc.Scan(&d.ID, &d.Code, &d.Token, &d.Name, &d.Location, &d.MAC, &d.LastIP,
		&d.Hostname, &d.ClientVersion, &d.Mode, &d.PPTContentID, &d.DefaultPPTPath, &d.WelcomeHTML,
		&d.WebURL, &d.MapX, &d.MapY, &d.LastSeen, &d.ScreenshotAt, &d.CreatedAt, &d.UpdatedAt)
	if err != nil {
		return nil, err
	}
	return &d, nil
}

// DeviceByID 按 ID 查询设备。
func (s *Store) DeviceByID(id string) (*Device, error) {
	row := s.db.QueryRow(`SELECT `+deviceCols+` FROM devices WHERE id = ?`, id)
	d, err := scanDevice(row)
	if errors.Is(err, sql.ErrNoRows) {
		return nil, ErrNotFound
	}
	return d, err
}

// DeviceByCode 按设备码查询设备。
func (s *Store) DeviceByCode(code string) (*Device, error) {
	row := s.db.QueryRow(`SELECT `+deviceCols+` FROM devices WHERE code = ?`, NormalizeCode(code))
	d, err := scanDevice(row)
	if errors.Is(err, sql.ErrNoRows) {
		return nil, ErrNotFound
	}
	return d, err
}

// ListDevices 返回全部设备。
func (s *Store) ListDevices() ([]*Device, error) {
	rows, err := s.db.Query(`SELECT ` + deviceCols + ` FROM devices ORDER BY created_at ASC`)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []*Device
	for rows.Next() {
		d, err := scanDevice(rows)
		if err != nil {
			return nil, err
		}
		out = append(out, d)
	}
	return out, rows.Err()
}

// SaveDevice 保存设备的可编辑字段。
func (s *Store) SaveDevice(d *Device) error {
	d.UpdatedAt = now()
	_, err := s.db.Exec(`UPDATE devices SET
		name=?, location=?, mac=?, mode=?, ppt_content_id=?, welcome_html=?, web_url=?,
		map_x=?, map_y=?, updated_at=?
		WHERE id=?`,
		d.Name, d.Location, d.MAC, d.Mode, d.PPTContentID, d.WelcomeHTML, d.WebURL,
		d.MapX, d.MapY, d.UpdatedAt, d.ID)
	return err
}

// UpdateDeviceStatus 更新设备在线信息。
func (s *Store) UpdateDeviceStatus(id, ip, hostname, mac, version string) error {
	_, err := s.db.Exec(`UPDATE devices SET
		last_ip = CASE WHEN ? <> '' THEN ? ELSE last_ip END,
		hostname = CASE WHEN ? <> '' THEN ? ELSE hostname END,
		mac = CASE WHEN ? <> '' THEN ? ELSE mac END,
		client_version = CASE WHEN ? <> '' THEN ? ELSE client_version END,
		last_seen = ?
		WHERE id = ?`,
		ip, ip, hostname, hostname, mac, mac, version, version, now(), id)
	return err
}

// SetToken 轮换设备令牌。
func (s *Store) SetToken(id, token string) error {
	_, err := s.db.Exec(`UPDATE devices SET token=? WHERE id=?`, token, id)
	return err
}

// UpdateDeviceDefaultPPTPath 更新客户端上报的默认 PPT 路径。
func (s *Store) UpdateDeviceDefaultPPTPath(id, path string) error {
	_, err := s.db.Exec(`UPDATE devices SET default_ppt_path=? WHERE id=?`, path, id)
	return err
}

// SetScreenshotAt 更新截图时间。
func (s *Store) SetScreenshotAt(id string, ts int64) error {
	_, err := s.db.Exec(`UPDATE devices SET screenshot_at=? WHERE id=?`, ts, id)
	return err
}

// DeleteDevice 删除设备记录。
func (s *Store) DeleteDevice(id string) error {
	_, err := s.db.Exec(`DELETE FROM devices WHERE id=?`, id)
	return err
}

// CreateContent 保存 PPT 元信息。
func (s *Store) CreateContent(name, filename, path, sha string, size int64) (*Content, error) {
	c := &Content{
		ID: RandomHex(16), Name: name, Filename: filename, Path: path,
		Size: size, SHA256: sha, CreatedAt: now(),
	}
	if c.Name == "" {
		c.Name = filename
	}
	if err := s.InsertContent(c); err != nil {
		return nil, err
	}
	return c, nil
}

// InsertContent 按给定 ID 保存 PPT 元信息。
func (s *Store) InsertContent(c *Content) error {
	if c.ID == "" {
		c.ID = RandomHex(16)
	}
	if c.CreatedAt == 0 {
		c.CreatedAt = now()
	}
	if c.Name == "" {
		c.Name = c.Filename
	}
	_, err := s.db.Exec(`INSERT INTO contents (id,name,filename,path,size,sha256,created_at)
		VALUES (?,?,?,?,?,?,?)`, c.ID, c.Name, c.Filename, c.Path, c.Size, c.SHA256, c.CreatedAt)
	return err
}

// ListContents 返回全部 PPT。
func (s *Store) ListContents() ([]*Content, error) {
	rows, err := s.db.Query(`SELECT id,name,filename,path,size,sha256,created_at FROM contents ORDER BY created_at DESC`)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []*Content
	for rows.Next() {
		var c Content
		if err := rows.Scan(&c.ID, &c.Name, &c.Filename, &c.Path, &c.Size, &c.SHA256, &c.CreatedAt); err != nil {
			return nil, err
		}
		out = append(out, &c)
	}
	return out, rows.Err()
}

// ContentByID 查询 PPT。
func (s *Store) ContentByID(id string) (*Content, error) {
	var c Content
	err := s.db.QueryRow(`SELECT id,name,filename,path,size,sha256,created_at FROM contents WHERE id=?`, id).
		Scan(&c.ID, &c.Name, &c.Filename, &c.Path, &c.Size, &c.SHA256, &c.CreatedAt)
	if errors.Is(err, sql.ErrNoRows) {
		return nil, ErrNotFound
	}
	if err != nil {
		return nil, err
	}
	return &c, nil
}

// UpdateContentMeta 更新内容库里的显示名称与下载文件名。
func (s *Store) UpdateContentMeta(id, name, filename string) error {
	res, err := s.db.Exec(`UPDATE contents SET name=?, filename=? WHERE id=?`, name, filename, id)
	if err != nil {
		return err
	}
	n, err := res.RowsAffected()
	if err != nil {
		return err
	}
	if n == 0 {
		return ErrNotFound
	}
	return nil
}

// DeleteContent 删除 PPT 记录。
func (s *Store) DeleteContent(id string) error {
	_, err := s.db.Exec(`DELETE FROM contents WHERE id=?`, id)
	return err
}

// ClearContentRefs 清除设备对指定内容的引用。
func (s *Store) ClearContentRefs(id string) error {
	_, err := s.db.Exec(`UPDATE devices SET ppt_content_id='' WHERE ppt_content_id=?`, id)
	return err
}

// CreateClientUpdate 保存升级包元信息。
func (s *Store) CreateClientUpdate(version, filename, path, sha string, size int64) (*ClientUpdate, error) {
	u := &ClientUpdate{
		ID: RandomHex(16), Version: version, Filename: filename, Path: path,
		Size: size, SHA256: sha, CreatedAt: now(),
	}
	if err := s.InsertClientUpdate(u); err != nil {
		return nil, err
	}
	return u, nil
}

// InsertClientUpdate 按给定 ID 保存升级包元信息。
func (s *Store) InsertClientUpdate(u *ClientUpdate) error {
	if u.ID == "" {
		u.ID = RandomHex(16)
	}
	if u.CreatedAt == 0 {
		u.CreatedAt = now()
	}
	_, err := s.db.Exec(`INSERT INTO client_updates (id,version,filename,path,size,sha256,created_at)
		VALUES (?,?,?,?,?,?,?)`, u.ID, u.Version, u.Filename, u.Path, u.Size, u.SHA256, u.CreatedAt)
	return err
}

// ListClientUpdates 返回全部升级包。
func (s *Store) ListClientUpdates() ([]*ClientUpdate, error) {
	rows, err := s.db.Query(`SELECT id,version,filename,path,size,sha256,created_at FROM client_updates ORDER BY created_at DESC`)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []*ClientUpdate
	for rows.Next() {
		var u ClientUpdate
		if err := rows.Scan(&u.ID, &u.Version, &u.Filename, &u.Path, &u.Size, &u.SHA256, &u.CreatedAt); err != nil {
			return nil, err
		}
		out = append(out, &u)
	}
	return out, rows.Err()
}

// LatestClientUpdate 返回最新的升级包。
func (s *Store) LatestClientUpdate() (*ClientUpdate, error) {
	var u ClientUpdate
	err := s.db.QueryRow(`SELECT id,version,filename,path,size,sha256,created_at FROM client_updates ORDER BY created_at DESC LIMIT 1`).
		Scan(&u.ID, &u.Version, &u.Filename, &u.Path, &u.Size, &u.SHA256, &u.CreatedAt)
	if errors.Is(err, sql.ErrNoRows) {
		return nil, ErrNotFound
	}
	if err != nil {
		return nil, err
	}
	return &u, nil
}

// ClientUpdateByID 查询升级包。
func (s *Store) ClientUpdateByID(id string) (*ClientUpdate, error) {
	var u ClientUpdate
	err := s.db.QueryRow(`SELECT id,version,filename,path,size,sha256,created_at FROM client_updates WHERE id=?`, id).
		Scan(&u.ID, &u.Version, &u.Filename, &u.Path, &u.Size, &u.SHA256, &u.CreatedAt)
	if errors.Is(err, sql.ErrNoRows) {
		return nil, ErrNotFound
	}
	if err != nil {
		return nil, err
	}
	return &u, nil
}

// DeleteClientUpdate 删除升级包记录。
func (s *Store) DeleteClientUpdate(id string) error {
	_, err := s.db.Exec(`DELETE FROM client_updates WHERE id=?`, id)
	return err
}

// GetSetting 读取配置项。
func (s *Store) GetSetting(key string) (string, error) {
	var v string
	err := s.db.QueryRow(`SELECT value FROM settings WHERE key=?`, key).Scan(&v)
	if errors.Is(err, sql.ErrNoRows) {
		return "", ErrNotFound
	}
	return v, err
}

// SetSetting 写入配置项。
func (s *Store) SetSetting(key, value string) error {
	_, err := s.db.Exec(`INSERT INTO settings(key,value) VALUES(?,?)
		ON CONFLICT(key) DO UPDATE SET value=excluded.value`, key, value)
	return err
}

// GetOrCreateSetting 读取配置项，不存在时用 def 创建。
func (s *Store) GetOrCreateSetting(key, def string) (string, error) {
	v, err := s.GetSetting(key)
	if err == nil {
		return v, nil
	}
	if !errors.Is(err, ErrNotFound) {
		return "", err
	}
	if err := s.SetSetting(key, def); err != nil {
		return "", err
	}
	return def, nil
}
