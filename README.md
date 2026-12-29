# PPT 集中控制工具

**一块网页，管好展厅和实验室里的每一块 PPT 屏幕。**

不用再逐台拷贝 PPT、现场按遥控笔、跑机器重启。在一台内网电脑上启动服务端，工控机接上电视装好客户端，打开浏览器就能统一更新内容、控制播放、查看画面、远程唤醒——手机也能直接当遥控器。

> 适用：展厅多屏讲解、实验室多台工控机展示、会议室/前台大屏轮播等**同一内网内集中控制 PPT 播放**的场景。

## 能做什么

- 🖥 **集中管理多块屏幕**：设备列表显示在线状态、当前位置、当前播放内容与最新截图
- 📤 **一键下发 PPT**：上传到内容库，选中一台或多台终端推送；按内容 ID 缓存，不重复下载
- ⏯ **远程控制播放**：上一页、下一页、重新开始、切换 PPT / 欢迎页 / 网页模式，重启播放器
- 📱 **手机网页遥控器**：手机打开 `/remote`，选电视、点大按钮翻页，站在电视前就能操作
- ⏰ **开机自动播放**：工控机开机自动启动并全屏播放；连不上服务端时仍播放本地 PPT
- ⚡ **WOL 远程唤醒**：离线设备一键网络唤醒，支持批量操作
- 🗺 **地图标注**：拖拽设备位置，点一下看对应屏幕
- 🔄 **客户端自动升级**：管理端上传升级包，终端下次重启自动更新
- 👥 **两种权限**：管理员可操作；游客只读查看设备与地图

## 部署架构

典型部署：**一台内网电脑作为服务端 + 多台工控机各接一台电视**，全部在同一个局域网内，不需要公网、不需要云服务。

```text
              同一内网（展厅/实验室局域网）
  ┌───────────────────┐   HTTP :8080   ┌────────────────────────────┐
  │ 管理电脑 / 手机浏览器 │ ─────────────▶ │ 服务端电脑（1 台，内网常开）   │
  │ （桌面或手机端）     │                │ ppt-server 单文件            │
  └───────────────────┘                │ 内嵌管理端页面 + SQLite 数据   │
                                       └──────────────┬─────────────┘
                                                      │ HTTP + WebSocket
                                                      │ WOL（同一广播域）
             ┌────────────────────────┬───────────────┴───────────────┐
       ┌─────▼─────┐            ┌─────▼─────┐                   ┌─────▼─────┐
       │ 工控机 1   │            │ 工控机 2   │        ...        │ 工控机 N   │
       │ PptClient │            │ PptClient │                   │ PptClient │
       └─────┬─────┘            └─────┬─────┘                   └─────┬─────┘
          HDMI 输出                 HDMI 输出                       HDMI 输出
       ┌─────▼─────┐            ┌─────▼─────┐                   ┌─────▼─────┐
       │ 电视/屏幕 1 │            │ 电视/屏幕 2 │                   │ 电视/屏幕 N │
       └───────────┘            └───────────┘                   └───────────┘
```

部署特点：

- **服务端只部署一台**：一台内网常开电脑（Linux / Windows 均可）运行 `ppt-server`，单个可执行文件同时提供后端接口和管理端网页，数据保存在本地 `-data` 目录（SQLite、PPT 内容、截图、升级包）
- **每台电视配一台工控机**：工控机通过 HDMI 连接电视，运行 `PptClient` 调用本机 PowerPoint / WPS 全屏播放，无需改造成智能电视
- **浏览器即管理端**：管理电脑和手机连上同一 Wi-Fi / 局域网后，直接打开 `http://<服务端IP>:8080/` 即可使用
- **IP 变化不影响**：管理端只需登记设备码和 MAC，IP 由客户端上报，DHCP 变动也能自动定位
- **纯内网运行**：服务端、工控机、手机之间均为局域网直连 HTTP / WebSocket，不使用 HTTPS；WOL 唤醒要求服务端与工控机在同一广播域
- **离线兜底**：设备离线可在管理端查看最后画面并 WOL 唤醒；客户端崩溃由守护进程自动拉起

## 30 秒上手

