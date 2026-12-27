package api_test

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"mime/multipart"
	"net/http"
	"net/http/cookiejar"
	"net/http/httptest"
	"strings"
	"testing"
	"testing/fstest"
	"time"

	"github.com/gorilla/websocket"

	"ppt-server/internal/api"
	"ppt-server/internal/auth"
	"ppt-server/internal/config"
	"ppt-server/internal/hub"
	"ppt-server/internal/store"
)

type testEnv struct {
	ts     *httptest.Server
	client *http.Client
	store  *store.Store
}

func newEnv(t *testing.T) *testEnv {
	t.Helper()
	dir := t.TempDir()
	st, err := store.Open(dir)
	if err != nil {
		t.Fatalf("store.Open: %v", err)
	}
	if err := api.EnsureDefaultUsers(st, "admin", "admin", "guest", "guest"); err != nil {
		t.Fatalf("EnsureDefaultUsers: %v", err)
	}
	cfg := config.Config{
		Addr:          ":0",
		DataDir:       dir,
		AdminUser:     "admin",
		AdminPassword: "admin",
		GuestUser:     "guest",
		GuestPassword: "guest",
		WOLBroadcast:  "127.0.0.1",
		MaxUploadMB:   16,
	}
	h := hub.New()
	a := auth.New([]byte("test-secret"))
	webFS := fstest.MapFS{"index.html": {Data: []byte("ok")}}
	srv := api.New(cfg, st, h, a, webFS)
	ts := httptest.NewServer(srv.Routes())
	jar, _ := cookiejar.New(nil)
	client := &http.Client{Jar: jar, Timeout: 5 * time.Second}
	t.Cleanup(func() {
		ts.Close()
		st.Close()
	})
	return &testEnv{ts: ts, client: client, store: st}
}

func (e *testEnv) request(t *testing.T, method, path string, body any, out any) *http.Response {
	t.Helper()
	var reader io.Reader
	if body != nil {
		data, err := json.Marshal(body)
		if err != nil {
			t.Fatal(err)
		}
		reader = bytes.NewReader(data)
	}
	req, err := http.NewRequest(method, e.ts.URL+path, reader)
	if err != nil {
		t.Fatal(err)
	}
	if body != nil {
		req.Header.Set("Content-Type", "application/json")
	}
	resp, err := e.client.Do(req)
	if err != nil {
		t.Fatalf("%s %s: %v", method, path, err)
	}
	if out != nil {
		defer resp.Body.Close()
		if err := json.NewDecoder(resp.Body).Decode(out); err != nil {
			t.Fatalf("%s %s decode: %v", method, path, err)
		}
	}
	return resp
}

func TestAdminAuth(t *testing.T) {
	e := newEnv(t)
	resp := e.request(t, "GET", "/api/devices", nil, nil)
	if resp.StatusCode != http.StatusUnauthorized {
		t.Fatalf("unauthorized status = %d", resp.StatusCode)
	}
	var login map[string]string
	resp = e.request(t, "POST", "/api/auth/login", map[string]string{"username": "admin", "password": "wrong"}, &login)
	if resp.StatusCode != http.StatusUnauthorized {
		t.Fatalf("wrong password status = %d", resp.StatusCode)
	}
	resp = e.request(t, "POST", "/api/auth/login", map[string]string{"username": "admin", "password": "admin"}, &login)
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("login status = %d", resp.StatusCode)
	}
	resp = e.request(t, "GET", "/api/devices", nil, nil)
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("authorized status = %d", resp.StatusCode)
	}
}

