package auth

import (
	"crypto/hmac"
	"crypto/sha256"
	"crypto/subtle"
	"encoding/base64"
	"errors"
	"strconv"
	"strings"
	"time"

	"golang.org/x/crypto/bcrypt"
)

// CookieName 是管理端会话 Cookie 名称。
const CookieName = "ppt_session"

// Auth 负责账号密码校验与会话签名。
type Auth struct {
	secret []byte
}

// New 创建认证器。
func New(secret []byte) *Auth {
	return &Auth{secret: secret}
}

// HashPassword 生成 bcrypt 哈希。
func HashPassword(pw string) (string, error) {
	b, err := bcrypt.GenerateFromPassword([]byte(pw), bcrypt.DefaultCost)
	return string(b), err
}

// CheckPassword 校验密码哈希。
func CheckPassword(hash, pw string) bool {
	return bcrypt.CompareHashAndPassword([]byte(hash), []byte(pw)) == nil
}

// Issue 生成签名的会话令牌。
func (a *Auth) Issue(user string, ttl time.Duration) string {
	exp := time.Now().Add(ttl).Unix()
	payload := user + "|" + strconv.FormatInt(exp, 10)
	p := base64.RawURLEncoding.EncodeToString([]byte(payload))
	return p + "." + a.sign(p)
}

// Verify 校验会话令牌，返回用户名。
func (a *Auth) Verify(token string) (string, bool) {
	parts := strings.Split(token, ".")
	if len(parts) != 2 {
		return "", false
	}
	expect := a.sign(parts[0])
	if subtle.ConstantTimeCompare([]byte(expect), []byte(parts[1])) != 1 {
		return "", false
	}
	raw, err := base64.RawURLEncoding.DecodeString(parts[0])
	if err != nil {
		return "", false
	}
	payload := string(raw)
	i := strings.LastIndex(payload, "|")
	if i <= 0 {
		return "", false
	}
	user := payload[:i]
	exp, err := strconv.ParseInt(payload[i+1:], 10, 64)
	if err != nil || time.Now().Unix() > exp {
		return "", false
	}
	return user, true
}

func (a *Auth) sign(payload string) string {
	m := hmac.New(sha256.New, a.secret)
	m.Write([]byte(payload))
	return base64.RawURLEncoding.EncodeToString(m.Sum(nil))
}

// ErrInvalidCredentials 表示账号或密码错误。
var ErrInvalidCredentials = errors.New("invalid credentials")
