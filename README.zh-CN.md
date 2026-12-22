# Endfield 1.7.2 · Campofinale r18

[English](README.md) · **简体中文**

这份服务端用于在 Windows 本机测试《明日方舟：终末地》1.7.2。仓库包含 C# 服务端、Protobuf 协议、运行资源、便携版 MongoDB 和验证工具。游戏客户端与客户端补丁需另行准备。

## 1.7.2 安卓客户端兼容

- 调度服务已提供 1.7.2 远程配置接口（`canary`、`network_config`、`game_config`、`gameupdate-remote-config`、`download-remote-config`、`u8-remote-config`、`agreement_version`）以及启动器 `get_latest_game_info` / `get_latest_resources` 响应。
- `server_config.json` 使用官方国服调度密钥并开启 `useEncryption=true`、`clientMockLogin=true`；本机回环连接可用任意纯数字 UID 模拟登录。
- 热更新资源仍指向官方 CDN；安卓 1.7.2 客户端通过重打包 APK 指向本机调度服务。

r18 支持创建角色、部分开场剧情、队伍管理，以及部分活动和卡池功能。剧情事件、触发区域的持久化计数和商店目录仍不完整。

## 首次启动

准备 **Windows x64**、PowerShell 5.1 或更高版本、Git 和 [x64 版 .NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)。首次构建需要访问 NuGet。只启动服务端无需安装 Python，仓库已附带 MongoDB。

在可写目录打开 PowerShell，执行以下命令。后续操作均在仓库根目录下进行。

```powershell
git clone https://github.com/MeChen618/Endfield.git
cd Endfield
dotnet --list-sdks
dotnet build .\server\src\Campofinale.csproj -c Release
.\run\start-local.ps1 -NoBuild
```

启动脚本会根据[配置模板](run/server_config.example.json)创建 `run/server_config.json`，启动 MongoDB 并等待服务端加载完成。以后运行 `.\run\start-local.ps1` 即可自动构建并启动。仅在 Release 产物已是最新时使用 `-NoBuild`。

### 检查启动状态

```powershell
Invoke-RestMethod http://127.0.0.1:10001/serverStatus | Select-Object status, gameVersion
```

返回 `Online` 和 `1.7.2` 表示服务端已就绪。如果显示 `Starting`，请等资源表加载完再试。

| 本机服务 | 默认地址 |
| --- | --- |
| 调度服务与状态检查 | `127.0.0.1:10001` |
| 游戏 TCP | `127.0.0.1:30080` |
| MongoDB | `127.0.0.1:37017` |

### 停服与更新

```powershell
.\run\stop-local.ps1
```

脚本会核对已记录的进程再停止服务。两个进程停止后，先备份 **`run/mongodb-data/`** 和 **`run/server_config.json`**。更新时运行 `git pull --ff-only`，然后运行 `.\run\start-local.ps1` 重新构建并启动。

## 本地配置

停服后编辑 `run/server_config.json`。启动器会校验各服务是否使用 IPv4 回环地址。默认配置使用本地测试身份，游戏流量未加密。请仅使用测试数据，并保持端口仅本机可访问。

- 如果 `dispatchServer.aesKey` 为空，服务端会生成本机专用的调度密钥并写入配置。本地检查会读取同一值。依赖其他固定密钥的客户端可能无法兼容。请勿将生成的配置提交到 Git。
- 剧情测试档案使用 UID `172000001`，UID `91721720000001000` 留给自动回归。其余本地档案默认使用自由测试模式。
- 两个可选网页接口会将查询参数转发到 `zonai.skport.com` 和 `cdn1.teamstardust.org`。请勿在请求中填写敏感信息。在 Windows 上，服务端还会检查并尝试启动已有的 MongoDB 系统服务。

## 可选验证

**离线检查队伍逻辑**只需要 .NET SDK，无需启动 MongoDB 或游戏服务。

```powershell
dotnet build .\tools\TransportVerification\TransportVerification.csproj -c Release -o .\artifacts\verification
dotnet .\artifacts\verification\TransportVerification.dll . --teams
```

**检查已启动的本地服务**需要 Python 3.12 或更高版本。模拟客户端会创建或复用本地测试账号。

```powershell
python -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r .\tools\requirements.txt
.\run\launch-local.ps1 -Action Verify -PythonExe .\.venv\Scripts\python.exe
```

将 `-Action Verify` 改为 `-Action Start` 可一次完成启动和两项联调检查。双击 `Start-Local.cmd` 或 `Stop-Local.cmd` 也可以启动或停止服务。启动快捷方式使用 PATH 中的 `python`，该解释器需已安装上述依赖。

## 常见问题

| 现象 | 检查方法 |
| --- | --- |
| 构建还没开始就失败 | 运行 `dotnet --list-sdks` 确认安装了支持 .NET 8 的 SDK，并检查 NuGet 连接。 |
| 端口被占用 | 停止之前的本地实例，检查是否有其他服务正在使用上述三个端口。 |
| 启动超时 | 查看 `logs/server.stderr.log`、`logs/server.stdout.log` 和 `logs/mongodb.log`。使用联调启动器时查看 `logs/local-*/launch.json` 和同目录下的日志。 |
| 提示缺少资源 | 确认 `exports/server-resources/TableCfg/` 与 `exports/server-resources/Json/` 均存在。使用随附脚本启动，确保工作目录为 `run/`。 |

## 源码与依赖

服务端代码位于 [server/src](server/src)，协议位于 [server/Campofinale.Protocol](server/Campofinale.Protocol)。[PROVENANCE.json](PROVENANCE.json) 记录上游 r18 快照的来源，文件中的构建哈希对应原始快照。

工程依赖原包随附的预编译文件 `StardustUtils.dll`，原包未提供其源码。[MongoDB 目录](tools/mongodb) 保留 Windows 8.0.17 可执行文件、许可证和第三方声明。仓库保留原作者署名及相关声明。