func TestDeviceLifecycle(t *testing.T) {
	e := newEnv(t)
	e.request(t, "POST", "/api/auth/login", map[string]string{"username": "admin", "password": "admin"}, nil)

	const code = "A1B2-C3D4-E5F6-7890"
	var dev map[string]any
	resp := e.request(t, "POST", "/api/devices", map[string]any{
		"name": "测试屏", "location": "1F", "code": code, "mac": "AA:BB:CC:DD:EE:FF",
	}, &dev)
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("create device status = %d", resp.StatusCode)
	}
	id, _ := dev["id"].(string)
	if id == "" {
		t.Fatal("device id empty")
	}

	var reg struct {
		DeviceID string `json:"device_id"`
		Token    string `json:"token"`
	}
	resp, err := http.Post(e.ts.URL+"/api/device/register", "application/json",
		strings.NewReader(fmt.Sprintf(`{"code":%q,"hostname":"PC-1","mac":"AA:BB:CC:DD:EE:FF","client_version":"1.0.0"}`, code)))
	if err != nil {
		t.Fatal(err)
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		t.Fatalf("register status = %d", resp.StatusCode)
	}
	if err := json.NewDecoder(resp.Body).Decode(&reg); err != nil {
		t.Fatal(err)
	}
	if reg.DeviceID != id || reg.Token == "" {
		t.Fatalf("register result = %+v", reg)
	}

	hdr := http.Header{}
	hdr.Set("X-Device-Id", reg.DeviceID)
	hdr.Set("X-Device-Token", reg.Token)
	wsURL := "ws" + strings.TrimPrefix(e.ts.URL, "http") + "/api/device/ws"
	ws, _, err := websocket.DefaultDialer.Dial(wsURL, hdr)
	if err != nil {
		t.Fatalf("ws dial: %v", err)
	}
	defer ws.Close()

	msg := readWS(t, ws)
	if msg["type"] != "state" {
		t.Fatalf("first ws message = %v", msg)
	}

	var updated map[string]any
	e.request(t, "PUT", "/api/devices/"+id+"/mode", map[string]string{"mode": "welcome"}, &updated)
	msg = readWS(t, ws)
	if msg["type"] != "state" || msg["mode"] != "welcome" {
		t.Fatalf("state after mode = %v", msg)
	}

	e.request(t, "PUT", "/api/devices/"+id+"/welcome", map[string]string{"html": "<h1>hi</h1>"}, &updated)
	msg = readWS(t, ws)
	if msg["type"] != "state" || msg["welcome_html"] != "<h1>hi</h1>" {
		t.Fatalf("state after welcome = %v", msg)
	}

	e.request(t, "POST", "/api/devices/"+id+"/command", map[string]string{"action": "next"}, &updated)
	msg = readWS(t, ws)
	if msg["type"] != "command" || msg["action"] != "next" {
		t.Fatalf("command message = %v", msg)
	}

	status, _ := json.Marshal(map[string]any{
		"type": "status", "mode": "welcome", "hostname": "PC-1",
		"ip": "10.0.0.9", "mac": "AA:BB:CC:DD:EE:FF", "client_version": "1.0.0",
	})
	if err := ws.WriteMessage(websocket.TextMessage, status); err != nil {
		t.Fatal(err)
	}
	time.Sleep(150 * time.Millisecond)
	var list struct {
		Devices []struct {
			ID       string `json:"id"`
			Online   bool   `json:"online"`
			LastIP   string `json:"last_ip"`
			Hostname string `json:"hostname"`
		} `json:"devices"`
	}
	e.request(t, "GET", "/api/devices", nil, &list)
	if len(list.Devices) != 1 || !list.Devices[0].Online || list.Devices[0].LastIP != "10.0.0.9" {
		t.Fatalf("device status not updated: %+v", list)
	}
}

func readWS(t *testing.T, ws *websocket.Conn) map[string]any {
	t.Helper()
	if err := ws.SetReadDeadline(time.Now().Add(3 * time.Second)); err != nil {
		t.Fatal(err)
	}
	_, data, err := ws.ReadMessage()
	if err != nil {
		t.Fatalf("ws read: %v", err)
	}
	var msg map[string]any
	if err := json.Unmarshal(data, &msg); err != nil {
		t.Fatalf("ws decode: %v", err)
	}
	return msg
}