1. **启动服务端**：解压 `dist/ppt-server-<平台>.zip`（只有单个可执行文件，**前端已内嵌**），运行：

   ```bash
   # Linux
   cd /opt/ppt-server
   nohup ./ppt-server-linux-amd64 -addr :8080 -data ./data > server.log 2>&1 &
   ```

   ```powershell
   # Windows
   .\ppt-server-windows-amd64.exe -addr :8080 -data .\data
   ```

2. **打开管理端**：浏览器访问 `http://<服务器IP>:8080/`，默认管理员 `admin / admin`、游客 `guest / guest`（首次登录后请在“设置”中修改密码）。

3. **接入工控机**：把 `dist/PptClient-win-x64-self-contained.zip`（无需预装运行时）或 `dist/PptClient-win-x64.zip` 解压到工控机，运行 `PptClient.exe` → 托盘右键“打开配置”复制设备码 → 管理端“添加设备”填写名称、位置、设备码、MAC → 客户端填写服务端地址并点击“注册 / 重新注册”，选择 PowerPoint / WPS 和默认 PPT 即可开始播放。

4. **用手机遥控**：手机连同一 Wi-Fi，浏览器打开 `http://<服务器IP>:8080/remote`，选择电视，点击 **上一页 / 下一页 / 重新开始播放**。

## 详细部署

### 服务端

解压 `dist/ppt-server-<平台>.zip`（Windows / Linux amd64 / arm64 / armv7 任选），管理端页面已内嵌在二进制中，不需要单独部署前端。

| 角色 | 用户名 | 密码 | 权限 |
| --- | --- | --- | --- |
| 管理员 | `admin` | `admin` | 全部操作 |
| 游客 | `guest` | `guest` | 只读查看设备与地图 |

常用参数：

| 参数 | 默认值 | 说明 |
| --- | --- | --- |
| `-addr` | `:8080` | HTTP 监听地址 |
| `-data` | `./data` | 数据目录（SQLite、内容、截图、升级包） |
| `-admin-user` / `-admin-password` | `admin` / `admin` | 首次启动写入的管理员账号 |
| `-guest-user` / `-guest-password` | `guest` / `guest` | 首次启动写入的游客账号 |
| `-wol-broadcast` | `255.255.255.255` | WOL 广播地址 |
| `-reset-admin-password` | 空 | 重置管理员密码后退出 |

忘记管理员密码：执行 `./ppt-server-linux-amd64 -data ./data -reset-admin-password admin`，然后重启服务端。`data/` 是运行时数据，重新部署可直接清空；管理员密码只在首次启动时写入。

### 客户端

| 版本 | zip | 体积（zip） | 适用 |
| --- | --- | --- | --- |
| 框架依赖 | `dist/PptClient-win-x64.zip` | 约 0.8 MB | 工控机已装 .NET 9 Desktop Runtime x64 |
| 自包含 | `dist/PptClient-win-x64-self-contained.zip` | 约 50 MB | 无需预装运行时，解压即用 |

