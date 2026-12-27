# 本地脚本

集中存放 Windows 下的开发、打包与本地进程管理脚本，统一使用 PowerShell（Windows 10/11 自带的 5.1 即可）。脚本按项目分目录：

```text
scripts/
├─ common/common.ps1        公共函数（路径、端口、进程、日志）
├─ server/                  服务端（ppt-server）
├─ manager/                 管理端（ppt-manager）
├─ client/                  客户端（ppt-client）
└─ .run/                    运行时 PID 与日志（自动创建，已加入 .gitignore）
```

## 约定

| 项目 | 默认端口 | 后台日志 |
| --- | --- | --- |
| 服务端 | `8080` | `scripts/.run/server/server.out.log`、`server.err.log` |
| 管理端 dev | `5173` | `scripts/.run/manager/manager.out.log`、`manager.err.log` |
| 管理端 preview | `4173` | 同上 |

- `dev.ps1` 是前台快速启动，关闭终端或 `Ctrl+C` 即停止，适合日常开发。
- `start.ps1` 是后台启动，`stop.ps1` / `restart.ps1` 配套使用；PID 和日志在 `scripts/.run/`。
- 若脚本被执行策略拦截，可在当前窗口先运行：
  `Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass`

## 一键启动前端 + 后端

管理端是纯静态页面，构建后会内嵌进 Go 服务端，只需启动服务端一个进程即可：

```powershell
# 构建管理端 -> 同步到 ppt-server\web\dist -> 编译并前台启动服务端
.\scripts\dev.ps1

# 后台运行（配合 scripts\server\stop.ps1 / restart.ps1）
.\scripts\dev.ps1 -Background

# 跳过前端重新构建（复用已有 ppt-server\web\dist）
.\scripts\dev.ps1 -NoWebBuild

# 换端口 / 数据目录
.\scripts\dev.ps1 -Addr ":8081" -Data "./tmpdata"
```

启动后访问 <http://127.0.0.1:8080/> 即可，前端页面由服务端同端口提供，不需要单独启动 `manager\dev.ps1`。只有需要前端热更新（Vite HMR）时才分开运行 `scripts\server\dev.ps1` 与 `scripts\manager\dev.ps1`。

## 服务端

```powershell
# debug：编译到 ppt-server\bin\ppt-server-dev.exe 并前台运行
.\scripts\server\dev.ps1

# debug：只编译
.\scripts\server\build.ps1

# release：构建管理端 + 交叉编译 Windows/Linux 产物（复用 ppt-server\scripts\build.ps1）
.\scripts\server\publish.ps1

# 后台启动 release 产物（默认 :8080，数据目录 ./data）
.\scripts\server\start.ps1
.\scripts\server\restart.ps1
.\scripts\server\stop.ps1

# 后台启动 debug 产物
.\scripts\server\start.ps1 -DebugBuild

# 换端口 / 数据目录 / 页面目录
.\scripts\server\dev.ps1 -Addr ":8081" -Data "./tmpdata" -WebDir ".\ppt-manager\dist"
```

`dev.ps1 -SyncWeb` 会先构建管理端并同步到 `ppt-server/web/dist`，适合验证内嵌页面。

## 管理端

```powershell
# debug：npm install（按需）+ vite dev，前台运行，默认 5173，/api 代理到 8080
.\scripts\manager\dev.ps1

# 构建到 ppt-manager\dist
.\scripts\manager\build.ps1

# release：构建、同步到 ppt-server\web\dist，并生成 dist\ppt-manager-web.zip
.\scripts\manager\publish.ps1
# 不生成 zip
.\scripts\manager\publish.ps1 -NoZip

# 后台运行 dev 服务器
.\scripts\manager\start.ps1
.\scripts\manager\restart.ps1
.\scripts\manager\stop.ps1

# 后台预览已构建的静态页面（4173）
.\scripts\manager\start.ps1 -Mode preview
```

本地联调通常开两个终端：先 `scripts\server\dev.ps1`，再 `scripts\manager\dev.ps1`，浏览器访问 <http://127.0.0.1:5173/>。

## 客户端

```powershell
# debug：编译解决方案并启动 PptClient.exe
.\scripts\client\dev.ps1

# debug：只编译
.\scripts\client\build.ps1

# 诊断（不启动界面）
.\scripts\client\dev.ps1 -Diagnostics
.\scripts\client\dev.ps1 -Diagnostics -Register

# release：生成框架依赖与自包含两种包（复用 ppt-client\scripts\publish.ps1）
.\scripts\client\publish.ps1

# 启动已打包的客户端（默认框架依赖版）
.\scripts\client\start.ps1
.\scripts\client\start.ps1 -Variant self-contained
.\scripts\client\restart.ps1
.\scripts\client\stop.ps1
```

注意：

- `dev.ps1` 的 Debug 输出目录里没有 `PptClient.Watchdog.exe`，因此不会启动守护进程，便于调试界面；需要完整守护行为请 `publish.ps1` 后用 `start.ps1`。
- `stop.ps1` 会先写 `%LOCALAPPDATA%\PptClient\stop.flag` 再结束进程，避免守护进程把客户端重新拉起。下一次 `start.ps1` / `dev.ps1` 会自动删除该文件。
- `stop.ps1` 按进程名结束本机所有 `PptClient.exe` / `PptClient.Watchdog.exe`，包括非本目录启动的实例。