func TestContentAndScreenshot(t *testing.T) {
	e := newEnv(t)
	e.request(t, "POST", "/api/auth/login", map[string]string{"username": "admin", "password": "admin"}, nil)

	var dev map[string]any
	e.request(t, "POST", "/api/devices", map[string]any{
		"name": "屏", "code": "1111-2222-3333-4444", "mac": "AA:BB:CC:DD:EE:FF",
	}, &dev)
	id := dev["id"].(string)
	var reg struct {
		DeviceID string `json:"device_id"`
		Token    string `json:"token"`
	}
	body := strings.NewReader(`{"code":"1111-2222-3333-4444"}`)
	resp, _ := http.Post(e.ts.URL+"/api/device/register", "application/json", body)
	json.NewDecoder(resp.Body).Decode(&reg)
	resp.Body.Close()

	var buf bytes.Buffer
	mw := multipart.NewWriter(&buf)
	fw, _ := mw.CreateFormFile("file", "demo.pptx")
	fw.Write([]byte("hello-ppt"))
	mw.WriteField("name", "演示")
	mw.Close()
	req, _ := http.NewRequest("POST", e.ts.URL+"/api/contents", &buf)
	req.Header.Set("Content-Type", mw.FormDataContentType())
	resp, err := e.client.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	var content map[string]any
	json.NewDecoder(resp.Body).Decode(&content)
	resp.Body.Close()
	cid, _ := content["id"].(string)
	if cid == "" {
		t.Fatal("content id empty")
	}

	req, _ = http.NewRequest("GET", e.ts.URL+"/api/device/files/"+cid, nil)
	req.Header.Set("X-Device-Id", reg.DeviceID)
	req.Header.Set("X-Device-Token", reg.Token)
	resp, err = http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	data, _ := io.ReadAll(resp.Body)
	resp.Body.Close()
	if string(data) != "hello-ppt" {
		t.Fatalf("downloaded = %q", data)
	}

	var shot bytes.Buffer
	smw := multipart.NewWriter(&shot)
	sfw, _ := smw.CreateFormFile("file", "shot.jpg")
	sfw.Write([]byte{0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3})
	smw.Close()
	req, _ = http.NewRequest("POST", e.ts.URL+"/api/device/screenshot", &shot)
	req.Header.Set("Content-Type", smw.FormDataContentType())
	req.Header.Set("X-Device-Id", reg.DeviceID)
	req.Header.Set("X-Device-Token", reg.Token)
	resp, err = http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	resp.Body.Close()
	if resp.StatusCode != http.StatusNoContent {
		t.Fatalf("screenshot upload = %d", resp.StatusCode)
	}

	resp, err = e.client.Get(e.ts.URL + "/api/devices/" + id + "/screenshot")
	if err != nil {
		t.Fatal(err)
	}
	data, _ = io.ReadAll(resp.Body)
	resp.Body.Close()
	if resp.StatusCode != http.StatusOK || len(data) != 7 {
		t.Fatalf("screenshot get status=%d len=%d", resp.StatusCode, len(data))
	}

	var wake map[string]any
	resp = e.request(t, "POST", "/api/devices/"+id+"/wake", nil, &wake)
	if resp.StatusCode != http.StatusOK || wake["sent"] != true {
		t.Fatalf("wake = %v status=%d", wake, resp.StatusCode)
	}
}

func TestGuestRole(t *testing.T) {
	e := newEnv(t)
	dev, err := e.store.CreateDevice("访客屏", "1F", "ABCD-EF01-2345-6789", "AA:BB:CC:DD:EE:FF")
	if err != nil {
		t.Fatal(err)
	}

	var login map[string]string
	resp := e.request(t, "POST", "/api/auth/login", map[string]string{"username": "guest", "password": "guest"}, &login)
	if resp.StatusCode != http.StatusOK || login["role"] != "guest" || login["user"] != "guest" {
		t.Fatalf("guest login = %d %+v", resp.StatusCode, login)
	}

	var me map[string]string
	e.request(t, "GET", "/api/auth/me", nil, &me)
	if me["user"] != "guest" || me["role"] != "guest" {
		t.Fatalf("guest me = %+v", me)
	}

	allowed := []struct{ method, path string }{
		{"GET", "/api/devices"},
		{"GET", "/api/devices/" + dev.ID},
		{"GET", "/api/system"},
	}
	for _, c := range allowed {
		if resp := e.request(t, c.method, c.path, nil, nil); resp.StatusCode != http.StatusOK {
			t.Fatalf("guest %s %s = %d, want 200", c.method, c.path, resp.StatusCode)
		}
	}

	forbidden := []struct{ method, path string }{
		{"POST", "/api/devices"},
		{"POST", "/api/devices/batch"},
		{"PATCH", "/api/devices/" + dev.ID},
		{"DELETE", "/api/devices/" + dev.ID},
		{"POST", "/api/devices/" + dev.ID + "/command"},
		{"POST", "/api/devices/" + dev.ID + "/wake"},
		{"PUT", "/api/devices/" + dev.ID + "/mode"},
		{"PUT", "/api/devices/" + dev.ID + "/welcome"},
		{"PUT", "/api/auth/password"},
		{"PUT", "/api/announcement"},
		{"GET", "/api/contents"},
		{"GET", "/api/contents/anything/file"},
		{"GET", "/api/client-updates"},
		{"GET", "/api/client-updates/anything/file"},
	}
	for _, c := range forbidden {
		if resp := e.request(t, c.method, c.path, map[string]string{}, nil); resp.StatusCode != http.StatusForbidden {
			t.Fatalf("guest %s %s = %d, want 403", c.method, c.path, resp.StatusCode)
		}
	}
}