解压到工控机任意目录（例如 `C:\PptClient\`），运行 `PptClient.exe`。首次使用：

1. 托盘图标右键 →“打开配置”，复制设备码。
2. 在管理端“添加设备”，填写名称、位置、设备码、MAC。
3. 客户端填写服务端地址，点击“注册 / 重新注册”。
4. 选择播放器模式（PowerPoint / WPS），确认程序路径和默认 PPT（可点“自动检测”）。
5. 保存后自动连接；配置界面默认开启“开机自动启动”，需要无人值守循环播放时再打开“播放结束后自动重新播放”。

工控机需要配置 Windows 自动登录，并建议关闭休眠、锁屏和系统更新自动重启。

### 环境要求

- 服务端：Linux x86_64 / ARM64 / ARMv7 或 Windows，与工控机在同一局域网（WOL 需同一广播域）
- 工控机：Windows 10 1607 及以上，安装 PowerPoint 或 WPS；网页模式与欢迎页需要 WebView2（Win10/11 一般已自带）
- 客户端运行时：框架依赖版需预装 [.NET 9 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/9.0)，自包含版无需预装
- 构建：Go 1.25+、Node.js 20+、.NET 9 SDK

### 管理端功能一览

- **手机遥控**：选择显示屏后点击上一页 / 下一页 / 重新开始播放，支持离线设备 WOL 唤醒
- **设备**：卡片/列表查看在线状态与最新截图；详情页可截图、翻页、切换 PPT / 欢迎页 / 网页模式、远程设置默认 PPT；支持批量 WOL 唤醒、重启播放、重启客户端等
- **内容库**：上传 PPT，按内容 ID 缓存并下发到一台或多台终端，已下载过不会重复下载
- **远程文档**：查看、重命名、删除终端 `文档\ppt-rc` 下的 PPT，或上传到内容库
- **地图**：拖拽标注设备位置，点击查看对应屏幕
- **升级**：上传客户端升级包 zip 并填写版本号，客户端下次重启时自动更新
- **设置**：修改密码、配置首页/页面顶部公告

游客只读，不能修改、控制或下载。

## 打包与开发

三个子项目可分别打包，zip 统一输出到仓库根目录 `dist/`（Windows 下使用 `scripts\` 脚本）：

| 项目 | 打包命令 | 产物 |
| --- | --- | --- |
| Go 服务端（含内嵌前端） | `.\scripts\server\publish.ps1` 或 `bash ppt-server/scripts/build.sh` | `dist/ppt-server-<平台>.zip` ×4（Windows / Linux amd64 / arm64 / armv7） |
| 前端（管理端） | `.\scripts\manager\publish.ps1` | `dist/ppt-manager-web.zip`（可选，服务端已内嵌前端） |
| 客户端 | `.\scripts\client\publish.ps1` | `dist/PptClient-win-x64.zip`、`dist/PptClient-win-x64-self-contained.zip` |

发布客户端前请先退出正在运行的 `PptClient.exe` 与 `PptClient.Watchdog.exe`，否则 `dist\client` 被占用会导致发布失败。

客户端升级包：取 `dist/client/` 目录内容压缩为 zip（根目录直接是 `PptClient.exe` 等文件）上传到管理端升级页，包内程序版本号必须高于当前版本。

本地开发时一条命令构建前端并启动前后端（单端口，管理端页面由服务端内嵌提供）：

```powershell
.\scripts\dev.ps1                # 前台运行，访问 http://127.0.0.1:8080/
.\scripts\dev.ps1 -Background    # 后台运行，scripts\server\stop.ps1 停止
.\scripts\dev.ps1 -NoWebBuild    # 跳过前端重新构建
```

需要前端热更新（Vite HMR）时分开运行 `.\scripts\server\dev.ps1` 和 `.\scripts\manager\dev.ps1`，访问 `http://127.0.0.1:5173/`。更多脚本用法见 [scripts/README.md](scripts/README.md)。

测试与诊断：

```bash
cd ppt-server && go test ./...
```

```powershell
dotnet build .\ppt-client\PptClient.sln -c Release
.\PptClient.exe --diagnostics            # 输出设备码、播放器探测、服务端连通性
.\PptClient.exe --diagnostics --register # 同时测试注册
```

## 主要行为与限制

- 客户端以子进程方式启动 PowerPoint/WPS，不依赖 COM；翻页通过模拟 PageUp/PageDown 实现，拿不到页码/总页数
- 客户端与守护进程互相看护；播放结束默认不自动重播，可在配置中开启；现场人工按下 Esc 或操作网页时客户端不抢占前台
- 在线期间每 60 秒自动上传一次屏幕截图，服务端按设备只保留最新一张
- 配置界面在“界面”分组可设置“无操作时自动最小化配置界面”开关与超时秒数（默认开启、默认 30 秒），避免遮挡播放画面；欢迎页与网页窗口不受影响
- 远程“重启电脑”和“关机”当前为模拟指令；WOL 与“重启客户端”是真实操作
- WOL 需工控机主板/网卡开启网络唤醒且与服务端在同一广播域；锁屏/无人会话下截图可能只能拿到锁屏画面
- 设备规模按 20 台以内设计，单机 SQLite；地图不带底图，只做坐标标记
- 不使用 HTTPS，仅适合受控内网；设备码由硬件信息计算，更换硬件后需重新登记

## 目录

| 目录 | 说明 |
| --- | --- |
| `ppt-server/` | Go 服务端（设备管理、内容分发、播放控制、WOL、鉴权、SQLite 存储） |
| `ppt-manager/` | Vue 3 管理端页面，构建后内嵌进服务端 |
| `ppt-client/` | C# 客户端（托盘程序 + 守护进程 + 更新程序），运行在工控机上 |
| `scripts/` | Windows 下的开发、打包与本地进程管理脚本 |
| `test-data/` | 本地联调用的示例 PPT |
