package store

import (
	"database/sql"
	"errors"
	"time"
)

// UserByName 按用户名读取管理端账号。
func (s *Store) UserByName(username string) (*User, error) {
	var u User
	err := s.db.QueryRow(
		`SELECT username, password_hash, role, created_at FROM users WHERE username=?`,
		username,
	).Scan(&u.Username, &u.PasswordHash, &u.Role, &u.CreatedAt)
	if errors.Is(err, sql.ErrNoRows) {
		return nil, ErrNotFound
	}
	if err != nil {
		return nil, err
	}
	return &u, nil
}

// HasUser 判断账号是否存在。
func (s *Store) HasUser(username string) (bool, error) {
	var one int
	err := s.db.QueryRow(`SELECT 1 FROM users WHERE username=?`, username).Scan(&one)
	if errors.Is(err, sql.ErrNoRows) {
		return false, nil
	}
	if err != nil {
		return false, err
	}
	return true, nil
}

// CreateUser 创建管理端账号。
func (s *Store) CreateUser(username, passwordHash, role string) error {
	_, err := s.db.Exec(
		`INSERT INTO users(username, password_hash, role, created_at) VALUES(?,?,?,?)`,
		username, passwordHash, role, time.Now().Unix(),
	)
	return err
}

// UpdateUserPassword 更新指定账号的密码哈希。
func (s *Store) UpdateUserPassword(username, passwordHash string) error {
	res, err := s.db.Exec(`UPDATE users SET password_hash=? WHERE username=?`, passwordHash, username)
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