func TestBatchCommand(t *testing.T) {
	e := newEnv(t)
	e.request(t, "POST", "/api/auth/login", map[string]string{"username": "admin", "password": "admin"}, nil)

	withMAC, err := e.store.CreateDevice("有 MAC", "1F", "AAAA-BBBB-CCCC-DDDD", "AA:BB:CC:DD:EE:FF")
	if err != nil {
		t.Fatal(err)
	}
	noMAC, err := e.store.CreateDevice("无 MAC", "2F", "1111-2222-3333-4444", "")
	if err != nil {
		t.Fatal(err)
	}

	var out struct {
		Sent    int `json:"sent"`
		Failed  int `json:"failed"`
		Results []struct {
			ID    string `json:"id"`
			OK    bool   `json:"ok"`
			Error string `json:"error"`
		} `json:"results"`
	}

	// 离线设备下发控制命令：逐台返回失败，但整体请求成功。
	resp := e.request(t, "POST", "/api/devices/batch", map[string]any{
		"action": "restart_client",
		"ids":    []string{withMAC.ID, noMAC.ID, withMAC.ID},
	}, &out)
	if resp.StatusCode != http.StatusOK || out.Sent != 0 || out.Failed != 2 || len(out.Results) != 2 {
		t.Fatalf("batch offline = %d %+v", resp.StatusCode, out)
	}
	for _, r := range out.Results {
		if r.OK || r.Error != "设备离线" {
			t.Fatalf("batch offline result = %+v", r)
		}
	}

	// WOL 不要求设备在线，但要求登记 MAC。
	out = struct {
		Sent    int `json:"sent"`
		Failed  int `json:"failed"`
		Results []struct {
			ID    string `json:"id"`
			OK    bool   `json:"ok"`
			Error string `json:"error"`
		} `json:"results"`
	}{}
	resp = e.request(t, "POST", "/api/devices/batch", map[string]any{
		"action": "wake",
		"ids":    []string{withMAC.ID, noMAC.ID},
	}, &out)
	if resp.StatusCode != http.StatusOK || out.Sent != 1 || out.Failed != 1 {
		t.Fatalf("batch wake = %d %+v", resp.StatusCode, out)
	}

	// 批量重启播放：离线设备同样逐台返回失败。
	reloadOut := struct {
		Sent    int `json:"sent"`
		Failed  int `json:"failed"`
		Results []struct {
			ID    string `json:"id"`
			OK    bool   `json:"ok"`
			Error string `json:"error"`
		} `json:"results"`
	}{}
	resp = e.request(t, "POST", "/api/devices/batch", map[string]any{
		"action": "reload",
		"ids":    []string{withMAC.ID},
	}, &reloadOut)
	if resp.StatusCode != http.StatusOK || reloadOut.Sent != 0 || reloadOut.Failed != 1 ||
		len(reloadOut.Results) != 1 || reloadOut.Results[0].Error != "设备离线" {
		t.Fatalf("batch reload = %d %+v", resp.StatusCode, reloadOut)
	}

	if resp := e.request(t, "POST", "/api/devices/batch", map[string]any{"action": "next", "ids": []string{withMAC.ID}}, nil); resp.StatusCode != http.StatusBadRequest {
		t.Fatalf("batch invalid action = %d", resp.StatusCode)
	}
	if resp := e.request(t, "POST", "/api/devices/batch", map[string]any{"action": "wake", "ids": []string{}}, nil); resp.StatusCode != http.StatusBadRequest {
		t.Fatalf("batch empty ids = %d", resp.StatusCode)
	}
}

func TestDeviceDefaultPPT(t *testing.T) {
	e := newEnv(t)
	e.request(t, "POST", "/api/auth/login", map[string]string{"username": "admin", "password": "admin"}, nil)

	const code = "5555-6666-7777-8888"
	var dev map[string]any
	e.request(t, "POST", "/api/devices", map[string]any{"name": "默认PPT屏", "code": code}, &dev)
	id, _ := dev["id"].(string)
	if id == "" {
		t.Fatal("device id empty")
	}

	if resp := e.request(t, "PUT", "/api/devices/"+id+"/default-ppt", map[string]string{"path": `C:\ppts\a.pptx`}, nil); resp.StatusCode != http.StatusConflict {
		t.Fatalf("offline default ppt status = %d", resp.StatusCode)
	}
	if resp := e.request(t, "PUT", "/api/devices/"+id+"/default-ppt", map[string]string{"path": "  "}, nil); resp.StatusCode != http.StatusBadRequest {
		t.Fatalf("empty default ppt status = %d", resp.StatusCode)
	}

	var reg struct {
		DeviceID string `json:"device_id"`
		Token    string `json:"token"`
	}
	resp, err := http.Post(e.ts.URL+"/api/device/register", "application/json", strings.NewReader(fmt.Sprintf(`{"code":%q}`, code)))
	if err != nil {
		t.Fatal(err)
	}
	if err := json.NewDecoder(resp.Body).Decode(&reg); err != nil {
		t.Fatal(err)
	}
	resp.Body.Close()

	hdr := http.Header{}
	hdr.Set("X-Device-Id", reg.DeviceID)
	hdr.Set("X-Device-Token", reg.Token)
	wsURL := "ws" + strings.TrimPrefix(e.ts.URL, "http") + "/api/device/ws"
	ws, _, err := websocket.DefaultDialer.Dial(wsURL, hdr)
	if err != nil {
		t.Fatalf("ws dial: %v", err)
	}
	defer ws.Close()
	if msg := readWS(t, ws); msg["type"] != "state" {
		t.Fatalf("first ws message = %v", msg)
	}

	// 客户端上报默认 PPT 路径，服务端保存并在设备详情返回。
	status, _ := json.Marshal(map[string]any{"type": "status", "default_ppt_path": `D:\ppts\local.pptx`})
	if err := ws.WriteMessage(websocket.TextMessage, status); err != nil {
		t.Fatal(err)
	}
	time.Sleep(150 * time.Millisecond)
	var got map[string]any
	e.request(t, "GET", "/api/devices/"+id, nil, &got)
	if got["default_ppt_path"] != `D:\ppts\local.pptx` {
		t.Fatalf("default ppt not reported: %+v", got)
	}

	type setResult struct {
		status int
		body   map[string]any
	}
	setPath := func(path string) <-chan setResult {
		ch := make(chan setResult, 1)
		go func() {
			data, _ := json.Marshal(map[string]string{"path": path})
			req, _ := http.NewRequest("PUT", e.ts.URL+"/api/devices/"+id+"/default-ppt", bytes.NewReader(data))
			req.Header.Set("Content-Type", "application/json")
			resp, err := e.client.Do(req)
			if err != nil {
				ch <- setResult{status: -1}
				return
			}
			defer resp.Body.Close()
			var body map[string]any
			_ = json.NewDecoder(resp.Body).Decode(&body)
			ch <- setResult{status: resp.StatusCode, body: body}
		}()
		return ch
	}

	// 远程设置：服务端下发 set_default_ppt 并等待 ack。
	resCh := setPath(`E:\ppts\new.pptx`)
	cmd := readWS(t, ws)
	if cmd["type"] != "command" || cmd["action"] != "set_default_ppt" || cmd["path"] != `E:\ppts\new.pptx` {
		t.Fatalf("default ppt command = %v", cmd)
	}
	ack, _ := json.Marshal(map[string]any{"type": "ack", "id": cmd["id"], "ok": true, "error": ""})
	if err := ws.WriteMessage(websocket.TextMessage, ack); err != nil {
		t.Fatal(err)
	}
	res := <-resCh
	if res.status != http.StatusOK || res.body["default_ppt_path"] != `E:\ppts\new.pptx` || res.body["mode"] != "ppt" {
		t.Fatalf("set default ppt = %d %+v", res.status, res.body)
	}
	state := readWS(t, ws)
	if state["type"] != "state" || state["mode"] != "ppt" || state["ppt"] != nil {
		t.Fatalf("state after default ppt = %v", state)
	}

	// 客户端 ack 失败：服务端透传错误信息，不修改已保存路径。
	resCh = setPath(`Z:\missing.pptx`)
	cmd = readWS(t, ws)
	ack, _ = json.Marshal(map[string]any{"type": "ack", "id": cmd["id"], "ok": false, "error": "客户端未找到文件"})
	if err := ws.WriteMessage(websocket.TextMessage, ack); err != nil {
		t.Fatal(err)
	}
	res = <-resCh
	if res.status != http.StatusBadRequest || res.body["error"] != "客户端未找到文件" {
		t.Fatalf("failed default ppt = %d %+v", res.status, res.body)
	}
	var after map[string]any
	e.request(t, "GET", "/api/devices/"+id, nil, &after)
	if after["default_ppt_path"] != `E:\ppts\new.pptx` {
		t.Fatalf("default ppt changed after failure: %+v", after)
	}
}

func TestResetAdminPassword(t *testing.T) {
	e := newEnv(t)

	// 模拟管理员修改过密码后忘记。
	if err := api.ResetAdminPassword(e.store, "admin", "forgotten-pass"); err != nil {
		t.Fatalf("set forgotten password: %v", err)
	}
	if err := api.ResetAdminPassword(e.store, "admin", "admin"); err != nil {
		t.Fatalf("ResetAdminPassword: %v", err)
	}
	if resp := e.request(t, "POST", "/api/auth/login", map[string]string{"username": "admin", "password": "forgotten-pass"}, nil); resp.StatusCode != http.StatusUnauthorized {
		t.Fatalf("old password login status = %d", resp.StatusCode)
	}
	var login map[string]string
	if resp := e.request(t, "POST", "/api/auth/login", map[string]string{"username": "admin", "password": "admin"}, &login); resp.StatusCode != http.StatusOK || login["role"] != "admin" {
		t.Fatalf("reset password login = %d %+v", resp.StatusCode, login)
	}
	if err := api.ResetAdminPassword(e.store, "", ""); err == nil {
		t.Fatal("empty password should fail")
	}
}

func TestRenameContent(t *testing.T) {
	e := newEnv(t)
	e.request(t, "POST", "/api/auth/login", map[string]string{"username": "admin", "password": "admin"}, nil)

	c, err := e.store.CreateContent("旧名称", "old.pptx", "x", "sha", 1)
	if err != nil {
		t.Fatal(err)
	}

	var updated map[string]any
	resp := e.request(t, "PATCH", "/api/contents/"+c.ID, map[string]string{"name": "新名称"}, &updated)
	if resp.StatusCode != http.StatusOK || updated["name"] != "新名称" || updated["filename"] != "新名称.pptx" {
		t.Fatalf("rename content = %d %+v", resp.StatusCode, updated)
	}

	// 带扩展名的新名称不再重复追加扩展名。
	resp = e.request(t, "PATCH", "/api/contents/"+c.ID, map[string]string{"name": "另一份.PPTX"}, &updated)
	if resp.StatusCode != http.StatusOK || updated["filename"] != "另一份.PPTX" {
		t.Fatalf("rename content with ext = %d %+v", resp.StatusCode, updated)
	}

	if resp := e.request(t, "PATCH", "/api/contents/"+c.ID, map[string]string{"name": "bad/name"}, nil); resp.StatusCode != http.StatusBadRequest {
		t.Fatalf("rename content invalid = %d", resp.StatusCode)
	}
	if resp := e.request(t, "PATCH", "/api/contents/not-exist", map[string]string{"name": "x"}, nil); resp.StatusCode != http.StatusNotFound {
		t.Fatalf("rename content missing = %d", resp.StatusCode)
	}
}

func TestDeviceDocuments(t *testing.T) {
	e := newEnv(t)
	e.request(t, "POST", "/api/auth/login", map[string]string{"username": "admin", "password": "admin"}, nil)

	const code = "9999-8888-7777-6666"
	var dev map[string]any
	e.request(t, "POST", "/api/devices", map[string]any{"name": "文档屏", "code": code}, &dev)
	id, _ := dev["id"].(string)

	// 离线设备返回 409。
	if resp := e.request(t, "GET", "/api/devices/"+id+"/documents", nil, nil); resp.StatusCode != http.StatusConflict {
		t.Fatalf("offline docs status = %d", resp.StatusCode)
	}
	if resp := e.request(t, "POST", "/api/devices/"+id+"/documents/rename", map[string]string{"name": "a.pptx", "new_name": "b.pptx"}, nil); resp.StatusCode != http.StatusConflict {
		t.Fatalf("offline rename status = %d", resp.StatusCode)
	}

	var reg struct {
		DeviceID string `json:"device_id"`
		Token    string `json:"token"`
	}
	resp, err := http.Post(e.ts.URL+"/api/device/register", "application/json",
		strings.NewReader(fmt.Sprintf(`{"code":%q}`, code)))
	if err != nil {
		t.Fatal(err)
	}
	if err := json.NewDecoder(resp.Body).Decode(&reg); err != nil {
		t.Fatal(err)
	}
	resp.Body.Close()

	hdr := http.Header{}
	hdr.Set("X-Device-Id", reg.DeviceID)
	hdr.Set("X-Device-Token", reg.Token)
	wsURL := "ws" + strings.TrimPrefix(e.ts.URL, "http") + "/api/device/ws"
	ws, _, err := websocket.DefaultDialer.Dial(wsURL, hdr)
	if err != nil {
		t.Fatalf("ws dial: %v", err)
	}
	defer ws.Close()
	if msg := readWS(t, ws); msg["type"] != "state" {
		t.Fatalf("first ws message = %v", msg)
	}

	type httpResult struct {
		status int
		body   map[string]any
	}
	doAsync := func(method, path string, payload any) <-chan httpResult {
		ch := make(chan httpResult, 1)
		go func() {
			var reader *bytes.Reader
			if payload != nil {
				data, _ := json.Marshal(payload)
				reader = bytes.NewReader(data)
			} else {
				reader = bytes.NewReader(nil)
			}
			req, _ := http.NewRequest(method, e.ts.URL+path, reader)
			if payload != nil {
				req.Header.Set("Content-Type", "application/json")
			}
			resp, err := e.client.Do(req)
			if err != nil {
				ch <- httpResult{status: -1}
				return
			}
			defer resp.Body.Close()
			var body map[string]any
			_ = json.NewDecoder(resp.Body).Decode(&body)
			ch <- httpResult{status: resp.StatusCode, body: body}
		}()
		return ch
	}
	ack := func(cmd map[string]any, ok bool, errMsg string, data any) {
		msg := map[string]any{"type": "ack", "id": cmd["id"], "ok": ok, "error": errMsg}
		if data != nil {
			msg["data"] = data
		}
		b, _ := json.Marshal(msg)
		if err := ws.WriteMessage(websocket.TextMessage, b); err != nil {
			t.Fatal(err)
		}
	}

	// 列出文档。
	ch := doAsync("GET", "/api/devices/"+id+"/documents", nil)
	cmd := readWS(t, ws)
	if cmd["type"] != "command" || cmd["action"] != "list_ppt_files" || cmd["id"] == "" {
		t.Fatalf("list docs command = %v", cmd)
	}
	ack(cmd, true, "", map[string]any{
		"dir": `C:\docs\ppt-rc`,
		"files": []map[string]any{
			{"name": "a.pptx", "path": `C:\docs\ppt-rc\a.pptx`, "size": 12, "modified_at": 1700000000},
		},
	})
	res := <-ch
	if res.status != http.StatusOK || res.body["dir"] != `C:\docs\ppt-rc` {
		t.Fatalf("list docs = %d %+v", res.status, res.body)
	}
	files, _ := res.body["files"].([]any)
	if len(files) != 1 {
		t.Fatalf("list docs files = %+v", res.body)
	}

	// 重命名文档。
	ch = doAsync("POST", "/api/devices/"+id+"/documents/rename", map[string]string{"name": "a.pptx", "new_name": "b.pptx"})
	cmd = readWS(t, ws)
	if cmd["action"] != "rename_ppt_file" || cmd["name"] != "a.pptx" || cmd["new_name"] != "b.pptx" {
		t.Fatalf("rename command = %v", cmd)
	}
	ack(cmd, true, "", map[string]any{"name": "b.pptx"})
	res = <-ch
	if res.status != http.StatusOK || res.body["name"] != "b.pptx" {
		t.Fatalf("rename docs = %d %+v", res.status, res.body)
	}

	// 设备返回失败时透传错误信息。
	ch = doAsync("POST", "/api/devices/"+id+"/documents/delete", map[string]string{"name": "demo.pptx"})
	cmd = readWS(t, ws)
	if cmd["action"] != "delete_ppt_file" || cmd["name"] != "demo.pptx" {
		t.Fatalf("delete command = %v", cmd)
	}
	ack(cmd, false, "文件正在使用中", nil)
	res = <-ch
	if res.status != http.StatusBadRequest || res.body["error"] != "文件正在使用中" {
		t.Fatalf("delete docs fail = %d %+v", res.status, res.body)
	}

	// 纯下发：只发送 push_content，带上内容 ID 和文件名。
	c, err := e.store.CreateContent("演示", "demo.pptx", "x", "sha", 1)
	if err != nil {
		t.Fatal(err)
	}
	ch = doAsync("POST", "/api/devices/"+id+"/documents/push", map[string]string{"content_id": c.ID})
	cmd = readWS(t, ws)
	if cmd["action"] != "push_content" || cmd["content_id"] != c.ID || cmd["filename"] != "demo.pptx" {
		t.Fatalf("push command = %v", cmd)
	}
	ack(cmd, true, "", map[string]any{"filename": "demo.pptx"})
	res = <-ch
	if res.status != http.StatusOK || res.body["filename"] != "demo.pptx" {
		t.Fatalf("push docs = %d %+v", res.status, res.body)
	}

	// 上传到内容库。
	ch = doAsync("POST", "/api/devices/"+id+"/documents/import", map[string]string{"name": "b.pptx"})
	cmd = readWS(t, ws)
	if cmd["action"] != "import_ppt_file" || cmd["name"] != "b.pptx" {
		t.Fatalf("import command = %v", cmd)
	}
	ack(cmd, true, "", nil)
	res = <-ch
	if res.status != http.StatusOK || res.body["ok"] != true {
		t.Fatalf("import docs = %d %+v", res.status, res.body)
	}

	// 设备接口上传内容。
	var buf bytes.Buffer
	mw := multipart.NewWriter(&buf)
	fw, _ := mw.CreateFormFile("file", "from-client.pptx")
	fw.Write([]byte("hello"))
	mw.Close()
	req, _ := http.NewRequest("POST", e.ts.URL+"/api/device/documents/import", &buf)
	req.Header.Set("Content-Type", mw.FormDataContentType())
	req.Header.Set("X-Device-Id", reg.DeviceID)
	req.Header.Set("X-Device-Token", reg.Token)
	upResp, err := http.DefaultClient.Do(req)
	if err != nil {
		t.Fatal(err)
	}
	defer upResp.Body.Close()
	if upResp.StatusCode != http.StatusOK {
		t.Fatalf("device import status = %d", upResp.StatusCode)
	}
	var uploaded map[string]any
	_ = json.NewDecoder(upResp.Body).Decode(&uploaded)
	if uploaded["name"] != "from-client" || uploaded["filename"] != "from-client.pptx" {
		t.Fatalf("device import result = %+v", uploaded)
	}
}

func TestAnnouncement(t *testing.T) {
	e := newEnv(t)

	// 未登录也能读取公告（初始为空）。
	var got map[string]string
	resp := e.request(t, "GET", "/api/announcement", nil, &got)
	if resp.StatusCode != http.StatusOK || got["html"] != "" {
		t.Fatalf("anonymous get announcement = %d %+v", resp.StatusCode, got)
	}

	// 未登录不能修改。
	resp = e.request(t, "PUT", "/api/announcement", map[string]string{"html": "<p>x</p>"}, nil)
	if resp.StatusCode != http.StatusUnauthorized {
		t.Fatalf("anonymous put announcement = %d, want 401", resp.StatusCode)
	}

	e.request(t, "POST", "/api/auth/login", map[string]string{"username": "admin", "password": "admin"}, nil)
	const body = "<h3>通知</h3><p>今天 18:00 停机维护</p>"
	resp = e.request(t, "PUT", "/api/announcement", map[string]string{"html": body}, &got)
	if resp.StatusCode != http.StatusOK || got["html"] != body {
		t.Fatalf("admin put announcement = %d %+v", resp.StatusCode, got)
	}

	e.request(t, "GET", "/api/announcement", nil, &got)
	if got["html"] != body {
		t.Fatalf("saved announcement = %q, want %q", got["html"], body)
	}

	tooLong := strings.Repeat("a", 64<<10+1)
	if resp := e.request(t, "PUT", "/api/announcement", map[string]string{"html": tooLong}, &got); resp.StatusCode != http.StatusRequestEntityTooLarge {
		t.Fatalf("oversized announcement = %d, want 413", resp.StatusCode)
	}
}
